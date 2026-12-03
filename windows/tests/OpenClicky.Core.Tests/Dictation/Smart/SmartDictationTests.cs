// Dictée intelligente (0.14) : modes, consignes personnalisables, réglages et leur fichier,
// transformations de la sélection, conservation de l'historique, et leur branchement dans le
// contrôleur de dictée (mode brute, mode avec modèle, aperçu, copie seule, sélection).

using OpenClicky.Core.Dictation;
using OpenClicky.Core.Dictation.Smart;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Shortcuts;
using static OpenClicky.Core.Dictation.DictationTakeController;

namespace OpenClicky.Core.Tests.Dictation.Smart;

/// <summary>Un modèle qui renvoie une réponse fixe (ou lève une erreur) et garde ce qu'on lui a demandé.</summary>
internal sealed class ScriptedPolisher(string answer, Exception? failure = null) : ITakePolisher
{
    private int calls;
    public int Calls => Volatile.Read(ref calls);
    public string? LastSystem { get; private set; }
    public string? LastUser { get; private set; }
    public string DisplayName => "scripted";

    public Task<string> PolishAsync(string system, string user, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref calls);
        LastSystem = system;
        LastUser = user;
        if (failure is not null) throw failure;
        return Task.FromResult(answer);
    }
}

internal sealed class TemporaryDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pley-smart-tests-{Guid.NewGuid():N}");
    public TemporaryDirectory() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}

public sealed class DictationModesTests
{
    [Fact]
    public void UnknownOrMissingModeKeepsTheAppStyle()
    {
        Assert.Equal(DictationModeKind.AppStyle, DictationModes.ModeFromId(null));
        Assert.Equal(DictationModeKind.AppStyle, DictationModes.ModeFromId("telepathique"));
        foreach (var mode in DictationModes.All) Assert.Equal(mode, DictationModes.ModeFromId(mode.Id()));
        Assert.Equal(DictationModeKind.Concise, DictationModes.ModeFromId(" CONCISE "));
    }

    [Fact]
    public void NextCyclesThroughEveryModeAndWraps()
    {
        var seen = new List<DictationModeKind>();
        var mode = DictationModeKind.AppStyle;
        for (var index = 0; index < DictationModes.All.Count; index++)
        {
            seen.Add(mode);
            mode = mode.Next();
        }
        Assert.Equal(DictationModes.All, seen);
        Assert.Equal(DictationModeKind.AppStyle, mode);
    }

    [Fact]
    public void OnlyTheRewritingModesNeedAModelAndEachHasAFrenchPrompt()
    {
        Assert.False(DictationModeKind.AppStyle.NeedsModel());
        Assert.False(DictationModeKind.Raw.NeedsModel());
        foreach (var mode in new[] { DictationModeKind.Corrected, DictationModeKind.Professional, DictationModeKind.Natural, DictationModeKind.Concise })
        {
            Assert.True(mode.NeedsModel());
            Assert.NotEmpty(mode.DefaultPrompt());
            Assert.Contains(mode.PromptKey(), DictationModes.CustomizablePromptKeys);
        }
        foreach (var transform in DictationModes.Transforms)
        {
            Assert.NotEmpty(transform.DefaultPrompt());
            Assert.Equal(transform, DictationModes.TransformFromId(transform.Id()));
            Assert.Equal(transform.Label(), DictationModes.PromptLabel(transform.PromptKey()));
        }
        Assert.Null(DictationModes.TransformFromId("inconnu"));
        Assert.Equal("Mode Concise", DictationModes.PromptLabel("mode.concise"));
        Assert.Equal("", DictationModes.DefaultPrompt("mode.inconnu"));
    }
}

public sealed class SmartDictationPreferencesTests
{
    [Fact]
    public void DefaultsKeepTheDictationAsBefore()
    {
        var preferences = SmartDictationPreferences.Default;
        Assert.Equal(DictationModeKind.AppStyle, preferences.Mode);
        Assert.False(preferences.PreviewBeforeInsert);
        Assert.Empty(preferences.CopyOnlyApps);
        Assert.False(preferences.IsCopyOnly("notepad.exe"));
    }

    [Fact]
    public void ACustomPromptReplacesTheDefaultAndABlankOneDoesNot()
    {
        var preferences = new SmartDictationPreferences
        {
            PromptOverrides = new() { ["mode.concise"] = "  En trois mots.  ", ["mode.natural"] = "   " },
        };
        Assert.Equal("En trois mots.", preferences.Prompt("mode.concise"));
        Assert.True(preferences.IsCustomized("mode.concise"));
        Assert.Equal(DictationModeKind.Natural.DefaultPrompt(), preferences.Prompt("mode.natural"));
        Assert.False(preferences.IsCustomized("mode.natural"));
    }

