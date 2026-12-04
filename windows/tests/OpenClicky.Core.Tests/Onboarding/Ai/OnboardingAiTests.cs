// Étape 5 de l’accueil, « Une IA qui vous accompagne » (mission E) : fournisseurs proposés, démonstrations sans LLM,
// connexion testée avant d’être enregistrée, essai adapté à la voix installée, réussite seulement sur une vraie réponse.

using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding.Ai;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Core.Tests.Onboarding.Ai;

public class OnboardingAiProvidersTests
{
    [Fact]
    public void ChatGptAndTheClassicApisComeFirstAndTheAdvancedOnesAreGroupedLast()
    {
        var options = OnboardingAiProviders.Options;
        Assert.Equal(AnswerSource.CodexPlan, options[0].Source);
        Assert.Equal(OnboardingAiConnection.ChatGptPlan, options[0].Connection);
        Assert.Equal(
            [AnswerSource.Anthropic, AnswerSource.OpenRouter, AnswerSource.OpenAI, AnswerSource.Gemini, AnswerSource.Mistral, AnswerSource.Groq, AnswerSource.Xai],
            OnboardingAiProviders.KeyOptions.Select(option => option.Source));
        Assert.Equal([AnswerSource.Ollama, AnswerSource.LMStudio, AnswerSource.CustomOpenAI],
            OnboardingAiProviders.AdvancedOptions.Select(option => option.Source));
        var firstAdvanced = options.ToList().FindIndex(option => option.IsAdvanced);
        Assert.All(options.Skip(firstAdvanced), option => Assert.True(option.IsAdvanced));
        Assert.All(OnboardingAiProviders.KeyOptions, option => Assert.NotNull(option.Key));
    }

    [Fact]
    public void TheRetiredClaudeCodePlanAndTheOldAccountAreNeverOffered()
    {
        Assert.DoesNotContain(OnboardingAiProviders.Options, option => option.Source is AnswerSource.ClaudeCodePlan or AnswerSource.OpenClickyAccount);
        Assert.All(OnboardingAiProviders.Options, option => Assert.False(option.Source.IsRetired()));
        Assert.False(OnboardingAiProviders.IsOffered(AnswerSource.ClaudeCodePlan));
        Assert.True(OnboardingAiProviders.IsOffered(AnswerSource.Anthropic));
    }

