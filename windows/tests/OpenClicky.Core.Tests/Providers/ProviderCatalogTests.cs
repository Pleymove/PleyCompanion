// 0.15 Fournisseurs IA: what each source is (billing, availability), the Claude Code plan retired, the chosen backup
// asked only after the main source failed before saying anything, and « who really answered » recorded.
// Simulated: fake answer providers, no network, no key.

using OpenClicky.Core.Answers;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Tests.Answers;

namespace OpenClicky.Core.Tests.Providers;

public sealed class ProviderCatalogTests
{
    private readonly ProviderUsage usage = new();

    [Fact]
    public void EachOfferedSourceSaysHowItIsPaidFor()
    {
        Assert.Equal(ProviderBilling.Subscription, ProviderCatalog.Descriptor(AnswerSource.CodexPlan).Billing);
        Assert.Equal(ProviderBilling.Local, ProviderCatalog.Descriptor(AnswerSource.Ollama).Billing);
        Assert.Equal(ProviderBilling.Local, ProviderCatalog.Descriptor(AnswerSource.LMStudio).Billing);
        Assert.Equal(ProviderBilling.Local, ProviderCatalog.Descriptor(AnswerSource.PleyLocal).Billing);
        Assert.False(AnswerSource.PleyLocal.MayBillPerUse());
        Assert.Equal(ProviderBilling.SelfHosted, ProviderCatalog.Descriptor(AnswerSource.CustomOpenAI).Billing);
        foreach (var paid in new[] { AnswerSource.Anthropic, AnswerSource.OpenAI, AnswerSource.OpenRouter, AnswerSource.Gemini,
                                     AnswerSource.Mistral, AnswerSource.Groq, AnswerSource.Xai })
        {
            Assert.Equal(ProviderBilling.PayPerUse, ProviderCatalog.Descriptor(paid).Billing);
            Assert.True(paid.MayBillPerUse());
            Assert.Equal("API facturée à l’usage", paid.BillingLabel());
        }
        Assert.False(AnswerSource.Ollama.MayBillPerUse());
        Assert.False(AnswerSource.CodexPlan.MayBillPerUse());
    }

    [Fact]
    public void ThePageOffersEveryUsefulProviderAndNothingRetired()
    {
        Assert.Equal(12, ProviderCatalog.Offered.Count);
        Assert.All(ProviderCatalog.Offered, source => Assert.False(source.IsRetired()));
        Assert.DoesNotContain(AnswerSource.ClaudeCodePlan, ProviderCatalog.Offered);
        Assert.DoesNotContain(AnswerSource.OpenClickyAccount, ProviderCatalog.Offered);
        foreach (var kept in new[] { AnswerSource.Anthropic, AnswerSource.OpenAI, AnswerSource.OpenRouter, AnswerSource.Gemini, AnswerSource.Mistral,
                                     AnswerSource.Groq, AnswerSource.Xai, AnswerSource.Ollama, AnswerSource.LMStudio, AnswerSource.CustomOpenAI, AnswerSource.CodexPlan, AnswerSource.PleyLocal })
        {
            Assert.Contains(kept, ProviderCatalog.Offered);
        }
    }

    [Fact]
    public void TheClaudeCodePlanIsRetiredAndSaysWhy()
    {
        var descriptor = ProviderCatalog.Descriptor(AnswerSource.ClaudeCodePlan);
        Assert.Equal(ProviderAvailability.Retired, descriptor.Availability);
        Assert.Contains("confirmation d’Anthropic", descriptor.AvailabilityNote, StringComparison.Ordinal);
        Assert.False(new ProviderCredentials(null, null, null, claudeCodePlanOn: true).CanAnswer(AnswerSource.ClaudeCodePlan));
        Assert.Empty(new ProviderCredentials(null, null, null, claudeCodePlanOn: true).AnswerSourcesInOrder);
        // An old shell.json with the switch on still loads, and still says it.
        Assert.True(ProviderCredentials.FromSettings(new() { UseClaudeCodePlan = true }).ClaudeCodePlanOn);
    }

    private static readonly (byte[] Data, string Label)[] OneImage = [([0x89, 0x50, 0x4E, 0x47, 0x01], "screen 1")];

    private sealed class FailingProvider(AnswerSource source, string message) : IAnswerProvider
    {
        public int Calls;

        public Task<AnswerResult> AnswerAsync(AnswerRequest request, Action<string> onTextChunk, CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new AnswerProviderException(source, 503, message);
        }
    }

    private sealed class HalfAnswerProvider : IAnswerProvider
    {
        public Task<AnswerResult> AnswerAsync(AnswerRequest request, Action<string> onTextChunk, CancellationToken cancellationToken = default)
        {
            onTextChunk("Le début");
            throw new AnswerProviderException(AnswerSource.Mistral, 0, "coupé");
        }
    }

    private ClaudeAPI Api(ProviderCredentials credentials, Func<AnswerSource, IAnswerProvider> providers) =>
        new(() => "https://backend.example/chat", "claude-test-model", () => credentials,
            makeAnswerProvider: (source, _, _) => Task.FromResult(providers(source)), warmUpConnection: false, usage: usage);