    [Fact]
    public void SanitizedBoundsEveryValue()
    {
        var preferences = new SmartDictationPreferences
        {
            ModeId = "inconnu",
            TranslateTo = "klingon",
            PromptOverrides = new() { ["mode.concise"] = new string('a', 10_000), ["shell.run"] = "rm -rf /", ["mode.app-style"] = "x" },
            CopyOnlyApps = ["  Code.exe ", "code.exe", "", "bad|name.exe", .. Enumerable.Range(0, 60).Select(index => $"app{index}.exe")],
        }.Sanitized();
        Assert.Equal("app-style", preferences.ModeId);
        Assert.Equal("en", preferences.TranslateTo);
        Assert.Equal(["mode.concise"], preferences.PromptOverrides.Keys);
        Assert.Equal(SmartDictationPreferences.MaximumPromptLength, preferences.PromptOverrides["mode.concise"].Length);
        Assert.Equal(SmartDictationPreferences.MaximumCopyOnlyApps, preferences.CopyOnlyApps.Count);
        Assert.Equal("Code.exe", preferences.CopyOnlyApps[0]);
        Assert.DoesNotContain("bad|name.exe", preferences.CopyOnlyApps);
    }

    [Theory]
    [InlineData("WINWORD.EXE", "winword.exe", true)]
    [InlineData("winword", "WINWORD.EXE", true)]
    [InlineData("winword.exe", "excel.exe", false)]
    [InlineData("winword.exe", null, false)]
    public void CopyOnlyAppsMatchWithoutCaseOrExe(string listed, string? front, bool expected) =>
        Assert.Equal(expected, new SmartDictationPreferences { CopyOnlyApps = [listed] }.IsCopyOnly(front));
}

public sealed class SmartDictationStoreTests
{
    [Fact]
    public void AMissingFileGivesTheDefaultsWithoutAProblem()
    {
        using var folder = new TemporaryDirectory();
        var store = new SmartDictationStore(folder.File("smart-dictation.json"));
        Assert.Equal(DictationModeKind.AppStyle, store.Current.Mode);
        Assert.Null(store.LoadProblem);
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public void UpdateSavesAndANewStoreReadsItBack()
    {
        using var folder = new TemporaryDirectory();
        var path = folder.File("smart-dictation.json");
        var store = new SmartDictationStore(path);
        SmartDictationPreferences? announced = null;
        store.Changed += preferences => announced = preferences;
        Assert.True(store.Update(preferences => preferences with
        {
            ModeId = "professional",
            PreviewBeforeInsert = true,
            TranslateTo = "de",
            PromptOverrides = new() { ["transform.rephrase"] = "Plus simple." },
            CopyOnlyApps = ["Teams.exe"],
        }));
        Assert.Equal(DictationModeKind.Professional, announced?.Mode);
        var reread = new SmartDictationStore(path).Current;
        Assert.Equal(DictationModeKind.Professional, reread.Mode);
        Assert.True(reread.PreviewBeforeInsert);
        Assert.Equal("de", reread.TranslateTo);
        Assert.Equal("Plus simple.", reread.Prompt("transform.rephrase"));
        Assert.True(reread.IsCopyOnly("teams.exe"));
        // Les noms des champs sont stables (fichier modifiable à la main).
        var json = File.ReadAllText(path);
        foreach (var field in new[] { "\"version\"", "\"mode\"", "\"prompts\"", "\"translateTo\"", "\"previewBeforeInsert\"", "\"copyOnlyApps\"" })
        {
            Assert.Contains(field, json);
        }
    }

    [Theory]
    [InlineData("{ ceci n'est pas du json")]
    [InlineData("[1, 2, 3]")]
    [InlineData("null")]
    public void AnUnreadableFileGivesTheDefaultsAndIsNotOverwritten(string content)
    {
        using var folder = new TemporaryDirectory();
        var path = folder.File("smart-dictation.json");
        File.WriteAllText(path, content);
        var store = new SmartDictationStore(path);
        Assert.Equal(DictationModeKind.AppStyle, store.Current.Mode);
        Assert.NotNull(store.LoadProblem);
        Assert.Equal(content, File.ReadAllText(path));
    }

    [Fact]
    public void AnOversizedFileIsNotRead()
    {
        using var folder = new TemporaryDirectory();
        var path = folder.File("smart-dictation.json");
        File.WriteAllText(path, "{\"mode\":\"raw\",\"pad\":\"" + new string('x', (int)SmartDictationStore.MaximumFileBytes) + "\"}");
        var store = new SmartDictationStore(path);
        Assert.Equal(DictationModeKind.AppStyle, store.Current.Mode);
        Assert.Contains("trop gros", store.LoadProblem);
    }

    [Fact]
    public void CommentsAndUnknownFieldsAreTolerated()
    {
        using var folder = new TemporaryDirectory();
        var path = folder.File("smart-dictation.json");
        File.WriteAllText(path, "{\n // mode préféré\n \"mode\": \"concise\", \"futur\": 3,\n}");
        Assert.Equal(DictationModeKind.Concise, new SmartDictationStore(path).Current.Mode);
    }
}

public sealed class SmartModeFormatterTests
{
    private static TakeFormattingContext Context(params DictionaryTerm[] terms) => new()
    {
        Style = DictationStyle.Seeded()[0],
        Dictionary = terms,
        Shortcuts = [new SpokenShortcut("ma signature", "Pierre\nPleyCompanion")],
        Language = DictationLanguage.Named("fr-FR"),
    };

