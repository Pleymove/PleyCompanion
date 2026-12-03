// A whole-take model read once on release (Voxtral Small through transcribe.cpp): cancelling the take also stops the
// final read in progress, so the engine aborts the computation instead of finishing a minutes-long read nobody wants.
// The sherpa models keep their previous behaviour: the read runs to its end and its answer is dropped.
// No timing in these tests: each read ends only when the test (or the cancellation) lets it.

using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech.Transcribe;

public class OfflineTakeCancellationTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private sealed class Read
    {
        public readonly TaskCompletionSource<CancellationToken> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly List<string> Finals = [];
        public readonly List<Exception> Errors = [];

        public ParakeetTranscriptionSession Start(bool cancelFinalRead) =>
            new(_ => { }, text => { lock (Finals) Finals.Add(text); }, error => { lock (Errors) Errors.Add(error); },
                async (_, token) =>
                {
                    Started.TrySetResult(token);
                    try
                    {
                        // Ends when the test releases it, or when its token is cancelled.
                        await Release.Task.WaitAsync(token);
                        return "words";
                    }
                    finally
                    {
                        Ended.TrySetResult();
                    }
                },
                liveWords: false, cancelFinalRead: cancelFinalRead);
    }

    [Fact]
    public async Task CancellingTheTakeStopsTheFinalReadForTranscribeCpp()
    {
        var read = new Read();
        var session = read.Start(cancelFinalRead: true);
        session.AppendPcm16(new byte[3200]);
        session.RequestFinalTranscript();
        var token = await read.Started.Task.WaitAsync(Wait);
        Assert.False(token.IsCancellationRequested);

        session.Cancel();
        Assert.True(token.IsCancellationRequested);
        // The read ends on its own, without being released.
        await read.Ended.Task.WaitAsync(Wait);
        await Task.Delay(100);
        lock (read.Finals) Assert.Empty(read.Finals);
        lock (read.Errors) Assert.Empty(read.Errors);
    }

    [Fact]
    public async Task OtherModelsKeepReadingAndDropTheAnswer()
    {
        var read = new Read();
        var session = read.Start(cancelFinalRead: false);
        session.AppendPcm16(new byte[3200]);
        session.RequestFinalTranscript();
        var token = await read.Started.Task.WaitAsync(Wait);
        Assert.False(token.CanBeCanceled);

        session.Cancel();
        Assert.False(read.Ended.Task.IsCompleted);
        read.Release.TrySetResult();
        await read.Ended.Task.WaitAsync(Wait);
        await Task.Delay(100);
        lock (read.Finals) Assert.Empty(read.Finals);
        lock (read.Errors) Assert.Empty(read.Errors);
    }
}
