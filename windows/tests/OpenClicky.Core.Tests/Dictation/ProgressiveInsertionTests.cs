// Insertion progressive pendant la dictée (0.14, mission B): the pure rules (whole committed words, the caret check, which
// fields take keystrokes) and the take controller with a streaming engine that declares its final words (Voxtral Realtime),
// a rich editor, a manual edit, a slow app, the setting, and PleyCompanion's own practice box.

using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Shortcuts;
using OpenClicky.Core.Speech.Transcribe;
using Xunit;
using static OpenClicky.Core.Dictation.DictationTakeController;

namespace OpenClicky.Core.Tests.Dictation;

public sealed class ProgressiveInsertionTests
{
    private static readonly CompanionShortcutEvent Pressed = CompanionShortcutEvent.DictationPressed;
    private static readonly CompanionShortcutEvent Held = CompanionShortcutEvent.DictationReleased(wasTap: false);

    // MARK: whole committed words

    [Fact]
    public void ACommittedWordCutByTheTentativePartWaits()
    {
        // « L'acc » + « ident » : the split falls inside a word, which is not inserted yet.
        Assert.Equal(["Bonjour,", "c'est"], EngineCommittedWords.Settled("Bonjour, c'est l'acc", "ident"));
        // The tentative part starts a new word: the last committed word is whole.
        Assert.Equal(["Bonjour,", "c'est", "l'accident"], EngineCommittedWords.Settled("Bonjour, c'est l'accident", " de"));
        // Punctuation alone proves nothing: the next token may continue the word (« 3, » then « 14 »: 3,14).
        Assert.Equal(["Bonjour,"], EngineCommittedWords.Settled("Bonjour, Pierre.", ""));
        Assert.Empty(EngineCommittedWords.Settled("3,", "14 euros"));
        Assert.Equal(["Le", "prix"], EngineCommittedWords.Settled("Le prix 3,", "14 euros"));
        Assert.Equal(["3,"], EngineCommittedWords.Settled("3,", " puis"));
        Assert.Equal(["Pierre."], EngineCommittedWords.Settled("Pierre. ", ""));
        // Nothing after the last word yet: it may still go on.
        Assert.Equal(["Bonjour"], EngineCommittedWords.Settled("Bonjour Pie", ""));
        Assert.Empty(EngineCommittedWords.Settled("", " bonjour"));
    }

    [Fact]
    public void FrenchHighPunctuationKeepsItsSpaceBetweenSegments()
    {
        Assert.True(LivePhraseFormatter.NeedsSeparatingSpace("Vraiment", "? Oui"));
        Assert.True(LivePhraseFormatter.NeedsSeparatingSpace("Attention", "!"));
        Assert.True(LivePhraseFormatter.NeedsSeparatingSpace("Il a dit", ": « non »"));
        // Attached punctuation (the engine wrote it glued to the word) stays glued; a comma never takes a space.
        Assert.False(LivePhraseFormatter.NeedsSeparatingSpace("Hello", ", then"));
        Assert.False(LivePhraseFormatter.NeedsSeparatingSpace("Hello", "?!"));
    }

    // MARK: the caret

    [Fact]
    public void TheCaretFollowsTheInsertedTextDespiteAutocorrect()
    {
        Assert.True(CaretContinuity.FollowsInsertedText("Objet : Réunion\r\nBonjour Pierre, j'espère", "Bonjour Pierre, j'espère"));
        // Word: smart apostrophe, no-break space before « ? », a capital after a full stop, a ligature.
        Assert.True(CaretContinuity.FollowsInsertedText("Bonjour. Comment vas-tu ? L’œuvre", " bonjour. comment vas-tu? L'oeuvre"));
        // Unknown (the app does not expose its text): the focus checks decide.
        Assert.True(CaretContinuity.FollowsInsertedText(null, "Bonjour"));
        // Nothing inserted yet: nothing to compare.
        Assert.True(CaretContinuity.FollowsInsertedText("Texte de la personne", ""));
    }