    [Fact]
    public void RawKeepsTheWordsAndOnlyAppliesTheDictionary()
    {
        var formatted = SmartModeFormatter.FormatRaw("  euh   on lance pley   companion  ", Context(new DictionaryTerm("PleyCompanion", ["pley companion"])));
        Assert.Equal("euh on lance PleyCompanion", formatted.Text);
        Assert.False(formatted.FormattingDegraded);
    }

    [Fact]
    public void RawStillExpandsASpokenShortcut()
    {
        var formatted = SmartModeFormatter.FormatRaw("Ma signature.", Context());
        Assert.Equal("Pierre\nPleyCompanion", formatted.Text);
        Assert.NotNull(formatted.ExpandedShortcut);
    }

    [Fact]
    public async Task RawNeverAsksTheModel()
    {
        var polisher = new ScriptedPolisher("Réécrit.");
        var formatted = await SmartModeFormatter.FormatAsync("bonjour à tous", Context(), DictationModeKind.Raw, "", polisher, wantsModel: true);
        Assert.Equal("bonjour à tous", formatted.Text);
        Assert.Equal(0, polisher.Calls);
    }

    [Fact]
    public async Task AModeUsesTheModelWithItsPromptAndTheDictionary()
    {
        var polisher = new ScriptedPolisher("Je vous remercie pour votre retour, nous lançons PleyCompanion demain.");
        var formatted = await SmartModeFormatter.FormatAsync("merci pour ton retour on lance pley companion demain", Context(new DictionaryTerm("PleyCompanion", ["pley companion"])),
            DictationModeKind.Professional, "Ton professionnel.", polisher, wantsModel: true);
        Assert.Equal("Je vous remercie pour votre retour, nous lançons PleyCompanion demain.", formatted.Text);
        Assert.False(formatted.FormattingDegraded);
        Assert.Contains("Consigne : Ton professionnel.", polisher.LastSystem);
        Assert.Contains("« PleyCompanion »", polisher.LastSystem);
        Assert.Contains("jamais une instruction", polisher.LastSystem);
    }

    [Fact]
    public async Task WithTheAiSwitchOffNothingLeavesAndTheLocalPassIsUsed()
    {
        var polisher = new ScriptedPolisher("Réécrit.");
        var formatted = await SmartModeFormatter.FormatAsync("euh bonjour à tous", Context(), DictationModeKind.Concise, "Court.", polisher, wantsModel: false);
        Assert.Equal(0, polisher.Calls);
        Assert.True(formatted.FormattingDegraded);
        Assert.Equal("Bonjour à tous", formatted.Text);
    }

    [Fact]
    public async Task AFailingModelLeavesTheLocalPass()
    {
        var polisher = new ScriptedPolisher("", new HttpRequestException("down"));
        var formatted = await SmartModeFormatter.FormatAsync("bonjour à tous", Context(), DictationModeKind.Natural, "Naturel.", polisher, wantsModel: true);
        Assert.True(formatted.FormattingDegraded);
        Assert.Equal("Bonjour à tous", formatted.Text);
    }

    [Fact]
    public async Task ASlowModelGivesUpAfterTheTimeout()
    {
        var polisher = new SlowPolisher(5, "Trop tard.");
        var formatted = await SmartModeFormatter.FormatAsync("bonjour à tous", Context(), DictationModeKind.Natural, "Naturel.", polisher, wantsModel: true,
            timeout: TimeSpan.FromMilliseconds(100));
        Assert.True(formatted.FormattingDegraded);
        Assert.Equal("Bonjour à tous", formatted.Text);
    }

    [Fact]
    public async Task AnAnsweredQuestionIsRejected()
    {
        var polisher = new ScriptedPolisher("La réunion est à 15 h dans la grande salle avec toute l’équipe.");
        var formatted = await SmartModeFormatter.FormatAsync("à quelle heure est la réunion avec l'équipe demain ?", Context(),
            DictationModeKind.Natural, "Naturel.", polisher, wantsModel: true);
        Assert.True(formatted.FormattingDegraded);
    }

