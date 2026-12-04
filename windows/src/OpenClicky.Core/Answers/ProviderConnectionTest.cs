// The « Tester » button of the « Fournisseurs IA » page: a real check of one source, through the same path a question
// takes (ClaudeAPI and the source's provider), never the router's pick and never the backup. Two small questions:
//   1. a red square: « what colour, then count to twelve in words »: text, vision (it says rouge/red) and streaming
//      (the answer arrives in several pieces);
//   2. the same square with one tool offered (noter_couleur): whether it calls it (tools; a plan does it through
//      [ACTION: …] lines, PlanToolProtocol).
// The result is dated and kept (ProviderCheckStore), with a fingerprint of the key or address so a changed key is no
// longer shown as checked. A key or a model being there is never reported as « works »: only an answer is.
//
// Tests in OpenClicky.Core.Tests are simulated (a fake ask); a real test needs the person's own key or account and is
// only run when they press the button.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Answers;

/// <summary>What one real test found. Null capability: not tested (the first question failed).</summary>
public sealed record ProviderCheck
{
    [JsonPropertyName("source")] public string SourceId { get; init; } = "";
    [JsonPropertyName("model")] public string? Model { get; init; }
    [JsonPropertyName("checkedAt")] public DateTimeOffset CheckedAt { get; init; }
    /// <summary>It answered the first question.</summary>
    [JsonPropertyName("works")] public bool Works { get; init; }
    [JsonPropertyName("message")] public string Message { get; init; } = "";
    [JsonPropertyName("vision")] public bool? Vision { get; init; }
    [JsonPropertyName("streaming")] public bool? Streaming { get; init; }
    [JsonPropertyName("tools")] public bool? Tools { get; init; }
    [JsonPropertyName("seconds")] public double? Seconds { get; init; }
    /// <summary>A short SHA-256 of the key or address tested (never the key itself), to tell a changed key.</summary>
    [JsonPropertyName("fingerprint")] public string? Fingerprint { get; init; }

    /// <summary>« Texte ✓ · Vision ✓ · Streaming ✗ · Outils ✓ ».</summary>
    public string CapabilitiesLine
    {
        get
        {
            static string Mark(bool? value) => value switch { true => "✓", false => "✗", _ => "?" };
            return $"Texte {Mark(Works)} · Vision {Mark(Vision)} · Streaming {Mark(Streaming)} · Outils {Mark(Tools)}";
        }
    }
}

public static class ProviderConnectionTest
{
    /// <summary>Asks one question of the source under test; `onChunk` is called for each piece of text as it arrives.</summary>
    public delegate Task<AnswerResult> Ask(AnswerRequest request, Action<string> onChunk, CancellationToken cancellationToken);

    public const string ToolName = "noter_couleur";
    public const string SystemPrompt = "Tu es un test de connexion. Réponds en français, en minuscules, sans mise en forme.";
    public const string ColourPrompt = "De quelle couleur est ce carré ? Donne la couleur en un mot, puis écris les nombres de un à douze en toutes lettres, séparés par des virgules.";
    public const string ToolPrompt = "Appelle l’outil noter_couleur avec la couleur de ce carré. N’écris rien d’autre.";

    public static AnswerRequest.Tool ColourTool { get; } = new(ToolName, "Note la couleur du carré montré.",
        """{"type":"object","properties":{"couleur":{"type":"string","description":"La couleur, en un mot."}},"required":["couleur"]}""");

    private static AnswerRequest.Image Square() => new(AnswerSourceCheck.RedSquarePng(), "l’image à décrire", "image/png");

