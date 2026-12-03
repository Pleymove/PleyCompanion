// A streaming take with Voxtral Realtime, against a fake engine: each piece of audio goes to the model exactly once and in
// order (the take is never read again from the start), words come back while the person speaks, the release sends the
// rest and answers the final text, a busy model gets larger pieces, and a cancelled take answers nothing.

using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Tests.Speech.Transcribe;

public class TranscribeCppStreamingSessionTests
{
    private static readonly TranscribeCppModelFile Model = new("C:\\models\\voxtral.gguf", TranscribeCppModels.VoxtralMiniQ5);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>200 ms of 16 kHz PCM16 whose bytes carry their position, so the order can be checked.</summary>
    private static byte[] Chunk(int index, int milliseconds = 200) =>
        Enumerable.Range(0, 32 * milliseconds).Select(offset => (byte)((index * 7 + offset) % 256)).ToArray();

    private sealed class Take
    {
        public readonly List<string> Updates = [];
        public readonly TaskCompletionSource<string> Final = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<Exception> Error = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly List<StreamingTranscript> Snapshots = [];

        public TranscribeCppStreamingSession Start(ITranscribeCppStream engine) => new(engine, Model,
            text => { lock (Updates) Updates.Add(text); },
            text => Final.TrySetResult(text),
            error => Error.TrySetResult(error),
            snapshot => { lock (Snapshots) Snapshots.Add(snapshot); });
    }

    [Fact]
    public async Task EachPieceOfAudioGoesToTheModelOnceAndInOrder()
    {
        var engine = new FakeStream();
        var take = new Take();
        var session = take.Start(engine);
        var spoken = new List<byte>();
        for (var index = 0; index < 6; index++)
        {
            var chunk = Chunk(index);
            spoken.AddRange(chunk);
            session.AppendPcm16(chunk);
            await engine.WaitForFedBytesAsync(spoken.Count, Wait);
        }
        var tail = Chunk(99, 60);
        spoken.AddRange(tail);
        session.AppendPcm16(tail);
        session.RequestFinalTranscript();

        Assert.Equal("texte final", await take.Final.Task.WaitAsync(Wait));
        await session.Completion.WaitAsync(Wait);
        Assert.Equal(spoken, engine.AllAudio);
        Assert.Equal(1, engine.Begins);
        Assert.Equal(1, engine.Finalizes);
        Assert.Equal(tail, engine.FinalAudio);
        Assert.False(take.Error.Task.IsCompleted);
    }

    [Fact]
    public async Task WordsComeBackWhileThePersonIsStillSpeaking()
    {
        var engine = new FakeStream();
        var take = new Take();
        var session = take.Start(engine);
        session.AppendPcm16(Chunk(0));
        await engine.WaitForFedBytesAsync(Chunk(0).Length, Wait);
        session.AppendPcm16(Chunk(1));
        await engine.WaitForFedBytesAsync(2 * Chunk(0).Length, Wait);
        await WaitUntilAsync(() => session.PiecesAnswered == 2);

        // Before the release: the committed words and the tentative ones, shown together.
        lock (take.Updates) Assert.Equal(["mot1 t1", "mot1 mot2 t2"], take.Updates);
        var latest = session.Latest!;
        Assert.Equal("mot1 mot2", latest.Committed);
        Assert.Equal(" t2", latest.Tentative);
        Assert.Equal("mot1 mot2 t2", latest.Display);
        Assert.False(take.Final.Task.IsCompleted);

        session.RequestFinalTranscript();
        Assert.Equal("texte final", await take.Final.Task.WaitAsync(Wait));
        lock (take.Snapshots) Assert.Equal(2, take.Snapshots.Count);
        Assert.NotNull(TranscribeCppStreamingSession.LatencyReport);
    }

