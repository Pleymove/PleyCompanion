// The transcribe.cpp helper process (0.14, Mission 2): PleyCompanion.exe started with --pley-transcribe-helper, caught in
// Program.Main before any UI exists. It holds one model (Voxtral…) loaded between takes, and answers the requests of
// Core/Speech/Transcribe/TranscribeCppProtocol.cs, one JSON line each way. Audio and text stay in memory: nothing is
// written to disk or to the log but the engine's own device and timing lines.
//
// Two threads: the input thread reads every line as it arrives, so an "abort" stops the computation in progress at once
// (transcribe.cpp polls the session's abort callback between chunks and decode steps); the main thread computes the
// requests in order. An abort stops only the requests read before it, never a later one. The helper ends when the app
// closes its input, or after a long silence, so an orphan never lingers.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using OpenClicky.Core.Speech.Transcribe;
using static OpenClicky.Windows.Speech.Transcribe.TranscribeNative;

namespace OpenClicky.Windows.Speech.Transcribe;

public static class TranscribeHelperMain
{
    /// <summary>Longer than the app's own idle unload (10 minutes): the app ends the helper first.</summary>
    public static readonly TimeSpan IdleExit = TimeSpan.FromMinutes(15);

    public static bool IsHelperInvocation(string[] args) => args.Contains(TranscribeCppEngineFacts.HelperFlag);