    [Fact]
    public async Task TheChosenBackupAnswersWhenTheMainSourceFailsBeforeSayingAnything()
    {
        var credentials = new ProviderCredentials(null, null, null, mistralKey: "m", ollamaUrl: "http://localhost:11434",
                                                  preferredAnswerSource: AnswerSource.Mistral, fallbackAnswerSource: AnswerSource.Ollama);
        var mistral = new FailingProvider(AnswerSource.Mistral, "surchargé");
        var ollama = new FakeAnswerProvider(["Rouge."], []);
        var chunks = new List<string>();
        var result = await Api(credentials, source => source == AnswerSource.Mistral ? mistral : ollama)
            .AnalyzeImageStreamingAsync(OneImage, "s", null, "q", null, chunks.Add);
        Assert.Equal("Rouge.", result.Text);
        Assert.Equal(1, mistral.Calls);
        Assert.Single(ollama.Requests);
        var last = usage.Last!;
        Assert.Equal(AnswerSource.Ollama, last.Source);
        Assert.Equal(AnswerSource.Mistral, last.StandsInFor);
        Assert.Contains("surchargé", last.MainFailure, StringComparison.Ordinal);
        Assert.Contains("(secours : Mistral a échoué)", ProviderUsage.Sentence(last), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAChosenBackupTheFailureIsSaidAsItIs()
    {
        // An Anthropic key is there too: it must not be used behind the person's back.
        var credentials = new ProviderCredentials(null, "a", null, mistralKey: "m", preferredAnswerSource: AnswerSource.Mistral);
        var mistral = new FailingProvider(AnswerSource.Mistral, "surchargé");
        var error = await Assert.ThrowsAsync<AnswerProviderException>(() =>
            Api(credentials, _ => mistral).AnalyzeImageStreamingAsync(OneImage, "s", null, "q", null, _ => { }));
        Assert.Equal(AnswerSource.Mistral, error.AnswerSource);
        Assert.Null(usage.Last);
    }

    [Fact]
    public async Task HalfAnAnswerIsNeverFinishedByTheBackup()
    {
        var credentials = new ProviderCredentials(null, null, null, mistralKey: "m", ollamaUrl: "http://localhost:11434",
                                                  preferredAnswerSource: AnswerSource.Mistral, fallbackAnswerSource: AnswerSource.Ollama);
        var ollama = new FakeAnswerProvider(["Rouge."], []);
        await Assert.ThrowsAsync<AnswerProviderException>(() =>
            Api(credentials, source => source == AnswerSource.Mistral ? new HalfAnswerProvider() : ollama)
                .AnalyzeImageStreamingAsync(OneImage, "s", null, "q", null, _ => { }));
        Assert.Empty(ollama.Requests);
    }

    private sealed class TimingOutProvider : IAnswerProvider
    {
        public Task<AnswerResult> AnswerAsync(AnswerRequest request, Action<string> onTextChunk, CancellationToken cancellationToken = default) =>
            throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout");
    }

    [Fact]
    public async Task ANetworkTimeoutIsAFailureTheBackupAnswers()
    {
        // Revue Codex : un délai réseau dépassé (TaskCanceledException sans annulation de l'appelant) n'est pas une annulation.
        var credentials = new ProviderCredentials(null, null, null, mistralKey: "m", ollamaUrl: "http://localhost:11434",
                                                  preferredAnswerSource: AnswerSource.Mistral, fallbackAnswerSource: AnswerSource.Ollama);
        var ollama = new FakeAnswerProvider(["Rouge."], []);
        var result = await Api(credentials, source => source == AnswerSource.Mistral ? new TimingOutProvider() : ollama)
            .AnalyzeImageStreamingAsync(OneImage, "s", null, "q", null, _ => { });
        Assert.Equal("Rouge.", result.Text);
        Assert.Equal(AnswerSource.Mistral, usage.Last!.StandsInFor);
    }

    [Fact]
    public async Task CancellingByThePersonNeverAsksTheBackup()
    {
        var credentials = new ProviderCredentials(null, null, null, mistralKey: "m", ollamaUrl: "http://localhost:11434",
                                                  preferredAnswerSource: AnswerSource.Mistral, fallbackAnswerSource: AnswerSource.Ollama);
        var ollama = new FakeAnswerProvider(["Rouge."], []);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Api(credentials, source => source == AnswerSource.Mistral ? new TimingOutProvider() : ollama)
                .AnalyzeImageStreamingAsync(OneImage, "s", null, "q", null, _ => { }, cancellation.Token));
        Assert.Empty(ollama.Requests);
    }

    [Fact]
    public async Task TheMainSourceAnsweringIsRecordedAsSuch()
    {
        var credentials = new ProviderCredentials(null, null, null, groqKey: "g", preferredAnswerSource: AnswerSource.Groq);
        await Api(credentials, _ => new FakeAnswerProvider(["Oui."], [])).AnalyzeImageStreamingAsync(OneImage, "s", null, "q", null, _ => { });
        Assert.Equal(AnswerSource.Groq, usage.Last!.Source);
        Assert.Null(usage.Last.StandsInFor);
        Assert.StartsWith("Dernière réponse : Groq, à ", ProviderUsage.Sentence(usage.Last), StringComparison.Ordinal);
        Assert.Equal("Aucune question posée depuis le démarrage de PleyCompanion.", ProviderUsage.Sentence(null));
    }

}