    [Fact]
    public void AClickElsewhereOrAManualEditBreaksTheContinuity()
    {
        Assert.False(CaretContinuity.FollowsInsertedText("Objet : Réunion", "Bonjour Pierre, j'espère"));
        Assert.False(CaretContinuity.FollowsInsertedText("Bonjour Pierre, j'espère que tu vas bien merci", "Bonjour Pierre, j'espère"));
        // Everything deleted.
        Assert.False(CaretContinuity.FollowsInsertedText("", "Bonjour"));
        // A field holding little more than the take is compared on what it holds.
        Assert.True(CaretContinuity.FollowsInsertedText("père", "Bonjour Pierre, j'espère"));
    }

    // MARK: fields that take keystrokes

    [Fact]
    public void ARichEditorIsAcceptedOnlyWithEvidenceForThatElement()
    {
        var word = new FocusedFieldSnapshot { AppProcessName = "WINWORD.EXE", Role = "Document", IsEditable = true, TakesKeystrokes = true, RuntimeId = "42.1" };
        var documentTarget = new FocusedTextTarget { ProcessId = 7, RuntimeId = "42.1", Role = "Document", AppProcessName = "WINWORD.EXE" };
        Assert.True(ProgressiveInsertionTargets.Accepts(documentTarget, word, out var onEvidence));
        Assert.True(onEvidence);
        // A page that only says nothing (editable for a paste, not for keystrokes).
        Assert.False(ProgressiveInsertionTargets.Accepts(documentTarget, word with { TakesKeystrokes = false }, out _));
        // Another element than the one the evidence was read for.
        Assert.False(ProgressiveInsertionTargets.Accepts(documentTarget with { RuntimeId = "42.9" }, word, out _));
        // A password field, never.
        Assert.False(ProgressiveInsertionTargets.Accepts(documentTarget with { IsSecure = true }, word, out _));
        // A plain text box needs no evidence.
        var edit = new FocusedTextTarget { ProcessId = 7, RuntimeId = "1", Role = "Edit" };
        Assert.True(ProgressiveInsertionTargets.Accepts(edit, FocusedFieldSnapshot.Unknown, out onEvidence));
        Assert.False(onEvidence);
    }

    // MARK: the take controller with Voxtral Realtime

    private static void UseVoxtralInFrench(TakeHarness h)
    {
        h.Settings.Engine = DictationEngineChoice.Parakeet;
        h.Settings.LanguageCode = "fr-FR";
        h.EngineCommits = true;
    }

    /// <summary>A streaming update: the engine's committed and tentative text, then its partial (as the provider does).</summary>
    private static void Hear(TakeHarness h, string committed, string tentative)
    {
        h.Streaming = new StreamingTranscript(committed, tentative, TimeSpan.FromMilliseconds(200), 1_000);
        h.Capture.DeliverPartial(h.Streaming.Display);
    }

    [Fact]
    public Task OnlyTheWordsTheEngineCommittedAreInsertedWhileSpeaking() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        Hear(h, "Bonjour", " Pierre");
        await TakeHarness.WaitUntil(() => h.Typed.Count == 1);
        Assert.Equal(["Bonjour"], h.Typed);
        // Tentative words are never inserted, however long they stand still.
        h.LiveClock = h.LiveClock.AddSeconds(5);
        Hear(h, "Bonjour", " Pierre, je");
        await TakeHarness.Settle();
        Assert.Equal(["Bonjour"], h.Typed);
        Hear(h, "Bonjour Pierre, j'esp", "ère que");
        await TakeHarness.WaitUntil(() => h.Typed.Count == 2);
        Assert.Equal(["Bonjour", " Pierre,"], h.Typed);
        Hear(h, "Bonjour Pierre, j'espère que tu vas bien", " ?");
        await TakeHarness.WaitUntil(() => h.Typed.Count == 3);
        Assert.Equal(["Bonjour", " Pierre,", " j'espère que tu vas bien"], h.Typed);
        Assert.Equal(TakeState.Listening, h.State);

