// Pley Local comme fournisseur IA : il répond quand il est installé, se place après les clés de la personne en mode
// automatique, n’appelle jamais un service payant de lui-même, et sa demande coupe la réflexion à voix haute.

using OpenClicky.Core.Answers;
using OpenClicky.Core.LocalLlm;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Tests.LocalLlm;

public sealed class PleyLocalProviderTests
{
    private static AnswerRequest Request() => new(
        [new AnswerRequest.Image([1, 2, 3], "screen", "image/jpeg")],
        "system", [], "Qu’est-ce que c’est ?",
        [new AnswerRequest.Tool("open_url", "Ouvrir", """{"type":"object","properties":{}}""")]);

    [Fact]
    public void PleyLocalKeepsItsStoredNameAndIsFreeAndLocal()
    {
        Assert.Equal("pleyLocal", AnswerSource.PleyLocal.Id());
        Assert.Equal(AnswerSource.PleyLocal, AnswerSources.FromRawValue("pleyLocal"));
        Assert.Equal("Pley Local (gratuit, sur ce PC)", AnswerSource.PleyLocal.DisplayName());
        Assert.False(AnswerSource.PleyLocal.IsSelfHosted());
        Assert.Equal(AnswerSource.PleyLocal, ProviderCatalog.Offered[0]);
    }

    [Fact]
    public void ItAnswersOnlyOnceInstalledAndAfterThePersonsOwnKeys()
    {
        var notInstalled = new ProviderCredentials(null, null, null);
        Assert.False(notInstalled.CanAnswer(AnswerSource.PleyLocal));

        var installed = new ProviderCredentials(null, null, null, ollamaUrl: "http://localhost:11434") { PleyLocalReady = true };
        Assert.Equal([AnswerSource.PleyLocal, AnswerSource.Ollama], installed.AnswerSourcesInOrder);
        Assert.Equal(ProviderRoute.AnswerProvider(AnswerSource.PleyLocal), ProviderRouter.Route(ProviderCapability.Claude, installed));

        var withKey = new ProviderCredentials(null, null, null, groqKey: "gsk") { PleyLocalReady = true };
        Assert.Equal(ProviderRoute.AnswerProvider(AnswerSource.Groq), ProviderRouter.Route(ProviderCapability.Claude, withKey));
    }

    [Fact]
    public void WhenPleyLocalIsPickedButMissingNoOtherServiceAnswersUnlessItIsTheChosenBackup()
    {
        var picked = new ProviderCredentials("sk-openai", "ak", null, preferredAnswerSource: AnswerSource.PleyLocal);
        Assert.Equal(ProviderRoute.Unavailable(ProviderRouter.PreferredSourceUnavailableSentence(AnswerSource.PleyLocal)),
            ProviderRouter.Route(ProviderCapability.Claude, picked));
        Assert.Null(ProviderRouter.BackupAfterFailure(AnswerSource.PleyLocal, picked with { PleyLocalReady = true }));

        var withBackup = new ProviderCredentials("sk-openai", null, null, preferredAnswerSource: AnswerSource.PleyLocal,
            fallbackAnswerSource: AnswerSource.OpenAI) { PleyLocalReady = true };
        Assert.Equal(ProviderRoute.AnswerProvider(AnswerSource.PleyLocal), ProviderRouter.Route(ProviderCapability.Claude, withBackup));
        Assert.Equal(ProviderRoute.AnswerProvider(AnswerSource.OpenAI).StandingInFor(AnswerSource.PleyLocal),
            ProviderRouter.BackupAfterFailure(AnswerSource.PleyLocal, withBackup));
    }

    [Fact]
    public void TheLocalRequestTurnsThinkingOffAndKeepsImagesAndTools()
    {
        var body = OpenAIChatAnswerProvider.MakeRequestBody(AnswerSource.PleyLocal, "qwen3.5-4b", Request());
        Assert.False(body["chat_template_kwargs"]!["enable_thinking"]!.GetValue<bool>());
        Assert.NotNull(body["tools"]);
        Assert.Contains("image_url", body["messages"]!.ToJsonString(), StringComparison.Ordinal);

        var other = OpenAIChatAnswerProvider.MakeRequestBody(AnswerSource.Ollama, "llava", Request());
        Assert.Null(other["chat_template_kwargs"]);
    }

