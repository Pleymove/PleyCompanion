// The « Tester » button (0.15 Fournisseurs IA): what a test says about text, vision, streaming and tools, its kept
// result and fingerprint. Simulated: a fake ask stands in for the source, no network, no key.

using OpenClicky.Core.Answers;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Tests.Answers;

public sealed class ProviderConnectionTestTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"pley-provider-checks-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private static readonly DateTimeOffset Noon = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static ProviderConnectionTest.Ask Fake(Func<AnswerRequest, Action<string>, AnswerResult> answer, List<AnswerRequest>? asked = null) =>
        (request, onChunk, _) =>
        {
            asked?.Add(request);
            return Task.FromResult(answer(request, onChunk));
        };

    [Fact]
    public async Task ASourceThatDoesEverythingIsShownAsSuch()
    {
        var asked = new List<AnswerRequest>();
        var check = await ProviderConnectionTest.RunAsync(AnswerSource.Mistral, "mistral-medium-latest", "abc", Fake((request, onChunk) =>
        {
            if (request.Tools.Count > 0) return new AnswerResult("", [new ClaudeToolCall("t1", ProviderConnectionTest.ToolName, new Dictionary<string, string> { ["couleur"] = "rouge" })]);
            onChunk("rouge, un,");
            onChunk(" deux, trois");
            return new AnswerResult("rouge, un, deux, trois", []);
        }, asked), now: () => Noon);
        Assert.True(check.Works);
        Assert.True(check.Vision);
        Assert.True(check.Streaming);
        Assert.True(check.Tools);
        Assert.Equal("mistral", check.SourceId);
        Assert.Equal("mistral-medium-latest", check.Model);
        Assert.Equal("abc", check.Fingerprint);
        Assert.Equal(Noon, check.CheckedAt);
        Assert.Equal("Texte ✓ · Vision ✓ · Streaming ✓ · Outils ✓", check.CapabilitiesLine);
        Assert.StartsWith("Fonctionne : réponse en ", check.Message, StringComparison.Ordinal);
        // Two questions, each with the red square; only the second offers the tool.
        Assert.Equal(2, asked.Count);
        Assert.All(asked, request => Assert.Equal("image/png", Assert.Single(request.Images).MediaType));
        Assert.Empty(asked[0].Tools);
        Assert.Equal(ProviderConnectionTest.ToolName, Assert.Single(asked[1].Tools).Name);
    }

    [Fact]
    public async Task ALocalModelThatIsBlindAndDoesNotStreamIsSaidPlainly()
    {
        var check = await ProviderConnectionTest.RunAsync(AnswerSource.Ollama, "llama3", "f", Fake((request, onChunk) =>
        {
            onChunk("je ne vois pas d’image");
            return new AnswerResult("je ne vois pas d’image", []);
        }));
        Assert.True(check.Works);
        Assert.False(check.Vision);
        Assert.False(check.Streaming);
        Assert.False(check.Tools);
        Assert.Contains("ne semble pas voir les images", check.Message, StringComparison.Ordinal);
        Assert.Contains("actions rapides", check.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEnglishAnswerStillCountsForVision()
    {
        var check = await ProviderConnectionTest.RunAsync(AnswerSource.Groq, null, null, Fake((request, onChunk) => new AnswerResult("Red.", [])));
        Assert.True(check.Vision);
    }

    [Fact]
    public async Task ARefusalIsAFailureWithTheVendorsReasonAndNothingElseIsTried()
    {
        var asked = new List<AnswerRequest>();
        var check = await ProviderConnectionTest.RunAsync(AnswerSource.OpenAI, "gpt-4.1", "f",
            Fake((_, _) => throw new AnswerProviderException(AnswerSource.OpenAI, 401, "incorrect API key provided"), asked));
        Assert.False(check.Works);
        Assert.Null(check.Vision);
        Assert.Null(check.Streaming);
        Assert.Null(check.Tools);
        Assert.Equal("Incorrect API key provided", check.Message);
        Assert.Single(asked);
        Assert.Equal("Texte ✗ · Vision ? · Streaming ? · Outils ?", check.CapabilitiesLine);
    }

    [Fact]
    public async Task AnEmptyAnswerIsNotAWorkingConnection()
    {
        var check = await ProviderConnectionTest.RunAsync(AnswerSource.Xai, null, null, Fake((_, _) => new AnswerResult("  ", [])));
        Assert.False(check.Works);
        Assert.Equal("Il a répondu sans aucun texte.", check.Message);
    }

    [Fact]
    public async Task CancellingStopsTheTest()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProviderConnectionTest.RunAsync(AnswerSource.Gemini, null, null,
            (_, _, token) => { token.ThrowIfCancellationRequested(); return Task.FromResult(new AnswerResult("rouge", [])); }, cancellation.Token));
    }

    [Fact]
    public void TheFingerprintChangesWithTheKeyAndNeverContainsIt()
    {
        var first = ProviderConnectionTest.Fingerprint(AnswerSource.Mistral, new ProviderCredentials(null, null, null, mistralKey: "sk-secret-1"));
        var second = ProviderConnectionTest.Fingerprint(AnswerSource.Mistral, new ProviderCredentials(null, null, null, mistralKey: "sk-secret-2"));
        Assert.NotNull(first);
        Assert.Equal(12, first!.Length);
        Assert.NotEqual(first, second);
        Assert.DoesNotContain("secret", first, StringComparison.Ordinal);
        Assert.Null(ProviderConnectionTest.Fingerprint(AnswerSource.Mistral, new ProviderCredentials(null, null, null)));
        var ollama = new ProviderCredentials(null, null, null, ollamaUrl: "http://localhost:11434");
        Assert.NotNull(ProviderConnectionTest.Fingerprint(AnswerSource.Ollama, ollama));
        Assert.NotEqual(ProviderConnectionTest.Fingerprint(AnswerSource.Ollama, ollama),
                        ProviderConnectionTest.Fingerprint(AnswerSource.Ollama, new ProviderCredentials(null, null, null, ollamaUrl: "http://192.168.1.2:11434")));
    }

    [Fact]
    public void AKeptResultOnlyCountsForTheKeyItTested()
    {
        var store = new ProviderCheckStore(Path.Combine(folder, "provider-checks.json"));
        Assert.Empty(store.All());
        store.Save(new ProviderCheck { SourceId = "mistral", Works = true, Fingerprint = "aaa", CheckedAt = Noon, Message = "ok" });
        store.Save(new ProviderCheck { SourceId = "groq", Works = false, Fingerprint = "bbb", CheckedAt = Noon, Message = "non" });
        // A newer test of the same source replaces the older one.
        store.Save(new ProviderCheck { SourceId = "mistral", Works = false, Fingerprint = "aaa", CheckedAt = Noon.AddHours(1), Message = "plus tard" });
        Assert.Equal(2, store.All().Count);
        Assert.Equal("plus tard", store.Current(AnswerSource.Mistral, "aaa")!.Message);
        // A changed key: the old result no longer applies.
        Assert.Null(store.Current(AnswerSource.Mistral, "zzz"));
        Assert.Null(store.Current(AnswerSource.Mistral, null));
        store.Forget(AnswerSource.Mistral);
        Assert.Null(store.Current(AnswerSource.Mistral, "aaa"));
        Assert.NotNull(store.Current(AnswerSource.Groq, "bbb"));
        // Nothing secret is written: only what the record holds.
        var text = File.ReadAllText(store.FilePath);
        Assert.DoesNotContain("key", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnUnreadableFileStartsAfresh()
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "provider-checks.json");
        File.WriteAllText(path, "{ pas du json");
        var store = new ProviderCheckStore(path);
        Assert.Empty(store.All());
        store.Save(new ProviderCheck { SourceId = "openAI", Works = true, Fingerprint = "f", CheckedAt = Noon });
        Assert.Single(store.All());
    }
}
