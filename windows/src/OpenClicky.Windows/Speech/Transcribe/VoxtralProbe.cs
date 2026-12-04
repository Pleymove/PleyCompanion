// The Windows check of Voxtral Realtime through transcribe.cpp (0.14, Mission 2), run by the windows-voxtral workflow:
//
//   PleyCompanion.exe --pley-smoke-voxtral <folder>
//
// <folder> holds fleurs-fr.wav and jfk.wav (transcribe.cpp's own samples, FLEURS CC-BY-4.0 and public domain, pinned by
// the workflow). The probe goes through the app's own path, not a shortcut:
//   1. the bundled engine (transcribe\, contract 0.5.2) answers from its helper process, with its devices;
//   2. the hardware estimate of the three models on this PC;
//   3. Voxtral Mini 4B Realtime Q4_K_M, found through the voice catalog (Handy's catalog compiled into the app, engine
//      « transcribe-cpp » registered), is downloaded by the model manager, interrupted, then resumed (HTTP Range) and checked;
//   4. a French take is fed to the dictation provider at the microphone's pace (reported: the runner's processor is
//      slower than real time), then at a third of it: words must come back before the release (real streaming);
//   5. a second take reuses the loaded model (same helper, no new load);
//   6. a take cancelled mid-way stops cleanly, and the next take (English, detected) works;
//   7. the whole take read at once (the microphone test);
//   8. progressive insertion end to end (ProgressiveInsertionProbe): the take controller types the engine's settled
//      words into Notepad and a WPF box while the recording plays, stops on a click elsewhere, a window in front or a
//      cancel, never types into a password box, and leaves the clipboard alone.
// Memory is measured, not assumed: the helper process (private bytes, working set) and PleyCompanion's own process,
// idle, model loaded, at their peak during a streamed take, during a whole take read at once, during the insertion
// scenarios and after unloading.
// results.txt and metrics.json go to <folder>; the exit code is the number of failed checks. Texts go only there (CI
// samples, not anyone's speech), never to the app log.

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;
using OpenClicky.Core.Speech.Transcribe;
using OpenClicky.Windows.Dictation;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Speech.Transcribe;

internal static class VoxtralProbe
{
    public const string Argument = "--pley-smoke-voxtral";

    private const int BytesPer100Ms = 16_000 * 2 / 10;
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan FinalTimeout = TimeSpan.FromMinutes(5);

    public static int Run(string folder) => Task.Run(() => RunAsync(folder)).GetAwaiter().GetResult();

    private sealed record TakeResult(string Final, int Updates, TimeSpan FirstWords, TimeSpan FinalLatency, double AudioSeconds,
        StreamingTranscript? LastPartial, IReadOnlyList<string> Partials);

    private static async Task<int> RunAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringWriter();
        var metrics = new Dictionary<string, object?>();
        var failures = new List<string>();
        void Check(bool ok, string what)
        {
            report.WriteLine((ok ? "OK    " : "FAIL  ") + what);
            if (!ok) failures.Add(what);
        }