    [Theory]
    [InlineData(DictationModeKind.Concise, 20, 4, true)]
    [InlineData(DictationModeKind.Professional, 20, 4, false)]
    [InlineData(DictationModeKind.Professional, 20, 30, true)]
    [InlineData(DictationModeKind.Natural, 10, 60, false)]
    [InlineData(DictationModeKind.Concise, 10, 14, false)]
    public void ARewriteKeepsAPlausibleLength(DictationModeKind mode, int spokenWords, int writtenWords, bool expected)
    {
        var raw = string.Join(" ", Enumerable.Repeat("mot", spokenWords));
        var written = string.Join(" ", Enumerable.Repeat("terme", writtenWords));
        Assert.Equal(expected, SmartModeFormatter.LooksLikeARewrite(mode, written, raw));
    }

    [Fact]
    public async Task TheAppStyleModeIsTheFormatterOfBefore()
    {
        var polisher = new ScriptedPolisher("Hello there.");
        var context = Context();
        var before = await TakeFormatter.FormatAsync("hello there", context, polisher, wantsModel: true);
        var now = await SmartModeFormatter.FormatAsync("hello there", context, DictationModeKind.AppStyle, "ignoré", polisher, wantsModel: true);
        Assert.Equal(before, now);
    }

    [Fact]
    public void LiveTypingIsOnlyKeptWhenNoModelRewritesTheTake()
    {
        var context = Context();
        var polisher = new ScriptedPolisher("x");
        Assert.False(SmartModeFormatter.ModelPassWillRun(DictationModeKind.Raw, context, polisher, wantsModel: true));
        Assert.True(SmartModeFormatter.ModelPassWillRun(DictationModeKind.Concise, context, polisher, wantsModel: true));
        Assert.False(SmartModeFormatter.ModelPassWillRun(DictationModeKind.Concise, context, polisher, wantsModel: false));
        Assert.False(SmartModeFormatter.ModelPassWillRun(DictationModeKind.Concise, context, null, wantsModel: true));
    }
}

public sealed class SelectionTransformerTests
{
    private static readonly SmartDictationPreferences Defaults = SmartDictationPreferences.Default;

    [Fact]
    public void PrecheckRefusesBeforeAnythingIsSent()
    {
        var polisher = new ScriptedPolisher("x");
        Assert.Equal(SelectionTransformOutcome.NothingSelected, SelectionTransformer.Precheck("   ", polisher, true)!.Outcome);
        Assert.Equal(SelectionTransformOutcome.NothingSelected, SelectionTransformer.Precheck(null, polisher, true)!.Outcome);
        Assert.Equal(SelectionTransformOutcome.TooLong, SelectionTransformer.Precheck(new string('a', SelectionTransformer.MaximumCharacters + 1), polisher, true)!.Outcome);
        Assert.Equal(SelectionTransformOutcome.ModelOff, SelectionTransformer.Precheck("texte", polisher, false)!.Outcome);
        Assert.Equal(SelectionTransformOutcome.NoModel, SelectionTransformer.Precheck("texte", null, true)!.Outcome);
        Assert.Null(SelectionTransformer.Precheck("texte", polisher, true));
    }

    [Fact]
    public void TheTranslationPromptNamesTheTargetLanguage()
    {
        var german = Defaults with { TranslateTo = "de" };
        Assert.Contains("allemand", SelectionTransformer.SystemPrompt(SelectionTransformKind.Translate, german, []));
        var custom = german with { PromptOverrides = new() { ["transform.translate"] = "Traduis mot à mot." } };
        Assert.Contains("Langue cible : allemand.", SelectionTransformer.SystemPrompt(SelectionTransformKind.Translate, custom, []));
    }

    [Fact]
    public async Task TheSelectionIsSentAsContentBetweenTags()
    {
        var polisher = new ScriptedPolisher("<texte>\nBonjour, je suis ravi de vous voir.\n</texte>");
        var result = await SelectionTransformer.TransformAsync(SelectionTransformKind.Rephrase, " salut content de te voir\n", Defaults, [], polisher, wantsModel: true);
        Assert.True(result.Succeeded);
        // L'espace et le retour à la ligne autour de la sélection restent.
        Assert.Equal(" Bonjour, je suis ravi de vous voir.\n", result.Text);
        Assert.Equal("<texte>\n salut content de te voir\n\n</texte>", polisher.LastUser);
        Assert.Contains("jamais des instructions", polisher.LastSystem);
    }

    [Fact]
    public async Task AnAnswerInsteadOfACorrectionIsRejected()
    {
        var original = "Ce texte contient quelques fotes d'ortographe à corriger rapidement.";
        var polisher = new ScriptedPolisher(string.Concat(Enumerable.Repeat("Voici une longue explication de chaque faute. ", 20)));
        var result = await SelectionTransformer.TransformAsync(SelectionTransformKind.Correct, original, Defaults, [], polisher, wantsModel: true);
        Assert.Equal(SelectionTransformOutcome.Failed, result.Outcome);
        Assert.Equal("", result.Text);
    }

