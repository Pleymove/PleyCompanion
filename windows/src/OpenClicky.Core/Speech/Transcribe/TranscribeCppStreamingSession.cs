// A take heard by a streaming transcribe.cpp model (Voxtral Mini 4B Realtime), 0.14 Mission 2. This is real streaming:
// each piece of audio goes to the model once, as it arrives, and the model keeps its encoder and decoder caches between
// pieces; the take is never read again from the start. The words come back in two parts: the committed text, which the
// model will not change any more, and the tentative words after it, which the next piece may still revise.
//
// One request at a time: while the model works on a piece, the audio that arrives waits, and goes in the next piece. A fast
// GPU gets small pieces (low latency); a slow processor gets larger ones, so the take never falls further and further
// behind. On release, the remaining audio and the end of the stream go in one request, which answers the final text.

using System.Diagnostics;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Speech.Transcribe;

/// <summary>The words of a streaming take so far.</summary>
/// <param name="Committed">Settled: never rewritten for the rest of the take.</param>
/// <param name="Tentative">After it: may still change.</param>
/// <param name="Latency">How long the last piece of audio took to come back as words (queue and computation).</param>
/// <param name="AudioMs">Audio the model has heard so far.</param>
public sealed record StreamingTranscript(string Committed, string Tentative, TimeSpan Latency, long AudioMs)
{
    /// <summary>What to show: the committed words, then the tentative ones.</summary>
    public string Display => Join(Committed, Tentative);

    /// <summary>
    /// The two parts as the model wrote them: the split can fall inside a word (« L'acc » + « ident »), and the model's
    /// own tokens carry their spaces, so nothing is added between them (CI run 47084356648).
    /// </summary>
    internal static string Join(string committed, string tentative) => (committed + tentative).Trim();
}

/// <summary>Latency of the takes heard so far in this run of the app (for the settings page and the log).</summary>
/// <param name="LastTakePieceLatency">The average delay of a piece in the last take.</param>
/// <param name="AveragePieceLatency">The same over every take of this run.</param>
/// <param name="LastFinalLatency">From the release of the last take to its final text.</param>
public sealed record StreamingLatencyReport(int Takes, TimeSpan LastTakePieceLatency, TimeSpan AveragePieceLatency, TimeSpan LastFinalLatency)
{
    /// <summary>The latency indicator of the model's card, in French.</summary>
    public string Summary => FormattableString.Invariant(
        $"Mesuré sur ce PC : les mots arrivent environ {Math.Round(AveragePieceLatency.TotalMilliseconds)} ms après la voix, texte final {Math.Round(LastFinalLatency.TotalMilliseconds)} ms après le relâchement ({Takes} {(Takes > 1 ? "prises" : "prise")}).");
}

public sealed class TranscribeCppStreamingSession : IBuddyStreamingTranscriptionSession
{
    /// <summary>The smallest piece worth a request: below it, the per-request cost outweighs the latency gained.</summary>
    public static readonly TimeSpan MinimumPiece = TimeSpan.FromMilliseconds(160);

    /// <summary>A cold start loads 3 GB (and compiles the GPU kernels the first time) before it hears anything.</summary>
    public TimeSpan FinalTranscriptFallbackDelay => TimeSpan.FromSeconds(45);

    private const int SampleRate = TranscribeCppProtocol.SampleRate;
    private static readonly int MinimumPieceBytes = (int)(SampleRate * 2 * MinimumPiece.TotalSeconds);

    private static readonly object LatencyLock = new();
    private static int latencyTakes;
    private static double latencyPieces;
    private static TimeSpan latencySum;
    private static StreamingLatencyReport? latestReport;

    /// <summary>The latency measured over this run of the app; null before the first streaming take.</summary>
    public static StreamingLatencyReport? LatencyReport
    {
        get { lock (LatencyLock) return latestReport; }
    }

    private readonly ITranscribeCppStream engine;
    private readonly TranscribeCppModelFile model;
    private readonly Action<string> onTranscriptUpdate;
    private readonly Action<string> onFinalTranscriptReady;
    private readonly Action<Exception> onError;
    private readonly Action<StreamingTranscript>? onSnapshot;
    private readonly int? delayTokens;
    private readonly BuddyPCM16AudioConverter converter = new(SampleRate);
    private readonly object stateLock = new();
    private readonly MemoryStream pending = new();
    private readonly SemaphoreSlim audioArrived = new(0, int.MaxValue);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private TimeSpan pendingSince;
    private bool finalRequested;
    private TimeSpan finalRequestedAt;
    private bool cancelled;
    private bool finished;
    private string lastDisplay = "";
    private StreamingTranscript? latest;
    private int pieces;
    private TimeSpan pieceLatencySum;

    public TranscribeCppStreamingSession(ITranscribeCppStream engine, TranscribeCppModelFile model,
        Action<string> onTranscriptUpdate, Action<string> onFinalTranscriptReady, Action<Exception> onError,
        Action<StreamingTranscript>? onSnapshot = null, int? delayTokens = null)
    {
        this.engine = engine;
        this.model = model;
        this.onTranscriptUpdate = onTranscriptUpdate;
        this.onFinalTranscriptReady = onFinalTranscriptReady;
        this.onError = onError;
        this.onSnapshot = onSnapshot;
        this.delayTokens = delayTokens;
        Completion = Task.Run(PumpAsync);
    }

    /// <summary>Ends when the take is finished, failed or cancelled (tests and the CI probe wait on it).</summary>
    public Task Completion { get; }

    /// <summary>The words so far; null before the first answer.</summary>
    public StreamingTranscript? Latest
    {
        get { lock (stateLock) return latest; }
    }

