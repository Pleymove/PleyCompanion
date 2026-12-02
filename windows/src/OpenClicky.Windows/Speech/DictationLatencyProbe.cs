// Parakeet Ultra's part of the delay between the end of a sentence and its text (--pley-smoke-voice-fr): a take fed in
// real time, as the microphone would, through the same streaming session as Ctrl + Win (live words every second), then
// released; the time from the release to the final words is measured. "Before" is a take after a quiet spell: the model
// loads when the key is pressed (0.12.x behaviour, still the default). "Kept ready" is the same take with
// "dictationKeepReady": "always", the model loaded at start-up and kept. The model's memory is reported too, since
// keeping it is its price.

using System.Diagnostics;
using System.IO;
using OpenClicky.Core.Speech;

namespace OpenClicky.Windows.Speech;

internal static class DictationLatencyProbe
{
    private const int BytesPer100Ms = 16_000 * 2 / 10;

    private sealed record Take(TimeSpan Final, int LiveUpdates, string Text);

    public static async Task RunAsync(ParakeetDictation ultra, IBuddyTranscriptionProvider provider, byte[] pcm16, TextWriter report, CancellationToken cancellationToken)
    {
        var shortTake = pcm16[..Math.Min(pcm16.Length, BytesPer100Ms * 12)];

        // Before, after a quiet spell: nothing loaded when the key is pressed.
        await ultra.UnloadAsync();
        var helpersBefore = HelperMemory();
        var coldShort = await TakeAsync(provider, shortTake, cancellationToken);
        await ultra.UnloadAsync();
        var coldWhole = await TakeAsync(provider, pcm16, cancellationToken);

        // Kept ready: loaded beforehand by the keeper's own call, then the same takes.
        await ultra.UnloadAsync();
        ultra.KeepReady();
        var loading = Stopwatch.StartNew();
        while (!ultra.IsEngineLoaded && loading.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(20, cancellationToken);
        // The keeper's first request loads the model; the take waits for nothing once it has answered.
        await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
        var helpersLoaded = HelperMemory();
        var warmShort = await TakeAsync(provider, shortTake, cancellationToken);
        var warmWhole = await TakeAsync(provider, pcm16, cancellationToken);

        // The final read alone, model loaded, nothing else queued: what a live read still running at release adds.
        var alone = Stopwatch.StartNew();
        await ultra.TranscribeAsync(pcm16, cancellationToken);
        var aloneTime = alone.Elapsed;

        if (!ultra.IsEngineLoaded) throw new InvalidOperationException("Ultra was not kept loaded.");
        if (!warmWhole.Text.Contains("préparé", StringComparison.OrdinalIgnoreCase) || !coldWhole.Text.Contains("préparé", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A measured take missed the expected French words.");

        report.WriteLine("Dictation latency (Parakeet Ultra, release of Ctrl + Win to final words, take fed in real time):");
        report.WriteLine(FormattableString.Invariant($"  short take (1.2 s): after a quiet spell {Ms(coldShort.Final)}, kept ready {Ms(warmShort.Final)}."));
        report.WriteLine(FormattableString.Invariant($"  sentence ({pcm16.Length / 32_000.0:F2} s, {coldWhole.LiveUpdates}/{warmWhole.LiveUpdates} live updates): after a quiet spell {Ms(coldWhole.Final)}, kept ready {Ms(warmWhole.Final)}; final read alone {Ms(aloneTime)}."));
        report.WriteLine(FormattableString.Invariant($"  memory kept by the helpers with Ultra loaded: +{(helpersLoaded - helpersBefore) / 1_048_576.0:F0} MB (working set)."));
        report.WriteLine($"  same words both ways: {(Normalize(coldWhole.Text) == Normalize(warmWhole.Text) ? "yes" : "no")} ({warmWhole.Text})");
    }

    private static async Task<Take> TakeAsync(IBuddyTranscriptionProvider provider, byte[] pcm16, CancellationToken cancellationToken)
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var updates = 0;
        var session = await provider.StartStreamingSessionAsync([], _ => Interlocked.Increment(ref updates),
            text => result.TrySetResult(text), error => result.TrySetException(error), cancellationToken);
        try
        {
            if (session is not ParakeetTranscriptionSession local) throw new InvalidOperationException("The take did not go to Parakeet.");
            var clock = Stopwatch.StartNew();
            for (var offset = 0; offset < pcm16.Length; offset += BytesPer100Ms)
            {
                local.AppendPcm16(pcm16[offset..Math.Min(pcm16.Length, offset + BytesPer100Ms)]);
                var due = TimeSpan.FromMilliseconds((offset / BytesPer100Ms + 1) * 100);
                if (due > clock.Elapsed) await Task.Delay(due - clock.Elapsed, cancellationToken);
            }
            var released = Stopwatch.StartNew();
            local.RequestFinalTranscript();
            var text = await result.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            return new Take(released.Elapsed, updates, text);
        }
        finally
        {
            session.Cancel();
        }
    }

    /// <summary>The working set of this app's other processes (the helpers: same executable, another process).</summary>
    private static long HelperMemory()
    {
        using var self = Process.GetCurrentProcess();
        long total = 0;
        foreach (var process in Process.GetProcessesByName(self.ProcessName))
        {
            using (process)
            {
                if (process.Id == self.Id) continue;
                try { process.Refresh(); total += process.WorkingSet64; }
                catch (InvalidOperationException) { }
            }
        }
        return total;
    }

    private static string Normalize(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static string Ms(TimeSpan time) => FormattableString.Invariant($"{time.TotalMilliseconds:F0} ms");
}