    [Fact]
    public void EveryTextIsFrench()
    {
        foreach (var option in OnboardingAiProviders.Options)
        {
            Assert.False(string.IsNullOrWhiteSpace(option.Pitch));
            Assert.False(string.IsNullOrWhiteSpace(option.Cost));
            Assert.DoesNotContain("API key", option.Pitch, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("  sk-ant-api03-abcdef  ", "sk-ant-api03-abcdef")]
    [InlineData("\"sk-or-v1-abcdef12\"", "sk-or-v1-abcdef12")]
    [InlineData("sk-abcdefgh\n", "sk-abcdefgh")]
    [InlineData("", null)]
    [InlineData("court", null)]
    [InlineData("sk-ant abc def ghi", null)]
    public void APastedKeyIsCleanedOrRefused(string typed, string? expected) =>
        Assert.Equal(expected, OnboardingAiProviders.CleanedKey(typed));

    [Fact]
    public void AKeyProblemSaysWhatToDo()
    {
        Assert.Equal("Collez votre clé d’API.", OnboardingAiProviders.KeyProblem("  "));
        Assert.NotNull(OnboardingAiProviders.KeyProblem("abc"));
        Assert.Null(OnboardingAiProviders.KeyProblem("sk-ant-api03-abcdef"));
    }

    [Fact]
    public void AnEmptyAddressIsTheUsualOneForOllamaAndLmStudioButNotForYourServer()
    {
        Assert.Equal("http://localhost:11434", OnboardingAiProviders.CleanedEndpoint(AnswerSource.Ollama, ""));
        Assert.Equal("http://localhost:1234", OnboardingAiProviders.CleanedEndpoint(AnswerSource.LMStudio, null));
        Assert.Null(OnboardingAiProviders.CleanedEndpoint(AnswerSource.CustomOpenAI, ""));
        Assert.Equal("https://mon-serveur.example", OnboardingAiProviders.CleanedEndpoint(AnswerSource.CustomOpenAI, "https://mon-serveur.example/v1/"));
        Assert.Null(OnboardingAiProviders.CleanedEndpoint(AnswerSource.CustomOpenAI, "ftp://mon-serveur"));
    }
}

public class OnboardingAiDemosTests
{
    private static ProviderCheck Check(bool works, bool? vision = true, bool? tools = true) =>
        new() { SourceId = "anthropic", Works = works, Vision = vision, Tools = tools, Message = "ok" };

    [Fact]
    public void TheSevenDemosPierreAskedForAreAllThereWithAScriptedQuestionAndAnswer()
    {
        Assert.Equal(["questions", "voice", "screen", "cursor", "guide", "drawing", "rewrite"], OnboardingAiDemos.All.Select(demo => demo.Id));
        Assert.Equal(OnboardingAiDemos.All.Count, OnboardingAiDemos.All.Select(demo => demo.Scene).Distinct().Count());
        foreach (var demo in OnboardingAiDemos.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(demo.Question));
            Assert.False(string.IsNullOrWhiteSpace(demo.Answer));
            Assert.True(demo.Explanation.Length > 80, $"{demo.Id} : l’explication doit être assez détaillée.");
        }
    }

    [Fact]
    public void WithoutAVerifiedProviderNothingIsClaimed()
    {
        foreach (var demo in OnboardingAiDemos.All)
        {
            Assert.Equal(OnboardingAiDemoReadiness.NeedsProvider, OnboardingAiDemos.Readiness(demo, null));
            Assert.Equal(OnboardingAiDemoReadiness.NeedsProvider, OnboardingAiDemos.Readiness(demo, Check(works: false)));
        }
    }

    [Fact]
    public void AModelThatDoesNotSeeImagesCannotDoTheScreenDemosButStillAnswers()
    {
        var blind = Check(works: true, vision: false, tools: true);
        Assert.Equal(OnboardingAiDemoReadiness.NeedsVision, OnboardingAiDemos.Readiness(OnboardingAiDemos.Find("screen")!, blind));
        Assert.Equal(OnboardingAiDemoReadiness.NeedsVision, OnboardingAiDemos.Readiness(OnboardingAiDemos.Find("cursor")!, blind));
        Assert.Equal(OnboardingAiDemoReadiness.Ready, OnboardingAiDemos.Readiness(OnboardingAiDemos.Find("questions")!, blind));
        Assert.Equal(OnboardingAiDemoReadiness.Ready, OnboardingAiDemos.Readiness(OnboardingAiDemos.Find("drawing")!, blind));
    }

    [Fact]
    public void AModelWithoutToolsCannotDrawAndAnUnmeasuredCapabilityIsNotARefusal()
    {
        Assert.Equal(OnboardingAiDemoReadiness.NeedsTools, OnboardingAiDemos.Readiness(OnboardingAiDemos.Find("drawing")!, Check(true, tools: false)));
        Assert.Equal(OnboardingAiDemoReadiness.Ready, OnboardingAiDemos.Readiness(OnboardingAiDemos.Find("drawing")!, Check(true, tools: null)));
        Assert.Equal(OnboardingAiDemoReadiness.Ready, OnboardingAiDemos.Readiness(OnboardingAiDemos.Find("screen")!, Check(true, vision: null)));
    }
}

public class OnboardingAiTrialPlanTests
{
    private static readonly ProviderCheck Sees = new() { SourceId = "anthropic", Works = true, Vision = true, Tools = true };
    private static readonly ProviderCheck Blind = new() { SourceId = "groq", Works = true, Vision = false, Tools = true };

    [Fact]
    public void NoTrialIsOfferedBeforeAProviderAnsweredARealTest()
    {
        var plan = OnboardingAiTrialPlanner.Plan(null, new(true, true), "Ctrl + Windows");
        Assert.Equal(OnboardingAiTrialMode.Unavailable, plan.Mode);
        Assert.Equal(OnboardingAiTrialMode.Unavailable,
            OnboardingAiTrialPlanner.Plan(Sees with { Works = false }, new(true, true), "Ctrl + Windows").Mode);
    }