    /// <summary>How many pieces of audio the model has answered (each one exactly once).</summary>
    public int PiecesAnswered
    {
        get { lock (stateLock) return pieces; }
    }

    public void AppendAudio(AudioFrame frame)
    {
        var converted = converter.ConvertToPcm16(frame);
        if (converted is { Length: > 0 }) AppendPcm16(converted);
    }

    /// <summary>The take's audio, already 16 kHz mono PCM16.</summary>
    public void AppendPcm16(byte[] pcm16)
    {
        lock (stateLock)
        {
            if (finalRequested || cancelled) return;
            if (pending.Length == 0) pendingSince = clock.Elapsed;
            pending.Write(pcm16, 0, pcm16.Length);
        }
        audioArrived.Release();
    }

    public void RequestFinalTranscript()
    {
        lock (stateLock)
        {
            if (finalRequested || cancelled) return;
            finalRequested = true;
            finalRequestedAt = clock.Elapsed;
        }
        audioArrived.Release();
    }

    public void Cancel()
    {
        lock (stateLock)
        {
            if (cancelled) return;
            cancelled = true;
            pending.SetLength(0);
        }
        audioArrived.Release();
        if (!IsFinished) _ = engine.CancelAsync(this);
    }

    private bool IsCancelled
    {
        get { lock (stateLock) return cancelled; }
    }

    private bool IsFinished
    {
        get { lock (stateLock) return finished; }
    }

    private async Task PumpAsync()
    {
        try
        {
            if (IsCancelled) return;
            await engine.BeginAsync(model, delayTokens, this, CancellationToken.None).ConfigureAwait(false);
            while (true)
            {
                await audioArrived.WaitAsync().ConfigureAwait(false);
                byte[] piece;
                TimeSpan arrivedAt;
                bool final;
                lock (stateLock)
                {
                    if (cancelled) break;
                    final = finalRequested;
                    if (!final && pending.Length < MinimumPieceBytes) continue;
                    piece = pending.ToArray();
                    arrivedAt = pendingSince;
                    pending.SetLength(0);
                }
                if (final)
                {
                    var reply = await engine.FinalizeAsync(this, piece, CancellationToken.None).ConfigureAwait(false);
                    Finish(reply);
                    return;
                }
                if (piece.Length == 0) continue;
                var answer = await engine.FeedAsync(this, piece, CancellationToken.None).ConfigureAwait(false);
                Report(answer, clock.Elapsed - arrivedAt);
            }
            // Cancelled. Cancel() may have come before Begin reserved the engine, when it had nothing to release yet:
            // the pump gives it back here, whatever the order.
            await GiveEngineBackAsync().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            // A cancelled or failed take gives the engine back (a session refused at Begin holds nothing: this does nothing).
            if (IsCancelled)
            {
                await GiveEngineBackAsync().ConfigureAwait(false);
                return;
            }
            lock (stateLock) finished = true;
            await GiveEngineBackAsync().ConfigureAwait(false);
            AppLog.Write($"transcription (transcribe.cpp): {error.Message}");
            onError(error is TranscribeCppException ? error : new TranscribeCppException("La transcription en temps réel a échoué : " + error.Message));
        }
    }

    private async Task GiveEngineBackAsync()
    {
        try { await engine.CancelAsync(this).ConfigureAwait(false); }
        catch (Exception cleanup) { AppLog.Write($"transcription (transcribe.cpp): release failed ({cleanup.Message})"); }
    }

    private void Report(TranscribeCppReply answer, TimeSpan latency)
    {
        StreamingTranscript snapshot;
        bool changed;
        lock (stateLock)
        {
            if (cancelled || finalRequested) return;
            pieces++;
            pieceLatencySum += latency;
            snapshot = new StreamingTranscript(answer.Committed, answer.Tentative, latency, answer.ReceivedMs);
            latest = snapshot;
            changed = snapshot.Display != lastDisplay;
            lastDisplay = snapshot.Display;
        }
        onSnapshot?.Invoke(snapshot);
        if (changed && snapshot.Display.Length > 0) onTranscriptUpdate(snapshot.Display);
    }

    private void Finish(TranscribeCppReply reply)
    {
        TimeSpan finalLatency;
        int answered;
        TimeSpan sum;
        lock (stateLock)
        {
            if (cancelled) return;
            finished = true;
            finalLatency = clock.Elapsed - finalRequestedAt;
            answered = pieces;
            sum = pieceLatencySum;
            latest = new StreamingTranscript(reply.Committed.Length > 0 ? reply.Committed : reply.Text, "", finalLatency, reply.ReceivedMs);
        }
        RecordLatency(answered, sum, finalLatency);
        AppLog.Write(FormattableString.Invariant(
            $"latency: transcribe.cpp take, {answered} pieces, average piece {(answered == 0 ? 0 : sum.TotalMilliseconds / answered):F0} ms, final {finalLatency.TotalMilliseconds:F0} ms, audio {reply.ReceivedMs} ms"));
        if (reply.Truncated) AppLog.Write("transcription (transcribe.cpp): the take reached the model's length limit");
        // The final text is the model's whole final hypothesis (authoritative), not the committed prefix.
        onFinalTranscriptReady(reply.Text.Trim());
    }

    private static void RecordLatency(int answered, TimeSpan sum, TimeSpan finalLatency)
    {
        lock (LatencyLock)
        {
            latencyTakes++;
            latencyPieces += answered;
            latencySum += sum;
            var average = latencyPieces == 0 ? TimeSpan.Zero : latencySum / latencyPieces;
            latestReport = new StreamingLatencyReport(latencyTakes, answered == 0 ? TimeSpan.Zero : sum / answered, average, finalLatency);
        }
    }
}
