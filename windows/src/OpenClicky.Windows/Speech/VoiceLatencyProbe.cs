// The voice latency measurements of the French voice smoke (--pley-smoke-voice-fr): Estelle as 0.12.5 to 0.13.0-beta.5
// speak (one `generate` process per piece, the model loaded each time) against Estelle kept ready (the official
// server, loaded once). Same runner, same texts, same binary and model, measured one after the other.
//
// "First sound" here is the local part of the delay between the end of the question and the voice: the first piece's
// audio, ready to play. The answer provider's own delay (network, model) comes on top and is not measured in CI.
// The audio of both paths is kept beside the report so it can be listened to, and both must last about as long:
// a kept-ready voice that cut or stretched sentences fails the smoke.

using System.Diagnostics;
using System.IO;
using NAudio.Wave;
using OpenClicky.Core.Speech;

namespace OpenClicky.Windows.Speech;

internal static class VoiceLatencyProbe
{
    /// <summary>A typical answer as the chunker cuts it: a short first sentence, then grouped sentences.</summary>
    private static readonly (string Name, string Text)[] Answer =
    [
        ("premiere", "D’accord, je regarde ça tout de suite."),
        ("deuxieme", "Le bouton Paramètres se trouve en haut à droite de la fenêtre, juste à côté de ton nom. Clique dessus pour ouvrir le menu."),
        ("troisieme", "Ensuite, choisis l’onglet Voix, puis active l’option qui te convient. Les changements sont enregistrés tout de suite, tu n’as pas besoin de redémarrer l’application. Si tu veux revenir en arrière, il suffit de désactiver la même option au même endroit, et tout redevient comme avant."),
    ];

    private sealed record Piece(string Name, TimeSpan Generation, TimeSpan Audio, double Rms);

