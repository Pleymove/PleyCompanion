using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenRegion;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Tests.ScreenRegion;

public sealed class RegionActionsTests
{
    [Fact]
    public void EveryActionPierreAskedForIsInTheMenuOnceWithItsOwnKey()
    {
        Assert.Equal(Enum.GetValues<RegionActionKind>().Length, RegionActions.All.Count);
        Assert.Equal(RegionActions.All.Count, RegionActions.All.Select(action => action.Kind).Distinct().Count());
        Assert.Equal(RegionActions.All.Count, RegionActions.All.Select(action => action.ControlKey).Distinct().Count());
        Assert.Equal(RegionActions.All.Count, RegionActions.All.Select(action => action.Id).Distinct().Count());
        Assert.All(RegionActions.All, action => Assert.StartsWith(RegionActions.IdPrefix, action.Id));
        // Ctrl + A stays « tout sélectionner » in the search field.
        Assert.DoesNotContain(RegionActions.All, action => action.ControlKey == RegionActions.KeyA);
    }

    [Theory]
    [InlineData(RegionActionKind.ExtractText, RegionActionLocality.Local)]
    [InlineData(RegionActionKind.CopyText, RegionActionLocality.Local)]
    [InlineData(RegionActionKind.ToNote, RegionActionLocality.Local)]
    [InlineData(RegionActionKind.SaveCapture, RegionActionLocality.Local)]
    [InlineData(RegionActionKind.Explain, RegionActionLocality.RemoteAi)]
    [InlineData(RegionActionKind.Translate, RegionActionLocality.RemoteAi)]
    [InlineData(RegionActionKind.Summarize, RegionActionLocality.RemoteAi)]
    [InlineData(RegionActionKind.ExplainChart, RegionActionLocality.RemoteAi)]
    [InlineData(RegionActionKind.Annotate, RegionActionLocality.RemoteAi)]
    public void WhatLeavesThePcIsSaidOnEveryAction(RegionActionKind kind, RegionActionLocality locality)
    {
        var action = RegionActions.Info(kind);
        Assert.Equal(locality, action.Locality);
        Assert.Equal(locality == RegionActionLocality.Local ? "Sur ce PC" : "IA distante", action.LocalityLabel);
        // An AI action has a question; a local one never asks anything.
        Assert.Equal(locality == RegionActionLocality.RemoteAi, RegionPrompts.Question(kind) is not null);
    }

    [Fact]
    public void PrivacyDecisionsBecomeAccess()
    {
        Assert.Equal(RegionAccess.Full, RegionActions.Access(new ScreenDecision.Send([])));
        Assert.Equal(RegionAccess.LocalOnly, RegionActions.Access(new ScreenDecision.Withhold(ScreenWithheldReason.Paused)));
        Assert.Equal(RegionAccess.Refused, RegionActions.Access(new ScreenDecision.Withhold(ScreenWithheldReason.ExcludedApp)));
        Assert.Equal(RegionAccess.Refused, RegionActions.Access(new ScreenDecision.Withhold(ScreenWithheldReason.PrivateBrowsing)));
    }

    [Fact]
    public void ThePauseOnlyStopsWhatLeavesThePcAndKeepsTheProtections()
    {
        var masks = new List<PixelRect> { new(1, 2, 3, 4) };
        Assert.Equal(RegionAccess.Full, new RegionPrivacy(false, new ScreenDecision.Send(masks)).Access);
        Assert.Equal(RegionAccess.LocalOnly, new RegionPrivacy(true, new ScreenDecision.Send(masks)).Access);
        Assert.Equal(masks, new RegionPrivacy(true, new ScreenDecision.Send(masks)).Masks);
        Assert.Equal(RegionAccess.Refused, new RegionPrivacy(true, new ScreenDecision.Withhold(ScreenWithheldReason.ExcludedApp)).Access);
        Assert.Equal(RegionAccess.Refused, new RegionPrivacy(true, new ScreenDecision.Withhold(ScreenWithheldReason.PrivateBrowsing)).Access);
        Assert.Empty(new RegionPrivacy(false, new ScreenDecision.Withhold(ScreenWithheldReason.ExcludedApp)).Masks);
    }

    [Fact]
    public void PausedScreenLeavesOnlyLocalActions()
    {
        var menu = RegionActions.Menu(RegionAccess.LocalOnly, aiAvailable: true, ocrAvailable: true);
        Assert.All(menu, entry => Assert.Equal(entry.Action.Locality == RegionActionLocality.Local, entry.IsEnabled));
        Assert.All(menu.Where(entry => !entry.IsEnabled), entry => Assert.Equal(RegionActions.PausedReason, entry.DisabledReason));
    }

