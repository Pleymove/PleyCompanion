// The local voices side by side on the Windows runner (--pley-smoke-voice-fr, after the Pocket latency measurements):
// Estelle, Kokoro (Siwis), Piper Siwis and Supertonic 3 say the study's five French sentences (docs/etudes/synthese-vocale.md).
// For each voice: model load, first sound (the short sentence, after a warm-up), RTF per sentence, the peak private memory
// of its engine process, and intelligibility (each WAV re-transcribed by Parakeet Ultra, word error rate). The WAVs and a
// JSON report go beside the smoke report; the catalog's Windows measures come from here.
//
// Supertonic is new in 0.15: it is downloaded through the real manager, must speak French that Ultra understands, and is
// removed afterwards. The other voices are only measured (they have their own checks in the smoke).

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Speech;

namespace OpenClicky.Windows.Speech;

internal static class TtsComparisonProbe
{
    private sealed record SentenceResult(string Sentence, int GenerationMs, double AudioSeconds, double Rtf, double Wer, string Heard);

    private sealed record VoiceResult(string Voice, int LoadMs, int FirstSoundMs, double MeanRtf, double MeanWer, long PeakPrivateMb,
        int SampleRate, IReadOnlyList<SentenceResult> Sentences);

    public static async Task RunAsync(PocketVoice pocket, TextWriter report, string folder, CancellationToken cancellationToken)
    {
        var runtime = VoiceModelRuntime.Shared ?? throw new InvalidOperationException("The voice runtime is not ready.");
        var ultra = runtime.FindRecognizer(VoiceModelCatalog.ParakeetUltra);
        if (ultra is not { IsModelInstalled: true }) throw new InvalidOperationException("Parakeet Ultra must be installed to measure intelligibility.");
        var output = Path.Combine(folder, "tts-comparaison");
        Directory.CreateDirectory(output);

        var supertonic = runtime.FindVoice(SpeechVoiceChoice.Supertonic) ?? throw new InvalidOperationException("Supertonic is not in the runtime.");
        var download = Stopwatch.StartNew();
        supertonic.Download();
        while (supertonic.State is not ModelInstallState.InstalledState)
        {
            if (supertonic.State is ModelInstallState.FailedState failure) throw new InvalidOperationException("Supertonic download: " + failure.Message);
            await Task.Delay(200, cancellationToken);
        }
        report.WriteLine(FormattableString.Invariant($"Supertonic 3 verified and installed in {download.Elapsed.TotalSeconds:F2} s."));

        var results = new List<VoiceResult>();
        try
        {
            results.Add(await MeasureAsync("pocket-estelle", pocket, ultra, output, cancellationToken));
            foreach (var choice in new[] { SpeechVoiceChoice.Kokoro, SpeechVoiceChoice.Piper, SpeechVoiceChoice.Supertonic })
            {
                if (runtime.FindVoice(choice) is not { IsModelInstalled: true } voice)
                {
                    report.WriteLine($"  {choice.StoredValue()}: not installed at this point, not measured.");
                    continue;
                }
                results.Add(await MeasureAsync(choice.StoredValue()!, voice, ultra, output, cancellationToken));
            }

            // A male preset must give another voice than the default (Aurore, F1).
            var previous = OpenClickyConfiguration.Settings.SupertonicSpeaker;
            try
            {
                OpenClickyConfiguration.Update(shell => shell.SupertonicSpeaker = 5);
                var arno = await supertonic.AudioAsync(TtsIntelligibility.FrenchSentences[0].Text, "fr", cancellationToken);
                await File.WriteAllBytesAsync(Path.Combine(output, "supertonic-3-arno-courte.wav"), arno, cancellationToken);
                var aurore = await File.ReadAllBytesAsync(Path.Combine(output, "supertonic-3-courte.wav"), cancellationToken);
                if (arno.AsSpan().SequenceEqual(aurore)) throw new InvalidOperationException("Supertonic's preset 5 (Arno) spoke with the default voice.");
                var heard = await ultra.TranscribeAsync(Pcm16k(arno), "fr", cancellationToken);
                var wer = TtsIntelligibility.WordErrorRate(TtsIntelligibility.FrenchSentences[0].Text, heard);
                report.WriteLine(FormattableString.Invariant($"  Supertonic preset Arno (M1): WER {wer:P0} ({heard})."));
                if (wer > 0.35) throw new InvalidOperationException("Supertonic's Arno preset was not understood: " + heard);
            }
            finally
            {
                OpenClickyConfiguration.Update(shell => shell.SupertonicSpeaker = previous);
            }
        }
        finally
        {
            await supertonic.RemoveAsync();
        }
        if (supertonic.IsModelInstalled) throw new InvalidOperationException("Supertonic was not removed.");

        report.WriteLine("Local voices compared (same runner, five French sentences; first sound = the whole short sentence after a warm-up, Estelle one process per piece: her progressive first sound is above):");
        foreach (var voice in results)
            report.WriteLine(FormattableString.Invariant(
                $"  {voice.Voice}: load {voice.LoadMs} ms, first sound {voice.FirstSoundMs} ms, mean RTF {voice.MeanRtf:F3}, peak engine memory {voice.PeakPrivateMb} MB, re-transcribed WER {voice.MeanWer:P1}, {voice.SampleRate} Hz."));
        await File.WriteAllTextAsync(Path.Combine(output, "mesures.json"), JsonSerializer.Serialize(new
        {
            runner = $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} / {Environment.ProcessorCount} logical CPUs",
            date = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            voices = results,
        }, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);

        var measured = results.FirstOrDefault(voice => voice.Voice == SupertonicVoice.Id)
            ?? throw new InvalidOperationException("Supertonic was not measured.");
        if (measured.SampleRate != 44_100 || measured.Sentences.Any(sentence => sentence.AudioSeconds < 1))
            throw new InvalidOperationException("Supertonic did not return the expected 44.1 kHz French audio.");
        if (measured.MeanWer > 0.2) throw new InvalidOperationException(FormattableString.Invariant($"Supertonic's French was not understood (WER {measured.MeanWer:P0})."));
    }

