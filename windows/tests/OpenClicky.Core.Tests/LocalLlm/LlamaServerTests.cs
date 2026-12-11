// Pley Local : llama-server démarré à la demande, uniquement sur 127.0.0.1 avec une clé tirée à chaque lancement, rendu
// après l’inactivité choisie, et qui retombe sur le processeur quand la carte graphique refuse de démarrer.

using System.Net;
using System.Threading.Channels;
using OpenClicky.Core.LocalLlm;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Tests.LocalLlm;

public sealed class LlamaServerTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-local-server-" + Guid.NewGuid().ToString("N"));
    private readonly LlamaServerPlan plan;

    public LlamaServerTests()
    {
        Directory.CreateDirectory(folder);
        foreach (var file in new[] { "llama-server.exe", "model.gguf", "mmproj.gguf" }) File.WriteAllText(Path.Combine(folder, file), "x");
        plan = new LlamaServerPlan(Path.Combine(folder, "llama-server.exe"), Path.Combine(folder, "model.gguf"), Path.Combine(folder, "mmproj.gguf"),
            "qwen3.5-4b", 16384, 4, GpuOffload.Auto);
    }

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void TheServerOnlyEverListensOnTheLoopbackAddress()
    {
        var arguments = LlamaServerCommand.Arguments(plan, 51234).ToList();
        Assert.Equal("127.0.0.1", arguments[arguments.IndexOf("--host") + 1]);
        Assert.Equal("51234", arguments[arguments.IndexOf("--port") + 1]);
        Assert.Equal("1", arguments[arguments.IndexOf("--parallel") + 1]);
        Assert.Equal("auto", arguments[arguments.IndexOf("--n-gpu-layers") + 1]);
        Assert.Equal(plan.ProjectorPath, arguments[arguments.IndexOf("--mmproj") + 1]);
        Assert.Contains("--no-webui", arguments);
        Assert.Contains("--jinja", arguments);
        // La clé passe par l’environnement : jamais dans la ligne de commande visible par les autres processus.
        Assert.DoesNotContain("--api-key", arguments);
        Assert.DoesNotContain(arguments, argument => argument.Contains("0.0.0.0", StringComparison.Ordinal));
    }

    [Fact]
    public void TheProcessorOnlyPlanKeepsEveryLayerOnTheProcessorAndATextModelHasNoProjector()
    {
        var arguments = LlamaServerCommand.Arguments(plan with { Offload = GpuOffload.None, ProjectorPath = null, ImageMaxTokens = 256 }, 8080).ToList();
        Assert.Equal("0", arguments[arguments.IndexOf("--n-gpu-layers") + 1]);
        Assert.DoesNotContain("--mmproj", arguments);
        Assert.DoesNotContain("--image-max-tokens", arguments);
    }

    [Fact]
    public void AMixtureOfExpertsKeepsItsExpertsInMemoryWithACacheOnTheCard()
    {
        string[] model = ["-fa", "on", "-ot", "per_layer_token_embd=CPU"];
        var cached = LlamaServerCommand.Arguments(plan with { MixtureOfExperts = true, MoeCacheMib = 8984, ModelArguments = model }, 8080).ToList();
        Assert.Equal("999", cached[cached.IndexOf("--n-gpu-layers") + 1]);
        Assert.Contains("--cpu-moe", cached);
        Assert.Equal("8984", cached[cached.IndexOf("--moe-cache-mib") + 1]);
        Assert.Equal("per_layer_token_embd=CPU", cached[cached.IndexOf("-ot") + 1]);

        var fit = LlamaServerCommand.Arguments(plan with { MixtureOfExperts = true }, 8080).ToList();
        Assert.Equal("on", fit[fit.IndexOf("--fit") + 1]);
        Assert.DoesNotContain("--cpu-moe", fit);

        var processor = LlamaServerCommand.Arguments(plan with { MixtureOfExperts = true, MoeCacheMib = 8984, Offload = GpuOffload.None }, 8080).ToList();
        Assert.Equal("none", processor[processor.IndexOf("--device") + 1]);
        Assert.DoesNotContain("--moe-cache-mib", processor);
    }

    [Theory]
    [InlineData("--host")]
    [InlineData("--port")]
    [InlineData("--api-key")]
    [InlineData("--model")]
    public void AModelCannotChangeWhereTheServerListens(string reserved) =>
        Assert.Throws<ArgumentException>(() => LlamaServerCommand.Arguments(plan with { ModelArguments = [reserved, "x"] }, 8080));

    [Fact]
    public async Task AnExpertCacheThatDoesNotFitFallsBackToAutomaticPlacementThenTheProcessor()
    {
        var runner = new FakeLlamaRunner { ExitWhen = request => request.Arguments.Contains("--moe-cache-mib"), ExitLine = "ggml_cuda: out of memory" };
        var moe = plan with { MixtureOfExperts = true, MoeCacheMib = 9000 };
        await using var supervisor = new LlamaServerSupervisor(runner, () => moe, new HttpClient(new Health(HttpStatusCode.OK)), _ => { }, freePort: () => 41000);

        using (await supervisor.AcquireAsync()) { }

        Assert.Equal(2, runner.Requests.Count);
        Assert.Contains("--fit", runner.Requests[1].Arguments);
        Assert.False(supervisor.FellBackToProcessor);
        // Le même plan ne relance pas le cache à la question suivante.
        using (await supervisor.AcquireAsync()) { }
        Assert.Equal(2, runner.Requests.Count);

        var failing = new FakeLlamaRunner { ExitWhen = request => !request.Arguments.Contains("none"), ExitLine = "CUDA error: no CUDA-capable device is detected" };
        await using var second = new LlamaServerSupervisor(failing, () => moe, new HttpClient(new Health(HttpStatusCode.OK)), _ => { }, freePort: () => 41001);
        using (await second.AcquireAsync()) { }
        Assert.Equal(3, failing.Requests.Count);
        Assert.True(second.FellBackToProcessor);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(70000)]
    public void AnImpossiblePortIsRefused(int port) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LlamaServerCommand.Arguments(plan, port));

    [Fact]
    public void EachLaunchGetsANewKey()
    {
        var first = LlamaServerCommand.NewApiKey();
        Assert.Equal(32, first.Length);
        Assert.NotEqual(first, LlamaServerCommand.NewApiKey());
    }

    [Fact]
    public async Task TheFirstQuestionStartsTheServerWithItsKeyAndTheNextOnesReuseIt()
    {
        var runner = new FakeLlamaRunner();
        await using var supervisor = Supervisor(runner, new Health(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK));

        using (var lease = await supervisor.AcquireAsync())
        {
            Assert.Equal(new Uri("http://127.0.0.1:41000/v1/chat/completions"), lease.Endpoint.ChatCompletionsUrl);
            Assert.Equal("qwen3.5-4b", lease.Endpoint.ModelId);
            Assert.True(lease.Endpoint.SeesImages);
            var request = runner.Requests.Single();
            Assert.Equal(lease.Endpoint.ApiKey, request.Environment![LlamaServerCommand.ApiKeyVariable]);
            Assert.True(request.EndsWithApp);
            Assert.Equal(folder, request.WorkingDirectory);
        }
        using (await supervisor.AcquireAsync()) { }

        Assert.Single(runner.Requests);
        Assert.Equal(LlamaServerState.Ready, supervisor.State);
    }

    [Fact]
    public async Task TheServerStopsAfterTheIdleTimeAndStartsAgainOnTheNextQuestion()
    {
        var runner = new FakeLlamaRunner();
        await using var supervisor = Supervisor(runner, new Health(HttpStatusCode.OK), idle: TimeSpan.FromMilliseconds(80));

        using (await supervisor.AcquireAsync()) { }
        await WaitUntil(() => supervisor.State == LlamaServerState.Stopped);
        Assert.True(runner.Processes[0].WasKilled);

        using (await supervisor.AcquireAsync()) { }
        Assert.Equal(2, runner.Requests.Count);
    }

    [Fact]
    public async Task AQuestionInProgressKeepsTheServerAlive()
    {
        var runner = new FakeLlamaRunner();
        await using var supervisor = Supervisor(runner, new Health(HttpStatusCode.OK), idle: TimeSpan.FromMilliseconds(50));

        using (await supervisor.AcquireAsync())
        {
            using (await supervisor.AcquireAsync()) { }
            await Task.Delay(200);
            Assert.False(runner.Processes[0].WasKilled);
        }
    }

    [Fact]
    public async Task AGraphicsCardThatFailsFallsBackToTheProcessor()
    {
        var runner = new FakeLlamaRunner { ExitWhen = request => request.Arguments.Contains("auto"), ExitLine = "ggml_vulkan: failed to initialize Vulkan device" };
        await using var supervisor = Supervisor(runner, new Health(HttpStatusCode.OK));

        using (await supervisor.AcquireAsync()) { }

        Assert.Equal(2, runner.Requests.Count);
        var second = runner.Requests[1].Arguments.ToList();
        Assert.Equal("0", second[second.IndexOf("--n-gpu-layers") + 1]);
        Assert.True(supervisor.FellBackToProcessor);
        Assert.Null(supervisor.FailureSentence);
        // Le même plan ne relance pas le GPU à la question suivante.
        using (await supervisor.AcquireAsync()) { }
        Assert.Equal(2, runner.Requests.Count);
    }

    [Fact]
    public async Task AServerThatRunsOutOfMemorySaysSoInFrench()
    {
        var runner = new FakeLlamaRunner { ExitWhen = _ => true, ExitLine = "llama_model_load: error: failed to allocate buffer (out of memory)" };
        await using var supervisor = Supervisor(runner, new Health(HttpStatusCode.OK));

        var error = await Assert.ThrowsAsync<LocalLlmUnavailableException>(() => supervisor.AcquireAsync());

        Assert.StartsWith("Pas assez de mémoire", error.Message, StringComparison.Ordinal);
        Assert.Equal(LlamaServerState.Failed, supervisor.State);
    }

    [Fact]
    public async Task NothingInstalledIsSaidPlainly()
    {
        await using var supervisor = new LlamaServerSupervisor(new FakeLlamaRunner(), () => null, new HttpClient(new Health(HttpStatusCode.OK)), _ => { });
        var error = await Assert.ThrowsAsync<LocalLlmUnavailableException>(() => supervisor.AcquireAsync());
        Assert.Contains("Installez votre assistant gratuit", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingFileNeverStartsTheProcess()
    {
        File.Delete(plan.ModelPath);
        var runner = new FakeLlamaRunner();
        await using var supervisor = Supervisor(runner, new Health(HttpStatusCode.OK));
        var error = await Assert.ThrowsAsync<LocalLlmUnavailableException>(() => supervisor.AcquireAsync());
        Assert.Contains("model.gguf", error.Message, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task ChangingTheModelRestartsTheServer()
    {
        var runner = new FakeLlamaRunner();
        var current = plan;
        await using var supervisor = new LlamaServerSupervisor(runner, () => current, new HttpClient(new Health(HttpStatusCode.OK)), _ => { }, freePort: () => 41000);

        using (await supervisor.AcquireAsync()) { }
        current = plan with { ContextTokens = 8192 };
        using (await supervisor.AcquireAsync()) { }

        Assert.Equal(2, runner.Requests.Count);
        Assert.True(runner.Processes[0].WasKilled);
    }

    [Theory]
    [InlineData("load_backend: loaded Vulkan backend from ggml-vulkan.dll", true)]
    [InlineData("main: server is listening on http://127.0.0.1:41000", true)]
    [InlineData("llama_model_load: error loading model: unknown model architecture: 'qwen35'", true)]
    [InlineData("slot launch_slot_: id  0 | task 12 | processing task", false)]
    [InlineData("prompt eval error: Bonjour, peux-tu lire mon écran ?", false)]
    [InlineData("srv  log_server_r: request: POST /v1/chat/completions 127.0.0.1 200", false)]
    [InlineData("", false)]
    public void OnlyStartupAndFailureLinesAreKept(string line, bool kept) => Assert.Equal(kept, LlamaServerOutput.IsDiagnostic(line));

    private LlamaServerSupervisor Supervisor(FakeLlamaRunner runner, Health health, TimeSpan? idle = null) =>
        new(runner, () => plan, new HttpClient(health), _ => { }, idleTimeout: idle ?? TimeSpan.FromMinutes(5), freePort: () => 41000);

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100 && !condition(); attempt++) await Task.Delay(20);
        Assert.True(condition());
    }

    /// <summary>/health : 503 pendant le chargement, puis la suite des réponses (la dernière se répète).</summary>
    internal sealed class Health(params HttpStatusCode[] answers) : HttpMessageHandler
    {
        private int index;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("127.0.0.1", request.RequestUri!.Host);
            Assert.Equal("/health", request.RequestUri.AbsolutePath);
            var status = answers[Math.Min(index++, answers.Length - 1)];
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }

    internal sealed class FakeLlamaRunner : IProcessRunner
    {
        public readonly List<ProcessLaunchRequest> Requests = [];
        public readonly List<FakeLlamaProcess> Processes = [];
        public Func<ProcessLaunchRequest, bool> ExitWhen = _ => false;
        public string ExitLine = "error";

        public string? ResolveExecutable(string command) => command;

        public IRunningProcess Start(ProcessLaunchRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            var process = new FakeLlamaProcess();
            Processes.Add(process);
            if (ExitWhen(request))
            {
                process.Log(ExitLine);
                process.Exit();
            }
            return process;
        }

        public Task<ProcessRunResult> RunAsync(ProcessLaunchRequest request, string? standardInput = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    internal sealed class FakeLlamaProcess : IRunningProcess
    {
        private readonly Channel<string> output = Channel.CreateUnbounded<string>();
        private readonly Channel<string> errors = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource<int> exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool WasKilled { get; private set; }
        public int ProcessId => 42;
        public ChannelReader<string> StandardOutputLines => output.Reader;
        public ChannelReader<string> StandardErrorLines => errors.Reader;

        public void Log(string line) => errors.Writer.TryWrite(line);

        public void Exit()
        {
            output.Writer.TryComplete();
            errors.Writer.TryComplete();
            exited.TrySetResult(1);
        }

        public Task WriteLineAsync(string line, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void CloseStandardInput() { }

        public void Kill()
        {
            WasKilled = true;
            Exit();
        }

        public Task<int> WaitForExitAsync(CancellationToken cancellationToken = default) => exited.Task.WaitAsync(cancellationToken);

        public ValueTask DisposeAsync()
        {
            Exit();
            return ValueTask.CompletedTask;
        }
    }
}