    [Fact]
    public void WithoutOcrTheTextActionsAreGreyedOutWithTheReason()
    {
        var menu = RegionActions.Menu(RegionAccess.Full, aiAvailable: true, ocrAvailable: false);
        foreach (var entry in menu)
        {
            Assert.Equal(!entry.Action.UsesOcr, entry.IsEnabled);
            if (entry.Action.UsesOcr) Assert.Equal(RegionActions.NoOcrReason, entry.DisabledReason);
        }
        Assert.True(menu.Single(entry => entry.Action.Kind == RegionActionKind.SaveCapture).IsEnabled);
    }

    [Fact]
    public void WithoutAiTheAiActionsAreGreyedOut()
    {
        var menu = RegionActions.Menu(RegionAccess.Full, aiAvailable: false, ocrAvailable: true);
        Assert.All(menu, entry => Assert.Equal(entry.Action.Locality == RegionActionLocality.Local, entry.IsEnabled));
    }

    [Fact]
    public void RefusedAccessEnablesNothing()
    {
        Assert.All(RegionActions.Menu(RegionAccess.Refused, true, true), entry => Assert.False(entry.IsEnabled));
    }

    [Theory]
    [InlineData("trad", RegionActionKind.Translate)]
    [InlineData("TRADUCTION", RegionActionKind.Translate)]
    [InlineData("resume", RegionActionKind.Summarize)]
    [InlineData("ocr", RegionActionKind.ExtractText)]
    [InlineData("graphique", RegionActionKind.ExplainChart)]
    [InlineData("png", RegionActionKind.SaveCapture)]
    [InlineData("note", RegionActionKind.ToNote)]
    public void TheSearchFieldFindsActionsByTitleOrWordAccentsIgnored(string typed, RegionActionKind expected)
    {
        var menu = RegionActions.Menu(RegionAccess.Full, true, true);
        Assert.Contains(RegionActions.Filter(menu, typed), entry => entry.Action.Kind == expected);
    }

    [Fact]
    public void AnEmptySearchKeepsTheWholeMenuInOrder()
    {
        var menu = RegionActions.Menu(RegionAccess.Full, true, true);
        Assert.Equal(menu, RegionActions.Filter(menu, "  "));
        Assert.Empty(RegionActions.Filter(menu, "zzzz"));
    }

    [Fact]
    public void ControlKeysRunTheirActionAndNothingElse()
    {
        Assert.Equal(RegionActionKind.Translate, RegionActions.Resolve(RegionActions.KeyT, control: true, shift: false, alt: false));
        Assert.Equal(RegionActionKind.CopyText, RegionActions.Resolve(RegionActions.KeyC, true, false, false));
        Assert.Equal(RegionActionKind.SaveCapture, RegionActions.Resolve(RegionActions.KeyS, true, false, false));
        Assert.Null(RegionActions.Resolve(RegionActions.KeyT, control: false, shift: false, alt: false));
        Assert.Null(RegionActions.Resolve(RegionActions.KeyT, true, shift: true, alt: false));
        Assert.Null(RegionActions.Resolve(RegionActions.KeyT, true, false, alt: true));
        Assert.Null(RegionActions.Resolve(RegionActions.KeyA, true, false, false));
        // Ctrl + C with text selected in the search field copies that text.
        Assert.Null(RegionActions.Resolve(RegionActions.KeyC, true, false, false, textSelected: true));
    }

    [Fact]
    public void ArrowsSkipGreyedOutLinesAndWrapRound()
    {
        var menu = RegionActions.Menu(RegionAccess.LocalOnly, true, true);
        var first = RegionActions.FirstEnabled(menu);
        Assert.Equal(RegionActionKind.ExtractText, menu[first].Action.Kind);
        var next = RegionActions.Move(menu, first, +1);
        Assert.Equal(RegionActionKind.CopyText, menu[next].Action.Kind);
        var afterCopy = RegionActions.Move(menu, next, +1);
        Assert.Equal(RegionActionKind.ToNote, menu[afterCopy].Action.Kind);
        // Up from the first enabled line wraps to the last enabled one.
        Assert.Equal(RegionActionKind.SaveCapture, menu[RegionActions.Move(menu, first, -1)].Action.Kind);
        Assert.Equal(-1, RegionActions.Move(RegionActions.Menu(RegionAccess.Refused, true, true), 0, 1));
        Assert.Equal(-1, RegionActions.FirstEnabled([]));
    }

    [Fact]
    public void ShortcutLabelsAreInTheLaunchersStyle()
    {
        Assert.Equal("Ctrl + T", RegionActions.Info(RegionActionKind.Translate).ShortcutLabel);
        Assert.Equal("Ctrl + E", RegionActions.Info(RegionActionKind.Explain).ShortcutLabel);
    }
}

public sealed class RegionShortcutTests
{
    [Fact]
    public void DefaultIsAltShiftSAndUnknownValuesKeepIt()
    {
        Assert.Equal(RegionShortcutChoice.AltShiftS, RegionShortcut.From(null));
        Assert.Equal(RegionShortcutChoice.AltShiftS, RegionShortcut.From("someLaterValue"));
        Assert.Equal(RegionShortcutChoice.Off, RegionShortcut.From("off"));
    }

