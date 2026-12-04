// Mission G (4 décembre 2026) : les cartes « Personnaliser votre expérience ». Une carte masquée ne revient pas au
// démarrage suivant, « Réafficher » la ramène, une fonction configurée après l’accueil ne propose que sa visite, et rien
// n’est noté pendant l’accueil ni proposé pour ce qui était déjà configuré lors d’une mise à jour.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Setup;

namespace OpenClicky.Core.Tests.Setup;

public sealed class SetupSuggestionsTests
{
    private static readonly Func<SetupFeature, bool> AllTours = _ => true;

    private sealed class FakeCapabilities : ISetupCapabilitiesSource
    {
        public SetupCapabilities Now { get; set; } = SetupCapabilities.None;
        public SetupCapabilities Read() => Now;
    }

    private sealed class FakeActions : ISetupActions
    {
        public List<string> Calls { get; } = [];
        public HashSet<SetupFeature> Tours { get; } = [.. SetupFeatures.All];
        public void Configure(SetupFeature feature) => Calls.Add($"configure:{SetupFeatures.RawValue(feature)}");
        public bool HasTour(SetupFeature feature) => Tours.Contains(feature);
        public void StartTour(SetupFeature feature) => Calls.Add($"tour:{SetupFeatures.RawValue(feature)}");
    }

    private static (SetupSuggestionCenter Center, FakeCapabilities Capabilities, FakeActions Actions, Preferences Preferences) Make(
        bool onboarding = false, Preferences? preferences = null)
    {
        var capabilities = new FakeCapabilities();
        var actions = new FakeActions();
        preferences ??= Preferences.InMemory();
        var inProgress = onboarding;
        return (new SetupSuggestionCenter(preferences, capabilities, actions, () => inProgress), capabilities, actions, preferences);
    }

    private static string Describe(IEnumerable<SetupSuggestion> cards) =>
        string.Join(", ", cards.Select(card => $"{(card.Kind == SetupSuggestionKind.Configure ? "configurer" : "découvrir")}:{SetupFeatures.RawValue(card.Feature)}"));

    [Fact]
    public void ANewInstallationSuggestsTheFourOptionalFeaturesInOrder()
    {
        var cards = SetupSuggestionRules.Cards(SetupSuggestionState.Empty, SetupCapabilities.None, AllTours);
        Assert.Equal("configurer:aiProvider, configurer:speechRecognition, configurer:obsidian, configurer:sync", Describe(cards));
        Assert.All(cards, card =>
        {
            Assert.False(string.IsNullOrWhiteSpace(card.Benefit));
            Assert.False(string.IsNullOrWhiteSpace(card.ActionLabel));
            Assert.StartsWith("Masquer la suggestion", card.DismissName);
        });
    }

    [Fact]
    public void EverythingConfiguredShowsNoCard()
    {
        var (center, capabilities, _, _) = Make();
        capabilities.Now = SetupCapabilities.All;
        Assert.Empty(center.Current());
    }

    [Fact]
    public void ADismissedCardStaysHiddenAfterARestartUntilShownAgain()
    {
        var preferences = Preferences.InMemory();
        var (center, _, _, _) = Make(preferences: preferences);
        var obsidian = center.Current().Single(card => card.Feature == SetupFeature.Obsidian);
        center.Dismiss(obsidian);
        Assert.DoesNotContain(center.Current(), card => card.Feature == SetupFeature.Obsidian);
        Assert.Equal(1, center.DismissedCount);

        // « Redémarrage » : un nouveau centre sur les mêmes préférences.
        var (restarted, _, _, _) = Make(preferences: preferences);
        Assert.DoesNotContain(restarted.Current(), card => card.Feature == SetupFeature.Obsidian);

        restarted.ShowDismissedAgain();
        Assert.Contains(restarted.Current(), card => card.Feature == SetupFeature.Obsidian);
        Assert.Equal(0, restarted.DismissedCount);
    }