        try
        {
            AppComposition.RegisterLocalModels(new ProcessRunner(), mainThread: null);
            var engine = TranscribeCppEngine.Shared ?? throw new InvalidOperationException("TranscribeCppEngine.Shared is not registered.");

            // 1. The bundled engine.
            Check(TranscribeCppEngineFacts.IsBundledIn(AppContext.BaseDirectory), $"engine bundled in {TranscribeCppEngine.BundleFolder}");
            var started = Stopwatch.StartNew();
            var info = await engine.InfoAsync();
            metrics["engineVersion"] = info.Version;
            metrics["engineCommit"] = info.Commit;
            metrics["infoMs"] = started.Elapsed.TotalMilliseconds;
            metrics["devices"] = info.Devices;
            Check(info.Version == TranscribeCppEngineFacts.Version, $"engine version {info.Version}");
            var memory = new Dictionary<string, object>();
            metrics["memory"] = memory;
            void Memory(string phase, MemoryPeaks peaks)
            {
                memory[phase] = peaks;
                report.WriteLine($"      memory {phase}: {peaks}");
            }
            Memory("engine started, no model", MemoryPeaks.Now(engine.ProcessId));
            foreach (var device in info.Devices ?? [])
                report.WriteLine($"      device {device.Name}: {device.Description} ({device.Kind}{(device.IsGpu ? ", GPU" : "")}, {device.MemoryTotal / 1_048_576} MB)");

            // 2. What this PC can run.
            var ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            var disk = new DriveInfo(Path.GetPathRoot(TranscribeCppEngine.ModelFolder("x"))!).AvailableFreeSpace;
            var pc = HardwareSnapshot.From(ram, info.Devices, disk);
            metrics["ramBytes"] = ram;
            metrics["freeDiskBytes"] = disk;
            foreach (var spec in TranscribeCppModels.All)
            {
                var fit = HardwareFit.Assess(spec, pc);
                report.WriteLine($"      {spec.File.FileName}: {fit.Placement}, {fit.Verdict}. {fit.Summary}");
            }

            // 3. The model from the voice catalog, then its download, interrupted then resumed, through the model manager.
            VoiceCatalogStore.EnsureShared();
            var entry = CatalogModels.FindEntry(TranscribeCppCatalog.VoxtralMiniRealtimeLightId)
                ?? throw new InvalidOperationException("Voxtral Mini 4B Realtime Q4_K_M is not in the voice catalog.");
            var support = InferenceEngineRegistry.Check(entry, VoiceCatalogStore.AppVersionText);
            Check(support.IsSupported, $"catalog entry {entry.Id} runs on the bundled engine: {support.Support} {support.Reason}");
            var model = CatalogModels.FindStt(entry.Id) ?? throw new InvalidOperationException("The catalog entry did not bind to a model.");
            Check(model.Engine == LocalSttEngine.TranscribeCpp && model.Gguf is { Mode: TranscribeCppMode.Streaming },
                $"bound as a transcribe.cpp streaming model ({model.Gguf?.File.FileName})");
            var runtime = VoiceModelRuntime.Shared ?? throw new InvalidOperationException("VoiceModelRuntime.Shared is not registered.");
            var dictation = runtime.FindRecognizer(model) ?? throw new InvalidOperationException("Voxtral is not in the model manager.");
            var file = model.Gguf!.File;
            var undecidedBefore = RecommendedDictation.IsUndecidedProfile(Core.Configuration.Preferences.Shared, Core.Configuration.OpenClickyConfiguration.Settings);
            if (!dictation.IsModelInstalled)
            {
                var download = Stopwatch.StartNew();
                dictation.Download();
                await WaitUntilAsync(() => dictation.State is ModelInstallState.DownloadingState { Fraction: >= 0.05 } or ModelInstallState.FailedState, TimeSpan.FromMinutes(10));
                dictation.CancelDownload();
                await WaitUntilAsync(() => !dictation.State.IsBusy, TimeSpan.FromMinutes(1));
                var partial = GgufDownload.PartialBytes(file, dictation.Package.ModelFolder);
                metrics["partialBytesAfterCancel"] = partial;
                Check(partial > 0 && !dictation.IsModelInstalled, $"cancelled download kept {partial / 1_048_576} MB for the next attempt");

                dictation.Download();
                await WaitUntilAsync(() => dictation.State is ModelInstallState.InstalledState or ModelInstallState.FailedState, DownloadTimeout);
                metrics["downloadSeconds"] = download.Elapsed.TotalSeconds;
                Check(dictation.IsModelInstalled, $"download resumed and checked (SHA-256) in {download.Elapsed.TotalSeconds:F0} s: {dictation.State}");
            }
            else report.WriteLine("      model already in place: download not repeated");
            if (undecidedBefore && dictation.IsModelInstalled)
                Check(Core.Configuration.OpenClickyConfiguration.Settings.ParakeetModel == RecommendedDictation.ModelId,
                    $"new profile: the recommended model is in use once installed ({Core.Configuration.OpenClickyConfiguration.Settings.ParakeetModel ?? "none"})");
            else report.WriteLine($"      profile had a choice before the download (undecided: {undecidedBefore}): nothing adopted");
            if (!dictation.IsModelInstalled) return Finish(folder, report, metrics, failures);
            Check(await GgufDownload.MatchesAsync(GgufDownload.TargetPath(file, dictation.Package.ModelFolder), file), "installed file matches its pinned SHA-256");

            // 4. A French take at the microphone's pace, through the dictation provider.
            var french = ReadWav(Path.Combine(folder, "fleurs-fr.wav"));
            var english = ReadWav(Path.Combine(folder, "jfk.wav"));
            // The model is loaded first (what « keep ready » does at start-up), so the take measures streaming, not the load.
            var loading = Stopwatch.StartNew();
            await dictation.TranscribeAsync([], "fr");
            metrics["coldLoadMs"] = loading.Elapsed.TotalMilliseconds;
            Memory("model loaded, idle", MemoryPeaks.Now(engine.ProcessId));
            var provider = new ParakeetTranscriptionProvider(() => null, () => dictation, () => "fr");
            // At the microphone's pace: what a person gets on this PC. The runner has no GPU and its processor is slower
            // than real time for this model (Handy publishes 0.59× on a Ryzen 7 4750U), so here the words may only come
            // after the release: reported, not failed.
            TakeResult? first;
            await using (var sampler = new MemorySampler(() => engine.ProcessId))
            {
                first = await TakeAsync(provider, french, cancelAfter: null);
                Memory("peak during a streamed take", sampler.Peaks);
            }
            var helperPid = engine.ProcessId;
            var load = engine.LastLoad;
            metrics["load"] = load;
            metrics["take1"] = Describe(first!);
            report.WriteLine($"      loaded on {load?.DeviceKind} ({load?.Device}) in {load?.LoadMs:F0} ms{(load?.Note is { } note ? $" — {note}" : "")}");
            report.WriteLine($"      at the microphone's pace: {first!.Updates} live updates during the {first.AudioSeconds:F1} s take, final text {first.FinalLatency.TotalMilliseconds:F0} ms after the release");
            Check(WordCount(first.Final) >= 8, $"final French text: « {first.Final} »");

            // At a pace this processor can follow (a third of real time): the words must come while the audio still arrives,
            // settled ones first; this checks the streaming itself, whatever the hardware's speed.
            var slow = await TakeAsync(provider, french, cancelAfter: null, millisecondsPer100Ms: 300);
            metrics["takeSlowPace"] = Describe(slow!);
            Check(slow!.Updates >= 3, $"words before the release at a third of real time: {slow.Updates} updates, first after {slow.FirstWords.TotalSeconds:F1} s");
            Check(slow.LastPartial is { Committed.Length: > 0 }, $"settled words before the release: « {slow.LastPartial?.Committed} » + tentative « {slow.LastPartial?.Tentative} »");
            Check(WordCount(slow.Final) >= 8, $"final text after {slow.FinalLatency.TotalMilliseconds:F0} ms: « {slow.Final} »");
            foreach (var partial in slow.Partials.Take(15)) report.WriteLine($"      partial: {partial}");

            // 5. The loaded model serves the next take.
            var second = await TakeAsync(provider, french, cancelAfter: null);
            metrics["take2"] = Describe(second!);
            Check(engine.ProcessId == helperPid && ReferenceEquals(engine.LastLoad, load), $"second take reused the loaded model (helper {engine.ProcessId}), final {second!.FinalLatency.TotalMilliseconds:F0} ms");
            Check(second.Final.Length > 0, $"second take: « {second.Final} »");

            // 6. A take cancelled mid-way, then an English take (language detected).
            var cancelled = await TakeAsync(provider, french, cancelAfter: TimeSpan.FromSeconds(3));
            Check(cancelled is null, "cancelled take ended without a final text or an error");
            var englishProvider = new ParakeetTranscriptionProvider(() => null, () => dictation, () => null);
            var third = await TakeAsync(englishProvider, english, cancelAfter: null);
            metrics["take3English"] = Describe(third!);
            Check(third!.Final.Contains("country", StringComparison.OrdinalIgnoreCase), $"take after the cancellation (English): « {third.Final} »");
            Check(engine.ProcessId == helperPid, "same helper after the cancellation");

            // 7. The whole take at once (the microphone test).
            var run = Stopwatch.StartNew();
            string whole;
            await using (var sampler = new MemorySampler(() => engine.ProcessId))
            {
                whole = await dictation.TranscribeAsync(french, "fr");
                Memory("peak during a whole take read at once", sampler.Peaks);
            }
            metrics["wholeTakeMs"] = run.Elapsed.TotalMilliseconds;
            Check(WordCount(whole) >= 8, $"whole take read at once in {run.Elapsed.TotalMilliseconds:F0} ms: « {whole} »");

            metrics["latencyReport"] = TranscribeCppStreamingSession.LatencyReport;
            report.WriteLine("      " + TranscribeCppStreamingSession.LatencyReport?.Summary);

            // 8. Progressive insertion, end to end.
            await using (var sampler = new MemorySampler(() => engine.ProcessId))
            {
                await ProgressiveInsertionProbe.RunAsync(model, french, Check, report, metrics, folder);
                Memory("peak during the insertion scenarios", sampler.Peaks);
            }

            await engine.UnloadAsync();
            Check(!engine.IsRunning, "unloading ends the helper");
            GC.Collect();
            Memory("after unloading", MemoryPeaks.Now(engine.ProcessId));
        }
        catch (Exception error)
        {
            Check(false, $"probe stopped: {error.GetType().Name}: {error.Message}");
        }
        return Finish(folder, report, metrics, failures);
    }

    private static int Finish(string folder, StringWriter report, Dictionary<string, object?> metrics, List<string> failures)
    {
        report.WriteLine(failures.Count == 0 ? "Voxtral probe: every check passed." : $"Voxtral probe: {failures.Count} check(s) failed.");
        metrics["failures"] = failures;
        File.WriteAllText(Path.Combine(folder, "results.txt"), report.ToString());
        File.WriteAllText(Path.Combine(folder, "metrics.json"), JsonSerializer.Serialize(metrics, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
        return failures.Count;
    }

    private static object Describe(TakeResult take) => new
    {
        take.Updates,
        FirstWordsMs = take.FirstWords.TotalMilliseconds,
        FinalLatencyMs = take.FinalLatency.TotalMilliseconds,
        take.AudioSeconds,
        take.Final,
    };

    /// <summary>Feeds <paramref name="pcm16"/> 100 ms at a time, at the microphone's pace; null when cancelled.</summary>
    private static async Task<TakeResult?> TakeAsync(IBuddyTranscriptionProvider provider, byte[] pcm16, TimeSpan? cancelAfter,
        int millisecondsPer100Ms = 100)
    {
        var final = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var partials = new List<string>();
        var clock = Stopwatch.StartNew();
        TimeSpan? firstWords = null;
        var session = await provider.StartStreamingSessionAsync([], text =>
        {
            lock (partials)
            {
                firstWords ??= clock.Elapsed;
                partials.Add(text);
            }
        }, text => final.TrySetResult(text), error => final.TrySetException(error));
        if (session is not TranscribeCppStreamingSession streaming)
            throw new InvalidOperationException($"The take went to {session.GetType().Name}, not to the transcribe.cpp stream.");

        for (var offset = 0; offset < pcm16.Length; offset += BytesPer100Ms)
        {
            streaming.AppendPcm16(pcm16[offset..Math.Min(pcm16.Length, offset + BytesPer100Ms)]);
            var due = TimeSpan.FromMilliseconds((offset / BytesPer100Ms + 1) * millisecondsPer100Ms);
            if (cancelAfter is { } limit && due >= limit)
            {
                streaming.Cancel();
                await streaming.Completion.WaitAsync(TimeSpan.FromMinutes(2));
                await Task.Delay(500);
                if (final.Task.IsCompleted) throw new InvalidOperationException("A cancelled take still answered.");
                return null;
            }
            if (due > clock.Elapsed) await Task.Delay(due - clock.Elapsed);
        }
        var latestPartial = streaming.Latest;
        int updates;
        lock (partials) updates = partials.Count;
        var released = Stopwatch.StartNew();
        streaming.RequestFinalTranscript();
        var text = await final.Task.WaitAsync(FinalTimeout);
        await streaming.Completion.WaitAsync(TimeSpan.FromMinutes(1));
        lock (partials)
            return new TakeResult(text, updates, firstWords ?? TimeSpan.Zero, released.Elapsed, pcm16.Length / 32_000.0, latestPartial, [.. partials]);
    }

    /// <summary>Memory in MB: the helper process (null when it is not running) and PleyCompanion's own process.</summary>
    private sealed record MemoryPeaks(double? HelperPrivateMb, double? HelperWorkingSetMb, double? HelperPeakWorkingSetMb,
                                      double OwnPrivateMb, double OwnWorkingSetMb)
    {
        public static MemoryPeaks Now(int? helperProcessId)
        {
            var (helperPrivate, helperWorkingSet, helperPeak) = Read(helperProcessId);
            using var own = Process.GetCurrentProcess();
            return new(helperPrivate, helperWorkingSet, helperPeak, Mb(own.PrivateMemorySize64), Mb(own.WorkingSet64));
        }

        public static (double? Private, double? WorkingSet, double? Peak) Read(int? processId)
        {
            if (processId is not { } id) return (null, null, null);
            try
            {
                using var process = Process.GetProcessById(id);
                return (Mb(process.PrivateMemorySize64), Mb(process.WorkingSet64), Mb(process.PeakWorkingSet64));
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return (null, null, null); }
        }

        public static double Mb(long bytes) => Math.Round(bytes / 1_048_576.0, 1);

        public override string ToString() =>
            $"helper {(HelperPrivateMb is { } p ? $"{p:F0} MB private, {HelperWorkingSetMb:F0} MB working set (peak {HelperPeakWorkingSetMb:F0})" : "not running")}; "
            + $"PleyCompanion {OwnPrivateMb:F0} MB private, {OwnWorkingSetMb:F0} MB working set";
    }

    /// <summary>The highest memory seen every 100 ms while a step runs.</summary>
    private sealed class MemorySampler : IAsyncDisposable
    {
        private readonly CancellationTokenSource stop = new();
        private readonly Task loop;
        private MemoryPeaks? peaks;

        public MemorySampler(Func<int?> helperProcessId)
        {
            loop = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    var now = MemoryPeaks.Now(helperProcessId());
                    lock (stop)
                    {
                        peaks = peaks is null ? now : new MemoryPeaks(
                            Max(peaks.HelperPrivateMb, now.HelperPrivateMb), Max(peaks.HelperWorkingSetMb, now.HelperWorkingSetMb),
                            Max(peaks.HelperPeakWorkingSetMb, now.HelperPeakWorkingSetMb),
                            Math.Max(peaks.OwnPrivateMb, now.OwnPrivateMb), Math.Max(peaks.OwnWorkingSetMb, now.OwnWorkingSetMb));
                    }
                    try { await Task.Delay(100, stop.Token); }
                    catch (OperationCanceledException) { break; }
                }
            });
        }

        public MemoryPeaks Peaks
        {
            get { lock (stop) return peaks ?? MemoryPeaks.Now(null); }
        }

        private static double? Max(double? a, double? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);

        public async ValueTask DisposeAsync()
        {
            stop.Cancel();
            await loop;
            stop.Dispose();
        }
    }

    private static int WordCount(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > timeout) throw new TimeoutException($"waited {timeout.TotalSeconds:F0} s");
            await Task.Delay(100);
        }
    }

    /// <summary>The PCM16 data of a 16 kHz mono 16-bit WAV.</summary>
    private static byte[] ReadWav(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 44 || BitConverter.ToInt32(bytes, 24) != 16_000 || BitConverter.ToInt16(bytes, 22) != 1 || BitConverter.ToInt16(bytes, 34) != 16)
            throw new InvalidDataException($"{Path.GetFileName(path)} is not 16 kHz mono 16-bit PCM.");
        var position = 12;
        while (position + 8 <= bytes.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(bytes, position, 4);
            var size = BitConverter.ToInt32(bytes, position + 4);
            if (id == "data") return bytes[(position + 8)..Math.Min(bytes.Length, position + 8 + size)];
            position += 8 + size + (size & 1);
        }
        throw new InvalidDataException($"{Path.GetFileName(path)} has no data chunk.");
    }
}