    public static async Task RunAsync(PocketVoice pocket, TextWriter report, string folder, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        var keepReady = pocket.KeepReady;
        try
        {
            // Before: one process per piece, nothing kept.
            pocket.KeepReady = () => LocalVoiceKeepReady.Off;
            await pocket.Server.StopAsync();
            var before = new List<Piece>();
            foreach (var (name, text) in Answer)
                before.Add(await MeasureAsync(pocket, name, text, Path.Combine(folder, $"pocket-avant-{name}.wav"), cancellationToken));

            // Progressive (the new default): the same process, its samples played from the first 300 ms.
            var progressive = new List<(TimeSpan FirstPlayable, TimeSpan Total, int Underruns, TimeSpan WorstWait, bool Identical, TimeSpan Duration)>();
            for (var i = 0; i < Answer.Length; i++)
                progressive.Add(await MeasureProgressiveAsync(pocket, Answer[i].Text, Path.Combine(folder, $"pocket-avant-{Answer[i].Name}.wav"), cancellationToken));
            // Same binary, arguments and fixed seed: the samples should match the whole-piece run exactly. Should the
            // engine not be bit-for-bit repeatable, the pieces must still last about as long (a cut would not).
            for (var i = 0; i < Answer.Length; i++)
            {
                var ratio = progressive[i].Duration.TotalSeconds / before[i].Audio.TotalSeconds;
                if (!progressive[i].Identical && ratio is < 0.6 or > 1.6)
                    throw new InvalidOperationException(FormattableString.Invariant($"Progressive Pocket {Answer[i].Name} lasts {progressive[i].Duration.TotalSeconds:F2} s against {before[i].Audio.TotalSeconds:F2} s whole."));
            }

            // After: kept ready. The start is what preloading hides while the person talks.
            pocket.KeepReady = () => LocalVoiceKeepReady.WhileTalking;
            var start = Stopwatch.StartNew();
            await pocket.Server.EnsureStartedAsync(cancellationToken);
            var startTime = start.Elapsed;
            var after = new List<Piece>();
            foreach (var (name, text) in Answer)
                after.Add(await MeasureAsync(pocket, name, text, Path.Combine(folder, $"pocket-apres-{name}.wav"), cancellationToken));
            if (pocket.Server.IsSetAside || !pocket.Server.IsRunning)
                throw new InvalidOperationException("The kept-ready Pocket voice fell back during the measurement.");

            // The streamed bytes: how soon the first samples of a long piece are there (for progressive playback).
            var streamed = Stopwatch.StartNew();
            TimeSpan? firstBytes = null;
            await pocket.Server.SynthesizeAsync(Answer[2].Text, () => firstBytes ??= streamed.Elapsed, cancellationToken);
            var streamedTotal = streamed.Elapsed;

            // The same voice and words must last about as long on both paths (a cut or a loop would not).
            for (var i = 0; i < Answer.Length; i++)
            {
                var ratio = after[i].Audio.TotalSeconds / before[i].Audio.TotalSeconds;
                if (ratio is < 0.6 or > 1.6)
                    throw new InvalidOperationException(FormattableString.Invariant($"Pocket {Answer[i].Name} lasts {after[i].Audio.TotalSeconds:F2} s kept ready against {before[i].Audio.TotalSeconds:F2} s before."));
                if (after[i].Rms < 0.005) throw new InvalidOperationException($"Pocket {Answer[i].Name} kept ready is silent.");
            }

            // Interrupting: a long piece cancelled mid-way, then the next question's first piece.
            var longText = string.Join(" ", Answer.Skip(1).Select(piece => piece.Text).Concat(Answer.Skip(1).Select(piece => piece.Text)));
            using var interrupted = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            interrupted.CancelAfter(TimeSpan.FromMilliseconds(400));
            var cancel = Stopwatch.StartNew();
            try
            {
                await pocket.AudioAsync(longText, "fr", interrupted.Token);
                throw new InvalidOperationException("The kept-ready Pocket generation was not cancelled.");
            }
            catch (OperationCanceledException) when (interrupted.IsCancellationRequested) { }
            var cancelTime = cancel.Elapsed - TimeSpan.FromMilliseconds(400);
            var afterInterruption = await MeasureAsync(pocket, "apres-interruption", Answer[0].Text, null, cancellationToken);

            // Kept ready but not preloaded (first question after the quiet spell, preloading off).
            await pocket.Server.StopAsync();
            var cold = await MeasureAsync(pocket, "sans-prechargement", Answer[0].Text, null, cancellationToken);

            report.WriteLine("Voice latency (Pocket Estelle, same runner, before = one process per piece, after = kept ready):");
            for (var i = 0; i < Answer.Length; i++)
                report.WriteLine(FormattableString.Invariant(
                    $"  piece {i + 1} ({before[i].Audio.TotalSeconds:F2} s audio): before {Ms(before[i].Generation)}, after {Ms(after[i].Generation)} ({after[i].Audio.TotalSeconds:F2} s audio, RMS {before[i].Rms:F3} / {after[i].Rms:F3})."));
            report.WriteLine(FormattableString.Invariant($"  First sound, local part: before {Ms(before[0].Generation)}; after, preloaded while talking {Ms(after[0].Generation)}; after, not preloaded {Ms(cold.Generation)}."));
            for (var i = 0; i < Answer.Length; i++)
                report.WriteLine(FormattableString.Invariant(
                    $"  Progressive piece {i + 1} (start buffer {Ms(PocketVoice.StartBufferFor(Answer[i].Text))}): playable after {Ms(progressive[i].FirstPlayable)} (whole piece {Ms(progressive[i].Total)}), same samples as before: {(progressive[i].Identical ? "yes" : "no")} ({progressive[i].Duration.TotalSeconds:F2} s), waits while playing: {progressive[i].Underruns} (worst {Ms(progressive[i].WorstWait)})."));
            report.WriteLine(FormattableString.Invariant($"  First sound, local part, progressive (default): {Ms(progressive[0].FirstPlayable)} against {Ms(before[0].Generation)} before."));
            report.WriteLine(FormattableString.Invariant($"  Kept-ready start (model and voice loaded, hidden by preloading): {Ms(startTime)}."));
            report.WriteLine(FormattableString.Invariant($"  Silence between pieces of the 3-piece answer: before {Ms(Gaps(before))}, after {Ms(Gaps(after))}; whole answer ends {Ms(End(before))} vs {Ms(End(after))} after the first request."));
            report.WriteLine(FormattableString.Invariant($"  Streaming: the first samples of piece 3 arrive after {Ms(firstBytes ?? streamedTotal)} of {Ms(streamedTotal)}."));
            report.WriteLine(FormattableString.Invariant($"  Interruption: generation stopped {Ms(cancelTime)} after the cancel; next first piece in {Ms(afterInterruption.Generation)}."));
        }
        finally
        {
            pocket.KeepReady = keepReady;
        }

        // The local voices side by side, Supertonic 3 (0.15) included (TtsComparisonProbe).
        await TtsComparisonProbe.RunAsync(pocket, report, folder, cancellationToken);
    }