    [Fact]
    public void WithSpeechRecognitionTheVoiceTrialIsOfferedAndWritingIsPresentedToo()
    {
        var plan = OnboardingAiTrialPlanner.Plan(Sees, new(CanListen: true, CanSpeak: true), "Ctrl droit + Windows", "Ctrl gauche deux fois");
        Assert.Equal(OnboardingAiTrialMode.Voice, plan.Mode);
        Assert.Equal("Ctrl droit + Windows", plan.TalkKeys);
        Assert.Equal("Ctrl gauche deux fois", plan.WriteKeys);
        Assert.False(plan.OffersEstelle);
        Assert.Equal(OnboardingAiTrialPlanner.ScreenQuestion, plan.SuggestedQuestion);
    }

    [Fact]
    public void WithoutAVoiceEstelleIsOfferedAndTheAnswerIsWritten()
    {
        var plan = OnboardingAiTrialPlanner.Plan(Sees, new(CanListen: true, CanSpeak: false), "Ctrl + Windows");
        Assert.Equal(OnboardingAiTrialMode.Voice, plan.Mode);
        Assert.True(plan.OffersEstelle);
        Assert.Contains(plan.Notes, note => note.Contains("Estelle") && note.Contains("par écrit"));
    }

    [Fact]
    public void WithoutSpeechRecognitionOnlyTheWrittenTrialIsOfferedAndTheVoiceNeedIsExplained()
    {
        var plan = OnboardingAiTrialPlanner.Plan(Sees, new(CanListen: false, CanSpeak: true), "Ctrl + Windows");
        Assert.Equal(OnboardingAiTrialMode.Written, plan.Mode);
        Assert.False(plan.OffersEstelle);
        Assert.Contains(plan.Notes, note => note.Contains("reconnaissance vocale"));
    }

    [Fact]
    public void ABlindModelIsNeverAskedAboutTheScreen()
    {
        var plan = OnboardingAiTrialPlanner.Plan(Blind, new(true, true), "Ctrl + Windows");
        Assert.Equal(OnboardingAiTrialPlanner.TextQuestion, plan.SuggestedQuestion);
        Assert.Contains(plan.Notes, note => note.Contains("ne voit pas les images"));
    }

    [Theory]
    [InlineData(DictationHotkey.RightControl, "Ctrl gauche deux fois")]
    [InlineData(DictationHotkey.LeftControl, "Ctrl droit deux fois")]
    public void TheWriteKeysAreTheOtherCtrl(DictationHotkey dictation, string expected) =>
        Assert.Equal(expected, OnboardingAiTexts.WriteKeysName(dictation));
}

public class OnboardingAiTrialWatcherTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private static OnboardingAiAnswer Answer(string answer = "Voici trois idées : marcher, planifier, boire de l’eau.", int seconds = 5, bool typed = false) =>
        new(typed, "Donne-moi trois idées", answer, Start.AddSeconds(seconds));

    [Fact]
    public void ARealAnswerAfterTheStartSucceedsOnce()
    {
        var watcher = new OnboardingAiTrialWatcher();
        var changes = 0;
        watcher.Changed += () => changes++;
        watcher.Start(Start);
        watcher.QuestionStarted();
        Assert.Equal(OnboardingAiTrialPhase.Asked, watcher.Phase);
        Assert.True(watcher.Answered(Answer()));
        Assert.Equal(OnboardingAiTrialPhase.Succeeded, watcher.Phase);
        Assert.False(watcher.Answered(Answer(seconds: 9)));
        Assert.Equal(3, changes);
    }

    [Fact]
    public void NothingCountsBeforeTheTrialStartsNorFromBeforeIt()
    {
        var watcher = new OnboardingAiTrialWatcher();
        Assert.False(watcher.Answered(Answer()));
        Assert.Equal(OnboardingAiTrialPhase.Idle, watcher.Phase);
        watcher.Start(Start);
        Assert.False(watcher.Answered(Answer(seconds: -3)));
        Assert.Equal(OnboardingAiTrialPhase.Waiting, watcher.Phase);
    }