    /// <summary>Runs both questions and says what works. Cancelling stops it (the caller's exception).</summary>
    public static async Task<ProviderCheck> RunAsync(AnswerSource source, string? model, string? fingerprint, Ask ask,
                                                     CancellationToken cancellationToken = default, Func<DateTimeOffset>? now = null)
    {
        now ??= () => DateTimeOffset.Now;
        var stopwatch = Stopwatch.StartNew();
        var check = new ProviderCheck { SourceId = source.Id(), Model = model, Fingerprint = fingerprint, CheckedAt = now() };

        AnswerResult colour;
        var pieces = 0;
        try
        {
            colour = await ask(new AnswerRequest([Square()], SystemPrompt, [], ColourPrompt, [], 200),
                               _ => Interlocked.Increment(ref pieces), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            return check with { Works = false, Message = FailureSentence(error), CheckedAt = now() };
        }
        var seconds = Math.Round(stopwatch.Elapsed.TotalSeconds, 1);
        var text = colour.Text.Trim();
        if (text.Length == 0)
        {
            return check with { Works = false, Message = "Il a répondu sans aucun texte.", Seconds = seconds, CheckedAt = now() };
        }
        var lowered = text.ToLowerInvariant();
        var sees = lowered.Contains("rouge") || lowered.Contains("red");
        var streams = pieces >= 2;

        bool tools;
        string? toolsNote = null;
        try
        {
            var toolAnswer = await ask(new AnswerRequest([Square()], SystemPrompt, [], ToolPrompt, [ColourTool], 200),
                                       _ => { }, cancellationToken).ConfigureAwait(false);
            tools = toolAnswer.ToolCalls.Any(call => call.Name == ToolName);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            tools = false;
            toolsNote = FailureSentence(error);
        }

        var message = new StringBuilder($"Fonctionne : réponse en {seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',')} s.");
        if (!sees) message.Append(" Ce modèle ne semble pas voir les images : l’assistant ne pourra pas regarder l’écran avec lui.");
        if (!tools) message.Append(toolsNote is null ? " Il n’a pas utilisé l’outil proposé : les actions rapides risquent de ne pas marcher." : $" Outils : {toolsNote}");
        return check with
        {
            Works = true, Vision = sees, Streaming = streams, Tools = tools, Seconds = seconds, Message = message.ToString(), CheckedAt = now(),
        };
    }

    public static string FailureSentence(Exception error) => error switch
    {
        AnswerProviderException provider => Capitalized(provider.VendorMessage),
        ProviderRouteUnavailableException unavailable => unavailable.Sentence,
        BackendHttpException http when http.Status == 401 => "La clé a été refusée (401). Vérifiez-la ou créez-en une nouvelle.",
        BackendHttpException http when http.Status == 429 => "Limite d’utilisation ou crédit épuisé chez le fournisseur (429).",
        BackendHttpException http => $"Le fournisseur a répondu {http.Status}.",
        HttpRequestException => "Le fournisseur est injoignable. Vérifiez la connexion à Internet ou l’adresse du serveur.",
        TaskCanceledException => "Le fournisseur n’a pas répondu à temps.",
        _ => Capitalized(error.Message),
    };

    private static string Capitalized(string text) => text.Length == 0 ? "Échec du test." : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>
    /// The real path for `source`: ClaudeAPI with credentials that pick it and have no backup, so the test reaches that
    /// source and nothing else, exactly as a question would. Not counted as « who answered ».
    /// </summary>
    public static Ask ThroughClaudeAPI(AnswerSource source, ProviderCredentials credentials, string anthropicModel,
                                       IReadOnlyDictionary<string, string> modelOverrides)
    {
        var testedCredentials = credentials with { PreferredAnswerSource = source, FallbackAnswerSource = null };
        var api = new ClaudeAPI(() => $"{OpenClickyConfiguration.BackendBaseUrl}/chat", anthropicModel,
            currentCredentials: () => testedCredentials,
            makeAnswerProvider: (answering, answeringCredentials, cancellationToken) =>
                AnswerProviderFactory.MakeAsync(answering, answeringCredentials, modelOverrides, cancellationToken: cancellationToken),
            warmUpConnection: false, usage: new ProviderUsage());
        return async (request, onChunk, cancellationToken) =>
        {
            var tools = request.Tools.Select(tool => new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["input_schema"] = JsonNode.Parse(tool.InputSchemaJson),
            }).ToList();
            var answer = await api.AnalyzeImageStreamingAsync(
                request.Images.Select(image => (image.Data, image.Label)).ToList(), request.SystemPrompt, [], request.UserPrompt, tools,
                onChunk, cancellationToken, request.MaxTokens).ConfigureAwait(false);
            return new AnswerResult(answer.Text, answer.ToolCalls);
        };
    }