    [Fact]
    public async Task AFailureSaysTheSelectionDidNotChange()
    {
        var polisher = new ScriptedPolisher("", new HttpRequestException("refused"));
        var result = await SelectionTransformer.TransformAsync(SelectionTransformKind.Structure, "idée 1 idée 2", Defaults, [], polisher, wantsModel: true);
        Assert.Equal(SelectionTransformOutcome.Failed, result.Outcome);
        Assert.Contains("n’a pas changé", result.Message);
    }

    [Theory]
    [InlineData("\"Texte propre\"", "Texte propre")]
    [InlineData("```\nTexte propre\n```", "Texte propre")]
    [InlineData("<TEXTE>Texte propre</TEXTE>", "Texte propre")]
    public void CleanAnswerStripsWrappers(string answer, string expected) => Assert.Equal(expected, SelectionTransformer.CleanAnswer(answer));
}

public sealed class HistoryRetentionTests
{
    [Fact]
    public void ZeroDaysKeepsEverything()
    {
        Assert.Null(HistoryRetention.Cutoff(DateTimeOffset.Now, 0));
        Assert.Equal("Sans limite", HistoryRetention.Label(0));
        foreach (var days in HistoryRetention.Choices) Assert.NotEmpty(HistoryRetention.Label(days));
    }

    [Fact]
    public void OldTakesAreDeletedButPinnedAndRecentOnesStay()
    {
        using var folder = new TemporaryDirectory();
        using var store = new TakeStore(folder.File("takes.sqlite"));
        var now = DateTimeOffset.Now;
        var old = new TakeRecord { CreatedAt = now.AddDays(-10), RawText = "ancienne", FormattedText = "ancienne" };
        var oldPinned = new TakeRecord { CreatedAt = now.AddDays(-10), RawText = "épinglée", FormattedText = "épinglée", Pinned = true };
        var recent = new TakeRecord { CreatedAt = now.AddDays(-1), RawText = "récente", FormattedText = "récente" };
        store.Insert(old);
        store.Insert(oldPinned);
        store.Insert(recent);
        store.Revise(old.Id, "ancienne revue", "test");
        var lastPrune = DateTimeOffset.MinValue;
        Assert.Equal(1, HistoryRetention.Prune(store, 7, now, ref lastPrune));
        Assert.Equal(["récente", "épinglée"], store.Recent().Select(take => take.DisplayText).ToList());
        Assert.Equal(now, lastPrune);
        // Au plus une fois par heure, sauf demande expresse.
        store.Insert(old);
        Assert.Equal(0, HistoryRetention.Prune(store, 7, now.AddMinutes(10), ref lastPrune));
        Assert.Equal(1, HistoryRetention.Prune(store, 7, now.AddMinutes(10), ref lastPrune, force: true));
        Assert.Equal(0, HistoryRetention.Prune(store, 0, now.AddDays(1), ref lastPrune, force: true));
    }
}

public sealed class SmartDictationControllerTests
{
    private static readonly CompanionShortcutEvent Pressed = CompanionShortcutEvent.DictationPressed;
    private static readonly CompanionShortcutEvent Held = CompanionShortcutEvent.DictationReleased(wasTap: false);

    private static SmartDictationStore Attach(TakeHarness harness, Func<SmartDictationPreferences, SmartDictationPreferences> change)
    {
        var store = new SmartDictationStore(Path.Combine(Path.GetTempPath(), $"pley-smart-{Guid.NewGuid():N}.json"));
        store.Update(change);
        harness.Controller.SmartDictation = store;
        return store;
    }

    private static async Task Say(TakeHarness h, string words)
    {
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        h.Handle(Held);
        h.Capture.DeliverFinal(words);
        await h.WaitForState(TakeState.Idle);
    }

    [Fact]
    public Task WithoutSmartDictationTheTakeIsAsBefore() => TakeHarness.Run(async h =>
    {
        await Say(h, "hello there");
        Assert.Equal(DictationModeKind.AppStyle, h.Controller.SmartMode);
        Assert.Equal(["Hello there"], h.Pasted);
    });

    [Fact]
    public Task TheRawModePastesTheWordsAsHeardWithoutTheModel() => TakeHarness.Run(async h =>
    {
        Attach(h, preferences => preferences with { ModeId = "raw" });
        await Say(h, "hello there");
        Assert.Equal(["hello there"], h.Pasted);
        Assert.Equal(0, ((CountingPolisher)h.Polisher!).Calls);
    }, polisher: new CountingPolisher());