    public static int Run(string[] args)
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };
        return Serve(input, output, TranscribeCppEngineFacts.FolderIn(AppContext.BaseDirectory), IdleExit);
    }

    /// <summary>Answers requests until the input closes or stays silent for <paramref name="idleExit"/>.</summary>
    public static int Serve(TextReader input, TextWriter output, string bundleFolder, TimeSpan idleExit)
    {
        using var queue = new BlockingCollection<(long Sequence, TranscribeCppRequest? Request)>();
        var reader = new Thread(() =>
        {
            long sequence = 0;
            try
            {
                string? line;
                while ((line = input.ReadLine()) is not null)
                {
                    var request = TranscribeCppProtocol.ReadRequest(line);
                    if (request?.Op == TranscribeCppOps.Abort)
                    {
                        AbortState.AbortUpTo(sequence);
                        continue;
                    }
                    queue.Add((++sequence, request));
                }
            }
            catch (IOException) { }
            finally { queue.CompleteAdding(); }
        }) { IsBackground = true, Name = "transcribe.cpp input" };
        reader.Start();

        using var engine = new HelperEngine(bundleFolder);
        while (true)
        {
            if (!queue.TryTake(out var item, idleExit))
            {
                if (queue.IsCompleted) return 0;
                Console.Error.WriteLine("transcribe helper: idle, exiting");
                return 0;
            }
            AbortState.Begin(item.Sequence);
            TranscribeCppReply reply;
            try
            {
                reply = item.Request is { } request ? engine.Handle(request) : new() { Error = "requête illisible" };
            }
            catch (Exception error)
            {
                reply = new() { Error = error.Message };
            }
            output.WriteLine(TranscribeCppProtocol.Serialize(reply));
        }
    }

    /// <summary>Which request runs, and up to which one the app asked to stop.</summary>
    internal static class AbortState
    {
        private static long current;
        private static long abortUpTo;

        public static void Begin(long sequence) => Interlocked.Exchange(ref current, sequence);

        public static void AbortUpTo(long sequence)
        {
            long seen;
            do { seen = Interlocked.Read(ref abortUpTo); }
            while (sequence > seen && Interlocked.CompareExchange(ref abortUpTo, sequence, seen) != seen);
        }

        public static bool ShouldAbort => Interlocked.Read(ref current) <= Interlocked.Read(ref abortUpTo);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AbortCallback(nint userData) => AbortState.ShouldAbort ? (byte)1 : (byte)0;

    /// <summary>The loaded model and its session; everything native is freed in <see cref="Dispose"/>.</summary>
    private sealed unsafe class HelperEngine(string bundleFolder) : IDisposable
    {
        private bool initialized;
        private nint model;
        private nint session;
        private string? loadedKey;
        private bool streams;
        private bool streaming;
        private TranscribeCppReply? loadReply;

        public TranscribeCppReply Handle(TranscribeCppRequest request)
        {
            EnsureInitialized();
            return request.Op switch
            {
                TranscribeCppOps.Info => Info(),
                TranscribeCppOps.Load => Load(request),
                TranscribeCppOps.Begin => Begin(request),
                TranscribeCppOps.Feed => Feed(request),
                TranscribeCppOps.Finalize => Finish(request),
                TranscribeCppOps.Reset => Reset(),
                TranscribeCppOps.Run => RunOffline(request),
                _ => new() { Error = "opération inconnue" },
            };
        }

        private void EnsureInitialized()
        {
            if (initialized) return;
            Initialize(bundleFolder);
            initialized = true;
        }

        private static TranscribeCppReply Info()
        {
            var devices = new List<TranscribeCppDevice>();
            var count = DeviceCount();
            for (var index = 0; index < count; index++)
                if (DeviceGet(index) is var handle and not 0) devices.Add(Describe(handle));
            return new() { Version = TranscribeNative.Version, Commit = Commit, Devices = devices };
        }

        private static TranscribeCppDevice Describe(nint handle)
        {
            DeviceInfo info;
            DeviceInfoInit(&info);
            DeviceGetInfo(handle, &info);
            return new(Utf8(info.Name), Utf8(info.Description), Utf8(info.Kind),
                info.DeviceType is DeviceTypeGpu or DeviceTypeIgpu, info.DeviceType == DeviceTypeIgpu,
                (long)info.MemoryTotal, (long)info.MemoryFree);
        }

        private TranscribeCppReply Load(TranscribeCppRequest request)
        {
            var path = request.ModelPath ?? throw new InvalidOperationException("modèle non précisé");
            if (!path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new InvalidOperationException("Le fichier du modèle est introuvable ; téléchargez-le de nouveau dans Reconnaissance vocale.");
            var backend = request.Backend ?? "auto";
            var key = $"{path}|{backend}|{request.ContextTokens}";
            if (key == loadedKey && loadReply is not null) return loadReply with { Reused = true };
            FreeModel();

            var timer = Stopwatch.StartNew();
            var requested = backend switch { "cpu" => BackendCpu, "gpu" => BackendVulkan, _ => BackendAuto };
            string? fallbackNote = null;
            if (!TryLoad(path, requested, request.ContextTokens, out var failure))
            {
                if (requested == BackendCpu) throw new InvalidOperationException(failure);
                // The GPU could not hold it (memory, driver): the processor, slower, before giving up.
                Console.Error.WriteLine($"transcribe helper: GPU load failed ({failure}); trying the processor");
                fallbackNote = failure;
                if (!TryLoad(path, BackendCpu, request.ContextTokens, out var cpuFailure))
                    throw new InvalidOperationException(cpuFailure);
            }
            var device = ModelDevice(model) is var handle and not 0 ? Describe(handle) : null;
            loadedKey = key;
            loadReply = new()
            {
                Device = device?.Description ?? "?",
                DeviceKind = device?.Kind ?? "?",
                LoadMs = timer.Elapsed.TotalMilliseconds,
                Streams = streams,
                Note = fallbackNote is null ? null : "GPU indisponible pour ce modèle : " + fallbackNote,
            };
            return loadReply;
        }

        /// <summary>Loads, opens a session and computes one second of silence (the GPU's kernels are built there, and a
        /// model too large for the device fails here rather than in the person's first take).</summary>
        private bool TryLoad(string path, int backend, int contextTokens, out string failure)
        {
            failure = "";
            var pathBytes = Utf8Z(path);
            ModelLoadParams load;
            ModelLoadParamsInit(&load);
            load.Backend = backend;
            nint loaded;
            int status;
            fixed (byte* p = pathBytes) status = ModelLoadFile(p, &load, &loaded);
            if (status != Ok)
            {
                failure = Explain(status);
                return false;
            }
            SessionParams parameters;
            SessionParamsInit(&parameters);
            parameters.ContextTokens = contextTokens;
            nint opened;
            status = SessionInit(loaded, &parameters, &opened);
            if (status != Ok)
            {
                ModelFree(loaded);
                failure = Explain(status);
                return false;
            }
            SetAbortCallback(opened, (nint)(delegate* unmanaged[Cdecl]<nint, byte>)&AbortCallback, 0);
            var silence = new float[TranscribeCppProtocol.SampleRate];
            fixed (float* pcm = silence) status = TranscribeNative.Run(opened, pcm, silence.Length, null);
            if (status != Ok)
            {
                SessionFree(opened);
                ModelFree(loaded);
                failure = Explain(status);
                return false;
            }
            model = loaded;
            session = opened;
            streams = ModelAcceptsExtKind(loaded, SlotStream, ExtKindVoxtralRealtimeStream) != 0;
            return true;
        }

        private TranscribeCppReply Begin(TranscribeCppRequest request)
        {
            RequireModel();
            if (!streams) throw new InvalidOperationException("Ce modèle ne transcrit pas en temps réel.");
            if (streaming) StreamReset(session);
            VoxtralRealtimeStreamExt extension;
            VoxtralRealtimeStreamExtInit(&extension);
            if (request.DelayTokens is { } delay) extension.DelayTokens = delay;
            // Decode on every piece: the app already sends one piece at a time, as fast as the model answers.
            extension.MinDecodeIntervalMs = 0;
            StreamParams parameters;
            StreamParamsInit(&parameters);
            parameters.Family = (nint)(&extension);
            var status = StreamBegin(session, null, &parameters);
            if (status != Ok) throw new InvalidOperationException("Le flux n’a pas pu démarrer : " + Explain(status));
            streaming = true;
            return new();
        }

        private TranscribeCppReply Feed(TranscribeCppRequest request)
        {
            RequireStream();
            var samples = Samples(request);
            if (samples.Length == 0) return Snapshot(0, 0);
            var timer = Stopwatch.StartNew();
            StreamUpdate update;
            StreamUpdateInit(&update);
            int status;
            fixed (float* pcm = samples) status = StreamFeed(session, pcm, samples.Length, &update);
            if (status != Ok)
            {
                streaming = false;
                throw new InvalidOperationException(Explain(status));
            }
            return Snapshot(update.InputReceivedMs, timer.Elapsed.TotalMilliseconds);
        }

        private TranscribeCppReply Finish(TranscribeCppRequest request)
        {
            RequireStream();
            var timer = Stopwatch.StartNew();
            var samples = Samples(request);
            StreamUpdate update;
            StreamUpdateInit(&update);
            int status = Ok;
            if (samples.Length > 0)
                fixed (float* pcm = samples) status = StreamFeed(session, pcm, samples.Length, &update);
            if (status == Ok) status = StreamFinalize(session, &update);
            streaming = false;
            if (status != Ok) throw new InvalidOperationException(Explain(status));
            return Snapshot(update.InputReceivedMs, timer.Elapsed.TotalMilliseconds) with { Truncated = WasTruncated(session) != 0 };
        }

        private TranscribeCppReply Reset()
        {
            if (session != 0) StreamReset(session);
            streaming = false;
            return new();
        }

        private TranscribeCppReply RunOffline(TranscribeCppRequest request)
        {
            RequireModel();
            if (streaming)
            {
                StreamReset(session);
                streaming = false;
            }
            var samples = Samples(request);
            if (samples.Length == 0) return new();
            var timer = Stopwatch.StartNew();
            var language = request.Language is { Length: > 0 } code ? Utf8Z(code) : null;
            RunParams parameters;
            RunParamsInit(&parameters);
            int status;
            fixed (byte* lang = language)
            fixed (float* pcm = samples)
            {
                if (lang != null) parameters.Language = (nint)lang;
                status = TranscribeNative.Run(session, pcm, samples.Length, &parameters);
            }
            if (status != Ok) throw new InvalidOperationException(Explain(status));
            var text = Utf8(FullText(session));
            return new()
            {
                Text = text,
                Committed = text,
                ReceivedMs = TranscribeCppProtocol.DurationMs(samples.Length * 2L),
                ComputeMs = timer.Elapsed.TotalMilliseconds,
                Truncated = WasTruncated(session) != 0,
            };
        }

        private TranscribeCppReply Snapshot(long receivedMs, double computeMs)
        {
            StreamText text;
            StreamTextInit(&text);
            var status = StreamGetText(session, &text);
            if (status != Ok) throw new InvalidOperationException(Explain(status));
            return new()
            {
                Text = Utf8(text.FullText, text.FullTextBytes),
                Committed = Utf8(text.CommittedText, text.CommittedTextBytes),
                Tentative = Utf8(text.TentativeText, text.TentativeTextBytes),
                ReceivedMs = receivedMs,
                ComputeMs = computeMs,
            };
        }

        private static float[] Samples(TranscribeCppRequest request) =>
            string.IsNullOrEmpty(request.Pcm16Base64) ? [] : TranscribeCppProtocol.FloatSamples(Convert.FromBase64String(request.Pcm16Base64));

        private void RequireModel()
        {
            if (session == 0) throw new InvalidOperationException("Aucun modèle chargé.");
        }

        private void RequireStream()
        {
            RequireModel();
            if (!streaming) throw new InvalidOperationException("Aucun flux en cours.");
        }

        private static string Explain(int status) => status switch
        {
            ErrAborted => "Transcription interrompue.",
            ErrOom => "Mémoire insuffisante pour ce modèle.",
            ErrBackend => "Le processeur graphique n’a pas pu exécuter ce modèle.",
            _ => "Erreur du moteur : " + TranscribeNative.Describe(status),
        };

        private void FreeModel()
        {
            if (session != 0) SessionFree(session);
            if (model != 0) ModelFree(model);
            session = 0;
            model = 0;
            loadedKey = null;
            loadReply = null;
            streaming = false;
            streams = false;
        }

        public void Dispose() => FreeModel();
    }
}