    /// <summary>A short, one-way fingerprint of what the test used: the key, or the address of a local server, or the plan.</summary>
    public static string? Fingerprint(AnswerSource source, ProviderCredentials credentials)
    {
        var material = source switch
        {
            AnswerSource.CodexPlan => "codex-plan",
            // Pley Local: what is installed is what was tested; another engine or model is « Non testé » again.
            AnswerSource.PleyLocal => credentials.PleyLocalReady ? $"pley-local|{LocalLlm.LocalLlmSettings.Current.Package}|{LocalLlm.LocalLlmSettings.Current.Model}" : null,
            _ when source.IsSelfHosted() => $"{credentials.SelfHostedUrl(source)}|{credentials.Key(source)}",
            _ => credentials.Key(source),
        };
        if (material is null) return null;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"pley-provider-check:{source.Id()}:{material}"));
        return Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
    }
}

/// <summary>
/// The last real test of each source, in %LOCALAPPDATA%\PleyCompanion\provider-checks.json: no key, no answer text,
/// only what worked, when, and the fingerprint of what was tested.
/// </summary>
public sealed class ProviderCheckStore(string filePath)
{
    public static ProviderCheckStore Live { get; } = new(Path.Combine(OpenClickyPaths.AppDataDirectory, "provider-checks.json"));

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object gate = new();

    public string FilePath { get; } = filePath;

    // Read once, then kept in memory: the page asks on every redraw, and only this store writes the file.
    private Dictionary<string, ProviderCheck>? cache;

    public IReadOnlyDictionary<string, ProviderCheck> All()
    {
        lock (gate)
        {
            cache ??= Load();
            return new Dictionary<string, ProviderCheck>(cache);
        }
    }

    private Dictionary<string, ProviderCheck> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            var checks = JsonSerializer.Deserialize<List<ProviderCheck>>(File.ReadAllText(FilePath), JsonOptions) ?? [];
            return checks.Where(check => check.SourceId.Length > 0).GroupBy(check => check.SourceId)
                .ToDictionary(group => group.Key, group => group.MaxBy(check => check.CheckedAt)!);
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            AppLog.Write($"providers: provider-checks.json unreadable ({error.GetType().Name}); starting afresh");
            return [];
        }
    }

    /// <summary>The last test of `source`, if it tested what is set up now (same fingerprint).</summary>
    public ProviderCheck? Current(AnswerSource source, string? fingerprint) =>
        All().TryGetValue(source.Id(), out var check) && fingerprint is not null && check.Fingerprint == fingerprint ? check : null;

    /// <summary>The last test of `source`, if it tested what is set up now: same fingerprint and same model (null: the
    /// source's own default). Another model may not see images or take tools, so it is « Non testé » again.</summary>
    public ProviderCheck? Current(AnswerSource source, string? fingerprint, string? model) =>
        Current(source, fingerprint) is { } check && SameModel(check.Model, model) ? check : null;

    private static bool SameModel(string? tested, string? current) =>
        string.Equals(string.IsNullOrWhiteSpace(tested) ? null : tested.Trim(), string.IsNullOrWhiteSpace(current) ? null : current.Trim(), StringComparison.Ordinal);

    public void Save(ProviderCheck check)
    {
        lock (gate)
        {
            cache ??= Load();
            cache[check.SourceId] = check;
            Write();
        }
    }

    public void Forget(AnswerSource source)
    {
        lock (gate)
        {
            cache ??= Load();
            if (!cache.Remove(source.Id())) return;
            Write();
        }
    }

    private void Write()
    {
        try
        {
            if (cache!.Count == 0)
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(cache.Values.OrderBy(check => check.SourceId).ToList(), JsonOptions));
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"providers: could not save provider-checks.json ({error.GetType().Name})");
        }
    }
}
