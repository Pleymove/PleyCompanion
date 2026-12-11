// The « Fournisseurs IA » page's words and choices (0.15): the main provider and the backup, who answers now, a state
// that only a real test can turn into « Vérifié », and the ChatGPT plan card through Codex App Server.
// Simulated: no network, no key, a scripted Codex.

using System.Text.Json.Nodes;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Tests.Answers;

namespace OpenClicky.Core.Tests.Providers;

public sealed class ProviderPageTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheMainPickerOffersAutomaticAndOnlyWhatIsSetUp()
    {
        var credentials = new ProviderCredentials(null, "a", null, mistralKey: "m", ollamaUrl: "http://localhost:11434");
        var choices = ProviderPage.MainChoices(credentials);
        Assert.Equal([ProviderPage.AutomaticId, "anthropic", "mistral", "ollama"], choices.Select(choice => choice.Id));
        Assert.Equal("Mistral · API facturée à l’usage", choices[2].Title);
        Assert.Equal("Ollama (sur ce PC) · Modèle local gratuit", choices[3].Title);
    }

    [Fact]
    public void AStalePickStaysVisibleAndSaysWhy()
    {
        var gone = new ProviderCredentials(null, null, null, preferredAnswerSource: AnswerSource.Groq);
        Assert.Equal("Groq (non configuré)", ProviderPage.MainChoices(gone).Last().Title);
        var hidden = new ProviderCredentials(null, null, null, claudeCodePlanOn: true, preferredAnswerSource: AnswerSource.ClaudeCodePlan);
        Assert.Equal("Claude Code (votre abonnement Claude) (masqué)", ProviderPage.MainChoices(hidden).Last().Title);
    }

    [Fact]
    public void TheBackupIsNeverTheMainSourceAndNoneIsTheDefault()
    {
        var credentials = new ProviderCredentials(null, "a", null, mistralKey: "m", preferredAnswerSource: AnswerSource.Mistral);
        var choices = ProviderPage.BackupChoices(credentials);
        Assert.Equal([ProviderPage.NoBackupId, "anthropic"], choices.Select(choice => choice.Id));
        Assert.Null(ProviderPage.StoredBackup(ProviderPage.NoBackupId));
        Assert.Equal("anthropic", ProviderPage.StoredBackup("anthropic"));
        Assert.Null(ProviderPage.StoredMain(ProviderPage.AutomaticId));
    }

    [Fact]
    public void APaidBackupIsAnnouncedAndAFreeOneIsNot()
    {
        var paid = new ProviderCredentials(null, "a", null, ollamaUrl: "http://localhost:11434",
                                           preferredAnswerSource: AnswerSource.Ollama, fallbackAnswerSource: AnswerSource.Anthropic);
        Assert.Contains("facturé à l’usage", ProviderPage.BackupWarning(paid), StringComparison.Ordinal);
        var free = paid with { PreferredAnswerSource = AnswerSource.Anthropic, FallbackAnswerSource = AnswerSource.Ollama };
        Assert.Null(ProviderPage.BackupWarning(free));
    }

    [Fact]
    public void TheNowLineNamesWhoAnswersAndABackupStandingIn()
    {
        var main = new ProviderCredentials(null, null, null, groqKey: "g", preferredAnswerSource: AnswerSource.Groq);
        Assert.Equal("Répond maintenant : Groq · API facturée à l’usage.", ProviderPage.NowSentence(main));
        var standIn = new ProviderCredentials(null, null, null, ollamaUrl: "http://localhost:11434",
                                              preferredAnswerSource: AnswerSource.Mistral, fallbackAnswerSource: AnswerSource.Ollama);
        Assert.Equal("Répond maintenant : Ollama (sur ce PC) · Modèle local gratuit (secours, car Mistral non configuré).", ProviderPage.NowSentence(standIn));
        Assert.Equal(ProviderRouter.NeedsAnthropicKeySentence, ProviderPage.NowSentence(new ProviderCredentials(null, null, null)));
    }

    [Fact]
    public void AKeyThatIsThereIsNotTestedUntilATestSaysSo()
    {
        Assert.Equal(ProviderCheckState.NotTested, ProviderPage.Status(null, "abc").State);
        var works = new ProviderCheck { SourceId = "mistral", Works = true, Vision = true, Streaming = true, Tools = false, Fingerprint = "abc",
                                        CheckedAt = Noon, Message = "Fonctionne : réponse en 1,2 s." };
        var status = ProviderPage.Status(works, "abc");
        Assert.Equal(ProviderCheckState.Works, status.State);
        Assert.StartsWith("Vérifié le 3 déc. à ", status.Sentence, StringComparison.Ordinal);
        Assert.Equal("Texte ✓ · Vision ✓ · Streaming ✓ · Outils ✗", status.Capabilities);
        // Another key since: the old result no longer counts.
        Assert.Equal(ProviderCheckState.NotTested, ProviderPage.Status(works, "zzz").State);
        var failed = ProviderPage.Status(works with { Works = false, Message = "Clé refusée." }, "abc");
        Assert.Equal(ProviderCheckState.Failed, failed.State);
        Assert.EndsWith(": Clé refusée.", failed.Sentence, StringComparison.Ordinal);
        Assert.Equal("Échec", ProviderPage.StateTag(failed.State));
    }

    [Fact]
    public void AnotherModelIsNotTestedAgain()
    {
        // Revue Codex : un test ne vaut que pour la clé et le modèle qu'il a interrogés.
        var check = new ProviderCheck { SourceId = "mistral", Works = true, Model = "mistral-medium-latest", Fingerprint = "abc", CheckedAt = Noon, Message = "ok" };
        Assert.Equal(ProviderCheckState.Works, ProviderPage.Status(check, "abc", "mistral-medium-latest").State);
        Assert.Equal(ProviderCheckState.NotTested, ProviderPage.Status(check, "abc", "mistral-large-latest").State);
        var shell = new OpenClickyShellSettings();
        Assert.Equal("mistral-medium-latest", ProviderPage.EffectiveModel(AnswerSource.Mistral, shell, "claude-x"));
        Assert.Equal("claude-x", ProviderPage.EffectiveModel(AnswerSource.Anthropic, shell, "claude-x"));
        Assert.Null(ProviderPage.EffectiveModel(AnswerSource.CodexPlan, shell, "claude-x"));
        var folder = Path.Combine(Path.GetTempPath(), $"pley-checks-{Guid.NewGuid():N}");
        try
        {
            var store = new ProviderCheckStore(Path.Combine(folder, "provider-checks.json"));
            store.Save(check);
            Assert.NotNull(store.Current(AnswerSource.Mistral, "abc", " mistral-medium-latest "));
            Assert.Null(store.Current(AnswerSource.Mistral, "abc", "mistral-large-latest"));
            store.Save(check with { SourceId = "codexPlan", Model = null });
            Assert.NotNull(store.Current(AnswerSource.CodexPlan, "abc", ""));
            Assert.Null(store.Current(AnswerSource.CodexPlan, "abc", "gpt-5.5"));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (DirectoryNotFoundException) { }
        }
    }

    [Fact]
    public void TheModelLineSaysWhichModelIsAsked()
    {
        var shell = new OpenClickyShellSettings();
        Assert.Equal("Modèle : mistral-medium-latest (par défaut)", ProviderPage.ModelSentence(AnswerSource.Mistral, shell, "claude-sonnet-4-6"));
        Assert.Equal("Modèle : claude-sonnet-4-6", ProviderPage.ModelSentence(AnswerSource.Anthropic, shell, "claude-sonnet-4-6"));
        ProviderPage.StoreModel(shell, AnswerSource.Mistral, "  mistral-large-latest ");
        Assert.Equal("mistral-large-latest", ProviderPage.PickedModel(AnswerSource.Mistral, shell));
        Assert.Equal("Modèle : mistral-large-latest", ProviderPage.ModelSentence(AnswerSource.Mistral, shell, "x"));
        ProviderPage.StoreModel(shell, AnswerSource.Mistral, " ");
        Assert.Null(shell.AnswerModels);
        Assert.Equal("Modèle : celui de Codex par défaut", ProviderPage.ModelSentence(AnswerSource.CodexPlan, shell, "x"));
    }

    [Fact]
    public void TheClaudeCodeNoticeShowsOnlyForAnOldSwitchLeftOn()
    {
        Assert.Null(ProviderPage.ClaudeCodeNotice(new OpenClickyShellSettings()));
        Assert.Equal(ProviderCatalog.ClaudeCodeRetiredNote, ProviderPage.ClaudeCodeNotice(new OpenClickyShellSettings { UseClaudeCodePlan = true }));
    }

    [Fact]
    public void ThePageLeadsWithWhoAnswersAndHoldsEveryKindOfProvider()
    {
        var groups = SettingsLayout.Groups.Where(group => group.Page == Core.Settings.DictationSettingsPage.Account).ToList();
        Assert.Equal(["providers.main"], groups[0].ItemIds);
        Assert.Equal(["", "Vos fournisseurs", "Abonnement ChatGPT", "Pley Local (expérimental)", "Fournisseurs avancés"], groups.Select(group => group.Title));
        // Ollama, LM Studio and the person's own server are kept, folded by default (Pierre, 4 December 2026).
        Assert.True(groups.Single(group => group.Title == "Fournisseurs avancés").IsAdvanced);
        // Pley Local is back as an experiment (Pierre, 11 December 2026), in its own group, never folded away.
        Assert.Equal(["providers.local"], groups.Single(group => group.Title == "Pley Local (expérimental)").ItemIds);
        var laidOut = groups.SelectMany(group => group.ItemIds).ToList();
        Assert.Contains("models.ollama", laidOut);
        Assert.Contains("providers.codex", laidOut);
        Assert.Contains("providers.local", laidOut);
        Assert.DoesNotContain("account.claudeCodePlan", laidOut);
        // The assistant's page keeps its line on who answers, which leads here.
        Assert.Equal(Core.Settings.DictationSettingsPage.Clicky, SettingsLayout.DestinationOf("clicky.answerSource").SidebarPage);
    }

    [Fact]
    public void TheClaudeCodeRowIsOnlyForAnOldSwitchLeftOn()
    {
        var settings = new Core.Dictation.DictationSettings(Preferences.InMemory());
        var off = new SettingsCatalog(settings, () => new OpenClickyShellSettings(), () => new AccountCapabilities(AccountKind.SignedOut));
        Assert.DoesNotContain(off.RelevantItems, item => item.Id == "providers.claudeCode");
        Assert.Contains(off.RelevantItems, item => item.Id == "providers.main");
        var on = new SettingsCatalog(settings, () => new OpenClickyShellSettings { UseClaudeCodePlan = true }, () => new AccountCapabilities(AccountKind.SignedOut));
        Assert.Contains(on.RelevantItems, item => item.Id == "providers.claudeCode");
    }

    // MARK: - The ChatGPT plan card

    private static JsonObject Reply(JsonObject request, JsonNode? result) => ScriptedCodexServer.Result(request, result);

    private static string? Method(JsonObject request) => request["method"]?.GetValue<string>();

    private static CodexPlan Plan(ScriptedCodexServer server, string? path = "codex.exe") =>
        new(() => Task.FromResult(path), _ => new CodexAppServerSessions(_ => server, "0.15.0"));

    [Fact]
    public async Task NoCodexIsSaidPlainlyWithoutStartingAnything()
    {
        var server = new ScriptedCodexServer();
        var state = await Plan(server, path: null).ReadAsync();
        Assert.False(state.Installed);
        Assert.Empty(server.Sent);
        Assert.Equal(CodexPlan.NotInstalledSentence, CodexPlan.StateSentence(state));
        var outcome = await Plan(server, path: null).SignInAsync(_ => Assert.Fail("no browser"));
        Assert.False(outcome.SignedIn);
    }

    [Fact]
    public async Task ASignedInPlanShowsItsModelsAndUsage()
    {
        var server = new ScriptedCodexServer
        {
            Script = request => Method(request) switch
            {
                "initialize" => [Reply(request, new JsonObject())],
                "account/read" => [Reply(request, JsonNode.Parse("""{"account":{"type":"chatgpt","email":"x","planType":"plus"}}"""))],
                "model/list" => [Reply(request, JsonNode.Parse("""{"data":[{"model":"gpt-5.5","displayName":"GPT-5.5","inputModalities":["text","image"],"isDefault":true},{"model":"mini","displayName":"Mini","inputModalities":["text"]}]}"""))],
                "account/rateLimits/read" => [Reply(request, JsonNode.Parse("""{"rateLimits":{"primary":{"usedPercent":35}}}"""))],
                _ => [],
            },
        };
        var state = await Plan(server).ReadAsync();
        Assert.True(state.SignedInWithChatGpt);
        Assert.Equal("Compte ChatGPT Plus connecté dans Codex.", CodexPlan.StateSentence(state));
        Assert.Equal("Abonnement utilisé à 35 % sur la période en cours.", CodexPlan.UsageSentence(state.Usage));
        var choices = CodexPlan.ModelChoices(state.Models, picked: null);
        Assert.Equal(["", "gpt-5.5", "mini"], choices.Select(choice => choice.Id));
        Assert.Equal("GPT-5.5 · par défaut", choices[1].Title);
        Assert.Equal("Mini (ne voit pas les images)", choices[2].Title);
        Assert.Contains("(n’est plus proposé)", CodexPlan.ModelChoices(state.Models, "old").Last().Title, StringComparison.Ordinal);
        Assert.True(server.Disposed);
    }

    [Fact]
    public async Task AnApiKeySignInIsNeverTakenForThePlan()
    {
        var server = new ScriptedCodexServer
        {
            Script = request => Method(request) switch
            {
                "initialize" => [Reply(request, new JsonObject())],
                "account/read" => [Reply(request, JsonNode.Parse("""{"account":{"type":"apiKey"}}"""))],
                "model/list" => [Reply(request, JsonNode.Parse("""{"data":[]}"""))],
                _ => [],
            },
        };
        var state = await Plan(server).ReadAsync();
        Assert.False(state.SignedInWithChatGpt);
        Assert.Equal(CodexPlan.ApiKeySentence, CodexPlan.StateSentence(state));
        Assert.DoesNotContain("account/rateLimits/read", server.Methods);
    }

    [Fact]
    public async Task SigningInOpensOnlyOpenAIsPageAndWaitsForCodex()
    {
        var signedIn = false;
        var server = new ScriptedCodexServer();
        server.Script = request => Method(request) switch
        {
            "initialize" => [Reply(request, new JsonObject())],
            "account/login/start" => [Reply(request, JsonNode.Parse("""{"type":"chatgpt","loginId":"l1","authUrl":"https://auth.openai.com/oauth/authorize?x=1"}"""))],
            "account/read" => [Reply(request, JsonNode.Parse(signedIn ? """{"account":{"type":"chatgpt","planType":"pro"}}""" : """{"account":null}"""))],
            _ => [],
        };
        var opened = new List<string>();
        var outcome = await Plan(server).SignInAsync(url =>
        {
            opened.Add(url);
            signedIn = true;
            _ = Task.Run(() => server.Emit(ScriptedCodexServer.Notification("account/login/completed", new JsonObject { ["loginId"] = "l1", ["success"] = true })));
        });
        Assert.True(outcome.SignedIn);
        Assert.Equal("Connecté avec ChatGPT (Pro).", outcome.Sentence);
        Assert.Equal(["https://auth.openai.com/oauth/authorize?x=1"], opened);
    }

    [Fact]
    public async Task ASignInLeftUnfinishedIsCancelledInCodex()
    {
        var server = new ScriptedCodexServer();
        server.Script = request => Method(request) switch
        {
            "initialize" => [Reply(request, new JsonObject())],
            "account/login/start" => [Reply(request, JsonNode.Parse("""{"type":"chatgpt","loginId":"l2","authUrl":"https://auth.openai.com/a"}"""))],
            "account/login/cancel" => [Reply(request, new JsonObject())],
            _ => [],
        };
        var outcome = await Plan(server).SignInAsync(_ => { }, timeout: TimeSpan.FromMilliseconds(200));
        Assert.False(outcome.SignedIn);
        Assert.Contains("pas été terminée à temps", outcome.Sentence, StringComparison.Ordinal);
        Assert.Contains("account/login/cancel", server.Methods);
    }

    [Fact]
    public async Task AFailedSignInSaysWhy()
    {
        var server = new ScriptedCodexServer();
        server.Script = request => Method(request) switch
        {
            "initialize" => [Reply(request, new JsonObject())],
            "account/login/start" => [
                Reply(request, JsonNode.Parse("""{"type":"chatgpt","loginId":"l3","authUrl":"https://auth.openai.com/a"}""")),
                ScriptedCodexServer.Notification("account/login/completed", new JsonObject { ["loginId"] = "l3", ["success"] = false, ["error"] = "accès refusé" }),
            ],
            _ => [],
        };
        var outcome = await Plan(server).SignInAsync(_ => { });
        Assert.False(outcome.SignedIn);
        Assert.Equal("La connexion n’a pas abouti : accès refusé", outcome.Sentence);
    }

    [Fact]
    public void AReachedLimitSaysWhenItComesBack()
    {
        Assert.Null(CodexPlan.UsageSentence(null));
        Assert.StartsWith("Limite de l’abonnement atteinte", CodexPlan.UsageSentence(new CodexUsage(100, null, true)), StringComparison.Ordinal);
        Assert.Contains("de nouveau disponible le 3 déc. à ", CodexPlan.UsageSentence(new CodexUsage(100, Noon.AddYears(-1), true)), StringComparison.Ordinal);
    }
}
