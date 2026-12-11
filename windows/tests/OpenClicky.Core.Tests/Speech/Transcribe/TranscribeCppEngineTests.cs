// The app's side of the transcribe.cpp helper, against a fake helper process: one helper for many takes (the model is
// never reloaded per sentence), the requests it sends, the helper's errors, a helper that dies, and "abort", which goes
// out at once while a request is in progress and is never answered.

using System.Text.Json;
using System.Threading.Channels;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Tests.Speech.Transcribe;

public class TranscribeCppEngineTests
{
    private static readonly TranscribeCppModelFile Mini = new("C:\\models\\mini.gguf", TranscribeCppModels.VoxtralMiniQ5);
    private static readonly TranscribeCppModelFile Small = new("C:\\models\\small.gguf", TranscribeCppModels.VoxtralSmallQ4);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static TranscribeCppReply Answer(TranscribeCppRequest request) => request.Op switch
    {
        TranscribeCppOps.Load => new() { Device = "NVIDIA", DeviceKind = "vulkan", LoadMs = 1200, Streams = true },
        TranscribeCppOps.Feed => new() { Text = "bonjour", Committed = "bonjour" },
        TranscribeCppOps.Finalize => new() { Text = "bonjour à tous" },
        TranscribeCppOps.Run => new() { Text = " phrase entière " },
        _ => new(),
    };