    [Fact]
    public void ConfiguringAFeatureLaterOffersOnlyItsTourOnce()
    {
        var (center, capabilities, actions, _) = Make();
        Assert.Equal(4, center.Current().Count);

        capabilities.Now = SetupCapabilities.None with { HasAiProvider = true };
        var cards = center.Current();
        Assert.Equal("découvrir:aiProvider, configurer:speechRecognition, configurer:obsidian, configurer:sync", Describe(cards));

        center.Act(cards[0]);
        Assert.Equal(["tour:aiProvider"], actions.Calls);
        Assert.DoesNotContain(center.Current(), card => card.Feature == SetupFeature.AiProvider);
    }

    [Fact]
    public void ADismissedSetupCardStillOffersTheTourOnceTheFeatureIsConfigured()
    {
        var (center, capabilities, _, _) = Make();
        center.Dismiss(center.Current().Single(card => card.Feature == SetupFeature.SpeechRecognition));
        capabilities.Now = SetupCapabilities.None with { HasSpeechRecognition = true };
        Assert.Contains(center.Current(), card => card is { Feature: SetupFeature.SpeechRecognition, Kind: SetupSuggestionKind.Discover });
    }

    [Fact]
    public void ATourDismissedWithTheCrossIsNotOfferedAgain()
    {
        var (center, capabilities, actions, _) = Make();
        _ = center.Current();
        capabilities.Now = SetupCapabilities.None with { HasSync = true };
        var tour = center.Current().Single(card => card.Feature == SetupFeature.Sync);
        Assert.Equal(SetupSuggestionKind.Discover, tour.Kind);
        center.Dismiss(tour);
        Assert.DoesNotContain(center.Current(), card => card.Feature == SetupFeature.Sync);
        Assert.Empty(actions.Calls);
        // « Réafficher » ramène les cartes de configuration masquées, jamais une visite.
        center.ShowDismissedAgain();
        Assert.DoesNotContain(center.Current(), card => card.Feature == SetupFeature.Sync);
    }

    [Fact]
    public void NothingIsNotedDuringTheWelcomeTourSoItsSetupOffersNoTour()
    {
        var preferences = Preferences.InMemory();
        var (during, capabilities, _, _) = Make(onboarding: true, preferences: preferences);
        // Pendant l’accueil, les cartes de configuration restent visibles dans les paramètres…
        Assert.Equal(4, during.Current().Count);
        // … mais rien n’est noté : l’IA configurée dans l’accueil ne repropose pas sa visite.
        Assert.False(preferences.Contains(SetupSuggestionStore.PreferenceKey));
        capabilities.Now = SetupCapabilities.None with { HasAiProvider = true };
        Assert.DoesNotContain(during.Current(), card => card.Feature == SetupFeature.AiProvider);

        var (after, afterCapabilities, _, _) = Make(preferences: preferences);
        afterCapabilities.Now = capabilities.Now;
        Assert.DoesNotContain(after.Current(), card => card.Feature == SetupFeature.AiProvider);
    }

    [Fact]
    public void AnUpdatedProfileWithEverythingConfiguredNeverGetsATour()
    {
        var (center, capabilities, _, preferences) = Make();
        capabilities.Now = SetupCapabilities.All;
        Assert.Empty(center.Current());
        // Rien ne manque : rien n’est écrit.
        Assert.False(preferences.Contains(SetupSuggestionStore.PreferenceKey));

        // La clé est retirée puis remise : la carte de configuration, puis la visite.
        capabilities.Now = SetupCapabilities.All with { HasAiProvider = false };
        Assert.Equal("configurer:aiProvider", Describe(center.Current()));
        capabilities.Now = SetupCapabilities.All;
        Assert.Equal("découvrir:aiProvider", Describe(center.Current()));
    }

    [Fact]
    public void WithoutATourTheConfiguredFeatureShowsNothing()
    {
        var (center, capabilities, actions, _) = Make();
        actions.Tours.Remove(SetupFeature.Obsidian);
        _ = center.Current();
        capabilities.Now = SetupCapabilities.None with { HasObsidian = true };
        Assert.DoesNotContain(center.Current(), card => card.Feature == SetupFeature.Obsidian);
    }

