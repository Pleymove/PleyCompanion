using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Core.Tests.Companion;

public class IslandTextsTests
{
    [Theory]
    [InlineData(CompanionVoiceState.Idle, false, false, null, null, "Pley")]
    [InlineData(CompanionVoiceState.Idle, false, true, null, null, "Écoute continue · parlez")]
    [InlineData(CompanionVoiceState.Idle, false, false, "ran: ls", null, "Un agent travaille")]
    [InlineData(CompanionVoiceState.Listening, true, false, null, null, "Dictée en cours")]
    [InlineData(CompanionVoiceState.Listening, false, true, null, null, "Écoute continue")]
    [InlineData(CompanionVoiceState.Listening, false, false, null, null, "Je vous écoute")]
    [InlineData(CompanionVoiceState.Processing, true, false, null, null, "Je l’écris")]
    [InlineData(CompanionVoiceState.Processing, false, false, null, null, "Je regarde votre écran")]
    [InlineData(CompanionVoiceState.Processing, false, false, "ran: ls", null, "Au travail")]
    [InlineData(CompanionVoiceState.Responding, false, false, null, "Claude Code", "Pley répond · Claude Code")]
    [InlineData(CompanionVoiceState.Responding, false, false, null, null, "Pley répond")]
    public void TheBusyStripSaysWhatIsHappening(CompanionVoiceState voiceState, bool dictating, bool handsFree, string? agentActivity, string? source, string expected)
    {
        Assert.Equal(expected, IslandTexts.CompactStatus(voiceState, dictating, handsFree, agentActivity, source));
    }

    [Fact]
    public void TheCaptionLineIsTheAgentsProgressOrTheQuestionBeingAnswered()
    {
        Assert.Null(IslandTexts.DetailLine(CompanionVoiceState.Idle, "ran: ls", "hi"));
        Assert.Equal("ran: ls", IslandTexts.DetailLine(CompanionVoiceState.Processing, "ran: ls", "hi"));
        Assert.Equal("« hi »", IslandTexts.DetailLine(CompanionVoiceState.Responding, null, "hi"));
        Assert.Null(IslandTexts.DetailLine(CompanionVoiceState.Listening, null, "hi"));
        Assert.Null(IslandTexts.DetailLine(CompanionVoiceState.Responding, "", ""));
    }

    [Fact]
    public void ThePointerStatusFollowsPresence()
    {
        Assert.Equal("Le pointeur apparaît quand vous parlez", IslandTexts.PointerStatus(false, PointerPresence.Always, true));
        Assert.Equal("Le pointeur suit vos mouvements", IslandTexts.PointerStatus(true, PointerPresence.WhileMoving, false));
        Assert.Equal("Secouez la souris pour le pointeur", IslandTexts.PointerStatus(true, PointerPresence.OnShake, false));
        Assert.Equal("Le pointeur suit votre souris", IslandTexts.PointerStatus(true, PointerPresence.OnShake, true));
    }

    [Fact]
    public void TheShortcutGridShowsTheWindowsKeys()
    {
        var grid = IslandTexts.ShortcutGrid(DictationHotkey.RightControl, isAlwaysListening: true);
        Assert.Equal(new[] { "parler", "écrire", "dicter", "mains libres" }, grid.Select(shortcut => shortcut.Title));
        Assert.Equal(new[] { "Ctrl D", "Win" }, grid[0].Keys);
        Assert.Equal("maintenir", grid[0].Gesture);
        Assert.Equal("×2", grid[1].Gesture);
        Assert.Equal(new[] { "Ctrl D" }, grid[2].Keys);
        Assert.Equal(new[] { "Ctrl D", "Ctrl" }, grid[3].Keys);
        Assert.True(grid[3].IsLive);
        Assert.Equal(new[] { "Verr. Maj", "Ctrl" }, IslandTexts.ShortcutGrid(DictationHotkey.CapsLock, false)[3].Keys);
        // With another key dictating, either Ctrl talks (many laptops have no right Ctrl).
        Assert.Equal(new[] { "Ctrl", "Win" }, IslandTexts.ShortcutGrid(DictationHotkey.RightAlt, false)[0].Keys);
        Assert.Equal(new[] { "Ctrl G", "Win" }, IslandTexts.ShortcutGrid(DictationHotkey.LeftControl, false)[0].Keys);
    }

