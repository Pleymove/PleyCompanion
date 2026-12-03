// Codex App Server (0.15 Fournisseurs IA): the JSON-RPC client and the plan's answer provider, against a scripted
// server. The messages are the shapes codex-cli 0.173.0 sent in a live run on 3 December 2026 (account/read signed
// out, model/list, account/login/start, thread/start, turn/start, item/agentMessage/delta, turn/completed, error).
// Simulated: no codex process, no account.

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Tests.Answers;

/// <summary>A server that answers each request with the lines its script returns (responses and notifications).</summary>
internal sealed class ScriptedCodexServer : ICodexAppServerConnection
{
    private Action<string>? onLine;
    private Action<string?>? onClosed;
    public readonly ConcurrentQueue<JsonObject> Sent = new();
    public Func<JsonObject, IEnumerable<JsonObject>> Script { get; set; } = _ => [];
    public bool Disposed { get; private set; }

    public void Start(Action<string> onLine, Action<string?> onClosed)
    {
        this.onLine = onLine;
        this.onClosed = onClosed;
    }

    public Task SendLineAsync(string line, CancellationToken cancellationToken)
    {
        Assert.DoesNotContain('\n', line);
        var message = JsonNode.Parse(line)!.AsObject();
        Sent.Enqueue(message);
        var replies = Script(message).ToList();
        _ = Task.Run(() => { foreach (var reply in replies) onLine!(reply.ToJsonString()); });
        return Task.CompletedTask;
    }

    public void Emit(JsonObject message) => onLine!(message.ToJsonString());

    public void Close(string? reason) => onClosed!(reason);

    public IEnumerable<string> Methods => Sent.Select(message => message["method"]?.GetValue<string>() ?? "(reply)");

    public void Dispose() => Disposed = true;

    public static JsonObject Result(JsonObject request, JsonNode? result) => new() { ["id"] = request["id"]!.DeepClone(), ["result"] = result };

    public static JsonObject Notification(string method, JsonObject parameters) => new() { ["method"] = method, ["params"] = parameters };
}

public sealed class CodexAppServerTests
{
    private static CodexAppServerClient Client(ScriptedCodexServer server) => new(server, TimeSpan.FromSeconds(5));

    [Fact]
    public async Task ItInitializesThenSaysInitialized()
    {
        var server = new ScriptedCodexServer
        {
            Script = request => request["method"]?.GetValue<string>() == "initialize"
                ? [ScriptedCodexServer.Result(request, new JsonObject { ["userAgent"] = "pleycompanion/0.173.0" })]
                : [],
        };
        using var client = Client(server);
        await client.InitializeAsync("0.15.0", CancellationToken.None);
        Assert.Equal(["initialize", "initialized"], server.Methods);
        var initialize = server.Sent.First();
        Assert.Equal("pleycompanion", initialize["params"]!["clientInfo"]!["name"]!.GetValue<string>());
        Assert.Equal("PleyCompanion", initialize["params"]!["clientInfo"]!["title"]!.GetValue<string>());
        Assert.False(server.Sent.Last().ContainsKey("id"));
    }

    [Fact]
    public void TheAccountSaysHowCodexIsSignedIn()
    {
        Assert.Equal(CodexSignIn.SignedOut, CodexAppServerClient.ParseAccount(JsonNode.Parse("""{"account":null,"userId":null,"requiresOpenaiAuth":true}""")).SignIn);
        var plus = CodexAppServerClient.ParseAccount(JsonNode.Parse("""{"account":{"type":"chatgpt","email":"x@example.com","planType":"plus"},"requiresOpenaiAuth":true}"""));
        Assert.Equal(CodexSignIn.ChatGpt, plus.SignIn);
        Assert.Equal("Plus", plus.PlanName);
        Assert.Equal(CodexSignIn.ApiKey, CodexAppServerClient.ParseAccount(JsonNode.Parse("""{"account":{"type":"apiKey"},"requiresOpenaiAuth":true}""")).SignIn);
        Assert.Equal(CodexSignIn.Other, CodexAppServerClient.ParseAccount(JsonNode.Parse("""{"account":{"type":"amazonBedrock"},"requiresOpenaiAuth":false}""")).SignIn);
    }

