// L’accueil refait le 4 décembre 2026 : sept étapes, visites relançables une à une, progression gardée (étapes vues,
// passées, réussies), reprise après interruption, jamais d’ouverture après une mise à jour, états de l’accueil précédent
// ramenés aux nouvelles étapes, défi « Découvrir Pley » du launcher, note de démonstration et récapitulatif de fin.

using System.Text.RegularExpressions;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Core.Tests.Onboarding;

public class OnboardingPlanTests
{
    [Fact]
    public void TheGeneralTourHasTheSevenStepsInOrder()
    {
        Assert.Equal(
            [OnboardingStep.Welcome, OnboardingStep.Launcher, OnboardingStep.Voice, OnboardingStep.Notes, OnboardingStep.Ai, OnboardingStep.Memory, OnboardingStep.Finish],
            OnboardingSteps.Plan(OnboardingTour.General));
    }

    [Fact]
    public void EachSingleTourHasItsOwnStepOnly()
    {
        Assert.Equal([OnboardingStep.Ai], OnboardingSteps.Plan(OnboardingTour.Ai));
        Assert.Equal([OnboardingStep.Memory], OnboardingSteps.Plan(OnboardingTour.Obsidian));
        Assert.Equal([OnboardingStep.Voice], OnboardingSteps.Plan(OnboardingTour.Voice));
    }

    [Fact]
    public void OnlyWelcomeAndFinishCannotBeSkipped()
    {
        Assert.False(OnboardingSteps.IsOptional(OnboardingStep.Welcome));
        Assert.False(OnboardingSteps.IsOptional(OnboardingStep.Finish));
        foreach (var step in new[] { OnboardingStep.Launcher, OnboardingStep.Voice, OnboardingStep.Notes, OnboardingStep.Ai, OnboardingStep.Memory })
            Assert.True(OnboardingSteps.IsOptional(step), step.ToString());
    }

    [Fact]
    public void RawValuesRoundTripAndUnknownOnesAreIgnored()
    {
        foreach (var step in Enum.GetValues<OnboardingStep>())
            Assert.Equal(step, OnboardingSteps.StepFromRaw(OnboardingSteps.RawValue(step)));
        foreach (var tour in Enum.GetValues<OnboardingTour>())
            Assert.Equal(tour, OnboardingSteps.TourFromRaw(OnboardingSteps.RawValue(tour)));
        Assert.Null(OnboardingSteps.StepFromRaw("inconnue"));
        Assert.Null(OnboardingSteps.StepFromRaw(null));
        Assert.Equal(OnboardingTour.General, OnboardingSteps.TourFromRaw(null));
        Assert.Equal(OnboardingTour.General, OnboardingSteps.TourFromRaw("inconnue"));
    }

    [Theory]
    [InlineData("provider", OnboardingStep.Ai)]
    [InlineData("assistant", OnboardingStep.Ai)]
    [InlineData("cursor", OnboardingStep.Ai)]
    [InlineData("hardware", OnboardingStep.Voice)]
    [InlineData("voiceModels", OnboardingStep.Voice)]
    [InlineData("microphone", OnboardingStep.Voice)]
    [InlineData("raycastImport", OnboardingStep.Launcher)]
    [InlineData("obsidian", OnboardingStep.Memory)]
    [InlineData("sync", OnboardingStep.Memory)]
    [InlineData("privacy", OnboardingStep.Finish)]
    public void TheStepsOfThePreviousWelcomeMapToTheirReplacement(string legacy, OnboardingStep expected) =>
        Assert.Equal(expected, OnboardingSteps.StepFromRaw(legacy));
}

public class OnboardingLaunchTests
{
    [Fact]
    public void ANewInstallationStartsTheTourAndAnExistingProfileNeverDoes()
    {
        Assert.Equal(OnboardingLaunch.StartFresh, OnboardingLaunchPolicy.Decide(profileIsNew: true, state: null, isAutomatedRun: false));
        // Une mise à jour : profil existant sans état d’accueil.
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(profileIsNew: false, state: null, isAutomatedRun: false));
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(profileIsNew: true, state: null, isAutomatedRun: true));
    }

    [Fact]
    public void APreviousWelcomeAlreadyFinishedNeverOpensAgainAfterTheUpdate()
    {
        var legacy = new OnboardingState { Version = 1, Status = "completed", Step = "privacy", Modules = ["provider"] };
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, legacy, false));
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, legacy with { Status = "dismissed" }, false));
    }

    [Fact]
    public void AnInterruptedTourResumesAtMostTwiceThenWaits()
    {
        var state = new OnboardingState { Status = "paused", Step = "notes" };
        Assert.Equal(OnboardingLaunch.Resume, OnboardingLaunchPolicy.Decide(false, state, false));
        Assert.Equal(OnboardingLaunch.Resume, OnboardingLaunchPolicy.Decide(false, state with { AutomaticResumes = 1 }, false));
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, state with { AutomaticResumes = 2 }, false));
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, state with { Origin = OnboardingLaunchPolicy.ReplayOrigin }, false));
    }
}