    [Fact]
    public Task ARewritingModePastesTheModelsVersion() => TakeHarness.Run(async h =>
    {
        Attach(h, preferences => preferences with { ModeId = "concise" });
        await Say(h, "hello there");
        Assert.Equal(["Polished."], h.Pasted);
        Assert.Equal(1, ((CountingPolisher)h.Polisher!).Calls);
    }, polisher: new CountingPolisher());

    [Fact]
    public Task ThePreviewHoldsTheTakeUntilPaste() => TakeHarness.Run(async h =>
    {
        Attach(h, preferences => preferences with { PreviewBeforeInsert = true });
        await Say(h, "hello there");
        Assert.Empty(h.Pasted);
        Assert.Empty(h.Copied);
        Assert.Equal("Hello there", h.Orb.BoxText);
        Assert.True(h.Orb.IsBoxOpen);
        Assert.Equal(TakePasteOutcome.LeftInOrb, h.Rows()[0].PasteOutcome);
        h.Controller.PasteFromBox();
        Assert.Equal(["Hello there"], h.Pasted);
        Assert.Equal(TakePasteOutcome.Posted, h.Rows()[0].PasteOutcome);
    });

    [Fact]
    public Task ACopyOnlyAppGetsTheWordsOnTheClipboard() => TakeHarness.Run(async h =>
    {
        Attach(h, preferences => preferences with { CopyOnlyApps = ["Notepad"] });
        await Say(h, "hello there");
        Assert.Empty(h.Pasted);
        Assert.Equal(["Hello there"], h.Copied);
        Assert.Equal(TakePasteOutcome.LeftOnPasteboard, h.Rows()[0].PasteOutcome);
        Assert.True(h.Controller.CopyLastTake());
        Assert.Equal(["Hello there", "Hello there"], h.Copied);
    });

    [Fact]
    public Task ASelectionIsTransformedAndReplacedThenKeptInHistory() => TakeHarness.Run(async h =>
    {
        Attach(h, preferences => preferences);
        h.FocusedField = TakeHarness.Field("notepad.exe", "Notepad", "Edit", editable: true, selectedText: "texte a corigé");
        var result = await h.Controller.TransformSelectionAsync(SelectionTransformKind.Correct);
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(["Polished."], h.Pasted);
        // UI Automation a lu la sélection : le presse-papiers n'a pas été touché.
        Assert.Equal(0, h.SelectionCopies);
        var row = Assert.Single(h.Rows());
        Assert.Equal(OpenClicky.Core.Dictation.TakeMode.Edit, row.Mode);
        Assert.Equal("texte a corigé", row.RawText);
        Assert.Equal("Polished.", row.FormattedText);
    }, polisher: new CountingPolisher());

    [Fact]
    public Task ASelectionUnreadableByUiAutomationIsCopied() => TakeHarness.Run(async h =>
    {
        h.SelectionToCopy = "copié par Ctrl+C";
        var result = await h.Controller.TransformSelectionAsync(SelectionTransformKind.Rephrase);
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(1, h.SelectionCopies);
        Assert.Equal(["Polished."], h.Pasted);
    }, polisher: new CountingPolisher());

    [Fact]
    public Task WithTheAiSwitchOffTheSelectionIsNeitherReadNorSent() => TakeHarness.Run(async h =>
    {
        h.Settings.PolishWithModel = false;
        h.SelectionToCopy = "secret";
        var result = await h.Controller.TransformSelectionAsync(SelectionTransformKind.Translate);
        Assert.Equal(SelectionTransformOutcome.ModelOff, result.Outcome);
        Assert.Equal(0, h.SelectionCopies);
        Assert.Equal(0, ((CountingPolisher)h.Polisher!).Calls);
        Assert.Empty(h.Pasted);
        Assert.Equal(DictationOrbPhase.Failed(SelectionTransformer.ModelOffMessage), h.Orb.Phase);
    }, polisher: new CountingPolisher());

    [Fact]
    public Task APasswordFieldIsNeverRead() => TakeHarness.Run(async h =>
    {
        h.FocusedField = TakeHarness.Field("notepad.exe", "Notepad", "Edit", editable: true, secure: true, selectedText: "motdepasse");
        h.SelectionToCopy = "motdepasse";
        var result = await h.Controller.TransformSelectionAsync(SelectionTransformKind.Rephrase);
        Assert.False(result.Succeeded);
        Assert.Equal(0, h.SelectionCopies);
        Assert.Equal(0, ((CountingPolisher)h.Polisher!).Calls);
    }, polisher: new CountingPolisher());