    private static async Task<VoiceResult> MeasureAsync(string name, LocalSpeechVoice voice, ParakeetDictation ultra, string output, CancellationToken cancellationToken)
    {
        using var sampler = new MemorySampler(voice);
        var load = Stopwatch.StartNew();
        await voice.AudioAsync("Bonjour.", "fr", cancellationToken);
        var loadMs = (int)load.ElapsedMilliseconds;
        var sentences = new List<SentenceResult>();
        var sampleRate = 0;
        foreach (var (sentence, text, _) in TtsIntelligibility.FrenchSentences)
        {
            var timer = Stopwatch.StartNew();
            var wav = await voice.AudioAsync(text, "fr", cancellationToken);
            var generation = timer.Elapsed;
            await File.WriteAllBytesAsync(Path.Combine(output, $"{name}-{sentence}.wav"), wav, cancellationToken);
            double seconds;
            using (var reader = new WaveFileReader(new MemoryStream(wav)))
            {
                seconds = reader.TotalTime.TotalSeconds;
                sampleRate = reader.WaveFormat.SampleRate;
            }
            var heard = await ultra.TranscribeAsync(Pcm16k(wav), "fr", cancellationToken);
            sentences.Add(new SentenceResult(sentence, (int)generation.TotalMilliseconds, Math.Round(seconds, 2),
                seconds > 0 ? Math.Round(generation.TotalSeconds / seconds, 3) : 0,
                Math.Round(TtsIntelligibility.WordErrorRate(text, heard), 3), heard));
        }
        var counted = sentences.Where((_, index) => TtsIntelligibility.FrenchSentences[index].CountsForWer).ToList();
        return new VoiceResult(name, loadMs, sentences[0].GenerationMs, Math.Round(sentences.Average(sentence => sentence.Rtf), 3),
            Math.Round(counted.Average(sentence => sentence.Wer), 3), sampler.PeakMegabytes, sampleRate, sentences);
    }

    /// <summary>Any WAV as Parakeet's 16 kHz mono PCM16.</summary>
    private static byte[] Pcm16k(byte[] wav)
    {
        using var reader = new WaveFileReader(new MemoryStream(wav));
        ISampleProvider samples = reader.ToSampleProvider();
        if (samples.WaveFormat.Channels > 1) samples = new StereoToMonoSampleProvider(samples);
        if (samples.WaveFormat.SampleRate != 16_000) samples = new WdlResamplingSampleProvider(samples, 16_000);
        var all = new List<float>();
        var buffer = new float[16_000];
        int read;
        while ((read = samples.Read(buffer, 0, buffer.Length)) > 0) all.AddRange(buffer.AsSpan(0, read).ToArray());
        return BuddyPCM16AudioConverter.FloatToPcm16(all.ToArray());
    }

    /// <summary>
    /// The peak private memory of a voice's engine, sampled every 50 ms: its helper process (sherpa-onnx voices), or every
    /// pocket-tts process (Estelle runs the official runtime, one process per piece or a kept-ready server).
    /// </summary>
    private sealed class MemorySampler : IDisposable
    {
        private readonly CancellationTokenSource stop = new();
        private readonly Task loop;
        private long peak;

        public MemorySampler(LocalSpeechVoice voice)
        {
            loop = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    long total = 0;
                    var processes = voice is PocketVoice ? Process.GetProcessesByName("pocket-tts")
                        : voice.EngineProcessId is { } id ? TryGet(id) : [];
                    foreach (var process in processes)
                    {
                        using (process)
                        {
                            try { total += process.PrivateMemorySize64; }
                            catch (InvalidOperationException) { }
                        }
                    }
                    if (total > Interlocked.Read(ref peak)) Interlocked.Exchange(ref peak, total);
                    try { await Task.Delay(50, stop.Token); }
                    catch (OperationCanceledException) { }
                }
            });
        }

        public long PeakMegabytes => Interlocked.Read(ref peak) / (1024 * 1024);

        private static Process[] TryGet(int id)
        {
            try { return [Process.GetProcessById(id)]; }
            catch (ArgumentException) { return []; }
        }

        public void Dispose()
        {
            stop.Cancel();
            try { loop.Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException) { }
            stop.Dispose();
        }
    }
}