public class OnboardingSessionTests
{
    private static (OnboardingStore Store, Preferences Preferences) NewStore()
    {
        var preferences = Preferences.InMemory();
        return (OnboardingStore.For(preferences, OnboardingTour.General), preferences);
    }

    [Fact]
    public void ANewInstallationWalksThroughToTheEndAndIsRecordedAsCompleted()
    {
        var (store, _) = NewStore();
        var session = OnboardingSession.Start(store, isReplay: false);
        Assert.Equal(OnboardingStep.Welcome, session.Current);
        Assert.Equal("Étape 1 sur 7", session.Progress);
        Assert.False(session.CanSkip);
        for (var index = 0; index < 6; index++) session.Next();
        Assert.Equal(OnboardingStep.Finish, session.Current);
        Assert.True(session.IsLast);
        Assert.False(session.CanSkip);
        session.Next();
        Assert.Equal(OnboardingStatus.Completed, store.Load()!.StatusValue);
        Assert.Equal("general", store.Load()!.Tour);
        Assert.Equal(OnboardingState.CurrentVersion, store.Load()!.Version);
    }

    [Fact]
    public void FinishEndsFromAnyStepAndSkipOnlyWorksOnOptionalSteps()
    {
        var (store, _) = NewStore();
        var session = OnboardingSession.Start(store, isReplay: false);
        session.Skip();
        Assert.Equal(OnboardingStep.Welcome, session.Current);
        session.Next();
        session.Skip();
        Assert.Equal(OnboardingStep.Voice, session.Current);
        Assert.True(session.WasSkipped(OnboardingStep.Launcher));
        session.Finish();
        Assert.Equal(OnboardingStatus.Completed, session.Status);
        Assert.True(session.WasDone(OnboardingStep.Voice));
    }

    [Fact]
    public void ClosingMidwayKeepsTheStepTheSkippedAndTheAchievedSteps()
    {
        var (store, _) = NewStore();
        var session = OnboardingSession.Start(store, isReplay: false);
        session.Next();
        Assert.True(session.Achieve(OnboardingStep.Launcher));
        session.Next();
        session.Skip();
        session.DemoNoteId = "note-1";
        session.Later();

        var saved = store.Load()!;
        Assert.Equal("paused", saved.Status);
        Assert.Equal("notes", saved.Step);
        Assert.Equal(["launcher"], saved.Achieved);
        Assert.Equal(["voice"], saved.Skipped);
        Assert.Equal("note-1", saved.DemoNote);

        var resumed = OnboardingSession.Resume(store, saved, automatic: true);
        Assert.Equal(OnboardingStep.Notes, resumed.Current);
        Assert.True(resumed.WasAchieved(OnboardingStep.Launcher));
        Assert.True(resumed.WasSkipped(OnboardingStep.Voice));
        Assert.Equal("note-1", resumed.DemoNoteId);
        Assert.Equal(1, store.Load()!.AutomaticResumes);
    }

    [Fact]
    public void AnAchievementCountsOnceEvenWhenTheStepIsNotShown()
    {
        var (store, _) = NewStore();
        var session = OnboardingSession.Start(store, isReplay: false);
        var raised = new List<OnboardingStep>();
        session.Achieved += raised.Add;
        Assert.True(session.Achieve(OnboardingStep.Launcher));
        Assert.False(session.Achieve(OnboardingStep.Launcher));
        Assert.Equal([OnboardingStep.Launcher], raised);
        Assert.Equal(OnboardingStep.Welcome, session.Current);
        session.Dismiss();
        Assert.False(session.Achieve(OnboardingStep.Notes));
    }