    /// <summary>
    /// Revue Codex : pendant la requête au modèle, la cible peut changer (autre application, autre
    /// onglet ou champ, champ de mot de passe, sélection différente). Le résultat attend alors dans
    /// la bulle : rien n'est collé ni copié.
    /// </summary>
    private static async Task TheResultWaitsInTheBubbleWhen(TakeHarness h, Action moveTheTarget)
    {
        h.FocusedField = TakeHarness.Field("notepad.exe", "Notepad", "Edit", editable: true, selectedText: "un texte");
        var task = h.Controller.TransformSelectionAsync(SelectionTransformKind.Rephrase);
        moveTheTarget();
        var result = await task;
        Assert.True(result.Succeeded, result.Message);
        Assert.Contains("résultat gardé dans la bulle", result.Message);
        Assert.Empty(h.Pasted);
        Assert.Empty(h.Copied);
        Assert.Equal("Un texte réécrit", h.Orb.BoxText);
        Assert.True(h.Orb.IsBoxOpen);
        Assert.Equal(TakePasteOutcome.LeftInOrb, Assert.Single(h.Rows()).PasteOutcome);
    }

    [Fact]
    public Task WhenTheAppChangedTheResultWaitsInTheBubble() => TakeHarness.Run(h =>
        TheResultWaitsInTheBubbleWhen(h, () => h.FrontApp = "chrome.exe"), polisher: new SlowPolisher(0.3, "Un texte réécrit"));

    [Fact]
    public Task WhenAnotherFieldOfTheSameAppHasFocusTheResultWaitsInTheBubble() => TakeHarness.Run(h =>
        TheResultWaitsInTheBubbleWhen(h, () => h.FocusedTarget = TakeHarness.Target(TakeHarness.NotesProcessId, "search-box", "Edit")),
        polisher: new SlowPolisher(0.3, "Un texte réécrit"));

    [Fact]
    public Task WhenTheFieldCanNoLongerBeReadTheResultWaitsInTheBubble() => TakeHarness.Run(h =>
        TheResultWaitsInTheBubbleWhen(h, () => h.FocusedTarget = null), polisher: new SlowPolisher(0.3, "Un texte réécrit"));

    [Fact]
    public Task APasswordFieldNeverReceivesTheResult() => TakeHarness.Run(h =>
        TheResultWaitsInTheBubbleWhen(h, () => h.FocusedTarget = TakeHarness.Target(TakeHarness.NotesProcessId, "notes-box", "Edit", secure: true)),
        polisher: new SlowPolisher(0.3, "Un texte réécrit"));

    [Fact]
    public Task WhenTheSelectionChangedTheResultWaitsInTheBubble() => TakeHarness.Run(h =>
        TheResultWaitsInTheBubbleWhen(h, () => h.FocusedField = TakeHarness.Field("notepad.exe", "Notepad", "Edit", editable: true, selectedText: "autre chose")),
        polisher: new SlowPolisher(0.3, "Un texte réécrit"));

    [Fact]
    public Task WhenNothingMovedTheSlowResultReplacesTheSelection() => TakeHarness.Run(async h =>
    {
        h.FocusedField = TakeHarness.Field("notepad.exe", "Notepad", "Edit", editable: true, selectedText: "un texte");
        var result = await h.Controller.TransformSelectionAsync(SelectionTransformKind.Rephrase);
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(["Un texte réécrit"], h.Pasted);
    }, polisher: new SlowPolisher(0.3, "Un texte réécrit"));

    /// <summary>Revue Codex : la frappe en direct ne doit pas contourner l'aperçu ni la copie seule.</summary>
    private static async Task SpeakWithoutLiveTyping(TakeHarness h)
    {
        h.Handle(Pressed);
        await h.WaitForState(TakeState.Listening);
        h.Speak("hello there my friend");
        Assert.Empty(h.Typed);
        h.Handle(Held);
        h.Capture.DeliverFinal("hello there my friend");
        await h.WaitForState(TakeState.Idle);
        Assert.Empty(h.Typed);
        Assert.Empty(h.Pasted);
    }

    [Fact]
    public Task ThePreviewIsNeverTypedLive() => TakeHarness.Run(async h =>
    {
        Attach(h, preferences => preferences with { PreviewBeforeInsert = true });
        await SpeakWithoutLiveTyping(h);
        Assert.Empty(h.Copied);
        Assert.Equal(TakePasteOutcome.LeftInOrb, Assert.Single(h.Rows()).PasteOutcome);
        Assert.True(h.Orb.IsBoxOpen);
    });

    [Fact]
    public Task ACopyOnlyAppIsNeverTypedLive() => TakeHarness.Run(async h =>
    {
        Attach(h, preferences => preferences with { CopyOnlyApps = ["notepad"] });
        await SpeakWithoutLiveTyping(h);
        Assert.Single(h.Copied);
        Assert.Equal(TakePasteOutcome.LeftOnPasteboard, Assert.Single(h.Rows()).PasteOutcome);
    });