    [Fact]
    public void ChoicesRoundTripThroughPreferences()
    {
        var preferences = OpenClicky.Core.Configuration.Preferences.InMemory();
        Assert.Equal(RegionShortcutChoice.AltShiftS, RegionShortcut.Load(preferences));
        foreach (var (choice, _) in RegionShortcut.Choices)
        {
            RegionShortcut.Save(preferences, choice);
            Assert.Equal(choice, RegionShortcut.Load(preferences));
        }
    }

    [Fact]
    public void EveryOfferedShortcutFollowsTheLaunchersRulesAndTakesNoKnownKey()
    {
        foreach (var (choice, title) in RegionShortcut.Choices)
        {
            var hotkey = RegionShortcut.Hotkey(choice);
            if (choice == RegionShortcutChoice.Off)
            {
                Assert.Null(hotkey);
                continue;
            }
            Assert.NotNull(hotkey);
            Assert.Null(LauncherHotkeys.Check(hotkey!, []));
            Assert.Equal(title, hotkey!.Label);
        }
    }
}

public sealed class RegionSelectionTests
{
    [Fact]
    public void ADragEitherWayGivesTheSameRectangle()
    {
        var forward = RegionSelection.FromDrag(10, 20, 110, 70, 1920, 1080);
        var backward = RegionSelection.FromDrag(110, 70, 10, 20, 1920, 1080);
        Assert.Equal(new PixelRect(10, 20, 100, 50), forward);
        Assert.Equal(forward, backward);
    }

    [Fact]
    public void AClickIsNotASelection()
    {
        Assert.Null(RegionSelection.FromDrag(100, 100, 103, 160, 1920, 1080));
        Assert.Null(RegionSelection.FromDrag(100, 100, 100, 100, 1920, 1080));
    }

    [Fact]
    public void ADragPastTheEdgeStaysInsideTheImage()
    {
        Assert.Equal(new PixelRect(0, 0, 50, 40), RegionSelection.FromDrag(-30, -10, 50, 40, 1920, 1080));
        Assert.Equal(new PixelRect(1900, 1000, 20, 80), RegionSelection.FromDrag(1900, 1000, 2500, 1300, 1920, 1080));
    }

    [Fact]
    public void ArrowsMoveAndResizeInsideTheImage()
    {
        var rect = new PixelRect(0, 0, 100, 50);
        Assert.Equal(new PixelRect(0, 0, 100, 50), RegionSelection.Nudge(rect, -1, -1, resize: false, 1920, 1080));
        Assert.Equal(new PixelRect(10, 0, 100, 50), RegionSelection.Nudge(rect, 1, 0, false, 1920, 1080, step: 10));
        Assert.Equal(new PixelRect(0, 0, 110, 50), RegionSelection.Nudge(rect, 1, 0, resize: true, 1920, 1080, step: 10));
        Assert.Equal(RegionSelection.SmallestSide, RegionSelection.Nudge(rect, 0, -1, true, 1920, 1080, step: 500).Height);
        Assert.Equal(1920 - 1900, RegionSelection.Nudge(new PixelRect(1900, 0, 20, 20), 1, 0, true, 1920, 1080, step: 50).Width);
    }

    [Fact]
    public void TheZoneMapsBackToTheScreenItWasTakenOf()
    {
        // A second monitor at 2560 px to the right, captured at half size.
        var capture = new CompanionScreenCapture([], "image/png", "screen 2", true, 1920, 1080,
            new PixelRect(2560, 0, 3840, 2160), 2, @"\\.\DISPLAY2", 1920, 1080);
        Assert.Equal(new PixelRect(2560 + 200, 100, 400, 200), RegionSelection.OnScreen(capture, new PixelRect(100, 50, 200, 100)));
    }

    [Fact]
    public void TheMenuGoesBesideTheSelectionAndStaysOnTheScreen()
    {
        Assert.Equal((612, 100), RegionSelection.MenuPlacement(100, 100, 600, 300, 360, 420, 1920, 1080));
        // No room on the right: on the left.
        Assert.Equal((1068, 100), RegionSelection.MenuPlacement(1440, 100, 1900, 300, 360, 420, 1920, 1080));
        // A selection near the bottom: the menu is lifted to fit.
        Assert.Equal(1080 - 420 - 12, RegionSelection.MenuPlacement(100, 1000, 400, 1070, 360, 420, 1920, 1080).Top);
        // The whole screen selected: inside it, on the right.
        var whole = RegionSelection.MenuPlacement(0, 0, 1920, 1080, 360, 420, 1920, 1080);
        Assert.InRange(whole.Left, 12, 1920 - 360 - 12);
    }

    [Fact]
    public void SizeLabelAndWholeScreen()
    {
        Assert.Equal("640 × 360", RegionSelection.SizeLabel(new PixelRect(0, 0, 640, 360)));
        Assert.Equal(new PixelRect(0, 0, 1920, 1080), RegionSelection.Whole(1920, 1080));
    }
}