    [Fact]
    public void AReplayStartsOverKeepsAchievementsAndNeverTouchesTheSettings()
    {
        var (store, preferences) = NewStore();
        preferences.Set("dictation.key", "rightShift");
        var first = OnboardingSession.Start(store, isReplay: false);
        first.Achieve(OnboardingStep.Notes);
        first.Voice = false;
        first.Dismiss();

        var replay = OnboardingSession.Start(store, isReplay: true);
        Assert.Equal(OnboardingStep.Welcome, replay.Current);
        Assert.Equal(OnboardingLaunchPolicy.ReplayOrigin, replay.Origin);
        Assert.True(replay.WasAchieved(OnboardingStep.Notes));
        Assert.False(replay.Voice);
        Assert.Equal("rightShift", preferences.GetString("dictation.key"));
        replay.Later();
        Assert.Equal(OnboardingLaunch.None, OnboardingLaunchPolicy.Decide(false, store.Load(), false));
    }

    [Fact]
    public void ASingleTourHasItsOwnKeyAndNeverOverwritesTheGeneralProgress()
    {
        var preferences = Preferences.InMemory();
        var general = OnboardingSession.Start(OnboardingStore.For(preferences, OnboardingTour.General), isReplay: false);
        general.Next();
        general.Next();
        general.Later();

        var aiStore = OnboardingStore.For(preferences, OnboardingTour.Ai);
        Assert.Equal("pley.onboarding.ai", aiStore.Key);
        var ai = OnboardingSession.Start(aiStore, isReplay: true, OnboardingTour.Ai);
        Assert.Equal(OnboardingStep.Ai, ai.Current);
        Assert.True(ai.IsLast);
        ai.Next();
        Assert.Equal(OnboardingStatus.Completed, ai.Status);

        var saved = OnboardingStore.For(preferences, OnboardingTour.General).Load()!;
        Assert.Equal("voice", saved.Step);
        Assert.Equal("paused", saved.Status);
        Assert.Equal("ai", aiStore.Load()!.Tour);
    }

    [Fact]
    public void ThePreviousWelcomeResumesOnTheStepThatReplacesIt()
    {
        var (store, _) = NewStore();
        var legacy = new OnboardingState
        {
            Version = 1,
            Status = "inProgress",
            Step = "microphone",
            Modules = ["provider", "voice", "launcher"],
            Done = ["welcome", "provider", "hardware"],
            Skipped = ["voiceModels"],
        };
        var session = OnboardingSession.Resume(store, legacy, automatic: true);
        Assert.Equal(OnboardingStep.Voice, session.Current);
        Assert.Equal(OnboardingTour.General, session.Tour);
        Assert.True(session.WasDone(OnboardingStep.Ai));
        Assert.True(session.WasDone(OnboardingStep.Voice));
        Assert.False(session.WasSkipped(OnboardingStep.Voice));
        Assert.Null(store.Load()!.Modules);
    }

    [Fact]
    public void BackAndGoToStayInsideTheTour()
    {
        var (store, _) = NewStore();
        var session = OnboardingSession.Start(store, isReplay: false);
        session.Back();
        Assert.Equal(OnboardingStep.Welcome, session.Current);
        session.GoTo(OnboardingStep.Notes);
        Assert.Equal(OnboardingStep.Notes, session.Current);
        session.Back();
        Assert.Equal(OnboardingStep.Voice, session.Current);

        var ai = OnboardingSession.Start(OnboardingStore.For(Preferences.InMemory(), OnboardingTour.Ai), isReplay: true, OnboardingTour.Ai);
        ai.GoTo(OnboardingStep.Notes);
        Assert.Equal(OnboardingStep.Ai, ai.Current);
    }
}

public class OnboardingTextTests
{
    // Mots anglais qui trahiraient un texte non traduit.
    private static readonly Regex English = new(@"\b(the|your|you|and|with|click|settings|welcome|press|hold|next|skip|later)\b", RegexOptions.IgnoreCase);

