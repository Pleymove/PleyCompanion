// A whole-take model read once on release (Voxtral Small through transcribe.cpp): cancelling the take also stops the
// final read in progress, so the engine aborts the computation instead of finishing a minutes-long read nobody wants.
// The sherpa models keep their previous behaviour: the read runs to its end and its answer is dropped.

using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech.Transcribe;

public class OfflineTakeCancellationTests
{
    private static ParakeetTranscriptionSession Session(bool cancelFinalRead, TaskCompletionSource<CancellationToken> started, List<string> finals) =>
        new(_ => { }, text => { lock (finals) finals.Add(text); }, _ => { },
            async (_, token) =>
            {
                started.TrySetResult(token);
                await Task.Delay(TimeSpan.FromSeconds(1), token);
                return "words";
            },
            liveWords: false, cancelFinalRead: cancelFinalRead);

    [Fact]
    public async Task CancellingTheTakeStopsTheFinalReadForTranscribeCpp()
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finals = new List<string>();
        var session = Session(cancelFinalRead: true, started, finals);
        session.AppendPcm16(new byte[3200]);
        session.RequestFinalTranscript();
        var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(token.IsCancellationRequested);
        session.Cancel();
        Assert.True(token.IsCancellationRequested);
        await Task.Delay(1_300);
        Assert.Empty(finals);
    }

    [Fact]
    public async Task OtherModelsKeepReadingAndDropTheAnswer()
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finals = new List<string>();
        var session = Session(cancelFinalRead: false, started, finals);
        session.AppendPcm16(new byte[3200]);
        session.RequestFinalTranscript();
        var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        session.Cancel();
        Assert.False(token.CanBeCanceled);
        await Task.Delay(1_300);
        Assert.Empty(finals);
    }
}