    [Fact]
    public void TheEngineWarningSaysTheRealReason()
    {
        var download = IslandEngineWarning.Make("Parakeet", "needs its 465 MB download", "open dictation settings")!;
        Assert.StartsWith("Parakeet needs its 465 MB download", download.Message);
        Assert.EndsWith("La dictée reste désactivée en attendant.", download.Message);
        Assert.Equal("PARAKEET NE VOUS ENTEND PAS ENCORE", download.Heading);
        var sentence = IslandEngineWarning.Make("Parakeet", "parakeet doesn't hear hindi", "open language settings")!;
        Assert.StartsWith("Parakeet doesn't hear hindi.", sentence.Message);
        Assert.Null(IslandEngineWarning.Make("OpenClicky", null, "x"));
    }

    [Fact]
    public void TheExplanationSaysTheWindowsThingsInFrench()
    {
        var explanation = IslandTexts.ExplainMessage(DictationHotkey.RightAlt);
        Assert.StartsWith("Bonjour, je suis Pley.", explanation);
        Assert.Contains("Maintenez Ctrl + Windows", explanation);
        Assert.DoesNotContain("Ctrl droit", explanation);
        Assert.Contains("maintenez Alt droit pour dicter", explanation);
        Assert.Contains("Maintenez Ctrl droit + Windows", IslandTexts.ExplainMessage(DictationHotkey.RightControl));
        Assert.DoesNotContain("option", explanation);
        // The name the person gave the assistant; the inherited default reads as Pley.
        Assert.StartsWith("Bonjour, je suis Dyna.", IslandTexts.ExplainMessage(DictationHotkey.RightControl, "Dyna"));
        Assert.StartsWith("Bonjour, je suis Pley.", IslandTexts.ExplainMessage(DictationHotkey.RightControl, AssistantName.Default));
    }

