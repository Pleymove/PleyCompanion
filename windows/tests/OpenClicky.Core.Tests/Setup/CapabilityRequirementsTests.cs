// Mission G : la cohérence de l’application selon ce qui est configuré. Sans IA, le launcher, la dictée brute, les notes,
// les liens rapides, les extraits et le presse-papiers restent entiers ; sans Obsidian, les notes restent locales ; une
// fonction qui demande une configuration absente dit pourquoi et propose de la faire. Les avis sont placés dans les pages.

using OpenClicky.Core.Settings;
using OpenClicky.Core.Setup;

namespace OpenClicky.Core.Tests.Setup;

public sealed class CapabilityRequirementsTests
{
    [Fact]
    public void TheEverydayToolsNeedNothing()
    {
        AppFunction[] everyday = [AppFunction.Launcher, AppFunction.RawDictation, AppFunction.Notes, AppFunction.Quicklinks,
            AppFunction.Snippets, AppFunction.ClipboardHistory, AppFunction.FileSearch];
        Assert.Equal(everyday, CapabilityRequirements.WorkWithoutSetup);
        Assert.All(everyday, function => Assert.True(CapabilityRequirements.IsAvailable(function, SetupCapabilities.None)));
    }

    [Theory]
    [InlineData(AppFunction.AssistantWritten)]
    [InlineData(AppFunction.ScreenQuestion)]
    [InlineData(AppFunction.MarkArea)]
    [InlineData(AppFunction.Drawings)]
    [InlineData(AppFunction.PointerGuidance)]
    [InlineData(AppFunction.SmartDictation)]
    public void TheAiFunctionsExplainWhatIsMissingAndHowToFixIt(AppFunction function)
    {
        var missing = CapabilityRequirements.Missing(function, SetupCapabilities.None with { HasSpeechRecognition = true, HasObsidian = true });
        Assert.NotNull(missing);
        Assert.Equal(SetupFeature.AiProvider, missing.Needs);
        Assert.Equal("Configurer un fournisseur IA", missing.ActionLabel);
        Assert.StartsWith(CapabilityRequirements.Name(function), missing.Explanation);
        Assert.Contains("fonctionnent déjà sans IA", missing.Explanation);
        Assert.Null(CapabilityRequirements.Missing(function, SetupCapabilities.None with { HasAiProvider = true }));
    }

    [Fact]
    public void TalkingToTheAssistantNeedsItToAnswerFirstThenToHear()
    {
        Assert.Equal(SetupFeature.AiProvider, CapabilityRequirements.Missing(AppFunction.AssistantVoice, SetupCapabilities.None)!.Needs);
        var noModel = CapabilityRequirements.Missing(AppFunction.AssistantVoice, SetupCapabilities.None with { HasAiProvider = true });
        Assert.Equal(SetupFeature.SpeechRecognition, noModel!.Needs);
        Assert.Contains("Double Ctrl", noModel.Explanation);
        Assert.Null(CapabilityRequirements.Missing(AppFunction.AssistantVoice, SetupCapabilities.All));
    }

    [Fact]
    public void WithoutObsidianNotesStayLocalButTasksAskForAVault()
    {
        Assert.True(CapabilityRequirements.IsAvailable(AppFunction.Notes, SetupCapabilities.All with { HasObsidian = false }));
        var tasks = CapabilityRequirements.Missing(AppFunction.Tasks, SetupCapabilities.All with { HasObsidian = false });
        Assert.Equal(SetupFeature.Obsidian, tasks!.Needs);
        Assert.Equal("Pley Tasks s’appuie sur un coffre Obsidian. Vos notes Pley Notes, elles, fonctionnent déjà sans Obsidian.", tasks.Explanation);
        Assert.StartsWith("La mémoire dans Obsidian s’appuie", CapabilityRequirements.Missing(AppFunction.ObsidianMemory, SetupCapabilities.None)!.Explanation);
    }

    [Fact]
    public void PluralNamesTakeAPluralVerb()
    {
        Assert.StartsWith("Les dessins explicatifs demandent un fournisseur IA.", CapabilityRequirements.Missing(AppFunction.Drawings, SetupCapabilities.None)!.Explanation);
        Assert.StartsWith("L’assistant écrit demande un fournisseur IA.", CapabilityRequirements.Missing(AppFunction.AssistantWritten, SetupCapabilities.None)!.Explanation);
    }

    [Fact]
    public void NoExplanationMentionsTheRemovedLocalAssistant()
    {
        foreach (var function in Enum.GetValues<AppFunction>())
        foreach (var feature in SetupFeatures.All)
        {
            var missing = CapabilityRequirements.Missing(function, SetupCapabilities.All.With(feature, false));
            if (missing is null) continue;
            Assert.DoesNotContain("Pley Local", missing.Explanation);
            Assert.DoesNotContain("modèle local", missing.Explanation);
        }
    }

