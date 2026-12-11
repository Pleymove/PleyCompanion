// Codex App Server: the interface OpenAI documents for putting Codex inside another product
// (https://learn.chatgpt.com/docs/app-server). `codex app-server` speaks JSON-RPC over stdio, one JSON object per line:
// the client sends `initialize` then `initialized`, then requests (`account/read`, `model/list`, `thread/start`,
// `turn/start`…) and receives responses, notifications (`item/agentMessage/delta`, `turn/completed`, `error`…) and the
// odd request of its own (approvals), which PleyCompanion always declines.
//
// Why it replaces `codex exec` for the ChatGPT plan (0.15, Fournisseurs IA):
//   - the real sign-in state: `account/read` says whether Codex is signed in with ChatGPT (and which plan) or with an
//     API key, which bills by use and so is never used as « votre abonnement »;
//   - the official sign-in: `account/login/start` returns OpenAI's own page to open in the browser; Codex receives and
//     keeps the tokens. PleyCompanion never sees, reads, stores or forwards a token or a cookie;
//   - the models the account can use (`model/list`), its usage limits (`account/rateLimits/read`), and a streamed
//     answer (`item/agentMessage/delta`) instead of one block at the end.
// Methods and shapes checked on 3 December 2026 against `codex app-server generate-json-schema` and a live run of
// codex-cli 0.173.0. An older Codex without app-server falls back to `codex exec` (CodexAnswerProvider).

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Answers;

/// <summary>One connection to an app server: lines out, lines in. A fake in tests, a `codex app-server` process in the app.</summary>
public interface ICodexAppServerConnection : IDisposable
{
    /// <summary>Starts reading. `onLine` gets each stdout line in order (on a background thread); `onClosed` once at the end.</summary>
    void Start(Action<string> onLine, Action<string?> onClosed);

    Task SendLineAsync(string line, CancellationToken cancellationToken);
}

/// <summary>A JSON-RPC error from the app server, or the server going away.</summary>
public sealed class CodexAppServerException(string message, int code = 0) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>How Codex is signed in, from `account/read`.</summary>
public enum CodexSignIn
{
    SignedOut,
    /// <summary>With a ChatGPT account: the person's plan pays.</summary>
    ChatGpt,
    /// <summary>With an OpenAI API key: billed by use, never used as the plan.</summary>
    ApiKey,
    /// <summary>Another provider configured in Codex (Bedrock, Vertex…): not the ChatGPT plan either.</summary>
    Other,
}

public sealed record CodexAccount(CodexSignIn SignIn, string? PlanType)
{
    /// <summary>« Plus », « Pro »…: the plan name as ChatGPT writes it, or null.</summary>
    public string? PlanName => PlanType switch
    {
        null or "unknown" => null,
        "plus" => "Plus",
        "pro" => "Pro",
        "go" => "Go",
        "free" => "Free",
        "team" => "Team",
        "business" => "Business",
        "enterprise" => "Enterprise",
        "edu" => "Edu",
        { } other => other,
    };
}

public sealed record CodexModel(string Id, string DisplayName, bool SeesImages, bool IsDefault);

/// <summary>The plan's usage window from `account/rateLimits/read`: how much is used and when it resets.</summary>
public sealed record CodexUsage(int UsedPercent, DateTimeOffset? ResetsAt, bool LimitReached);

public sealed record CodexLogin(string LoginId, string AuthUrl);

/// <summary>JSON-RPC over one connection: requests with ids, notifications, and the server's own requests declined.</summary>
public sealed class CodexAppServerClient : IDisposable
{
    public const string ClientName = "pleycompanion";
    public const string ClientTitle = "PleyCompanion";

    private readonly ICodexAppServerConnection connection;
    private readonly TimeSpan requestTimeout;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonNode?>> pending = new();
    private long nextId;
    private volatile bool closed;
    private string? closedReason;

    /// <summary>Each notification: method and params (on the reading thread).</summary>
    public event Action<string, JsonObject>? Notification;