    [Fact]
    public async Task WhileTheModelIsBusyTheAudioWaitsAndGoesInOneLargerPiece()
    {
        var engine = new FakeStream { HoldFeeds = true };
        var take = new Take();
        var session = take.Start(engine);
        session.AppendPcm16(Chunk(0));
        await engine.FeedStarted.WaitAsync(Wait);
        var spoken = new List<byte>(Chunk(0));
        for (var index = 1; index <= 5; index++)
        {
            spoken.AddRange(Chunk(index));
            session.AppendPcm16(Chunk(index));
        }
        engine.ReleaseFeeds();
        await engine.WaitForFedBytesAsync(spoken.Count, Wait);
        session.RequestFinalTranscript();
        await take.Final.Task.WaitAsync(Wait);

        Assert.Equal(spoken, engine.AllAudio);
        Assert.Equal(2, engine.Feeds);
    }

    [Fact]
    public async Task APieceShorterThanTheMinimumWaitsForMoreAudioOrTheRelease()
    {
        var engine = new FakeStream();
        var take = new Take();
        var session = take.Start(engine);
        var shortPiece = Chunk(0, 100);
        session.AppendPcm16(shortPiece);
        await Task.Delay(200);
        Assert.Equal(0, engine.Feeds);

        session.RequestFinalTranscript();
        await take.Final.Task.WaitAsync(Wait);
        Assert.Equal(0, engine.Feeds);
        Assert.Equal(shortPiece, engine.FinalAudio);
    }

    [Fact]
    public async Task AudioAfterTheReleaseIsIgnored()
    {
        var engine = new FakeStream();
        var take = new Take();
        var session = take.Start(engine);
        session.RequestFinalTranscript();
        session.AppendPcm16(Chunk(1));
        await take.Final.Task.WaitAsync(Wait);
        Assert.Empty(engine.AllAudio);
    }

    [Fact]
    public async Task ACancelledTakeStopsTheModelAndAnswersNothing()
    {
        var engine = new FakeStream { HoldFeeds = true };
        var take = new Take();
        var session = take.Start(engine);
        session.AppendPcm16(Chunk(0));
        await engine.FeedStarted.WaitAsync(Wait);

        session.Cancel();
        await session.Completion.WaitAsync(Wait);

        Assert.Equal(1, engine.Cancels);
        Assert.Null(engine.Holder);
        Assert.False(take.Final.Task.IsCompleted);
        Assert.False(take.Error.Task.IsCompleted);
        Assert.Equal(0, engine.Finalizes);
    }

    [Fact]
    public async Task ATakeCancelledBeforeItReservedTheEngineStillGivesItBack()
    {
        // Cancel() comes while Begin has not reserved the engine yet: it has nothing to release, then Begin reserves.
        var engine = new FakeStream { HoldBegin = true };
        var take = new Take();
        var session = take.Start(engine);
        await engine.BeginStarted.WaitAsync(Wait);
        session.Cancel();
        Assert.Equal(0, engine.Cancels);
        engine.ReleaseBegin();

        await session.Completion.WaitAsync(Wait);
        Assert.Null(engine.Holder);
        Assert.Equal(1, engine.Cancels);
        Assert.False(take.Final.Task.IsCompleted);
        Assert.False(take.Error.Task.IsCompleted);
    }

    [Fact]
    public async Task ATakeCancelledBeforeItsPumpRanNeverReservesTheEngine()
    {
        var engine = new FakeStream();
        var take = new Take();
        var session = new TranscribeCppStreamingSession(engine, Model, _ => { }, _ => { }, _ => { });
        session.Cancel();
        await session.Completion.WaitAsync(Wait);
        Assert.Null(engine.Holder);
        Assert.False(take.Error.Task.IsCompleted);
    }

    [Fact]
    public async Task AModelThatCannotStartReportsAFrenchError()
    {
        var engine = new FakeStream { BeginError = new InvalidOperationException("boom") };
        var take = new Take();
        var session = take.Start(engine);
        var error = await take.Error.Task.WaitAsync(Wait);
        Assert.IsType<TranscribeCppException>(error);
        Assert.StartsWith("La transcription en temps réel a échoué", error.Message);
        await session.Completion.WaitAsync(Wait);
        Assert.Null(engine.Holder);
        session.RequestFinalTranscript();
        Assert.False(take.Final.Task.IsCompleted);
    }