    [Fact]
    public void ModelsAreTheVisibleOnesWithWhetherTheySeeImages()
    {
        var models = CodexAppServerClient.ParseModels(JsonNode.Parse("""
            {"data":[
              {"id":"gpt-6.2-sol","model":"gpt-6.2-sol","displayName":"GPT-6.2-Sol","hidden":false,"inputModalities":["text","image"],"isDefault":true},
              {"id":"gpt-text","model":"gpt-text","displayName":"Text only","hidden":false,"inputModalities":["text"],"isDefault":false},
              {"id":"secret","model":"secret","displayName":"Hidden","hidden":true,"inputModalities":["text","image"]}
            ]}
            """));
        Assert.Equal([new CodexModel("gpt-6.2-sol", "GPT-6.2-Sol", true, true), new CodexModel("gpt-text", "Text only", false, false)], models);
    }

    [Fact]
    public void UsageIsTheFullestWindow()
    {
        var usage = CodexAppServerClient.ParseUsage(JsonNode.Parse("""
            {"rateLimits":{"primary":{"usedPercent":12,"resetsAt":1796300000,"windowDurationMins":300},
                           "secondary":{"usedPercent":64,"resetsAt":1796900000,"windowDurationMins":10080},"rateLimitReachedType":null}}
            """));
        Assert.Equal(new CodexUsage(64, DateTimeOffset.FromUnixTimeSeconds(1796900000), false), usage);
        var reached = CodexAppServerClient.ParseUsage(JsonNode.Parse("""{"rateLimits":{"primary":{"usedPercent":100},"rateLimitReachedType":"rate_limit_reached"}}"""));
        Assert.True(reached!.LimitReached);
        Assert.Null(CodexAppServerClient.ParseUsage(JsonNode.Parse("""{"rateLimits":{}}""")));
    }

    [Fact]
    public async Task SignInOpensOnlyOpenAIsOwnPage()
    {
        var authUrl = "https://auth.openai.com/oauth/authorize?response_type=code&client_id=app_x&redirect_uri=http%3A%2F%2F127.0.0.1%3A1455%2Fauth%2Fcallback";
        var server = new ScriptedCodexServer
        {
            Script = request => [ScriptedCodexServer.Result(request, new JsonObject { ["type"] = "chatgpt", ["loginId"] = "l1", ["authUrl"] = authUrl })],
        };
        using var client = Client(server);
        var login = await client.StartChatGptLoginAsync(CancellationToken.None);
        Assert.Equal(new CodexLogin("l1", authUrl), login);
        Assert.Equal("chatgpt", server.Sent.Single()["params"]!["type"]!.GetValue<string>());

        server.Script = request => [ScriptedCodexServer.Result(request, new JsonObject { ["type"] = "chatgpt", ["loginId"] = "l2", ["authUrl"] = "http://evil.example/login" })];
        await Assert.ThrowsAsync<CodexAppServerException>(() => client.StartChatGptLoginAsync(CancellationToken.None));
        Assert.False(CodexAppServerClient.IsOpenAISignInUrl("https://auth.openai.com.evil.example/x"));
        Assert.True(CodexAppServerClient.IsOpenAISignInUrl(authUrl));
    }