    public CodexAppServerClient(ICodexAppServerConnection connection, TimeSpan? requestTimeout = null)
    {
        this.connection = connection;
        this.requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(20);
        connection.Start(HandleLine, OnClosed);
    }

    public bool IsClosed => closed;

    private void OnClosed(string? reason)
    {
        closed = true;
        closedReason = reason;
        foreach (var id in pending.Keys)
        {
            if (pending.TryRemove(id, out var waiter))
            {
                waiter.TrySetException(new CodexAppServerException(reason is { Length: > 0 } ? $"Codex s’est arrêté : {reason}" : "Codex s’est arrêté."));
            }
        }
        Notification?.Invoke("pley/closed", new JsonObject { ["reason"] = reason });
    }

    private void HandleLine(string line)
    {
        if (JsonHelpers.TryParse(line) is not JsonObject message) return;
        var method = JsonHelpers.String(message["method"]);
        var hasId = message.TryGetPropertyValue("id", out var idNode) && idNode is not null;
        if (method is null && hasId)
        {
            if (!TryReadId(idNode, out var id) || !pending.TryRemove(id, out var waiter)) return;
            if (message["error"] is JsonObject error)
            {
                var code = error["code"] is JsonValue codeValue && codeValue.TryGetValue<int>(out var number) ? number : 0;
                waiter.TrySetException(new CodexAppServerException(JsonHelpers.String(error["message"]) ?? "erreur inconnue", code));
            }
            else
            {
                waiter.TrySetResult(message["result"]?.DeepClone());
            }
            return;
        }
        if (method is null) return;
        if (hasId)
        {
            // The server asks something (an approval, a question for the person, a tool call): PleyCompanion never
            // lets Codex act on the PC, so the answer is always no.
            _ = ReplyToServerRequestAsync(idNode!.DeepClone(), method);
            return;
        }
        Notification?.Invoke(method, message["params"] as JsonObject ?? new JsonObject());
    }