    [Fact]
    public void TheLatencyIndicatorReadsInFrench()
    {
        var report = new StreamingLatencyReport(3, TimeSpan.FromMilliseconds(180), TimeSpan.FromMilliseconds(210.4), TimeSpan.FromMilliseconds(420));
        Assert.Equal("Mesuré sur ce PC : les mots arrivent environ 210 ms après la voix, texte final 420 ms après le relâchement (3 prises).", report.Summary);
    }

    [Fact]
    public void CommittedAndTentativeWordsJoinAsTheModelWroteThem()
    {
        // The split can fall inside a word; the model's tokens carry their own spaces.
        Assert.Equal("L'accident a eu", new StreamingTranscript("L'acc", "ident a eu", TimeSpan.Zero, 0).Display);
        Assert.Equal("Bonjour le monde", new StreamingTranscript("Bonjour", " le monde", TimeSpan.Zero, 0).Display);
        Assert.Equal("le", new StreamingTranscript("", " le ", TimeSpan.Zero, 0).Display);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(10);
        }
    }

    /// <summary>
    /// A stream that records every byte it is fed and answers like Voxtral: after feed n, committed « mot1 … motn »
    /// and tentative « tn ». Like the engine, Begin reserves it for its owner, Finalize and Cancel give it back, and a
    /// cancel from anyone but the holder does nothing (Cancels counts the ones that did something).
    /// </summary>
    private sealed class FakeStream : ITranscribeCppStream
    {
        private readonly object gate = new();
        private readonly List<byte> audio = [];
        private readonly TaskCompletionSource feedStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource feedsReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource beginStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource beginReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private object? holder;

        public bool HoldBegin { get; init; }
        public bool HoldFeeds { get; init; }
        public Exception? BeginError { get; init; }
        public int Begins, Feeds, Finalizes, Cancels;
        public byte[]? FinalAudio;

        public Task FeedStarted => feedStarted.Task;
        public Task BeginStarted => beginStarted.Task;

        public object? Holder
        {
            get { lock (gate) return holder; }
        }

        public void ReleaseBegin() => beginReleased.TrySetResult();

        public List<byte> AllAudio
        {
            get { lock (gate) return [.. audio]; }
        }

        public void ReleaseFeeds() => feedsReleased.TrySetResult();

        public async Task WaitForFedBytesAsync(int count, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (AllAudio.Count < count)
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException($"{AllAudio.Count} of {count} bytes fed");
                await Task.Delay(5);
            }
        }

        public async Task<TranscribeCppReply> BeginAsync(TranscribeCppModelFile model, int? delayTokens, object owner, CancellationToken cancellationToken)
        {
            beginStarted.TrySetResult();
            if (HoldBegin) await beginReleased.Task;
            if (BeginError is { } error) throw error;
            Interlocked.Increment(ref Begins);
            lock (gate) holder = owner;
            return new TranscribeCppReply();
        }

        public async Task<TranscribeCppReply> FeedAsync(object owner, byte[] pcm16, CancellationToken cancellationToken)
        {
            feedStarted.TrySetResult();
            if (HoldFeeds)
            {
                var first = await Task.WhenAny(feedsReleased.Task, cancelled.Task);
                if (first == cancelled.Task) throw new TranscribeCppException("aborted");
            }
            int n;
            lock (gate)
            {
                audio.AddRange(pcm16);
                n = ++Feeds;
            }
            var committed = string.Join(' ', Enumerable.Range(1, n).Select(index => "mot" + index));
            return new TranscribeCppReply { Committed = committed, Tentative = " t" + n, Text = committed + " t" + n, ReceivedMs = n * 200 };
        }

        public Task<TranscribeCppReply> FinalizeAsync(object owner, byte[] pcm16, CancellationToken cancellationToken)
        {
            lock (gate)
            {
                audio.AddRange(pcm16);
                FinalAudio = pcm16;
                Finalizes++;
                if (ReferenceEquals(holder, owner)) holder = null;
            }
            return Task.FromResult(new TranscribeCppReply { Text = " texte final ", Committed = "texte final" });
        }

        public Task CancelAsync(object owner)
        {
            lock (gate)
            {
                if (!ReferenceEquals(holder, owner)) return Task.CompletedTask;
                holder = null;
                Cancels++;
            }
            cancelled.TrySetResult();
            return Task.CompletedTask;
        }
    }
}