    [Fact]
    public void AnEmptyAnswerOrAnEmptyQuestionIsNotASuccess()
    {
        var watcher = new OnboardingAiTrialWatcher();
        watcher.Start(Start);
        Assert.False(watcher.Answered(Answer(answer: " ")));
        Assert.False(watcher.Answered(new(false, "  ", "Une réponse", Start.AddSeconds(1))));
        Assert.Equal(OnboardingAiTrialPhase.Waiting, watcher.Phase);
    }

    [Fact]
    public void AQuestionWithoutAnswerCanBeTriedAgain()
    {
        var watcher = new OnboardingAiTrialWatcher();
        watcher.Start(Start);
        watcher.QuestionStarted();
        watcher.AssistantIdle();
        Assert.Equal(OnboardingAiTrialPhase.NoAnswer, watcher.Phase);
        watcher.QuestionStarted();
        Assert.True(watcher.Answered(Answer(typed: true)));
        Assert.True(watcher.Success!.Typed);
    }

    [Fact]
    public void LeavingTheStepStopsCountingButKeepsASuccess()
    {
        var watcher = new OnboardingAiTrialWatcher();
        watcher.Start(Start);
        watcher.Stop();
        Assert.False(watcher.Answered(Answer()));
        Assert.Equal(OnboardingAiTrialPhase.Idle, watcher.Phase);

        watcher.Start(Start);
        Assert.True(watcher.Answered(Answer()));
        watcher.Stop();
        watcher.Start(Start.AddMinutes(1));
        Assert.Equal(OnboardingAiTrialPhase.Succeeded, watcher.Phase);
    }

    [Fact]
    public void EachPhaseHasAFrenchSentence()
    {
        foreach (var phase in new[] { OnboardingAiTrialPhase.Waiting, OnboardingAiTrialPhase.Asked, OnboardingAiTrialPhase.NoAnswer, OnboardingAiTrialPhase.Succeeded })
            Assert.False(string.IsNullOrWhiteSpace(OnboardingAiTrialWatcher.Sentence(phase, OnboardingAiTrialMode.Voice, null)));
        Assert.Contains("écrire", OnboardingAiTrialWatcher.Sentence(OnboardingAiTrialPhase.Succeeded, OnboardingAiTrialMode.Voice, Answer(typed: true)));
    }
}

public class OnboardingAiSetupTests
{
    private sealed class FakeBackend : IOnboardingAiBackend
    {
        public OpenClickyShellSettings Settings { get; set; } = new();
        public Func<AnswerSource, string?, ProviderCredentials, ProviderCheck>? Answer { get; set; }
        public List<(AnswerSource Source, string? Model, ProviderCredentials Credentials)> Ran { get; } = [];
        public Dictionary<string, ProviderCheck> Checks { get; } = [];
        public IReadOnlyList<string> Served { get; set; } = ["llama3.2", "llava:13b"];
        public Exception? ListFailure { get; set; }
        public int Updates { get; private set; }

        public OpenClickyShellSettings Shell() => Settings;
        public string AnthropicModel() => "claude-sonnet-4-6";
        public void Update(Action<OpenClickyShellSettings> change)
        {
            change(Settings);
            Updates++;
        }

        public Task<ProviderCheck> RunCheckAsync(AnswerSource source, string? model, ProviderCredentials credentials, CancellationToken cancellationToken)
        {
            Ran.Add((source, model, credentials));
            var check = Answer?.Invoke(source, model, credentials) ?? new ProviderCheck { Works = true, Vision = true, Tools = true, Message = "Fonctionne : réponse en 1,0 s." };
            return Task.FromResult(check with
            {
                SourceId = source.Id(), Model = model, Fingerprint = ProviderConnectionTest.Fingerprint(source, credentials), CheckedAt = DateTimeOffset.Now,
            });
        }

        public ProviderCheck? StoredCheck(AnswerSource source) => Checks.GetValueOrDefault(source.Id());
        public void SaveCheck(ProviderCheck check) => Checks[check.SourceId] = check;