    /// <summary>The refusal sent for a server request: a decline where the protocol has one, else an error.</summary>
    public static JsonObject ServerRequestReply(JsonNode id, string method) => method switch
    {
        "item/commandExecution/requestApproval" or "item/fileChange/requestApproval" =>
            new JsonObject { ["id"] = id, ["result"] = new JsonObject { ["decision"] = "decline" } },
        "execCommandApproval" or "applyPatchApproval" =>
            new JsonObject { ["id"] = id, ["result"] = new JsonObject { ["decision"] = "abort" } },
        _ => new JsonObject { ["id"] = id, ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "PleyCompanion ne l’autorise pas." } },
    };

    private async Task ReplyToServerRequestAsync(JsonNode id, string method)
    {
        AppLog.Write($"codex: declined server request {method}");
        try { await connection.SendLineAsync(ServerRequestReply(id, method).ToJsonString(), CancellationToken.None).ConfigureAwait(false); }
        catch (Exception) { /* the server went away */ }
    }

    private static bool TryReadId(JsonNode? node, out long id)
    {
        id = 0;
        return node is JsonValue value && (value.TryGetValue(out id) || (value.TryGetValue<string>(out var text) && long.TryParse(text, out id)));
    }

    public async Task<JsonNode?> RequestAsync(string method, JsonNode? parameters, CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        if (closed) throw new CodexAppServerException(closedReason is { Length: > 0 } ? $"Codex s’est arrêté : {closedReason}" : "Codex s’est arrêté.");
        var id = Interlocked.Increment(ref nextId);
        var waiter = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = waiter;
        var request = new JsonObject { ["id"] = id, ["method"] = method };
        if (parameters is not null) request["params"] = parameters;
        try
        {
            await connection.SendLineAsync(request.ToJsonString(), cancellationToken).ConfigureAwait(false);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout ?? requestTimeout);
            using var registration = limit.Token.Register(() => waiter.TrySetCanceled(limit.Token));
            try
            {
                return await waiter.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new CodexAppServerException($"Codex n’a pas répondu à temps ({method}).");
            }
        }
        finally
        {
            pending.TryRemove(id, out _);
        }
    }

    public Task NotifyAsync(string method, CancellationToken cancellationToken) =>
        connection.SendLineAsync(new JsonObject { ["method"] = method }.ToJsonString(), cancellationToken);

    /// <summary>`initialize` then `initialized`: required once before anything else.</summary>
    public async Task InitializeAsync(string appVersion, CancellationToken cancellationToken)
    {
        await RequestAsync("initialize", new JsonObject
        {
            ["clientInfo"] = new JsonObject { ["name"] = ClientName, ["title"] = ClientTitle, ["version"] = appVersion },
        }, cancellationToken).ConfigureAwait(false);
        await NotifyAsync("initialized", cancellationToken).ConfigureAwait(false);
    }

    public async Task<CodexAccount> ReadAccountAsync(CancellationToken cancellationToken) =>
        ParseAccount(await RequestAsync("account/read", new JsonObject { ["refreshToken"] = false }, cancellationToken).ConfigureAwait(false));

    public static CodexAccount ParseAccount(JsonNode? result)
    {
        if (result?["account"] is not JsonObject account) return new CodexAccount(CodexSignIn.SignedOut, null);
        return JsonHelpers.String(account["type"]) switch
        {
            "chatgpt" => new CodexAccount(CodexSignIn.ChatGpt, JsonHelpers.String(account["planType"])),
            "apiKey" => new CodexAccount(CodexSignIn.ApiKey, null),
            _ => new CodexAccount(CodexSignIn.Other, null),
        };
    }

    /// <summary>Starts OpenAI's own ChatGPT sign-in: the page to open in the browser. Codex receives and keeps the tokens.</summary>
    public async Task<CodexLogin> StartChatGptLoginAsync(CancellationToken cancellationToken)
    {
        var result = await RequestAsync("account/login/start", new JsonObject { ["type"] = "chatgpt" }, cancellationToken).ConfigureAwait(false);
        var loginId = JsonHelpers.String(result?["loginId"]);
        var authUrl = JsonHelpers.String(result?["authUrl"]);
        if (loginId is null || authUrl is null || !IsOpenAISignInUrl(authUrl))
        {
            throw new CodexAppServerException("Codex n’a pas proposé de page de connexion ChatGPT.");
        }
        return new CodexLogin(loginId, authUrl);
    }

    /// <summary>Only OpenAI's own https sign-in page is ever opened in the browser.</summary>
    public static bool IsOpenAISignInUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.Scheme == Uri.UriSchemeHttps
        && (parsed.Host.Equals("auth.openai.com", StringComparison.OrdinalIgnoreCase) || parsed.Host.EndsWith(".openai.com", StringComparison.OrdinalIgnoreCase)
            || parsed.Host.Equals("chatgpt.com", StringComparison.OrdinalIgnoreCase));

    public Task CancelLoginAsync(string loginId, CancellationToken cancellationToken) =>
        RequestAsync("account/login/cancel", new JsonObject { ["loginId"] = loginId }, cancellationToken);

    public async Task<IReadOnlyList<CodexModel>> ListModelsAsync(CancellationToken cancellationToken) =>
        ParseModels(await RequestAsync("model/list", new JsonObject(), cancellationToken).ConfigureAwait(false));

    public static IReadOnlyList<CodexModel> ParseModels(JsonNode? result)
    {
        if (result?["data"] is not JsonArray data) return [];
        var models = new List<CodexModel>();
        foreach (var entry in data.OfType<JsonObject>())
        {
            if (JsonHelpers.Bool(entry["hidden"]) == true) continue;
            var id = JsonHelpers.String(entry["model"]) ?? JsonHelpers.String(entry["id"]);
            if (id is null) continue;
            var seesImages = entry["inputModalities"] is JsonArray modalities && modalities.Any(modality => JsonHelpers.String(modality) == "image");
            models.Add(new CodexModel(id, JsonHelpers.String(entry["displayName"]) ?? id, seesImages, JsonHelpers.Bool(entry["isDefault"]) == true));
        }
        return models;
    }

    public async Task<CodexUsage?> ReadUsageAsync(CancellationToken cancellationToken) =>
        ParseUsage(await RequestAsync("account/rateLimits/read", null, cancellationToken).ConfigureAwait(false));

    public static CodexUsage? ParseUsage(JsonNode? result)
    {
        if (result?["rateLimits"] is not JsonObject snapshot) return null;
        var windows = new[] { snapshot["primary"], snapshot["secondary"] }.OfType<JsonObject>().ToList();
        if (windows.Count == 0) return null;
        // The fuller window is the one that will stop the person first.
        var fullest = windows.MaxBy(window => window["usedPercent"] is JsonValue value && value.TryGetValue<int>(out var percent) ? percent : 0)!;
        var used = fullest["usedPercent"] is JsonValue usedValue && usedValue.TryGetValue<int>(out var usedPercent) ? usedPercent : 0;
        DateTimeOffset? resetsAt = fullest["resetsAt"] is JsonValue resetValue && resetValue.TryGetValue<long>(out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
        var reached = JsonHelpers.String(snapshot["rateLimitReachedType"]) is { Length: > 0 } || used >= 100;
        return new CodexUsage(Math.Clamp(used, 0, 100), resetsAt, reached);
    }

    public void Dispose()
    {
        closed = true;
        connection.Dispose();
    }
}

