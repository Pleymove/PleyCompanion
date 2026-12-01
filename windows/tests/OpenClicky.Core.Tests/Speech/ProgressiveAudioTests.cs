// Estelle played while she is still speaking: the samples `generate` writes are handed to the player as they come,
// unchanged, whole samples only, and a failure or a cancellation reaches whoever is waiting.

using System.Threading.Channels;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech;

public class ProgressiveAudioTests
{
    [Fact]
    public void BytesArriveAsWholeSamplesInOrder()
    {
        var audio = new ProgressiveAudio(24_000);
        audio.Append([1, 2, 3]);
        Assert.Equal(2, audio.Length);
        audio.Append([4, 5]);
        Assert.Equal(4, audio.Length);
        var buffer = new byte[8];
        Assert.Equal(4, audio.Read(0, buffer, TimeSpan.Zero));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, buffer[..4]);
        Assert.Equal(2, audio.Read(2, buffer, TimeSpan.Zero));
        Assert.Equal(new byte[] { 3, 4 }, buffer[..2]);
    }

    [Fact]
    public void ReadingAheadWaitsThenSaysNotYetAndEndsWithTheEngine()
    {
        var audio = new ProgressiveAudio(24_000);
        var buffer = new byte[4];
        Assert.Equal(-1, audio.Read(0, buffer, TimeSpan.FromMilliseconds(20)));
        audio.Append([9, 9]);
        audio.Complete();
        Assert.Equal(2, audio.Read(0, buffer, TimeSpan.Zero));
        Assert.Equal(0, audio.Read(2, buffer, TimeSpan.FromSeconds(5)));
        Assert.True(audio.Completion.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task AReaderWaitingForSamplesWakesWhenTheyCome()
    {
        // The reader is the audio device's own thread, not a pool thread: a busy test run must not starve it.
        var audio = new ProgressiveAudio(24_000);
        var started = new ManualResetEventSlim();
        var reading = Task.Factory.StartNew(() =>
        {
            started.Set();
            return audio.Read(0, new byte[4], TimeSpan.FromSeconds(60));
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.True(started.Wait(TimeSpan.FromSeconds(30)));
        audio.Append([1, 1, 2, 2]);
        Assert.Equal(4, await reading.WaitAsync(TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public async Task AFailureReachesTheReaderAfterWhatWasPlayed()
    {
        var audio = new ProgressiveAudio(24_000);
        audio.Append([1, 1]);
        audio.Fail(new InvalidOperationException("boom"));
        var buffer = new byte[4];
        Assert.Equal(2, audio.Read(0, buffer, TimeSpan.Zero));
        Assert.Throws<InvalidOperationException>(() => audio.Read(2, buffer, TimeSpan.Zero));
        await Assert.ThrowsAsync<InvalidOperationException>(() => audio.Completion);
    }

    [Fact]
    public async Task ThePieceStartsOnceItsStartBufferIsThere()
    {
        var audio = new ProgressiveAudio(24_000);
        var waiting = audio.WaitForAsync(8, CancellationToken.None);
        audio.Append([1, 1, 1, 1]);
        await Task.Delay(30);
        Assert.False(waiting.IsCompleted);
        audio.Append([1, 1, 1, 1]);
        await waiting.WaitAsync(TimeSpan.FromSeconds(30));
        var shortPiece = new ProgressiveAudio(24_000);
        var shortWait = shortPiece.WaitForAsync(1000, CancellationToken.None);
        shortPiece.Append([1, 1]);
        shortPiece.Complete();
        await shortWait.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task AFailureBeforeAnySampleFailsTheStart()
    {
        var audio = new ProgressiveAudio(24_000);
        audio.Fail(new IOException("no file"));
        await Assert.ThrowsAsync<IOException>(() => audio.WaitForAsync(100, CancellationToken.None));
    }

    [Fact]
    public async Task TheWholeWavHoldsExactlyTheSamples()
    {
        var audio = new ProgressiveAudio(24_000);
        audio.Append([1, 2]);
        audio.Append([3, 4, 5, 6]);
        audio.Complete();
        var wav = await audio.ToWavAsync(CancellationToken.None);
        Assert.Equal(44 + 6, wav.Length);
        Assert.Equal(6, BitConverter.ToInt32(wav, 40));
        Assert.Equal(24_000, BitConverter.ToInt32(wav, 24));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, wav[44..]);
        Assert.True(PocketServer.FixStreamedWavSizes(wav));
    }

    [Fact]
    public async Task TheSamplesAreReadWhileTheEngineWritesThemThenTheFileGoes()
    {
        var output = Path.Combine(Path.GetTempPath(), "pley-test-" + Guid.NewGuid().ToString("N") + ".wav");
        var process = new WritingProcess(output);
        var audio = new ProgressiveAudio(24_000);
        var turn = new Turn();
        var producing = PocketVoice.ProduceAsync(process, "Bonjour.", output, audio, turn, new CancellationTokenSource(), CancellationToken.None);
        await process.WriteAsync(new byte[44]);
        await process.WriteAsync([1, 0, 2, 0, 3]);
        await audio.WaitForAsync(4, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(audio.IsComplete);
        await process.WriteAsync([0, 4, 0]);
        process.Exit(0);
        await producing.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(audio.Completion.IsCompletedSuccessfully);
        Assert.Equal(8, audio.Length);
        var buffer = new byte[8];
        audio.Read(0, buffer, TimeSpan.Zero);
        Assert.Equal(new byte[] { 1, 0, 2, 0, 3, 0, 4, 0 }, buffer);
        Assert.Equal("Bonjour.", process.Input);
        Assert.True(turn.Released);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task AFailedEngineFailsTheAudioAndReleasesTheTurn()
    {
        var output = Path.Combine(Path.GetTempPath(), "pley-test-" + Guid.NewGuid().ToString("N") + ".wav");
        var process = new WritingProcess(output);
        var audio = new ProgressiveAudio(24_000);
        var turn = new Turn();
        var producing = PocketVoice.ProduceAsync(process, "x", output, audio, turn, new CancellationTokenSource(), CancellationToken.None);
        process.Exit(1);
        await producing.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.ThrowsAsync<InvalidOperationException>(() => audio.Completion);
        Assert.True(turn.Released);
    }

    [Fact]
    public async Task ACancelledPieceEndsItsProcess()
    {
        var output = Path.Combine(Path.GetTempPath(), "pley-test-" + Guid.NewGuid().ToString("N") + ".wav");
        var process = new WritingProcess(output);
        var audio = new ProgressiveAudio(24_000);
        var turn = new Turn();
        using var cancellation = new CancellationTokenSource();
        var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
        var producing = PocketVoice.ProduceAsync(process, "x", output, audio, turn, limit, cancellation.Token);
        await process.WriteAsync(new byte[44 + 10]);
        cancellation.Cancel();
        await producing.WaitAsync(TimeSpan.FromSeconds(30));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => audio.Completion);
        Assert.True(process.WasKilled);
        Assert.True(turn.Released);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task StreamingPiecesPlayInOrderAndAnInterruptionStopsTheGenerationBehind()
    {
        var played = new List<string>();
        var fetchTokens = new List<CancellationToken>();
        var queue = new SpeechQueue(
            (text, token) =>
            {
                lock (fetchTokens) fetchTokens.Add(token);
                var audio = new ProgressiveAudio(24_000);
                audio.Append([1, 1]);
                if (text != "deux") audio.Complete();
                return Task.FromResult(SpokenAudio.Streaming(audio));
            },
            async (audio, token) =>
            {
                Assert.NotNull(audio.Progressive);
                lock (played) played.Add(audio.Progressive!.IsComplete ? "complete" : "still generating");
                await Task.Yield();
            });
        queue.Enqueue("un");
        queue.Enqueue("deux");
        queue.Finish();
        await queue.RunAsync(() => { }).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(["complete", "still generating"], played);
        Assert.All(fetchTokens, token => Assert.True(token.IsCancellationRequested));
    }

    [Theory]
    [InlineData("Bonjour Pierre, je regarde ça.", true)]
    [InlineData("D'accord !", true)]
    [InlineData("Voici la réponse. Il y a deux étapes.", false)]
    [InlineData("Première idée ; seconde idée", false)]
    public void AShortSingleSentenceStartsSooner(string text, bool shortOne)
    {
        Assert.Equal(shortOne, PocketVoice.IsOneShortSentence(text));
        Assert.Equal(shortOne ? PocketVoice.ShortStartBuffer : PocketVoice.LongStartBuffer, PocketVoice.StartBufferFor(text));
        Assert.False(PocketVoice.IsOneShortSentence(new string('a', 161)));
    }

    private sealed class Turn : IDisposable
    {
        public bool Released;
        public void Dispose() => Released = true;
    }

    /// <summary>A `generate` stand-in: the test writes its WAV bytes and decides when it exits.</summary>
    private sealed class WritingProcess(string output) : IRunningProcess
    {
        private readonly Channel<string> lines = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource<int> exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly FileStream file = new(output, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);

        public string Input = "";
        public bool WasKilled;
        public int ProcessId => 7;
        public ChannelReader<string> StandardOutputLines => lines.Reader;
        public ChannelReader<string> StandardErrorLines => lines.Reader;

        public async Task WriteAsync(byte[] bytes)
        {
            await file.WriteAsync(bytes);
            await file.FlushAsync();
        }

        public void Exit(int code)
        {
            file.Dispose();
            lines.Writer.TryComplete();
            exited.TrySetResult(code);
        }

        public Task WriteLineAsync(string line, CancellationToken cancellationToken = default)
        {
            Input += line;
            return Task.CompletedTask;
        }

        public void CloseStandardInput() { }

        public void Kill()
        {
            if (exited.Task.IsCompleted) return;
            WasKilled = true;
            Exit(-1);
        }

        public Task<int> WaitForExitAsync(CancellationToken cancellationToken = default) => exited.Task.WaitAsync(cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