    /// <summary>0.13.1: nothing the island says by itself is English or carries the inherited brand.</summary>
    [Fact]
    public void TheIslandsOwnWordsAreFrenchAndNeverOpenClicky()
    {
        var words = IslandTexts.Keys.Select(IslandTexts.Text).ToList();
        words.AddRange(new[]
        {
            IslandTexts.CompactStatus(CompanionVoiceState.Idle, false, false, null, null),
            IslandTexts.PointerStatus(true, PointerPresence.Always, true),
            IslandTexts.ExplainMessage(DictationHotkey.RightControl),
            IslandTexts.VoicePillToolTip("Parakeet"),
            IslandTexts.MicrophoneLine("Réseau de microphones"),
        });
        foreach (var word in words)
        {
            Assert.DoesNotContain("clicky", word, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("click to", word, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain(words, word => word is "settings" or "later" or "connect" or "not now" or "esc" or "↵ send");
        Assert.Equal("Encoche PleyCompanion", IslandTexts.Text(IslandTexts.AccessibleNameKey));
        Assert.Equal(IslandTexts.Keys.Count, IslandTexts.Keys.Distinct().Count());
        Assert.All(IslandTexts.Keys, key => Assert.StartsWith("island.", key));
    }
}

public class PermissionPromptTests
{
    [Fact]
    public void OnlineSpeechIsAskedForOnlyOnceWindowsSpeechRefused()
    {
        Assert.Equal(PermissionStep.Microphone, PermissionPromptController.NextStep(new PermissionStatus()));
        Assert.Null(PermissionPromptController.NextStep(new PermissionStatus(Microphone: true)));
        Assert.Equal(PermissionStep.OnlineSpeech, PermissionPromptController.NextStep(new PermissionStatus(Microphone: true, OnlineSpeech: false)));
        Assert.Equal(new[] { PermissionStep.Microphone }, PermissionSteps.Relevant(new PermissionStatus()));
        Assert.Equal("Étape 1 sur 1", new PermissionPrompt(PermissionStep.Microphone, new PermissionStatus()).ProgressLabel);
        Assert.Equal("Étape 2 sur 2", new PermissionPrompt(PermissionStep.OnlineSpeech, new PermissionStatus(true, false)).ProgressLabel);
    }

    [Fact]
    public void TurningOnOnlineSpeechOpensSettingsAndTheCardGoesOnceItIsOn()
    {
        var requested = new List<PermissionStep>();
        var controller = new PermissionPromptController { PerformRequest = requested.Add };
        controller.Update(new PermissionStatus(Microphone: true, OnlineSpeech: false));
        Assert.Equal("Activer", controller.CurrentPrompt!.ButtonTitle);
        Assert.Contains("Microsoft", controller.CurrentPrompt.Detail);
        controller.Grant();
        Assert.Equal(new[] { PermissionStep.OnlineSpeech }, requested);
        Assert.Equal(PermissionPromptStage.Waiting, controller.CurrentPrompt!.Stage);
        Assert.Contains("dans Paramètres", controller.CurrentPrompt.Detail);
        // The poll reads the switch as on.
        controller.Update(new PermissionStatus(Microphone: true));
        Assert.Null(controller.CurrentPrompt);
    }

    [Fact]
    public void LaterOnTheMicrophoneDoesNotHideTheOnlineSpeechCard()
    {
        var controller = new PermissionPromptController();
        controller.Update(new PermissionStatus());
        controller.Dismiss();
        controller.Update(new PermissionStatus(Microphone: true, OnlineSpeech: false));
        Assert.Equal(PermissionStep.OnlineSpeech, controller.CurrentPrompt!.Step);
        controller.Dismiss();
        controller.Update(new PermissionStatus(Microphone: true, OnlineSpeech: false));
        Assert.Null(controller.CurrentPrompt);
    }

    [Fact]
    public void GrantingAsksWindowsAndWaitsUntilTheMicrophoneLands()
    {
        var requested = new List<PermissionStep>();
        var controller = new PermissionPromptController { PerformRequest = requested.Add };
        controller.Update(new PermissionStatus());
        Assert.Equal("Autoriser", controller.CurrentPrompt!.ButtonTitle);
        Assert.Equal("Uniquement quand vous maintenez un raccourci ou passez en mains libres.", controller.CurrentPrompt.Detail);
        controller.Grant();
        Assert.Equal(new[] { PermissionStep.Microphone }, requested);
        Assert.Equal(PermissionPromptStage.Waiting, controller.CurrentPrompt!.Stage);
        Assert.Equal("Ouvrir", controller.CurrentPrompt.ButtonTitle);
        // The poll keeps the stage while the same permission is still missing.
        controller.Update(new PermissionStatus());
        Assert.Equal(PermissionPromptStage.Waiting, controller.CurrentPrompt!.Stage);
        controller.Update(new PermissionStatus(Microphone: true));
        Assert.Null(controller.CurrentPrompt);
        Assert.False(new PermissionPrompt(PermissionStep.Microphone, new PermissionStatus()).OffersAccessibilityTrustReset);
    }

    [Fact]
    public void LaterHidesTheCardsUntilTheNextLaunch()
    {
        var controller = new PermissionPromptController();
        controller.Update(new PermissionStatus());
        controller.Dismiss();
        controller.Update(new PermissionStatus());
        Assert.Null(controller.CurrentPrompt);
        Assert.True(controller.IsDismissedForThisLaunch);
    }
}

public class FirstRunTourCardsTests
{
    private static FirstRunTourCardInputs Inputs => new(DictationHotkey.RightControl, CanAsk: true, UsesAgent: true, MicrophoneName: "Microphone Array");

    [Fact]
    public void TheKeycapsPressHoldAndLetGoEveryTwoPointFourSeconds()
    {
        Assert.Equal(0, FirstRunTourCards.PressAmount(0.2));
        Assert.Equal(0.5, FirstRunTourCards.PressAmount(0.625), 3);
        Assert.Equal(1, FirstRunTourCards.PressAmount(1.2));
        Assert.Equal(0.5, FirstRunTourCards.PressAmount(1.875), 3);
        Assert.Equal(0, FirstRunTourCards.PressAmount(2.2));
        Assert.Equal(1, FirstRunTourCards.PressAmount(2.4 + 1.2));
    }

    [Fact]
    public void TheCardsShowTheWindowsKeys()
    {
        var dictate = FirstRunTourCards.Make(FirstRunTourStep.Dictate, Inputs);
        Assert.Equal("Maintenez Ctrl droit ou Alt droit et dites quelque chose", dictate.Title);
        Assert.Equal(new[] { "Ctrl D" }, dictate.Keys);
        Assert.Equal(0, dictate.PracticeIndex);
        Assert.Equal("Microphone Array", dictate.MicrophoneName);
        var talk = FirstRunTourCards.Make(FirstRunTourStep.Talk, Inputs);
        Assert.Equal(new[] { "Ctrl D", "Win" }, talk.Keys);
        Assert.Contains("Maintenez Ctrl droit + Windows", talk.Detail);
        Assert.Equal("Suivant", talk.PrimaryTitle);
        Assert.Contains("Pas de Ctrl droit ? Alt droit se trouve juste à droite de la barre d’espace.", dictate.Detail);
        var rightAlt = Inputs with { DictationKey = DictationHotkey.RightAlt };
        Assert.Equal("Maintenez Alt droit et dites quelque chose", FirstRunTourCards.Make(FirstRunTourStep.Dictate, rightAlt).Title);
        Assert.DoesNotContain("Pas de Ctrl droit", FirstRunTourCards.Make(FirstRunTourStep.Dictate, rightAlt).Detail);
        Assert.Equal(new[] { "Ctrl", "Win" }, FirstRunTourCards.Make(FirstRunTourStep.Talk, rightAlt).Keys);
        Assert.Contains("Maintenez Ctrl + Windows", FirstRunTourCards.Make(FirstRunTourStep.Act, rightAlt).Detail);
        Assert.Contains("Ajoute une note", FirstRunTourCards.Make(FirstRunTourStep.Act, Inputs).Detail);
        Assert.Contains("Ouvre le Bloc-notes", FirstRunTourCards.Make(FirstRunTourStep.Act, Inputs with { UsesAgent = false }).Detail);
        Assert.Equal("Configurer", FirstRunTourCards.Make(FirstRunTourStep.Talk, Inputs with { CanAsk = false }).PrimaryTitle);
    }

    [Fact]
    public void TheAccountCardAsksForAnEmailThenACode()
    {
        var email = FirstRunTourCards.Make(FirstRunTourStep.Account, Inputs with { AccountCardAsksForEmail = true });
        Assert.Equal(FirstRunTourFieldKind.Email, email.Field);
        Assert.Equal("Commencer", email.PrimaryTitle);
        var code = FirstRunTourCards.Make(FirstRunTourStep.Account, Inputs with { AccountCardAsksForEmail = true, NeedsCode = true });
        Assert.Equal(FirstRunTourFieldKind.Code, code.Field);
        Assert.Equal("Confirmer", code.PrimaryTitle);
        Assert.Null(FirstRunTourCards.Make(FirstRunTourStep.Account, Inputs).Field);
        var openAtLogin = FirstRunTourCards.Make(FirstRunTourStep.OpenAtLogin, Inputs with { StatusIsGood = true, Status = "✓" });
        Assert.Null(openAtLogin.PrimaryTitle);
        Assert.Equal("Fermer", openAtLogin.SecondaryTitle);
    }
}

public class OrbSettingsTests
{
    [Fact]
    public void DefaultsMatchTheMac()
    {
        var preferences = Preferences.InMemory();
        var settings = new OrbSettings(preferences);
        Assert.True(settings.OrbVisible);
        Assert.Equal(OrbLookChoice.Pill, settings.OrbLook);
        Assert.Equal(OrbThemeChoice.Black, settings.OrbTheme);
        Assert.Equal(OrbSizeChoice.Full, settings.OrbSize);
        Assert.True(settings.OrbIsDraggable);
        // "hide when not in use" was switched on once for everyone.
        Assert.True(settings.OrbHidesWhenIdle);
        Assert.True(preferences.GetBool(OrbSettings.Keys.OrbHidesWhenIdleDefaultApplied));
        Assert.Null(settings.OrbPosition);
        Assert.Equal(DictationHotkey.RightControl, settings.DictationKey);
    }

    [Fact]
    public void ThePersonsChoicesAreReadByTheMacKeyNames()
    {
        var preferences = Preferences.InMemory();
        preferences.Set(OrbSettings.Keys.OrbHidesWhenIdleDefaultApplied, true);
        preferences.Set(OrbSettings.Keys.OrbHidesWhenIdle, false);
        preferences.Set("dictation.orb.look", "pixel");
        preferences.Set("dictation.orb.theme", "coral");
        preferences.Set("dictation.orb.size", "mini");
        preferences.Set("dictation.key", "capsLock");
        var settings = new OrbSettings(preferences);
        Assert.False(settings.OrbHidesWhenIdle);
        Assert.Equal(OrbLookChoice.Pixel, settings.OrbLook);
        Assert.Equal(OrbThemeChoice.Coral, settings.OrbTheme);
        Assert.Equal(OrbSizeChoice.Mini, settings.OrbSize);
        Assert.Equal(DictationHotkey.CapsLock, settings.DictationKey);
        Assert.Equal((44.0, 20.0), OrbMetrics.PillSize(settings.OrbSize));
    }

    [Fact]
    public void TheDraggedSpotIsStoredAsXCommaY()
    {
        var preferences = Preferences.InMemory();
        var settings = new OrbSettings(preferences) { OrbPosition = (1512.5, 1880) };
        Assert.Equal("1512.5,1880", preferences.GetString(OrbSettings.Keys.OrbPosition));
        Assert.Equal((1512.5, 1880.0), settings.OrbPosition);
        Assert.Null(OrbSettings.DecodePoint("12"));
        Assert.Null(OrbSettings.DecodePoint("a,b"));
    }

    [Fact]
    public void TheOrbIsBusyOnlyWhileATakeIsUnderWay()
    {
        var model = new OrbModel();
        Assert.False(model.IsBusy);
        model.Phase = OrbPhase.Listening;
        Assert.True(model.IsBusy);
        model.Phase = OrbPhase.Working(OrbPhaseTexts.MovingYourWords);
        Assert.True(model.IsBusy);
        model.Phase = OrbPhase.Done(OrbPhaseTexts.MovedToTextBox);
        Assert.False(model.IsBusy);
        Assert.Equal(240, OrbMetrics.ContentWidth(OrbPhaseKind.Listening, OrbSizeChoice.Full, showsBox: false));
        Assert.Equal(76, OrbMetrics.ContentWidth(OrbPhaseKind.Idle, OrbSizeChoice.Full, showsBox: false));
        Assert.Equal(380, OrbMetrics.ContentWidth(OrbPhaseKind.Idle, OrbSizeChoice.Full, showsBox: true));
    }
}

public class AgentResultCardModelTests
{
    [Fact]
    public void TheStatusBadgeReadsAsOnTheMac()
    {
        var card = new AgentResultCardModel();
        card.BeginLoading("thread-1");
        Assert.Equal("…", card.StatusLabel);
        card.Status = "completed";
        Assert.Equal("Terminé", card.StatusLabel);
        card.Status = "interrupted";
        Assert.Equal("Interrompu", card.StatusLabel);
        card.Status = "error";
        Assert.Equal(AgentResultStatusKind.Error, card.StatusKind);
        card.IsWorking = true;
        Assert.Equal("En cours", card.StatusLabel);
    }

    [Fact]
    public void TheFreshestResultWinsAndFollowUpsCarryTheThread()
    {
        var card = new AgentResultCardModel();
        card.BeginLoading("thread-2");
        card.Summary = "from history";
        Assert.Equal("from history", card.LiveSummary);
        card.LiveResultText = "just now";
        Assert.Equal("just now", card.LiveSummary);
        var followUps = new List<(string, string)>();
        card.FollowUpRequested += (text, threadId) => followUps.Add((text, threadId));
        card.SendFollowUp("  and the rest?  ");
        card.SendFollowUp("   ");
        Assert.Equal(new[] { ("and the rest?", "thread-2") }, followUps);
    }
}