    /// <summary>
    /// One progressive piece: when its start buffer is there, when it ends, whether a player starting then would ever
    /// have caught up with the generation (a wait), and whether its samples are exactly the whole-piece ones.
    /// </summary>
    private static async Task<(TimeSpan FirstPlayable, TimeSpan Total, int Underruns, TimeSpan WorstWait, bool Identical, TimeSpan Duration)> MeasureProgressiveAsync(
        PocketVoice pocket, string text, string wholeWav, CancellationToken cancellationToken)
    {
        var bytesPerSecond = PocketVoice.SampleRate * ProgressiveAudio.BytesPerSample;
        var startBytes = (long)(PocketVoice.StartBufferFor(text).TotalSeconds * bytesPerSecond);
        var timer = Stopwatch.StartNew();
        var audio = await pocket.StartProgressiveAsync(text, cancellationToken);
        var arrivals = new List<(TimeSpan At, long Length)>();
        while (!audio.IsComplete)
        {
            arrivals.Add((timer.Elapsed, audio.Length));
            await Task.Delay(10, cancellationToken);
        }
        await audio.Completion;
        var total = timer.Elapsed;
        arrivals.Add((total, audio.Length));
        var firstPlayable = arrivals.FirstOrDefault(arrival => arrival.Length >= startBytes).At;
        if (firstPlayable == TimeSpan.Zero) firstPlayable = total;
        var underruns = 0;
        var worst = TimeSpan.Zero;
        var waiting = false;
        foreach (var (at, length) in arrivals)
        {
            if (at < firstPlayable || length >= audio.Length) continue;
            // What a player that started at firstPlayable would have needed by now.
            var needed = (long)((at - firstPlayable).TotalSeconds * bytesPerSecond);
            var deficit = needed - length;
            if (deficit > 0)
            {
                if (!waiting) underruns++;
                waiting = true;
                var wait = TimeSpan.FromSeconds(deficit / (double)bytesPerSecond);
                if (wait > worst) worst = wait;
            }
            else waiting = false;
        }
        var whole = await File.ReadAllBytesAsync(wholeWav, cancellationToken);
        var streamed = await audio.ToWavAsync(cancellationToken);
        var identical = whole.Length == streamed.Length && whole.AsSpan(44).SequenceEqual(streamed.AsSpan(44));
        return (firstPlayable, total, underruns, worst, identical, audio.Duration);
    }

    private static async Task<Piece> MeasureAsync(PocketVoice pocket, string name, string text, string? save, CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        var wav = await pocket.AudioAsync(text, "fr", cancellationToken);
        var generation = timer.Elapsed;
        if (save is not null) await File.WriteAllBytesAsync(save, wav, cancellationToken);
        using var reader = new WaveFileReader(new MemoryStream(wav));
        if (reader.WaveFormat.SampleRate != 24_000 || reader.WaveFormat.Channels != 1 || reader.WaveFormat.BitsPerSample != 16 || reader.TotalTime.TotalSeconds < 0.5)
            throw new InvalidOperationException($"Pocket {name} audio is invalid.");
        var samples = reader.ToSampleProvider();
        var buffer = new float[4096];
        double sum = 0;
        long count = 0;
        int read;
        while ((read = samples.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (var i = 0; i < read; i++) sum += buffer[i] * buffer[i];
            count += read;
        }
        return new Piece(name, generation, reader.TotalTime, count == 0 ? 0 : Math.Sqrt(sum / count));
    }

    /// <summary>Pieces generated one after the other, each played as soon as it is ready and the previous one ended.</summary>
    private static (TimeSpan Silence, TimeSpan End) Play(IReadOnlyList<Piece> pieces)
    {
        var ready = TimeSpan.Zero;
        var playedUntil = TimeSpan.Zero;
        var silence = TimeSpan.Zero;
        for (var i = 0; i < pieces.Count; i++)
        {
            ready += pieces[i].Generation;
            var startsAt = i == 0 ? ready : (ready > playedUntil ? ready : playedUntil);
            if (i > 0) silence += startsAt - playedUntil;
            playedUntil = startsAt + pieces[i].Audio;
        }
        return (silence, playedUntil);
    }

    private static TimeSpan Gaps(IReadOnlyList<Piece> pieces) => Play(pieces).Silence;

    private static TimeSpan End(IReadOnlyList<Piece> pieces) => Play(pieces).End;

    private static string Ms(TimeSpan time) => FormattableString.Invariant($"{time.TotalMilliseconds:F0} ms");
}