        public Task<IReadOnlyList<string>> ListModelsAsync(string baseUrl, string? key, CancellationToken cancellationToken) =>
            ListFailure is { } failure ? Task.FromException<IReadOnlyList<string>>(failure) : Task.FromResult(Served);

        public Task<CodexPlanState> ReadChatGptAsync(CancellationToken cancellationToken) => Task.FromResult(CodexPlanState.NotInstalled);
        public Task<CodexSignInOutcome> SignInChatGptAsync(Action<string> openBrowser, CancellationToken cancellationToken) =>
            Task.FromResult(new CodexSignInOutcome(false, "non"));
    }

    private static OnboardingAiOption Option(AnswerSource source) => OnboardingAiProviders.For(source)!;

    private static ProviderCheck Refused => new() { Works = false, Message = "Clé refusée (401)." };

    [Fact]
    public void WithoutAProviderNothingIsConnectedNorVerified()
    {
        var setup = new OnboardingAiSetup(new FakeBackend());
        var current = setup.Current();
        Assert.Null(current.Source);
        Assert.False(current.Verified);
        Assert.Contains("dès qu’un fournisseur sera connecté", current.Sentence);
    }

    [Fact]
    public void AConfiguredKeyIsNeverShownAsConnectedBeforeARealTest()
    {
        var backend = new FakeBackend();
        backend.Settings.AnthropicApiKey = "sk-ant-api03-deja-la";
        var current = new OnboardingAiSetup(backend).Current();
        Assert.Equal(AnswerSource.Anthropic, current.Source);
        Assert.False(current.Verified);
        Assert.Null(current.Check);
        Assert.Contains("pas encore vérifié", current.Sentence);
        Assert.Empty(backend.Ran);
    }

    [Fact]
    public async Task AWorkingKeyIsSavedAndBecomesTheMainProviderAfterItsTest()
    {
        var backend = new FakeBackend();
        backend.Settings.AnswerFallbackSource = AnswerSource.OpenRouter.Id();
        var setup = new OnboardingAiSetup(backend);
        var result = await setup.ConnectKeyAsync(Option(AnswerSource.OpenRouter), "  sk-or-v1-abcdef12  ", CancellationToken.None);

        Assert.True(result.Connected);
        Assert.Contains("une vraie question a reçu sa réponse", result.Sentence);
        Assert.Equal("sk-or-v1-abcdef12", backend.Settings.OpenRouterApiKey);
        Assert.Equal(AnswerSource.OpenRouter.Id(), backend.Settings.AnswerSource);
        Assert.Null(backend.Settings.AnswerFallbackSource);
        var (source, _, credentials) = Assert.Single(backend.Ran);
        Assert.Equal(AnswerSource.OpenRouter, source);
        Assert.Equal("sk-or-v1-abcdef12", credentials.OpenRouterKey);

        var current = setup.Current();
        Assert.True(current.Verified);
        Assert.Equal(AnswerSource.OpenRouter, current.Source);
    }

    [Fact]
    public async Task ARefusedKeyIsNeitherSavedNorChosenAndAnOldKeyIsKept()
    {
        var backend = new FakeBackend { Answer = (_, _, _) => Refused };
        backend.Settings.AnthropicApiKey = "sk-ant-api03-ancienne";
        var setup = new OnboardingAiSetup(backend);
        var result = await setup.ConnectKeyAsync(Option(AnswerSource.Anthropic), "sk-ant-api03-fausse", CancellationToken.None);

        Assert.False(result.Connected);
        Assert.Contains("n’a pas répondu au test", result.Sentence);
        Assert.Contains("La clé n’a pas été enregistrée.", result.Sentence);
        Assert.Equal("sk-ant-api03-ancienne", backend.Settings.AnthropicApiKey);
        Assert.Null(backend.Settings.AnswerSource);
        Assert.Equal(0, backend.Updates);
    }

    [Fact]
    public async Task AnIncompleteKeyIsNotEvenTested()
    {
        var backend = new FakeBackend();
        var result = await new OnboardingAiSetup(backend).ConnectKeyAsync(Option(AnswerSource.Gemini), "abc", CancellationToken.None);
        Assert.False(result.Connected);
        Assert.Empty(backend.Ran);
    }