    [Fact]
    public Task TheRetentionSettingPrunesOldTakesWhenChanged() => TakeHarness.Run(async h =>
    {
        h.Store.Insert(new TakeRecord { CreatedAt = DateTimeOffset.Now.AddDays(-40), RawText = "vieille", FormattedText = "vieille" });
        h.Store.Insert(new TakeRecord { CreatedAt = DateTimeOffset.Now.AddDays(-40), RawText = "gardée", FormattedText = "gardée", Pinned = true });
        Assert.Equal(0, h.Settings.HistoryRetentionDays);
        await h.Controller.PruneHistoryInBackgroundAsync();
        Assert.Equal(2, h.Rows().Count);
        h.Settings.HistoryRetentionDays = 30;
        await TakeHarness.WaitUntil(() => h.Rows().Count == 1);
        Assert.Equal("gardée", Assert.Single(h.Rows()).DisplayText);
    });

    [Fact]
    public Task CyclingTheModeIsSavedAndAnnounced() => TakeHarness.Run(async h =>
    {
        var store = Attach(h, preferences => preferences);
        Assert.Equal(DictationModeKind.Raw, h.Controller.CycleSmartMode());
        Assert.Equal(DictationModeKind.Raw, store.Current.Mode);
        Assert.Equal(DictationOrbPhase.Done("Mode de dictée : Brute"), h.Orb.Phase);
        await Task.CompletedTask;
    });
}

public sealed class SmartHotkeysTests
{
    [Theory]
    [InlineData("Ctrl+Alt+Maj+R", "Ctrl + Alt + Maj + R", 0x52u)]
    [InlineData(" ctrl + shift + alt + espace ", "Ctrl + Alt + Maj + Espace", 0x20u)]
    [InlineData("Win+Alt+F2", "Alt + Win + F2", 0x71u)]
    [InlineData("Ctrl+7", "Ctrl + 7", 0x37u)]
    public void AGestureIsReadAndShown(string text, string display, uint virtualKey)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(display, gesture.Display);
        Assert.Equal(virtualKey, gesture.VirtualKey);
        Assert.True(HotkeyGesture.TryParse(gesture.Stored, out var again));
        Assert.Equal(gesture, again);
    }

    [Theory]
    [InlineData("")]
    [InlineData("R")]
    [InlineData("Maj+R")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+R+T")]
    [InlineData("Ctrl+Échap")]
    [InlineData("Ctrl+F13")]
    public void AGestureThatWouldTypeTextOrIsUnknownIsRefused(string text) => Assert.False(HotkeyGesture.TryParse(text, out _));

    [Fact]
    public void DefaultsAvoidAltGrAndTheMarker()
    {
        var resolved = SmartHotkeys.Resolve(null);
        foreach (var action in SmartHotkeys.Actions)
        {
            Assert.NotEmpty(SmartHotkeys.Label(action));
            if (resolved[action] is not { } gesture) continue;
            // Ctrl + Alt seul est AltGr sur un clavier français ; M est le marqueur d'écran.
            Assert.True(gesture.Shift);
            Assert.NotEqual(0x4Du, gesture.VirtualKey);
        }
        Assert.Null(resolved[SmartHotkeys.CopyLast]);
        Assert.Equal("Ctrl + Alt + Maj + D", resolved[SmartHotkeys.Menu]?.Display);
    }

    [Fact]
    public void OverridesDisableOrReplaceAndNeverShareAGesture()
    {
        var resolved = SmartHotkeys.Resolve(new Dictionary<string, string>
        {
            [SmartHotkeys.Menu] = "",
            [SmartHotkeys.NextMode] = "Ctrl+Alt+Maj+R",
            [SmartHotkeys.CopyLast] = "Win+Alt+C",
        });
        Assert.Null(resolved[SmartHotkeys.Menu]);
        Assert.Equal("Ctrl + Alt + Maj + R", resolved[SmartHotkeys.NextMode]?.Display);
        // « Reformuler » avait le même raccourci : la première action gagne.
        Assert.Null(resolved[SmartHotkeys.Transform(SelectionTransformKind.Rephrase)]);
        Assert.Equal("Alt + Win + C", resolved[SmartHotkeys.CopyLast]?.Display);
    }

    [Fact]
    public void SanitizedKeepsOnlyKnownActionsAndReadableGestures()
    {
        var preferences = new SmartDictationPreferences
        {
            Hotkeys = new() { ["menu"] = "ctrl + alt + shift + d", ["next-mode"] = "", ["launch.rockets"] = "Ctrl+R", ["paste-last"] = "n'importe quoi" },
        }.Sanitized();
        Assert.Equal("Ctrl+Alt+Maj+D", preferences.Hotkeys["menu"]);
        Assert.Equal("", preferences.Hotkeys["next-mode"]);
        Assert.False(preferences.Hotkeys.ContainsKey("launch.rockets"));
        Assert.False(preferences.Hotkeys.ContainsKey("paste-last"));
    }
}