    [Fact]
    public async Task AnErrorReplyBecomesAnException()
    {
        var server = new ScriptedCodexServer
        {
            Script = request => [new JsonObject { ["id"] = request["id"]!.DeepClone(), ["error"] = new JsonObject { ["code"] = -32600, ["message"] = "codex account authentication required to read rate limits" } }],
        };
        using var client = Client(server);
        var error = await Assert.ThrowsAsync<CodexAppServerException>(() => client.ReadUsageAsync(CancellationToken.None));
        Assert.Equal(-32600, error.Code);
        Assert.Contains("authentication required", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheServersOwnRequestsAreAlwaysDeclined()
    {
        var server = new ScriptedCodexServer();
        using var client = Client(server);
        server.Emit(new JsonObject { ["id"] = 7, ["method"] = "item/commandExecution/requestApproval", ["params"] = new JsonObject() });
        server.Emit(new JsonObject { ["id"] = 8, ["method"] = "execCommandApproval", ["params"] = new JsonObject() });
        server.Emit(new JsonObject { ["id"] = 9, ["method"] = "item/tool/requestUserInput", ["params"] = new JsonObject() });
        for (var attempt = 0; attempt < 100 && server.Sent.Count < 3; attempt++) await Task.Delay(10);
        var replies = server.Sent.ToDictionary(reply => reply["id"]!.GetValue<int>());
        Assert.Equal("decline", replies[7]["result"]!["decision"]!.GetValue<string>());
        Assert.Equal("abort", replies[8]["result"]!["decision"]!.GetValue<string>());
        Assert.Equal(-32601, replies[9]["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task AServerThatStopsFailsWhatIsPending()
    {
        var server = new ScriptedCodexServer();
        using var client = Client(server);
        var pending = client.ReadAccountAsync(CancellationToken.None);
        server.Close("boom");
        var error = await Assert.ThrowsAsync<CodexAppServerException>(() => pending);
        Assert.Contains("boom", error.Message, StringComparison.Ordinal);
        Assert.True(client.IsClosed);
    }

    // MARK: answering

    private const string ThreadId = "01a23b3d-4ee8-7ec1-8c8b-2d206ab145fd";
    private const string TurnId = "01a23b3d-62ea-70c3-ab2a-b8e5124e92a2";

    /// <summary>A signed-in server that streams `deltas`, then ends the turn with `status` (and `error` when failed).</summary>
    private static ScriptedCodexServer AnsweringServer(string accountJson, string[] deltas, string status = "completed", JsonObject? turnError = null,
                                                      JsonObject? errorNotification = null)
    {
        return new ScriptedCodexServer
        {
            Script = request =>
            {
                var method = request["method"]?.GetValue<string>();
                return method switch
                {
                    "initialize" => [ScriptedCodexServer.Result(request, new JsonObject())],
                    "account/read" => [ScriptedCodexServer.Result(request, JsonNode.Parse(accountJson))],
                    "thread/start" => [ScriptedCodexServer.Result(request, new JsonObject { ["thread"] = new JsonObject { ["id"] = ThreadId } })],
                    "turn/start" =>
                    [
                        ScriptedCodexServer.Result(request, new JsonObject { ["turn"] = new JsonObject { ["id"] = TurnId, ["status"] = "inProgress" } }),
                        .. deltas.Select(delta => ScriptedCodexServer.Notification("item/agentMessage/delta",
                            new JsonObject { ["delta"] = delta, ["itemId"] = "i", ["threadId"] = ThreadId, ["turnId"] = TurnId })),
                        .. errorNotification is null ? [] : new[] { ScriptedCodexServer.Notification("error", errorNotification) },
                        ScriptedCodexServer.Notification("turn/completed", new JsonObject
                        {
                            ["threadId"] = ThreadId,
                            ["turn"] = new JsonObject { ["id"] = TurnId, ["status"] = status, ["error"] = turnError },
                        }),
                    ],
                    "turn/interrupt" => [ScriptedCodexServer.Result(request, new JsonObject())],
                    _ => [],
                };
            },
        };
    }

    private const string ChatGptAccount = """{"account":{"type":"chatgpt","email":null,"planType":"plus"},"requiresOpenaiAuth":true}""";

    private static AnswerRequest Question(IEnumerable<AnswerRequest.Tool>? tools = null) =>
        new([new AnswerRequest.Image([0x89, 0x50, 0x4E, 0x47], "screen 1", "image/png")], "Réponds en français.", [new("avant", "réponse")],
            "de quelle couleur ?", tools ?? []);

    private static CodexAppServerAnswerProvider Provider(ScriptedCodexServer server, string? model = null,
                                                        Func<CancellationToken, Task<IAnswerProvider?>>? legacy = null) =>
        new(new CodexAppServerSessions(_ => server, "0.15.0"), model, timeoutSeconds: 10, legacyProvider: legacy);

    [Fact]
    public async Task ItStreamsTheAnswerOnTheChatGptPlan()
    {
        var server = AnsweringServer(ChatGptAccount, ["Rou", "ge."]);
        var chunks = new List<string>();
        var result = await Provider(server, model: "gpt-6.2-sol").AnswerAsync(Question(), chunks.Add);
        Assert.Equal("Rouge.", result.Text);
        Assert.Equal(["Rou", "ge."], chunks);
        Assert.Equal(["initialize", "initialized", "account/read", "thread/start", "turn/start"], server.Methods);
        Assert.True(server.Disposed);

        var threadStart = server.Sent.Single(message => message["method"]?.GetValue<string>() == "thread/start")["params"]!.AsObject();
        Assert.True(threadStart["ephemeral"]!.GetValue<bool>());
        Assert.Equal("read-only", threadStart["sandbox"]!.GetValue<string>());
        Assert.Equal("never", threadStart["approvalPolicy"]!.GetValue<string>());
        Assert.Equal("gpt-6.2-sol", threadStart["model"]!.GetValue<string>());
        Assert.Equal("disabled", threadStart["config"]!["web_search"]!.GetValue<string>());
        Assert.Contains("Réponds en français.", threadStart["developerInstructions"]!.GetValue<string>(), StringComparison.Ordinal);

        var turnStart = server.Sent.Single(message => message["method"]?.GetValue<string>() == "turn/start")["params"]!.AsObject();
        Assert.Equal(ThreadId, turnStart["threadId"]!.GetValue<string>());
        var input = turnStart["input"]!.AsArray();
        Assert.Equal("text", input[0]!["type"]!.GetValue<string>());
        Assert.Contains("de quelle couleur ?", input[0]!["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("User: avant", input[0]!["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("localImage", input[1]!["type"]!.GetValue<string>());
        Assert.EndsWith("image-1.png", input[1]!["path"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuickActionsComeBackAsToolCallsAndNeverReachTheVoice()
    {
        var server = AnsweringServer(ChatGptAccount, ["J’ouvre la calculatrice.\n", "[ACTION: open_app {\"name\":\"calc\"}]"]);
        var chunks = new List<string>();
        var tool = new AnswerRequest.Tool("open_app", "Opens an app", """{"type":"object","properties":{"name":{"type":"string"}}}""");
        var result = await Provider(server).AnswerAsync(Question([tool]), chunks.Add);
        Assert.DoesNotContain("[ACTION", string.Concat(chunks), StringComparison.Ordinal);
        Assert.Equal("open_app", Assert.Single(result.ToolCalls).Name);
    }

    [Fact]
    public async Task SignedOutOrOnAnApiKeyItRefusesBeforeAsking()
    {
        var signedOut = AnsweringServer("""{"account":null,"requiresOpenaiAuth":true}""", ["x"]);
        var error = await Assert.ThrowsAsync<AnswerProviderException>(() => Provider(signedOut).AnswerAsync(Question(), _ => { }));
        Assert.Equal(CodexAppServerAnswerProvider.SignedOutSentence, error.VendorMessage);
        Assert.DoesNotContain("turn/start", signedOut.Methods);

        // An API key bills by use: never used as « votre abonnement ».
        var apiKey = AnsweringServer("""{"account":{"type":"apiKey"},"requiresOpenaiAuth":true}""", ["x"]);
        error = await Assert.ThrowsAsync<AnswerProviderException>(() => Provider(apiKey).AnswerAsync(Question(), _ => { }));
        Assert.Equal(CodexAppServerAnswerProvider.ApiKeySentence, error.VendorMessage);
        Assert.DoesNotContain("thread/start", apiKey.Methods);
    }

    [Fact]
    public async Task AUsageLimitIsSaidInFrench()
    {
        var server = AnsweringServer(ChatGptAccount, [], status: "failed",
            turnError: new JsonObject { ["message"] = "You've hit your usage limit.", ["codexErrorInfo"] = "usageLimitExceeded" });
        var error = await Assert.ThrowsAsync<AnswerProviderException>(() => Provider(server).AnswerAsync(Question(), _ => { }));
        Assert.Equal("Votre abonnement ChatGPT a atteint sa limite d’utilisation de Codex pour le moment.", error.VendorMessage);
    }

    [Fact]
    public async Task RetriedErrorsAreIgnoredAndTheFinalOneIsSaid()
    {
        var server = AnsweringServer(ChatGptAccount, [], status: "failed", errorNotification: new JsonObject
        {
            ["error"] = new JsonObject { ["message"] = "unauthorized", ["codexErrorInfo"] = "unauthorized" },
            ["willRetry"] = false, ["threadId"] = ThreadId, ["turnId"] = TurnId,
        });
        var error = await Assert.ThrowsAsync<AnswerProviderException>(() => Provider(server).AnswerAsync(Question(), _ => { }));
        Assert.Equal(CodexAppServerAnswerProvider.SignedOutSentence, error.VendorMessage);
        Assert.Null(CodexTurn.ErrorSentence(null));
    }

    [Fact]
    public async Task CancellingInterruptsTheTurn()
    {
        var server = AnsweringServer(ChatGptAccount, []);
        // The turn never completes: drop the completion from the script.
        var answering = server.Script;
        server.Script = request => answering(request).Where(message => message["method"]?.GetValue<string>() != "turn/completed");
        using var cancellation = new CancellationTokenSource();
        var answer = Provider(server).AnswerAsync(Question(), _ => { }, cancellation.Token);
        for (var attempt = 0; attempt < 200 && !server.Methods.Contains("turn/start"); attempt++) await Task.Delay(10);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => answer);
        Assert.Contains("turn/interrupt", server.Methods);
    }

    [Fact]
    public async Task ACodexWithoutAppServerFallsBackToExecOnThePlan()
    {
        var sessions = new CodexAppServerSessions(_ => throw new CodexAppServerException("unknown command app-server"), "0.15.0");
        var legacy = new FakeAnswerProvider(["Rouge."], []);
        var provider = new CodexAppServerAnswerProvider(sessions, legacyProvider: _ => Task.FromResult<IAnswerProvider?>(legacy));
        var result = await provider.AnswerAsync(Question(), _ => { });
        Assert.Equal("Rouge.", result.Text);
        Assert.Single(legacy.Requests);
    }

    [Fact]
    public void LoginStatusTellsThePlanFromAnApiKey()
    {
        static PlanCliProcessOutput Status(string text, int exit = 0) => new(exit, [], System.Text.Encoding.UTF8.GetBytes(text), false);
        Assert.Equal(CodexSignIn.ChatGpt, PlanCLIs.CodexSignInFromStatus(Status("Logged in using ChatGPT")));
        Assert.Equal(CodexSignIn.ApiKey, PlanCLIs.CodexSignInFromStatus(Status("Logged in using an API key - sk-proj-***")));
        Assert.Equal(CodexSignIn.SignedOut, PlanCLIs.CodexSignInFromStatus(Status("Not logged in", 1)));
    }

    [Fact]
    public void TheServerRunsWithTheAgentsToolsSwitchedOff()
    {
        var arguments = CodexAppServerProcess.Arguments();
        Assert.Equal("app-server", arguments[0]);
        foreach (var feature in CodexAnswerProvider.DisabledFeatures)
        {
            Assert.Contains(feature, arguments);
        }
        Assert.DoesNotContain("--listen", arguments);
    }
}