/// <summary>`codex app-server` as a child process, stdio, with the same environment as the other plan runs.</summary>
public sealed class CodexAppServerProcess(string executablePath, IReadOnlyDictionary<string, string> environment, string workingDirectory) : ICodexAppServerConnection
{
    /// <summary>Same as `codex exec`: nothing that would let the agent act on the PC, and analytics off (the default).</summary>
    public static IReadOnlyList<string> Arguments()
    {
        var arguments = new List<string> { "app-server" };
        foreach (var feature in CodexAnswerProvider.DisabledFeatures) arguments.AddRange(["--disable", feature]);
        return arguments;
    }

    private readonly object gate = new();
    private Process? process;
    private readonly StringBuilder lastError = new();

    public void Start(Action<string> onLine, Action<string?> onClosed)
    {
        var launch = PlanCliLaunch.Resolve(executablePath, Arguments(), environment);
        var startInfo = new ProcessStartInfo
        {
            FileName = launch.FileName,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        if (launch.RawArguments is { } rawArguments) startInfo.Arguments = rawArguments;
        else foreach (var argument in launch.ArgumentList) startInfo.ArgumentList.Add(argument);
        startInfo.Environment.Clear();
        foreach (var (name, value) in environment) startInfo.Environment[name] = value;
        var started = new Process { StartInfo = startInfo };
        try
        {
            started.Start();
        }
        catch (Win32Exception error)
        {
            started.Dispose();
            throw new CodexAppServerException($"Impossible de lancer Codex depuis {executablePath} : {error.Message}");
        }
        lock (gate) process = started;
        started.StandardInput.AutoFlush = true;
        // One JSON object per line, "\n" whatever the platform.
        started.StandardInput.NewLine = "\n";
        _ = Task.Run(async () =>
        {
            try
            {
                while (await started.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    lock (lastError) { lastError.Clear(); lastError.Append(line); }
                }
            }
            catch (Exception) { }
        });
        _ = Task.Run(async () =>
        {
            try
            {
                while (await started.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    if (line.Length > 0) onLine(line);
                }
            }
            catch (Exception) { }
            string? reason;
            lock (lastError) reason = lastError.Length > 0 ? lastError.ToString() : null;
            onClosed(reason);
        });
    }

    public async Task SendLineAsync(string line, CancellationToken cancellationToken)
    {
        Process? current;
        lock (gate) current = process;
        if (current is null) throw new CodexAppServerException("Codex n’est pas démarré.");
        try
        {
            await current.StandardInput.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
        {
            throw new CodexAppServerException("Codex s’est arrêté.");
        }
    }

    public void Dispose()
    {
        Process? current;
        lock (gate)
        {
            current = process;
            process = null;
        }
        if (current is null) return;
        try { current.StandardInput.Close(); } catch (Exception) { }
        try
        {
            if (!current.WaitForExit(1500)) current.Kill(entireProcessTree: true);
        }
        catch (Exception) { }
        current.Dispose();
    }
}

/// <summary>Opens app-server sessions: `connect` builds the connection, the client is initialized before it is handed out.</summary>
public sealed class CodexAppServerSessions(Func<string, ICodexAppServerConnection> connect, string appVersion)
{
    /// <summary>The live sessions on `codex app-server` at `executablePath`, from a scratch folder.</summary>
    public static CodexAppServerSessions ForExecutable(string executablePath, string appVersion) =>
        new(workingDirectory => new CodexAppServerProcess(executablePath, PlanCLIs.ProcessEnvironment(executablePath), workingDirectory), appVersion);

    public async Task<CodexAppServerClient> OpenAsync(string workingDirectory, CancellationToken cancellationToken)
    {
        var client = new CodexAppServerClient(connect(workingDirectory));
        try
        {
            await client.InitializeAsync(appVersion, cancellationToken).ConfigureAwait(false);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}

/// <summary>
/// Answers on the person's ChatGPT plan through Codex App Server: one ephemeral thread per question, read-only sandbox,
/// never asking for approval, with Codex's tools switched off, so the only thing it can do is answer. The text streams
/// as it arrives. Refuses to answer when Codex is signed in with an API key (that would bill by use, not the plan).
/// </summary>
public sealed class CodexAppServerAnswerProvider(
    CodexAppServerSessions sessions,
    string? model = null,
    double timeoutSeconds = 120,
    Func<CancellationToken, Task<IAnswerProvider?>>? legacyProvider = null) : IAnswerProvider
{
    public string? Model { get; } = model;

    public const string SignedOutSentence = "Codex n’est pas connecté à ChatGPT. Ouvrez la page Fournisseurs IA et choisissez « Se connecter avec ChatGPT ».";
    public const string ApiKeySentence = "Codex est connecté avec une clé API OpenAI, facturée à l’usage, et non avec votre abonnement ChatGPT. Reconnectez-le avec ChatGPT dans la page Fournisseurs IA.";

    public async Task<AnswerResult> AnswerAsync(AnswerRequest request, Action<string> onTextChunk, CancellationToken cancellationToken = default)
    {
        string scratchWorkingDirectory;
        try { scratchWorkingDirectory = PlanCLIs.MakeScratchWorkingDirectory(); }
        catch (Exception) { throw new AnswerProviderException(AnswerSource.CodexPlan, 0, "Impossible de créer un dossier de travail temporaire pour Codex."); }
        try
        {
            IReadOnlyList<string> imageFilePaths;
            try { imageFilePaths = CodexAnswerProvider.WriteImageFiles(request.Images, scratchWorkingDirectory); }
            catch (Exception) { throw new AnswerProviderException(AnswerSource.CodexPlan, 0, "Impossible d’enregistrer la capture d’écran pour Codex."); }

            CodexAppServerClient client;
            try
            {
                client = await sessions.OpenAsync(scratchWorkingDirectory, cancellationToken).ConfigureAwait(false);
            }
            catch (CodexAppServerException error) when (legacyProvider is not null)
            {
                // A Codex too old for app-server: `codex exec`, still on the plan (the legacy provider checks the sign-in).
                AppLog.Write($"codex: app-server unavailable ({error.Message}); using codex exec");
                var legacy = await legacyProvider(cancellationToken).ConfigureAwait(false)
                    ?? throw new AnswerProviderException(AnswerSource.CodexPlan, 0, CodexAnswerProvider.HumanSentence(error.Message));
                return await legacy.AnswerAsync(request, onTextChunk, cancellationToken).ConfigureAwait(false);
            }
            using var openSession = client;
            var account = await client.ReadAccountAsync(cancellationToken).ConfigureAwait(false);
            switch (account.SignIn)
            {
                case CodexSignIn.SignedOut: throw new AnswerProviderException(AnswerSource.CodexPlan, 401, SignedOutSentence);
                case CodexSignIn.ApiKey or CodexSignIn.Other: throw new AnswerProviderException(AnswerSource.CodexPlan, 0, ApiKeySentence);
            }

            var turn = new CodexTurn(request.Tools.Count == 0 ? null : new PlanActionLineFilter(), onTextChunk);
            client.Notification += turn.Handle;
            var threadResult = await client.RequestAsync("thread/start",
                ThreadStartParameters(Model, PlanToolProtocol.SystemPrompt(request.SystemPrompt, request.Tools), scratchWorkingDirectory),
                cancellationToken).ConfigureAwait(false);
            var threadId = JsonHelpers.String(threadResult?["thread"]?["id"])
                ?? throw new AnswerProviderException(AnswerSource.CodexPlan, 0, "Codex n’a pas ouvert de conversation.");
            turn.ThreadId = threadId;
            var turnResult = await client.RequestAsync("turn/start", TurnStartParameters(threadId, request, imageFilePaths), cancellationToken).ConfigureAwait(false);
            turn.TurnId = JsonHelpers.String(turnResult?["turn"]?["id"]);

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            try
            {
                await turn.Completion.WaitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Stop the turn cleanly before the process goes; then say why.
                if (turn.TurnId is { } turnId)
                {
                    try
                    {
                        await client.RequestAsync("turn/interrupt", new JsonObject { ["threadId"] = threadId, ["turnId"] = turnId },
                                                  CancellationToken.None, TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                    }
                    catch (Exception) { }
                }
                cancellationToken.ThrowIfCancellationRequested();
                throw new AnswerProviderException(AnswerSource.CodexPlan, 0, $"Codex a mis plus de {(int)timeoutSeconds} secondes à répondre.");
            }
            var answerText = turn.Finish();
            if (request.Tools.Count == 0) return new AnswerResult(answerText, []);
            var (spokenText, toolCalls) = PlanToolProtocol.Parse(answerText, request.Tools.Select(tool => tool.Name).ToHashSet());
            return new AnswerResult(spokenText, toolCalls);
        }
        catch (CodexAppServerException error)
        {
            throw new AnswerProviderException(AnswerSource.CodexPlan, 0, CodexAnswerProvider.HumanSentence(error.Message));
        }
        finally
        {
            PlanCLIs.RemoveScratchWorkingDirectory(scratchWorkingDirectory);
        }
    }

    /// <summary>An ephemeral, read-only thread that never asks for approval and cannot search the web.</summary>
    public static JsonObject ThreadStartParameters(string? model, string developerInstructions, string workingDirectory)
    {
        var parameters = new JsonObject
        {
            ["ephemeral"] = true,
            ["cwd"] = workingDirectory,
            ["sandbox"] = "read-only",
            ["approvalPolicy"] = "never",
            ["config"] = new JsonObject { ["web_search"] = "disabled" },
        };
        if (developerInstructions.Trim().Length > 0) parameters["developerInstructions"] = developerInstructions;
        if (model?.Trim() is { Length: > 0 } trimmedModel) parameters["model"] = trimmedModel;
        return parameters;
    }

    /// <summary>The question as text (earlier turns, image labels, question) and each screenshot as a local image.</summary>
    public static JsonObject TurnStartParameters(string threadId, AnswerRequest request, IReadOnlyList<string> imageFilePaths)
    {
        var input = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = CodexAnswerProvider.PromptText(request) } };
        foreach (var path in imageFilePaths) input.Add(new JsonObject { ["type"] = "localImage", ["path"] = path });
        return new JsonObject { ["threadId"] = threadId, ["input"] = input, ["effort"] = "low" };
    }
}

/// <summary>One turn's events: the streamed text, how it ended, and the last error Codex reported.</summary>
public sealed class CodexTurn(PlanActionLineFilter? actionLineFilter, Action<string> onTextChunk)
{
    private readonly object gate = new();
    private readonly StringBuilder text = new();
    private readonly TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? failure;
    private string? completedText;

    public string? ThreadId { get; set; }
    public string? TurnId { get; set; }
    public Task Completion => completion.Task;

    public void Handle(string method, JsonObject parameters)
    {
        if (method == "pley/closed")
        {
            lock (gate) failure ??= JsonHelpers.String(parameters["reason"]) is { Length: > 0 } reason ? $"Codex s’est arrêté : {reason}" : "Codex s’est arrêté.";
            completion.TrySetResult(false);
            return;
        }
        if (ThreadId is { } threadId && JsonHelpers.String(parameters["threadId"]) is { } eventThread && eventThread != threadId) return;
        switch (method)
        {
            case "item/agentMessage/delta":
                if (JsonHelpers.String(parameters["delta"]) is not { Length: > 0 } delta) return;
                lock (gate) text.Append(delta);
                if (actionLineFilter is null) onTextChunk(delta);
                else if (actionLineFilter.Consume(delta) is { Length: > 0 } safeText) onTextChunk(safeText);
                return;
            case "item/completed":
                if (parameters["item"] is JsonObject item && JsonHelpers.String(item["type"]) == "agentMessage"
                    && JsonHelpers.String(item["text"]) is { Length: > 0 } finalText)
                {
                    lock (gate) completedText = finalText;
                }
                return;
            case "error":
                if (JsonHelpers.Bool(parameters["willRetry"]) == true) return;
                lock (gate) failure = ErrorSentence(parameters["error"] as JsonObject);
                return;
            case "turn/completed":
                if (parameters["turn"] is JsonObject turn)
                {
                    var status = JsonHelpers.String(turn["status"]);
                    if (status is "failed" or "interrupted")
                    {
                        lock (gate) failure ??= ErrorSentence(turn["error"] as JsonObject) ?? (status == "interrupted" ? "Codex a été interrompu." : "Codex n’a pas pu répondre.");
                    }
                }
                completion.TrySetResult(true);
                return;
        }
    }

    /// <summary>The answer once the turn ended, or an AnswerProviderException with a sentence to say.</summary>
    public string Finish()
    {
        string? held = actionLineFilter?.Finish();
        if (held is { Length: > 0 }) onTextChunk(held);
        lock (gate)
        {
            if (failure is not null) throw new AnswerProviderException(AnswerSource.CodexPlan, 0, failure);
            var answer = (text.Length > 0 ? text.ToString() : completedText ?? "").Trim();
            if (answer.Length == 0) throw new AnswerProviderException(AnswerSource.CodexPlan, 0, "Codex s’est terminé sans réponse.");
            return answer;
        }
    }

    /// <summary>A French sentence for Codex's error (its `codexErrorInfo` says which kind).</summary>
    public static string? ErrorSentence(JsonObject? error)
    {
        if (error is null) return null;
        var message = JsonHelpers.String(error["message"]) ?? "";
        var kind = error["codexErrorInfo"] is JsonValue kindValue && kindValue.TryGetValue<string>(out var kindText) ? kindText : null;
        return kind switch
        {
            "usageLimitExceeded" => "Votre abonnement ChatGPT a atteint sa limite d’utilisation de Codex pour le moment.",
            "rateLimitExceeded" => "Codex reçoit trop de demandes. Réessayez dans un instant.",
            "unauthorized" => CodexAppServerAnswerProvider.SignedOutSentence,
            "modelNotFound" => "Ce modèle n’est pas disponible pour votre compte ChatGPT. Choisissez-en un autre dans la page Fournisseurs IA.",
            "serverOverloaded" or "internalServerError" => "Codex est surchargé. Réessayez dans un instant.",
            "contextWindowExceeded" => "La question est trop longue pour ce modèle.",
            _ => CodexAnswerProvider.HumanSentence(message),
        };
    }
}