    [Theory]
    [InlineData(DictationHotkey.RightControl)]
    [InlineData(DictationHotkey.RightShift)]
    public void EveryPageIsInFrenchAndNamesThePersonsKeys(DictationHotkey key)
    {
        foreach (var step in Enum.GetValues<OnboardingStep>())
        {
            var page = OnboardingTexts.For(step, key);
            var all = string.Join(" ", [page.Title, page.Lead, page.Spoken, .. page.Points, .. page.Shortcuts.Select(shortcut => shortcut.Action)]);
            Assert.False(English.IsMatch(all), $"{step}: {English.Match(all).Value}");
            Assert.DoesNotContain("OpenClicky", all, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Clicky", all, StringComparison.Ordinal);
            Assert.DoesNotContain("Parakeet", all, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(page.Spoken));
            Assert.True(page.Spoken.Length < 160, $"{step}: la phrase dite est trop longue");
        }
        var dictateKey = key == DictationHotkey.RightShift ? "Maj droite" : "Ctrl droit";
        Assert.Contains(dictateKey, OnboardingTexts.For(OnboardingStep.Voice, key).Spoken);
        Assert.Contains(OnboardingTexts.For(OnboardingStep.Finish, key).Shortcuts, shortcut => shortcut.Keys == dictateKey);
    }

    [Fact]
    public void TheWelcomeSaysItWorksWithoutAiOrObsidian()
    {
        var page = OnboardingTexts.For(OnboardingStep.Welcome, DictationHotkey.RightControl);
        Assert.Contains(OnboardingTexts.Tagline, page.Lead);
        Assert.Contains(page.Points, point => point.Contains("sans fournisseur IA ni Obsidian", StringComparison.Ordinal));
        Assert.DoesNotContain("Pley Local", string.Join(" ", page.Points), StringComparison.Ordinal);
    }

    [Fact]
    public void TheEyebrowNamesTheStepAndItsPlace()
    {
        Assert.Equal("ÉTAPE 2 SUR 7 · LAUNCHER", OnboardingTexts.Eyebrow(1, 7, OnboardingStep.Launcher));
        Assert.Equal("IA", OnboardingTexts.Eyebrow(0, 1, OnboardingStep.Ai));
    }
}

public class DiscoverPleyLauncherTests
{
    [Theory]
    [InlineData("Découvrir Pley")]
    [InlineData("decouvrir pley")]
    [InlineData("découvrir")]
    [InlineData("Pley")]
    [InlineData("démonstration")]
    public void ARealSearchFindsTheCommand(string typed)
    {
        var provider = new DiscoverPleyLauncherProvider(() => { });
        var row = Assert.Single(provider.Search(new LauncherQuery(typed)));
        Assert.Equal(DiscoverPleyLauncherProvider.ItemId, row.Id);
        Assert.Equal("Découvrir Pley", row.Title);
        Assert.True(row.Score >= DiscoverPleyLauncherProvider.MinimumScore);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("d")]
    [InlineData("calc")]
    [InlineData("notepad")]
    public void NothingTypedOrAnotherSearchHidesIt(string typed) =>
        Assert.Empty(new DiscoverPleyLauncherProvider(() => { }).Search(new LauncherQuery(typed)));

    [Fact]
    public void RunningItOnlyCallsBackAndOpensNothing()
    {
        var calls = 0;
        var provider = new DiscoverPleyLauncherProvider(() => calls++);
        var row = provider.Search(new LauncherQuery("Découvrir Pley")).Single();
        row.Primary.Run(new LauncherInvocation(0, new LauncherQuery("Découvrir Pley")));
        Assert.Equal(1, calls);
        Assert.Null(row.Secondary);
        Assert.Empty(row.Actions);
        Assert.False(row.Primary.KeepOpen);
        Assert.NotNull(provider.Find(DiscoverPleyLauncherProvider.ItemId));
        Assert.Null(provider.Find("autre:1"));
    }

