using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.TaskWidget;

namespace OpenClicky.Core.Tests.TaskWidget;

/// <summary>The floating tasks widget's preferences, placement and timing (Pley Tasks, lot 3).</summary>
public sealed class TaskWidgetTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 9, 0, 0, TimeSpan.FromHours(1));

    private static ScreenInfo Screen(string name, int left, int top, int width, int height, double scale = 1, bool primary = false,
                                     int taskbar = 48, bool taskbarOnTop = false)
    {
        var bounds = new PixelRect(left, top, width, height);
        var work = taskbarOnTop ? new PixelRect(left, top + taskbar, width, height - taskbar) : new PixelRect(left, top, width, height - taskbar);
        return new ScreenInfo(name, 0, bounds, work,
            new DoubleRect(left / scale, top / scale, width / scale, height / scale),
            new DoubleRect(work.Left / scale, work.Top / scale, work.Width / scale, work.Height / scale),
            scale, (int)(96 * scale), primary, false, 0);
    }

    // MARK: - Preferences

    [Fact]
    public void AFreshProfileHasTheWidgetOffWithSensibleDefaults()
    {
        var settings = new TaskWidgetSettings(Preferences.InMemory());
        Assert.False(settings.IsEnabled);
        Assert.Equal(TaskWidgetMode.Compact, settings.Mode);
        Assert.False(settings.IsPassive);
        Assert.Equal(TaskWidgetAnchor.TopRight, settings.Anchor);
        Assert.Equal(TaskWidgetSettings.DefaultMaxTasks, settings.MaxTasks);
        Assert.Equal(TaskWidgetFields.Due | TaskWidgetFields.Priority, settings.Fields);
        Assert.True(settings.HidesInFullScreen);
        Assert.Null(settings.HiddenUntil);
        Assert.Equal("today", settings.ViewId);
        Assert.Null(settings.ScreenDeviceName);
    }

    [Fact]
    public void ValuesAreKeptWithinTheirBoundsAndUnknownValuesFallBack()
    {
        var preferences = Preferences.InMemory();
        var settings = new TaskWidgetSettings(preferences);
        settings.Opacity = 0.05;
        settings.Width = 5000;
        settings.MaxTasks = 99;
        settings.HoverDelayMs = 10;
        Assert.Equal(TaskWidgetSettings.MinimumOpacity, settings.Opacity);
        Assert.Equal(TaskWidgetSettings.MaximumWidth, settings.Width);
        Assert.Equal(TaskWidgetSettings.MaximumMaxTasks, settings.MaxTasks);
        Assert.Equal(TaskWidgetSettings.MinimumHoverDelayMs, settings.HoverDelayMs);

        preferences.Set(TaskWidgetSettings.ModeKey, "holographic");
        preferences.Set(TaskWidgetSettings.AnchorKey, "middle");
        preferences.Set(TaskWidgetSettings.HiddenUntilKey, "pas une date");
        Assert.Equal(TaskWidgetMode.Compact, settings.Mode);
        Assert.Equal(TaskWidgetAnchor.TopRight, settings.Anchor);
        Assert.Null(settings.HiddenUntil);
    }

    [Fact]
    public void ModesAnchorsFieldsAndTheHiddenMomentReadBack()
    {
        var settings = new TaskWidgetSettings(Preferences.InMemory())
        {
            Mode = TaskWidgetMode.Transparent,
            Anchor = TaskWidgetAnchor.BottomLeft,
            Fields = TaskWidgetFields.Project | TaskWidgetFields.Tags,
            HiddenUntil = T0.AddHours(1),
        };
        Assert.Equal(TaskWidgetMode.Transparent, settings.Mode);
        Assert.Equal(TaskWidgetAnchor.BottomLeft, settings.Anchor);
        Assert.Equal(TaskWidgetFields.Project | TaskWidgetFields.Tags, settings.Fields);
        Assert.Equal(T0.AddHours(1), settings.HiddenUntil);
        Assert.Equal(["project", "tags"], TaskWidgetSettings.WriteFields(settings.Fields));
        settings.Fields = TaskWidgetFields.None;
        Assert.Equal(TaskWidgetFields.None, settings.Fields);
    }

    [Fact]
    public void ObservingTellsAboutEveryWidgetKeyUntilDisposed()
    {
        var preferences = Preferences.InMemory();
        var settings = new TaskWidgetSettings(preferences);
        var calls = 0;
        var observation = settings.Observe(() => calls++);
        settings.IsEnabled = true;
        settings.Mode = TaskWidgetMode.Floating;
        preferences.Set("other.key", true);
        Assert.Equal(2, calls);
        observation.Dispose();
        settings.IsPassive = true;
        Assert.Equal(2, calls);
    }

    // MARK: - Placement

    [Fact]
    public void ACornerWidgetStaysInsideTheWorkAreaAndNeverOverTheTaskbar()
    {
        var screens = new[] { Screen(@"\\.\DISPLAY1", 0, 0, 1920, 1080, primary: true) };
        var bottomRight = TaskWidgetLayout.Place(screens, null, TaskWidgetAnchor.BottomRight, 0, 0, 300, 200)!;
        Assert.Equal(new PixelRect(1920 - 16 - 300, 1080 - 48 - 16 - 200, 300, 200), bottomRight.Rect);
        var topLeft = TaskWidgetLayout.Place(screens, null, TaskWidgetAnchor.TopLeft, 0, 0, 300, 200)!;
        Assert.Equal(new PixelRect(16, 16, 300, 200), topLeft.Rect);
    }

    [Fact]
    public void ATaskbarAtTheTopPushesTheTopCornersDown()
    {
        var screens = new[] { Screen(@"\\.\DISPLAY1", 0, 0, 1920, 1080, primary: true, taskbarOnTop: true) };
        var topRight = TaskWidgetLayout.Place(screens, null, TaskWidgetAnchor.TopRight, 0, 0, 300, 200)!;
        Assert.Equal(48 + 16, topRight.Rect.Top);
    }

    [Fact]
    public void SizesFollowEachScreensOwnScale()
    {
        var screens = new[]
        {
            Screen(@"\\.\DISPLAY1", 0, 0, 1920, 1080, primary: true),
            Screen(@"\\.\DISPLAY2", 1920, 0, 3840, 2160, scale: 2, taskbar: 96),
        };
        var onSecond = TaskWidgetLayout.Place(screens, @"\\.\DISPLAY2", TaskWidgetAnchor.TopRight, 0, 0, 300, 200)!;
        Assert.Equal(@"\\.\DISPLAY2", onSecond.Screen.DeviceName);
        Assert.Equal(new PixelRect(1920 + 3840 - 32 - 600, 32, 600, 400), onSecond.Rect);
    }

    [Fact]
    public void AScreenThatIsGoneFallsBackToThePrimary()
    {
        var screens = new[] { Screen(@"\\.\DISPLAY2", -1920, 0, 1920, 1080), Screen(@"\\.\DISPLAY1", 0, 0, 1920, 1080, primary: true) };
        var placement = TaskWidgetLayout.Place(screens, @"\\.\DISPLAY9", TaskWidgetAnchor.TopLeft, 0, 0, 300, 200)!;
        Assert.Equal(@"\\.\DISPLAY1", placement.Screen.DeviceName);
        Assert.Null(TaskWidgetLayout.Place([], null, TaskWidgetAnchor.TopLeft, 0, 0, 300, 200));
    }

    [Fact]
    public void AFreeWidgetKeepsItsPlaceAsAFractionAndAWidgetLargerThanTheScreenShrinks()
    {
        var small = new[] { Screen(@"\\.\DISPLAY1", 0, 0, 1280, 720, primary: true) };
        var big = new[] { Screen(@"\\.\DISPLAY1", 0, 0, 2560, 1440, primary: true) };
        var onSmall = TaskWidgetLayout.Place(small, null, TaskWidgetAnchor.Free, 0.5, 0.5, 300, 200)!;
        var onBig = TaskWidgetLayout.Place(big, null, TaskWidgetAnchor.Free, 0.5, 0.5, 300, 200)!;
        Assert.Equal((1280 - 300) / 2, onSmall.Rect.Left);
        Assert.Equal((2560 - 300) / 2, onBig.Rect.Left);
        var tooBig = TaskWidgetLayout.Place(small, null, TaskWidgetAnchor.TopRight, 0, 0, 5000, 5000)!;
        Assert.True(tooBig.Rect.Right <= 1280 && tooBig.Rect.Bottom <= 720 - 48);
    }

    [Fact]
    public void ADropNearACornerSnapsAndADropElsewhereStaysFreeOnTheScreenUnderItsCentre()
    {
        var screens = new[] { Screen(@"\\.\DISPLAY1", 0, 0, 1920, 1080, primary: true), Screen(@"\\.\DISPLAY2", 1920, 0, 1920, 1080) };
        var nearTopRight = TaskWidgetLayout.Drop(screens, new PixelRect(1920 - 16 - 300 + 10, 16 + 12, 300, 200))!;
        Assert.Equal(TaskWidgetAnchor.TopRight, nearTopRight.Anchor);
        Assert.Equal(@"\\.\DISPLAY1", nearTopRight.ScreenDeviceName);

        var middleOfSecond = TaskWidgetLayout.Drop(screens, new PixelRect(1920 + 810, 416, 300, 200))!;
        Assert.Equal(TaskWidgetAnchor.Free, middleOfSecond.Anchor);
        Assert.Equal(@"\\.\DISPLAY2", middleOfSecond.ScreenDeviceName);
        Assert.Equal(0.5, middleOfSecond.FreeX, 2);
        // The free fractions put it back exactly where it was dropped.
        var back = TaskWidgetLayout.Place(screens, middleOfSecond.ScreenDeviceName, middleOfSecond.Anchor, middleOfSecond.FreeX,
            middleOfSecond.FreeY, 300, 200)!;
        Assert.Equal(new PixelRect(1920 + 810, 416, 300, 200), back.Rect);
    }

    [Fact]
    public void TheListOpensFromThePillsOwnCornerAndStaysOnScreen()
    {
        var work = new PixelRect(0, 0, 1920, 1032);
        var pill = new PixelRect(1920 - 16 - 64, 16, 64, 32);
        var down = TaskWidgetLayout.ExpandFrom(pill, work, 300, 400, growsUpward: false, alignsRight: true);
        Assert.Equal(pill.Right, down.Right);
        Assert.Equal(pill.Top, down.Top);
        var bottomPill = new PixelRect(16, 1032 - 16 - 32, 64, 32);
        var up = TaskWidgetLayout.ExpandFrom(bottomPill, work, 300, 2000, growsUpward: true, alignsRight: false);
        Assert.Equal(bottomPill.Left, up.Left);
        Assert.True(up.Top >= 0 && up.Bottom <= 1032);
        Assert.True(TaskWidgetLayout.GrowsUpward(TaskWidgetAnchor.BottomLeft, 0));
        Assert.True(TaskWidgetLayout.GrowsUpward(TaskWidgetAnchor.Free, 0.8));
        Assert.False(TaskWidgetLayout.GrowsUpward(TaskWidgetAnchor.TopLeft, 0.8));
        Assert.True(TaskWidgetLayout.AlignsRight(TaskWidgetAnchor.Free, 0.9));
    }

    // MARK: - Hover

    [Fact]
    public void APointerThatOnlyCrossesThePillOpensNothing()
    {
        var hover = new TaskWidgetHover(TimeSpan.FromMilliseconds(450));
        hover.Update(true, T0);
        hover.Update(true, T0.AddMilliseconds(200));
        hover.Update(false, T0.AddMilliseconds(250));
        hover.Update(true, T0.AddMilliseconds(300));
        Assert.False(hover.Update(true, T0.AddMilliseconds(600)));
        Assert.False(hover.IsOpen);
        Assert.True(hover.Update(true, T0.AddMilliseconds(760)));
        Assert.True(hover.IsOpen);
    }

    [Fact]
    public void TheListClosesOnlyAfterTheGraceAndHoldingKeepsItOpen()
    {
        var hover = new TaskWidgetHover(TimeSpan.FromMilliseconds(300));
        hover.OpenNow();
        hover.Update(false, T0);
        Assert.True(hover.IsOpen);
        hover.Update(true, T0.AddMilliseconds(200));
        hover.Update(false, T0.AddMilliseconds(300));
        Assert.True(hover.IsOpen);
        var hold = hover.Hold();
        hover.Update(false, T0.AddSeconds(5));
        Assert.True(hover.IsOpen);
        hold.Dispose();
        hold.Dispose();
        Assert.False(hover.IsHeld);
        hover.Update(false, T0.AddSeconds(6));
        Assert.True(hover.Update(false, T0.AddSeconds(7)));
        Assert.False(hover.IsOpen);
    }

    [Fact]
    public void ClosedUnderAStillPointerItWaitsForThePointerToLeave()
    {
        var hover = new TaskWidgetHover(TimeSpan.FromMilliseconds(300));
        hover.OpenNow();
        hover.CloseNow(pointerInside: true);
        hover.Update(true, T0);
        hover.Update(true, T0.AddSeconds(3));
        Assert.False(hover.IsOpen);
        Assert.Equal(0, hover.Progress(T0.AddSeconds(3)));
        hover.Update(false, T0.AddSeconds(4));
        hover.Update(true, T0.AddSeconds(5));
        Assert.Equal(0.5, hover.Progress(T0.AddSeconds(5).AddMilliseconds(150)), 2);
        hover.Update(true, T0.AddSeconds(5).AddMilliseconds(350));
        Assert.True(hover.IsOpen);
    }

    // MARK: - Passive mode

    [Fact]
    public void APassiveWidgetLetsClicksThroughUntilItsHandleWakesItThenGoesBackOnItsOwn()
    {
        var passive = new TaskWidgetPassive();
        Assert.True(passive.LetsClicksThrough(passiveSetting: true));
        Assert.False(passive.LetsClicksThrough(passiveSetting: false));
        passive.Wake();
        Assert.False(passive.LetsClicksThrough(true));
        Assert.False(passive.Update(pointerInside: true, isHeld: false, T0));
        Assert.False(passive.Update(false, false, T0.AddSeconds(1)));
        Assert.False(passive.Update(false, true, T0.AddSeconds(10)));
        Assert.False(passive.Update(false, false, T0.AddSeconds(11)));
        Assert.True(passive.Update(false, false, T0.AddSeconds(13.5)));
        Assert.True(passive.LetsClicksThrough(true));
    }

    // MARK: - Visibility

    [Fact]
    public void TheWidgetStepsAsideWhileHiddenOrBehindAFullScreenAppWhenConcentrationIsOn()
    {
        Assert.Equal(TaskWidgetVisibilityReason.SwitchedOff, TaskWidgetVisibility.Decide(false, null, T0, true, false));
        Assert.Equal(TaskWidgetVisibilityReason.HiddenForAWhile, TaskWidgetVisibility.Decide(true, T0.AddMinutes(5), T0, true, false));
        Assert.Equal(TaskWidgetVisibilityReason.Shown, TaskWidgetVisibility.Decide(true, T0.AddMinutes(-5), T0, true, false));
        Assert.Equal(TaskWidgetVisibilityReason.FullScreenApp, TaskWidgetVisibility.Decide(true, null, T0, true, true));
        Assert.Equal(TaskWidgetVisibilityReason.Shown, TaskWidgetVisibility.Decide(true, null, T0, false, true));
    }

    [Fact]
    public void HidingUntilTomorrowMorningMeansEightOClockTheNextDay()
    {
        var evening = new DateTimeOffset(2026, 12, 4, 22, 30, 0, TimeSpan.FromHours(1));
        Assert.Equal(new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.FromHours(1)), TaskWidgetVisibility.TomorrowMorning(evening));
        Assert.Equal(3, TaskWidgetVisibility.HideChoices.Count);
        Assert.Equal(T0.AddMinutes(30), TaskWidgetVisibility.HideChoices[0].Until(T0));
    }
}