    [Fact]
    public async Task OneHelperServesManyTakesWithoutReloading()
    {
        var runner = new FakeRunner(Answer);
        var engine = new TranscribeCppEngine(runner, "C:\\app\\PleyCompanion.exe");

        var take = new object();
        await engine.BeginAsync(Mini, null, take, default);
        await engine.FeedAsync(take, [1, 2, 3, 4], default);
        Assert.Equal("bonjour à tous", (await engine.FinalizeAsync(take, [], default)).Text);
        Assert.False(engine.IsStreaming);
        var next = new object();
        await engine.BeginAsync(Mini, 4, next, default);
        await engine.FinalizeAsync(next, [5, 6], default);

        Assert.Equal(1, runner.Starts);
        var launch = runner.Launches.Single();
        Assert.Equal("C:\\app\\PleyCompanion.exe", launch.Command);
        Assert.Equal([TranscribeCppEngineFacts.HelperFlag], launch.Arguments);
        Assert.True(launch.EndsWithApp);
        var requests = runner.Process!.Requests;
        Assert.Equal(["load", "begin", "feed", "finalize", "load", "begin", "finalize"], requests.Select(request => request.Op));
        Assert.Equal("auto", requests[0].Backend);
        Assert.Equal(Mini.Path, requests[0].ModelPath);
        Assert.Equal(Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }), requests[2].Pcm16Base64);
        Assert.Null(requests[3].Pcm16Base64);
        Assert.Null(requests[1].DelayTokens);
        Assert.Equal(4, requests[5].DelayTokens);
        Assert.Equal(Mini.Path, engine.LoadedModelPath);
        Assert.Equal("vulkan", engine.LastLoad!.DeviceKind);
        await engine.UnloadAsync();
    }

    [Fact]
    public async Task VoxtralSmallLoadsWithItsCappedContext()
    {
        var runner = new FakeRunner(Answer);
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        Assert.Equal("phrase entière", (await engine.RunAsync(Small, [0, 0], "fr", default)).Text.Trim());
        var requests = runner.Process!.Requests;
        Assert.Equal(TranscribeCppModels.SmallContextTokens, requests[0].ContextTokens);
        Assert.Equal("run", requests[1].Op);
        Assert.Equal("fr", requests[1].Language);
        await engine.UnloadAsync();
    }

    [Fact]
    public async Task TheHelpersErrorBecomesAFrenchException()
    {
        var runner = new FakeRunner(request => request.Op == TranscribeCppOps.Load
            ? new() { Error = "Mémoire insuffisante pour charger le modèle." }
            : new());
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        var error = await Assert.ThrowsAsync<TranscribeCppException>(() => engine.LoadAsync(Mini));
        Assert.Equal("Mémoire insuffisante pour charger le modèle.", error.Message);
        // The helper itself is still there for the next request.
        Assert.True(engine.IsRunning);
        await engine.UnloadAsync();
    }

    [Fact]
    public async Task AHelperThatDiesFailsTheRequestAndTheNextOneStartsANewHelper()
    {
        var runner = new FakeRunner(Answer);
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        var take = new object();
        await engine.BeginAsync(Mini, null, take, default);
        runner.Process!.DieOnNextRequest = true;
        var error = await Assert.ThrowsAsync<TranscribeCppException>(() => engine.FeedAsync(take, [1, 2], default));
        Assert.Contains("s’est arrêté", error.Message);
        Assert.False(engine.IsRunning);
        Assert.Null(engine.LoadedModelPath);

        await engine.LoadAsync(Mini);
        Assert.Equal(2, runner.Starts);
        await engine.UnloadAsync();
    }

    [Fact]
    public async Task CancellingAStreamAbortsTheComputationInProgressThenResets()
    {
        var runner = new FakeRunner(Answer) { HoldFeedUntilAbort = true };
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        var take = new object();
        await engine.BeginAsync(Mini, null, take, default);

        var feed = engine.FeedAsync(take, [1, 2, 3], default);
        await runner.Process!.FeedHeld.WaitAsync(Wait);
        await engine.CancelAsync(take).WaitAsync(Wait);

        var error = await Assert.ThrowsAsync<TranscribeCppException>(() => feed);
        Assert.Contains("interrompu", error.Message);
        Assert.Equal(["load", "begin", "feed", "abort", "reset"], runner.Process.Lines.Select(Op));
        // Abort is never answered: the next request gets its own reply.
        Assert.False(engine.IsStreaming);
        await engine.BeginAsync(Mini, null, new object(), default);
        Assert.Equal(1, runner.Starts);
        await engine.UnloadAsync();
    }

    [Fact]
    public async Task CancellingWithoutAStreamSendsNothing()
    {
        var runner = new FakeRunner(Answer);
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        await engine.CancelAsync(new object());
        Assert.Equal(0, runner.Starts);
        await engine.LoadAsync(Mini);
        await engine.CancelAsync(new object());
        Assert.Equal(["load"], runner.Process!.Lines.Select(Op));
        await engine.UnloadAsync();
    }

    [Fact]
    public async Task ACancelledRunAbortsTheHelper()
    {
        var runner = new FakeRunner(Answer) { HoldRunUntilAbort = true };
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        using var cancellation = new CancellationTokenSource();
        var run = engine.RunAsync(Small, [0, 0], null, cancellation.Token);
        await runner.Process!.FeedHeld.WaitAsync(Wait);
        cancellation.Cancel();
        await Assert.ThrowsAsync<TranscribeCppException>(() => run);
        Assert.Contains("abort", runner.Process.Lines.Select(Op));
        await engine.UnloadAsync();
    }

    [Fact]
    public async Task UnloadingEndsTheHelperAndTheModelWithIt()
    {
        var runner = new FakeRunner(Answer);
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        await engine.LoadAsync(Mini);
        await engine.UnloadAsync();
        Assert.False(engine.IsRunning);
        Assert.True(runner.Process!.Killed);
    }

    [Fact]
    public async Task ASecondTakeIsRefusedWithoutTouchingTheFirstOnesStream()
    {
        var runner = new FakeRunner(Answer);
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        var first = new object();
        var second = new object();
        await engine.BeginAsync(Mini, null, first, default);

        var error = await Assert.ThrowsAsync<TranscribeCppException>(() => engine.BeginAsync(Mini, null, second, default));
        Assert.Contains("Une autre transcription", error.Message);
        await Assert.ThrowsAsync<TranscribeCppException>(() => engine.RunAsync(Mini, [0, 0], null, default));
        await Assert.ThrowsAsync<TranscribeCppException>(() => engine.LoadAsync(Small));
        await Assert.ThrowsAsync<TranscribeCppException>(() => engine.FeedAsync(second, [1], default));
        await engine.CancelAsync(second);

        // The first take never saw a reset: its stream goes on and ends normally.
        await engine.FeedAsync(first, [1, 2], default);
        Assert.Equal("bonjour à tous", (await engine.FinalizeAsync(first, [], default)).Text);
        Assert.Equal(["load", "begin", "feed", "finalize"], runner.Process!.Lines.Select(Op));
        await engine.BeginAsync(Mini, null, second, default);
        await engine.UnloadAsync();
        Assert.False(engine.IsStreaming);
    }

    [Fact]
    public async Task ATakeThatCannotBeginGivesTheEngineBack()
    {
        var runner = new FakeRunner(request => request.Op == TranscribeCppOps.Begin ? new() { Error = "Le flux n’a pas pu démarrer." } : Answer(request));
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        await Assert.ThrowsAsync<TranscribeCppException>(() => engine.BeginAsync(Mini, null, new object(), default));
        Assert.False(engine.IsStreaming);
        Assert.Equal("phrase entière", (await engine.RunAsync(Mini, [0, 0], "fr", default)).Text.Trim());
        await engine.UnloadAsync();
    }

    [Fact]
    public async Task AWholeReadInProgressRefusesATakeUntilItsAnswer()
    {
        var runner = new FakeRunner(Answer) { HoldRunUntilAbort = true };
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        using var cancellation = new CancellationTokenSource();
        var run = engine.RunAsync(Mini, [0, 0], null, cancellation.Token);
        await runner.Process!.FeedHeld.WaitAsync(Wait);

        // The read holds the engine from its load to its answer: a take that starts meanwhile is refused, not queued
        // behind it where the read's "run" would reset its stream.
        var take = new object();
        var error = await Assert.ThrowsAsync<TranscribeCppException>(() => engine.BeginAsync(Mini, null, take, default));
        Assert.Contains("Une autre transcription", error.Message);
        Assert.DoesNotContain("begin", runner.Process.Lines.Select(Op));

        cancellation.Cancel();
        await Assert.ThrowsAsync<TranscribeCppException>(() => run);
        await engine.BeginAsync(Mini, null, take, default);
        Assert.True(engine.IsStreaming);
        Assert.Equal(["load", "run", "abort", "load", "begin"], runner.Process.Lines.Select(Op));
        await engine.UnloadAsync();
    }

    [Fact]
    public async Task ATakeLoadsItsOwnModelWhenAnotherOneIsStillLoaded()
    {
        var runner = new FakeRunner(Answer);
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        await engine.LoadAsync(Mini);
        var take = new object();
        await engine.BeginAsync(Small, null, take, default);
        Assert.Equal(Small.Path, engine.LoadedModelPath);
        Assert.Equal(["load", "load", "begin"], runner.Process!.Lines.Select(Op));
        await engine.FinalizeAsync(take, [], default);
        await engine.UnloadAsync();
    }

    [Fact]
    public async Task WholeReadsFollowOneAnother()
    {
        var runner = new FakeRunner(Answer);
        var engine = new TranscribeCppEngine(runner, "PleyCompanion.exe");
        var reads = await Task.WhenAll(
            engine.RunAsync(Mini, [0, 0], "fr", default),
            engine.RunAsync(Small, [0, 0], "fr", default));
        Assert.All(reads, reply => Assert.Equal("phrase entière", reply.Text.Trim()));
        Assert.Equal(["load", "run", "load", "run"], runner.Process!.Lines.Select(Op));
        await engine.UnloadAsync();
    }

    [Fact]
    public void RequestsAndRepliesRoundTripWithTheHelpersKeys()
    {
        var line = TranscribeCppProtocol.Serialize(new TranscribeCppRequest(TranscribeCppOps.Load, ModelPath: "m.gguf", Backend: "cpu", ContextTokens: 8192));
        Assert.Equal("{\"op\":\"load\",\"modelPath\":\"m.gguf\",\"backend\":\"cpu\",\"contextTokens\":8192}", line);
        var request = TranscribeCppProtocol.ReadRequest(line)!;
        Assert.Equal(("load", "m.gguf", "cpu", 8192), (request.Op, request.ModelPath, request.Backend, request.ContextTokens));
        Assert.Null(TranscribeCppProtocol.ReadRequest("pas du json"));

        var reply = TranscribeCppProtocol.ReadReply("{\"text\":\"a b\",\"committed\":\"a\",\"tentative\":\"b\",\"receivedMs\":480,\"truncated\":true}");
        Assert.Equal(("a b", "a", "b", 480L, true), (reply.Text, reply.Committed, reply.Tentative, reply.ReceivedMs, reply.Truncated));
        Assert.Equal("réponse illisible", TranscribeCppProtocol.ReadReply("{").Error);
    }

    [Fact]
    public void PcmBecomesFloatSamples()
    {
        var samples = TranscribeCppProtocol.FloatSamples(new byte[] { 0x00, 0x80, 0xFF, 0x7F, 0x00, 0x00 });
        Assert.Equal([-1f, 32767 / 32768f, 0f], samples);
        Assert.Equal(1000, TranscribeCppProtocol.DurationMs(32_000));
    }

    private static string Op(string line) => JsonDocument.Parse(line).RootElement.GetProperty("op").GetString()!;

    private sealed class FakeRunner(Func<TranscribeCppRequest, TranscribeCppReply> answer) : IProcessRunner
    {
        public int Starts;
        public readonly List<ProcessLaunchRequest> Launches = [];
        public FakeHelper? Process;
        public bool HoldFeedUntilAbort { get; init; }
        public bool HoldRunUntilAbort { get; init; }

        public string? ResolveExecutable(string command) => command;

        public IRunningProcess Start(ProcessLaunchRequest request, CancellationToken cancellationToken = default)
        {
            Starts++;
            Launches.Add(request);
            Process = new FakeHelper(answer, HoldFeedUntilAbort ? TranscribeCppOps.Feed : HoldRunUntilAbort ? TranscribeCppOps.Run : null);
            return Process;
        }

        public Task<ProcessRunResult> RunAsync(ProcessLaunchRequest request, string? standardInput = null, TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>Answers each request line in order; "abort" is never answered, and fails a held request.</summary>
    private sealed class FakeHelper(Func<TranscribeCppRequest, TranscribeCppReply> answer, string? holdUntilAbort) : IRunningProcess
    {
        private readonly Channel<string> output = Channel.CreateUnbounded<string>();
        private readonly Channel<string> errors = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource<int> exited = new();
        private readonly TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool holding;

        public readonly List<string> Lines = [];
        public bool DieOnNextRequest;
        public bool Killed;

        public Task FeedHeld => held.Task;

        public List<TranscribeCppRequest> Requests =>
            Lines.Select(line => TranscribeCppProtocol.ReadRequest(line)!).Where(request => request.Op != TranscribeCppOps.Abort).ToList();

        public int ProcessId => 4242;
        public ChannelReader<string> StandardOutputLines => output.Reader;
        public ChannelReader<string> StandardErrorLines => errors.Reader;

        public Task WriteLineAsync(string line, CancellationToken cancellationToken = default)
        {
            lock (Lines) Lines.Add(line);
            var request = TranscribeCppProtocol.ReadRequest(line)!;
            if (request.Op == TranscribeCppOps.Abort)
            {
                if (holding)
                {
                    holding = false;
                    output.Writer.TryWrite(TranscribeCppProtocol.Serialize(new TranscribeCppReply { Error = "Transcription interrompue." }));
                }
                return Task.CompletedTask;
            }
            if (DieOnNextRequest)
            {
                Kill();
                return Task.CompletedTask;
            }
            if (request.Op == holdUntilAbort)
            {
                holding = true;
                held.TrySetResult();
                return Task.CompletedTask;
            }
            output.Writer.TryWrite(TranscribeCppProtocol.Serialize(answer(request)));
            return Task.CompletedTask;
        }

        public void CloseStandardInput() { }

        public void Kill()
        {
            Killed = true;
            output.Writer.TryComplete();
            errors.Writer.TryComplete();
            exited.TrySetResult(-1);
        }

        public Task<int> WaitForExitAsync(CancellationToken cancellationToken = default) => exited.Task.WaitAsync(cancellationToken);

        public ValueTask DisposeAsync()
        {
            Kill();
            return ValueTask.CompletedTask;
        }
    }
}