    [Fact]
    public void ALocalAnswerCarriesTheConversationSoFar()
    {
        var request = new AnswerRequest([], LocalAskTurn.SystemPrompt,
            [new AnswerRequest.Turn("Quelle est la capitale de l'Australie ?", "Canberra."), new AnswerRequest.Turn("Et sa population ?", "Environ 470 000 habitants.")],
            "Et celle de Sydney ?", []) { MaxTokens = 4096 };
        var body = OpenAIChatAnswerProvider.MakeRequestBody(AnswerSource.PleyLocal, "qwen4-35b-a3b-q4km", LocalPrompt.Adapt(request));
        var messages = body["messages"]!.AsArray();
        Assert.Equal(["system", "user", "assistant", "user", "assistant", "user"], messages.Select(message => message!["role"]!.GetValue<string>()));
        Assert.Equal("Canberra.", messages[2]!["content"]!.GetValue<string>());
        Assert.Equal(LocalPrompt.MaximumAnswerTokens, body["max_tokens"]!.GetValue<int>());
    }

    [Fact]
    public void ALocalAnswerIsCappedButTheRequestIsNotChanged()
    {
        var request = Request();
        request.MaxTokens = 4096;
        var adapted = LocalPrompt.Adapt(request);
        Assert.Equal(LocalPrompt.MaximumAnswerTokens, adapted.MaxTokens);
        Assert.Equal(4096, request.MaxTokens);
        Assert.Equal(request.SystemPrompt, adapted.SystemPrompt);
        Assert.Equal(request.Tools.Count, adapted.Tools.Count);
        Assert.Single(adapted.Images);
    }

    [Fact]
    public void AModelWithoutVisionGetsTheQuestionWithoutTheScreenshot()
    {
        var request = Request();
        request.UserPrompt = "Où est Valider ?\n\n[Éléments de l'écran lus par l'accessibilité Windows et l'OCR, coordonnées en pixels de la capture 1280x800 :\n1. bouton « Valider » centre (35,20)]";

        var adapted = LocalPrompt.Adapt(request, seesImages: false);

        Assert.Empty(adapted.Images);
        Assert.Single(request.Images);
        Assert.Equal(request.UserPrompt, adapted.UserPrompt);
        Assert.DoesNotContain("image_url", OpenAIChatAnswerProvider.MakeRequestBody(AnswerSource.PleyLocal, "granite-4.2-3b", adapted).ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheLimitsAreSaidHonestly()
    {
        var limits = LocalPrompt.Limits(null);
        Assert.Contains(limits, line => line.Contains("Aucun service payant", StringComparison.Ordinal));
        var textOnly = LocalLlmAdvisorTests.Model("texte", 1, LocalLlmTier.Light, null) with { Projector = null };
        Assert.Contains(LocalPrompt.Limits(textOnly), line => line.StartsWith("Ce modèle ne voit pas les images", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnEngineThatCannotStartIsAProviderFailureTheRouterCanReport()
    {
        await using var supervisor = new LlamaServerSupervisor(new NoProcesses(), () => null, new HttpClient(), _ => { });
        var provider = new PleyLocalAnswerProvider(supervisor);

        var error = await Assert.ThrowsAsync<AnswerProviderException>(() => provider.AnswerAsync(Request(), _ => { }));

        Assert.Contains("Installez votre assistant gratuit", error.Message, StringComparison.Ordinal);
    }

    private sealed class NoProcesses : IProcessRunner
    {
        public string? ResolveExecutable(string command) => null;
        public IRunningProcess Start(ProcessLaunchRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProcessRunResult> RunAsync(ProcessLaunchRequest request, string? standardInput = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