    [Fact]
    public void TheSetupButtonOpensTheConfigurationWithoutHidingTheCard()
    {
        var (center, _, actions, _) = Make();
        var ai = center.Current()[0];
        center.Act(ai);
        Assert.Equal(["configure:aiProvider"], actions.Calls);
        Assert.Contains(center.Current(), card => card.Feature == SetupFeature.AiProvider);
    }

    [Fact]
    public void ChangedIsRaisedOnlyWhenSomethingChanges()
    {
        var (center, _, _, _) = Make();
        var raised = 0;
        center.Changed += () => raised++;
        var sync = center.Current().Single(card => card.Feature == SetupFeature.Sync);
        center.Dismiss(sync);
        center.Dismiss(sync);
        center.ShowDismissedAgain();
        center.ShowDismissedAgain();
        Assert.Equal(2, raised);
        center.NotifyCapabilitiesChanged();
        Assert.Equal(3, raised);
    }

    [Fact]
    public void ObservingWithNothingNewKeepsTheSameState()
    {
        var state = SetupSuggestionRules.Observe(SetupSuggestionState.Empty, SetupCapabilities.None, onboardingInProgress: false);
        Assert.Equal(4, state.SeenMissing.Length);
        Assert.Same(state, SetupSuggestionRules.Observe(state, SetupCapabilities.None, onboardingInProgress: false));
        Assert.Same(state, SetupSuggestionRules.Observe(state, SetupCapabilities.All, onboardingInProgress: false));
    }

    [Fact]
    public void UnknownOrUnreadableStoredValuesAreIgnored()
    {
        var preferences = Preferences.InMemory();
        preferences.SetJson(SetupSuggestionStore.PreferenceKey, new { version = 9, dismissed = new[] { "obsidian", "hologram" }, seenMissing = new[] { "teleport" } });
        var (center, _, _, _) = Make(preferences: preferences);
        Assert.Equal(1, center.DismissedCount);
        Assert.Equal("configurer:aiProvider, configurer:speechRecognition, configurer:sync", Describe(center.Current()));

        var broken = Preferences.InMemory();
        broken.Set(SetupSuggestionStore.PreferenceKey, "pas du JSON");
        var (fresh, _, _, _) = Make(preferences: broken);
        Assert.Equal(4, fresh.Current().Count);
    }

    [Fact]
    public void AFailingCapabilityReadCountsAsNotConfigured()
    {
        var source = new DelegateSetupCapabilities(() => true, () => throw new IOException("disque"), () => false, () => true);
        Assert.Equal(new SetupCapabilities(true, false, false, true), source.Read());
    }

    [Fact]
    public void AFailingOnboardingReadNotesNothing()
    {
        var preferences = Preferences.InMemory();
        var center = new SetupSuggestionCenter(preferences, new FakeCapabilities(), new FakeActions(), () => throw new InvalidOperationException());
        Assert.Equal(4, center.Current().Count);
        Assert.False(preferences.Contains(SetupSuggestionStore.PreferenceKey));
    }

    [Fact]
    public void TheIslandToolTipCountsTheCards()
    {
        Assert.Equal("Personnaliser votre expérience", SetupSuggestionTexts.IslandToolTip(0));
        Assert.Equal("Personnaliser votre expérience : 1 suggestion", SetupSuggestionTexts.IslandToolTip(1));
        Assert.Equal("Personnaliser votre expérience : 3 suggestions", SetupSuggestionTexts.IslandToolTip(3));
    }

    [Fact]
    public void RawValuesRoundTrip()
    {
        foreach (var feature in SetupFeatures.All) Assert.Equal(feature, SetupFeatures.FromRaw(SetupFeatures.RawValue(feature)));
        Assert.Null(SetupFeatures.FromRaw("pleyLocal"));
    }

    [Fact]
    public void NoTextMentionsTheRemovedLocalAssistant()
    {
        var texts = SetupFeatures.All.SelectMany(feature => new[] { SetupSuggestionTexts.Configure(feature), SetupSuggestionTexts.Discover(feature) })
            .SelectMany(card => new[] { card.Title, card.Benefit, card.ActionLabel });
        Assert.All(texts, text =>
        {
            Assert.DoesNotContain("Pley Local", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("llama", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Parakeet", text, StringComparison.OrdinalIgnoreCase);
        });
    }
}