    [Fact]
    public void AQuestionWithNothingToAnswerItStopsBeforeAnyCapture()
    {
        var unavailable = OpenClicky.Core.Providers.ProviderRoute.Unavailable("Ajoutez un fournisseur IA.");
        Assert.Equal("Ajoutez un fournisseur IA.", CapabilityRequirements.AskBlockedSentence(unavailable, hostedAccountsEnabled: false));
        // Le compte hébergé d’OpenClicky peut encore créer un invité : la question continue comme avant.
        Assert.Null(CapabilityRequirements.AskBlockedSentence(unavailable, hostedAccountsEnabled: true));
        Assert.Null(CapabilityRequirements.AskBlockedSentence(OpenClicky.Core.Providers.ProviderRoute.AnthropicDirect, hostedAccountsEnabled: false));
        Assert.Null(CapabilityRequirements.AskBlockedSentence(
            OpenClicky.Core.Providers.ProviderRoute.AnswerProvider(OpenClicky.Core.Providers.AnswerSource.OpenAI), hostedAccountsEnabled: false));
    }

    [Fact]
    public void TheTrayHintOnlyOffersWhatWorksNow()
    {
        Assert.Equal("Maintenez Ctrl + Win pour parler · Ctrl droit pour dicter", CapabilityRequirements.ShortcutHint(SetupCapabilities.All, "Ctrl droit"));
        Assert.Equal("Double Ctrl pour écrire à l’assistant · Ctrl droit pour dicter",
            CapabilityRequirements.ShortcutHint(SetupCapabilities.None with { HasAiProvider = true }, "Ctrl droit"));
        Assert.Equal("Alt + Espace pour le launcher · Ctrl droit pour dicter", CapabilityRequirements.ShortcutHint(SetupCapabilities.None, "Ctrl droit"));
        Assert.Equal("Alt + Espace pour le launcher · Ctrl droit pour dicter",
            CapabilityRequirements.ShortcutHint(SetupCapabilities.None with { HasSpeechRecognition = true }, "Ctrl droit"));
    }

    [Fact]
    public void TheIslandExplanationOnlyPromisesTheAssistantWhenItAnswers()
    {
        var key = OpenClicky.Core.Shortcuts.DictationHotkey.RightControl;
        Assert.Equal(OpenClicky.Core.Companion.IslandTexts.ExplainMessage(key), CapabilityRequirements.ExplainMessage(SetupCapabilities.All, key));
        var withoutAi = CapabilityRequirements.ExplainMessage(SetupCapabilities.None, key, "Dyna");
        Assert.StartsWith("Bonjour, je suis Dyna. Maintenez Ctrl droit pour dicter", withoutAi);
        Assert.Contains("Alt + Espace", withoutAi);
        Assert.Contains("Paramètres › Fournisseurs IA", withoutAi);
        Assert.DoesNotContain("Windows", withoutAi);
        Assert.DoesNotContain("agent", withoutAi);
    }

    [Fact]
    public void TheSettingsRowsArePlacedWhereTheyBelong()
    {
        Assert.Equal(DictationDestination.Of(DictationSettingsPage.General), SettingsLayout.DestinationOf(SetupSettingsItems.SuggestionsId));
        Assert.Equal(DictationDestination.Of(DictationSettingsPage.General), SettingsLayout.DestinationOf(SetupSettingsItems.ShowAgainId));
        Assert.Equal(DictationDestination.Of(DictationSettingsPage.Clicky, "Talking"), SettingsLayout.DestinationOf(SetupSettingsItems.NeedsAiTalkingId));
        Assert.Equal(DictationDestination.Of(DictationSettingsPage.Clicky, "Dessins"), SettingsLayout.DestinationOf(SetupSettingsItems.NeedsAiDrawingsId));
        // Les cartes ouvrent la page Général ; l’avis est la première ligne de sa section.
        var general = SettingsLayout.Groups.First(group => group.Page == DictationSettingsPage.General);
        Assert.Equal([SetupSettingsItems.SuggestionsId], general.ItemIds);
        Assert.Equal(SetupSettingsItems.NeedsAiTalkingId, SettingsLayout.Groups.First(group => group.Title == "Talking").ItemIds[0]);
    }

    [Fact]
    public void TheRowsOnlyShowWhenTheyHaveSomethingToSay()
    {
        var none = SetupSettingsItems.Items(() => null);
        Assert.All(none, item => Assert.False(item.IsRelevant()));

        var capabilities = SetupCapabilities.All;
        var center = new SetupSuggestionCenter(OpenClicky.Core.Configuration.Preferences.InMemory(), new DelegateSetupCapabilities(
                () => capabilities.HasAiProvider, () => capabilities.HasSpeechRecognition, () => capabilities.HasObsidian, () => capabilities.HasSync),
            new DelegateSetupActions(_ => { }, new SetupTourRegistry()), () => false);
        var items = SetupSettingsItems.Items(() => center).ToDictionary(item => item.Id);
        Assert.False(items[SetupSettingsItems.SuggestionsId].IsRelevant());
        Assert.True(items[SetupSettingsItems.ShowAgainId].IsRelevant());
        Assert.False(items[SetupSettingsItems.NeedsAiTalkingId].IsRelevant());

        capabilities = SetupCapabilities.All with { HasAiProvider = false };
        Assert.True(items[SetupSettingsItems.SuggestionsId].IsRelevant());
        Assert.True(items[SetupSettingsItems.NeedsAiTalkingId].IsRelevant());
        Assert.True(items[SetupSettingsItems.NeedsAiDrawingsId].IsRelevant());
    }
}