    [Fact]
    public async Task AServerIsTestedWithTheModelThatSeesImagesThenSaved()
    {
        var backend = new FakeBackend();
        var result = await new OnboardingAiSetup(backend).ConnectEndpointAsync(Option(AnswerSource.CustomOpenAI), "https://mon-serveur.example/v1", " cle-serveur ", CancellationToken.None);

        Assert.True(result.Connected);
        var run = Assert.Single(backend.Ran);
        Assert.Equal("llava:13b", run.Model);
        Assert.Equal("https://mon-serveur.example", run.Credentials.CustomOpenAIUrl);
        Assert.Equal("https://mon-serveur.example", backend.Settings.CustomOpenAIUrl);
        Assert.Equal("cle-serveur", backend.Settings.CustomOpenAIKey);
        Assert.Equal("llava:13b", backend.Settings.AnswerModels!["customOpenAI"]);
        Assert.Equal("customOpenAI", backend.Settings.AnswerSource);
    }

    [Fact]
    public async Task OllamaUsesItsUsualAddressAndNeverAKey()
    {
        var backend = new FakeBackend();
        var result = await new OnboardingAiSetup(backend).ConnectEndpointAsync(Option(AnswerSource.Ollama), "", "ignorée", CancellationToken.None);
        Assert.True(result.Connected);
        Assert.Equal("http://localhost:11434", backend.Settings.OllamaUrl);
        Assert.Null(backend.Settings.CustomOpenAIKey);
    }

    [Fact]
    public async Task AnUnreachableOrFailingServerIsNotSaved()
    {
        var backend = new FakeBackend { ListFailure = new LocalModelsException("impossible de joindre http://localhost:11434") };
        var setup = new OnboardingAiSetup(backend);
        var unreachable = await setup.ConnectEndpointAsync(Option(AnswerSource.Ollama), "", null, CancellationToken.None);
        Assert.False(unreachable.Connected);
        Assert.StartsWith("Impossible de joindre", unreachable.Sentence);

        backend.ListFailure = null;
        backend.Answer = (_, _, _) => Refused;
        var failing = await setup.ConnectEndpointAsync(Option(AnswerSource.LMStudio), "", null, CancellationToken.None);
        Assert.False(failing.Connected);
        Assert.Null(backend.Settings.LMStudioUrl);
        Assert.Null(backend.Settings.AnswerSource);
    }

    [Fact]
    public async Task TheChatGptPlanIsSwitchedOnOnlyWhenItAnswers()
    {
        var backend = new FakeBackend { Answer = (_, _, _) => Refused };
        var setup = new OnboardingAiSetup(backend);
        var refused = await setup.ConnectChatGptAsync(CancellationToken.None);
        Assert.False(refused.Connected);
        Assert.NotEqual(true, backend.Settings.UseCodexPlan);
        Assert.True(Assert.Single(backend.Ran).Credentials.CodexPlanOn);

        backend.Answer = null;
        var connected = await setup.ConnectChatGptAsync(CancellationToken.None);
        Assert.True(connected.Connected);
        Assert.True(backend.Settings.UseCodexPlan);
        Assert.Equal(AnswerSource.CodexPlan.Id(), backend.Settings.AnswerSource);
    }

    [Fact]
    public async Task ARetestOnlyAsksTheProviderThatAnswersAndAChangedKeyIsNoLongerVerified()
    {
        var backend = new FakeBackend();
        backend.Settings.MistralApiKey = "mistral-cle-1";
        var setup = new OnboardingAiSetup(backend);
        var retest = await setup.RetestAsync(CancellationToken.None);
        Assert.True(retest.Connected);
        Assert.True(setup.Current().Verified);

        backend.Settings.MistralApiKey = "mistral-cle-2";
        Assert.False(setup.Current().Verified);
    }

    [Fact]
    public async Task RetestWithoutAProviderSendsNothing()
    {
        var backend = new FakeBackend();
        var result = await new OnboardingAiSetup(backend).RetestAsync(CancellationToken.None);
        Assert.False(result.Connected);
        Assert.Empty(backend.Ran);
    }
}