    [Fact]
    public void TheDefaultCallbackGoesThroughTheHub()
    {
        var before = OnboardingHub.DiscoveredCount;
        var heard = 0;
        var previous = OnboardingHub.Discovered;
        OnboardingHub.Discovered = () => heard++;
        try
        {
            var row = new DiscoverPleyLauncherProvider().Search(new LauncherQuery("Découvrir Pley")).Single();
            row.Primary.Run(new LauncherInvocation(0, new LauncherQuery("Découvrir Pley")));
        }
        finally
        {
            OnboardingHub.Discovered = previous;
        }
        Assert.Equal(1, heard);
        Assert.Equal(before + 1, OnboardingHub.DiscoveredCount);
    }
}

public class OnboardingHubTests
{
    [Fact]
    public void ASingleTourNeedsTheTourEntryAndTheGeneralOneFallsBackToPresent()
    {
        var previousPresent = OnboardingHub.Present;
        var previousTour = OnboardingHub.PresentTour;
        try
        {
            OnboardingHub.PresentTour = null;
            var launches = new List<OnboardingLaunch>();
            OnboardingHub.Present = launches.Add;
            Assert.True(OnboardingHub.TryReplay());
            Assert.False(OnboardingHub.TryReplay(OnboardingTour.Ai));
            Assert.Equal([OnboardingLaunch.Replay], launches);

            var tours = new List<OnboardingTour>();
            OnboardingHub.PresentTour = tours.Add;
            Assert.True(OnboardingHub.TryReplay(OnboardingTour.Obsidian));
            Assert.True(OnboardingHub.TryReplay());
            Assert.Equal([OnboardingTour.Obsidian, OnboardingTour.General], tours);
        }
        finally
        {
            OnboardingHub.Present = previousPresent;
            OnboardingHub.PresentTour = previousTour;
        }
    }
}

public class OnboardingDemoNoteTests
{
    private static PleyNote Note(string id, NoteOrigin origin = NoteOrigin.Personal, int minutes = 0, bool deleted = false) => new()
    {
        Id = id,
        Content = id,
        Origin = origin,
        CreatedAt = DateTimeOffset.UnixEpoch.AddMinutes(minutes),
        DeletedAt = deleted ? DateTimeOffset.UnixEpoch : null,
    };

    [Fact]
    public void OnlyANewPersonalNoteIsTakenTheMostRecentFirst()
    {
        var before = new HashSet<string> { "ancienne" };
        var now = new[]
        {
            Note("ancienne", minutes: 9),
            Note("reponse", NoteOrigin.Assistant, minutes: 8),
            Note("corbeille", minutes: 7, deleted: true),
            Note(PleyNotesStore.ScratchpadId, minutes: 6),
            Note("nouvelle-1", minutes: 1),
            Note("nouvelle-2", minutes: 2),
        };
        Assert.Equal("nouvelle-2", OnboardingDemoNote.NewPersonalNote(before, now)?.Id);
        Assert.Null(OnboardingDemoNote.NewPersonalNote(before, now.Take(4)));
    }

    [Fact]
    public void TheShowcaseChangesTheLookAndOffersRealChoices()
    {
        var start = NoteLook.Default;
        var looks = OnboardingDemoNote.Showcase(start);
        Assert.Equal(4, looks.Count);
        Assert.All(looks, look => Assert.NotEqual(start, look.Look));
        Assert.Contains(looks, look => look.Look.Background == NoteBackground.Transparent);
        Assert.Contains(looks, look => look.Look.Background == NoteBackground.Translucent);
        Assert.All(OnboardingDemoNote.TextColors, color => Assert.Equal(color.Value, NoteColors.Find(color.Value).Id));
        Assert.All(OnboardingDemoNote.Fonts, font => Assert.Equal(font.Value, NoteFonts.Find(font.Value).Id));
        Assert.Equal(3, OnboardingDemoNote.Backgrounds.Count);
    }
}

public class OnboardingRecapTests
{
    [Fact]
    public void NothingConfiguredStillEndsWithTheLauncherAndNotesReady()
    {
        var items = OnboardingRecap.Build(new OnboardingCapabilities(false, false, false, false, false), _ => false);
        Assert.True(items.Single(item => item.Title == "Launcher").Ready);
        Assert.True(items.Single(item => item.Title == "Pley Notes").Ready);
        var later = items.Where(item => !item.Ready).ToArray();
        Assert.Equal(["Dictée locale", "Assistant IA", "Obsidian", "Pley Sync"], later.Select(item => item.Title));
        Assert.All(later, item =>
        {
            Assert.NotEqual(OnboardingRecapAction.None, item.Action);
            Assert.False(string.IsNullOrWhiteSpace(item.ActionLabel));
            Assert.False(item.Achieved);
        });
    }

    [Fact]
    public void WhatIsInstalledIsReadyAndAchievementsComeFromTheSessionOnly()
    {
        var items = OnboardingRecap.Build(new OnboardingCapabilities(true, true, true, true, true), step => step == OnboardingStep.Ai);
        Assert.All(items, item => Assert.True(item.Ready, item.Title));
        Assert.True(items.Single(item => item.Title == "Assistant IA").Achieved);
        Assert.False(items.Single(item => item.Title == "Dictée locale").Achieved);
    }
}