        // At release: only the rest of the final text, nothing twice.
        h.Handle(Held);
        h.Capture.DeliverFinal("Bonjour Pierre, j'espère que tu vas bien ? À demain.");
        await h.WaitForState(TakeState.Idle);
        Assert.Equal(["Bonjour", " Pierre,", " j'espère que tu vas bien", " ? À demain."], h.Typed);
        Assert.Equal("Bonjour Pierre, j'espère que tu vas bien ? À demain.", string.Concat(h.Typed));
        Assert.Empty(h.Pasted);
        Assert.Empty(h.Copied);
        Assert.Equal(TakePasteOutcome.Posted, h.Rows()[0].PasteOutcome);
    });

    [Fact]
    public Task ParakeetInFrenchWithoutCommittedWordsStillPastesAtRelease() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        h.EngineCommits = false;
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        h.Speak("bonjour pierre comment vas tu");
        Assert.Empty(h.Typed);
        h.Handle(Held);
        h.Capture.DeliverFinal("Bonjour Pierre, comment vas-tu ?");
        await h.WaitForState(TakeState.Idle);
        Assert.Empty(h.Typed);
        // One paste of the whole take (French typography may put a narrow no-break space before « ? »).
        Assert.Equal("Bonjour Pierre, comment vas-tu ?", Assert.Single(h.Pasted).Replace('\u202F', ' ').Replace('\u00A0', ' '));
    });

    [Fact]
    public Task TheSettingOffMeansOnePasteAtRelease() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        h.Settings.ProgressiveInsertion = false;
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        Hear(h, "Bonjour Pierre", " je");
        await TakeHarness.Settle();
        Assert.Empty(h.Typed);
        h.Handle(Held);
        h.Capture.DeliverFinal("Bonjour Pierre je suis là.");
        await h.WaitForState(TakeState.Idle);
        Assert.Equal(["Bonjour Pierre je suis là."], h.Pasted);
    });

    [Fact]
    public void TheSettingIsOnByDefaultAndKept()
    {
        var preferences = OpenClicky.Core.Configuration.Preferences.InMemory();
        Assert.True(new DictationSettings(preferences).ProgressiveInsertion);
        new DictationSettings(preferences).ProgressiveInsertion = false;
        Assert.False(new DictationSettings(preferences).ProgressiveInsertion);
    }

    [Fact]
    public Task AWordDocumentTakesTheWordsAsTheyAreSpoken() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        h.FrontApp = "WINWORD.EXE";
        h.FocusedTarget = TakeHarness.Target(5252, "word-body", "Document", processName: "WINWORD.EXE");
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        Hear(h, "Madame, Monsieur", " je");
        await TakeHarness.WaitUntil(() => h.Typed.Count == 1);
        Assert.Equal(["Madame, Monsieur"], h.Typed);
        h.Handle(Held);
        h.Capture.DeliverFinal("Madame, Monsieur je vous écris.");
        await h.WaitForState(TakeState.Idle);
        Assert.Equal("Madame, Monsieur je vous écris.", string.Concat(h.Typed));
        Assert.Empty(h.Pasted);
    }, field: new FocusedFieldSnapshot
    {
        AppProcessName = "WINWORD.EXE", AppName = "Microsoft Word", Role = "Document", IsEditable = true, TakesKeystrokes = true, RuntimeId = "word-body",
    });

    [Fact]
    public Task AManualEditStopsTheInsertionAndKeepsTheRestInTheBubble() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        Hear(h, "Bonjour Pierre", " je");
        await TakeHarness.WaitUntil(() => h.Typed.Count == 1);
        // The person clicks elsewhere in the field and types: the caret no longer follows the inserted words.
        h.TextBeforeCaret = () => "Bonjour Pierre et Marie";
        Hear(h, "Bonjour Pierre je voulais", " te");
        await TakeHarness.Settle(0.4);
        Assert.Equal(["Bonjour Pierre"], h.Typed);
        h.Handle(Held);
        h.Capture.DeliverFinal("Bonjour Pierre je voulais te dire merci.");
        await h.WaitForState(TakeState.Idle);
        // Nothing written into the person's changes, nothing on the clipboard: the rest waits in the bubble.
        Assert.Equal(["Bonjour Pierre"], h.Typed);
        Assert.Empty(h.Copied);
        Assert.Empty(h.Pasted);
        Assert.Equal("je voulais te dire merci.", h.Orb.BoxText);
        Assert.True(h.Orb.IsBoxOpen);
        Assert.Equal(TakePasteOutcome.LeftInOrb, h.Rows()[0].PasteOutcome);
        Assert.Equal(DictationOrbPhase.Done("Le texte a été modifié pendant la dictée. Le reste est gardé dans la bulle"), h.Orb.Phase);
    });

    [Fact]
    public Task ASlowAppThatHasNotShownTheLastSegmentYetIsNotAnEdit() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        // The app shows each segment 400 ms after it was posted (its input queue is busy): the next one waits for it.
        var shown = new List<(DateTime At, int Count)>();
        h.TextBeforeCaret = () =>
        {
            lock (shown)
            {
                if (shown.Count == 0 || shown[^1].Count != h.Typed.Count) shown.Add((DateTime.UtcNow, h.Typed.Count));
                var visible = DateTime.UtcNow - shown[^1].At >= TimeSpan.FromMilliseconds(400) ? h.Typed.Count : h.Typed.Count - 1;
                return string.Concat(h.Typed.Take(Math.Max(0, visible)));
            }
        };
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        Hear(h, "Bonjour Pierre", " je");
        await TakeHarness.WaitUntil(() => h.Typed.Count == 1);
        Hear(h, "Bonjour Pierre je suis", " en");
        await TakeHarness.WaitUntil(() => h.Typed.Count == 2);
        Hear(h, "Bonjour Pierre je suis en retard", " ce");
        await TakeHarness.WaitUntil(() => h.Typed.Count == 3);
        Assert.Equal(["Bonjour Pierre", " je suis", " en retard"], h.Typed);
    });

    [Fact]
    public Task AClickAtTheStartOfAFieldThatWasEmptyStopsTheInsertion() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        // The field was empty; once the first segment landed, the person clicks at its start (or deletes it).
        var clicked = false;
        h.TextBeforeCaret = () => h.Typed.Count == 0 ? "" : h.Typed.Count == 1 && !clicked ? h.Typed[0] : "";
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        Hear(h, "Bonjour Pierre", " je");
        await TakeHarness.WaitUntil(() => h.Typed.Count == 1);
        clicked = true;
        Hear(h, "Bonjour Pierre je voulais", " te");
        await TakeHarness.Settle(DictationTakeController.SegmentLandingTimeout.TotalSeconds + 0.5);
        // Never written in front of the first segment: the insertion stopped.
        Assert.Equal(["Bonjour Pierre"], h.Typed);
        h.Handle(Held);
        h.Capture.DeliverFinal("Bonjour Pierre je voulais te dire merci.");
        await h.WaitForState(TakeState.Idle);
        Assert.Equal(["Bonjour Pierre"], h.Typed);
        Assert.Empty(h.Copied);
        Assert.Equal("je voulais te dire merci.", h.Orb.BoxText);
        Assert.Equal(TakePasteOutcome.LeftInOrb, h.Rows()[0].PasteOutcome);
    });

    [Fact]
    public Task APasswordFieldNeverReceivesProgressiveWords() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        h.FocusedTarget = TakeHarness.Target(TakeHarness.NotesProcessId, "password", "Edit", secure: true);
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        Hear(h, "mon mot de passe", " est");
        await TakeHarness.Settle();
        h.Handle(Held);
        h.Capture.DeliverFinal("mon mot de passe est secret");
        await h.WaitForState(TakeState.Idle);
        Assert.Empty(h.Typed);
        Assert.Empty(h.Pasted);
        Assert.Empty(h.Copied);
    }, field: TakeHarness.Field("notepad.exe", "Notepad", "Edit", editable: false, secure: true));

    [Fact]
    public Task ACancelledTakeLeavesTheInsertedWordsAndTypesNothingMore() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        Hear(h, "Bonjour Pierre", " je");
        await TakeHarness.WaitUntil(() => h.Typed.Count == 1);
        h.Controller.CancelTake("Annulée");
        Hear(h, "Bonjour Pierre je suis là", " ");
        await TakeHarness.Settle();
        Assert.Equal(["Bonjour Pierre"], h.Typed);
        Assert.Equal(TakeStatus.Cancelled, h.Rows()[0].Status);
        Assert.Equal("Bonjour Pierre", h.Rows()[0].FormattedText);
    });

    // MARK: PleyCompanion's own practice box (the welcome, mission D)

    private sealed class PracticeBox : IInAppDictationTarget
    {
        public bool HasKeyboardFocus { get; set; } = true;
        public List<DictatedSegment> Segments { get; } = [];
        public void Insert(DictatedSegment segment) => Segments.Add(segment);
        public string Text => string.Concat(Segments.Select(segment => segment.Text));
    }

    [Fact]
    public Task ThePracticeBoxReceivesTheSegmentsDirectlyAndNothingIsTyped() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        var box = new PracticeBox();
        using var registration = InAppDictationTargets.Register(box);
        h.FrontApp = "PleyCompanion.exe";
        h.FocusedTarget = TakeHarness.Target(TakeHarness.OwnProcessId, "practice", "Edit", processName: "PleyCompanion.exe");
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        Hear(h, "Je teste la dictée", " en");
        await TakeHarness.WaitUntil(() => box.Segments.Count == 1);
        h.Handle(Held);
        h.Capture.DeliverFinal("Je teste la dictée en temps réel.");
        await h.WaitForState(TakeState.Idle);
        Assert.Empty(h.Typed);
        Assert.Empty(h.Pasted);
        Assert.Equal("Je teste la dictée en temps réel.", box.Text);
        Assert.False(box.Segments[0].IsFinal);
        Assert.Equal(4, box.Segments[0].WordCount);
        Assert.True(box.Segments[^1].IsFinal);
        Assert.Equal(" en temps réel.", box.Segments[^1].Text);
        Assert.All(box.Segments, segment => Assert.Equal(box.Segments[0].TakeId, segment.TakeId));
    }, field: TakeHarness.Field("PleyCompanion.exe", "PleyCompanion", "Edit", editable: true));

    [Fact]
    public Task WithAnEngineThatCommitsNothingThePracticeBoxGetsTheWholeTakeAtRelease() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        h.EngineCommits = false;
        var box = new PracticeBox();
        using var registration = InAppDictationTargets.Register(box);
        h.FrontApp = "PleyCompanion.exe";
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        h.Speak("bonjour à tous");
        Assert.Empty(box.Segments);
        h.Handle(Held);
        h.Capture.DeliverFinal("Bonjour à tous.");
        await h.WaitForState(TakeState.Idle);
        var only = Assert.Single(box.Segments);
        Assert.Equal("Bonjour à tous.", only.Text);
        Assert.True(only.IsFinal);
        Assert.Empty(h.Pasted);
    }, field: TakeHarness.Field("PleyCompanion.exe", "PleyCompanion", "Edit", editable: true));

    [Fact]
    public Task ThePracticeBoxLosingTheFocusStopsTheInsertion() => TakeHarness.Run(async h =>
    {
        UseVoxtralInFrench(h);
        var box = new PracticeBox();
        using var registration = InAppDictationTargets.Register(box);
        h.FrontApp = "PleyCompanion.exe";
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        Hear(h, "Première phrase", " puis");
        await TakeHarness.WaitUntil(() => box.Segments.Count == 1);
        box.HasKeyboardFocus = false;
        Hear(h, "Première phrase puis une autre", " ici");
        await TakeHarness.Settle();
        h.Handle(Held);
        h.Capture.DeliverFinal("Première phrase puis une autre ici.");
        await h.WaitForState(TakeState.Idle);
        Assert.Equal("Première phrase", box.Text);
        Assert.Empty(h.Typed);
        Assert.Equal("puis une autre ici.", h.Orb.BoxText);
    }, field: TakeHarness.Field("PleyCompanion.exe", "PleyCompanion", "Edit", editable: true));

    [Fact]
    public void ARegistrationOnlyRemovesItsOwnBox()
    {
        var first = new PracticeBox();
        var second = new PracticeBox();
        var firstRegistration = InAppDictationTargets.Register(first);
        using (InAppDictationTargets.Register(second))
        {
            firstRegistration.Dispose();
            Assert.Same(second, InAppDictationTargets.Active);
        }
        Assert.Null(InAppDictationTargets.Active);
    }
}
