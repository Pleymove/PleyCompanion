using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Tests.Companion;

/// <summary>0.13.1: graphite is the island's default style, and a profile still on black moves to it once.</summary>
public class IslandAppearanceTests
{
    [Fact]
    public void ANewProfileIsGraphite()
    {
        var preferences = Preferences.InMemory();
        IslandLooks.ResetToBlackOnce(preferences);
        IslandLooks.MoveToGraphiteOnce(preferences);
        Assert.Equal(IslandLook.Graphite, IslandLooks.Current(preferences));
        Assert.True(preferences.GetBool(IslandLooks.GraphiteOnceKey));
    }

    [Fact]
    public void AProfileOnBlackMovesToGraphiteOnceAndALaterBlackIsKept()
    {
        var preferences = Preferences.InMemory();
        preferences.Set(IslandLooks.BlackResetKey, true);
        preferences.Set(IslandLooks.DefaultsKey, "black");
        IslandLooks.MoveToGraphiteOnce(preferences);
        Assert.Equal(IslandLook.Graphite, IslandLooks.Current(preferences));
        // Picked again afterwards: black stays black.
        preferences.Set(IslandLooks.DefaultsKey, IslandLook.Black.RawValue());
        IslandLooks.MoveToGraphiteOnce(preferences);
        Assert.Equal(IslandLook.Black, IslandLooks.Current(preferences));
    }

    [Fact]
    public void TheOldSliderAtZeroCountsAsBlackAndMoves()
    {
        var preferences = Preferences.InMemory();
        preferences.Set(IslandLooks.BlackResetKey, true);
        preferences.Set(IslandLooks.LegacyGlassLevelKey, 0.0);
        Assert.Equal(IslandLook.Black, IslandLooks.Current(preferences));
        IslandLooks.MoveToGraphiteOnce(preferences);
        Assert.Equal(IslandLook.Graphite, IslandLooks.Current(preferences));
    }

    [Theory]
    [InlineData("glass", IslandLook.Glass)]
    [InlineData("blend", IslandLook.Blend)]
    [InlineData("graphite", IslandLook.Graphite)]
    public void GlassBlendAndGraphiteAreKept(string stored, IslandLook expected)
    {
        var preferences = Preferences.InMemory();
        preferences.Set(IslandLooks.BlackResetKey, true);
        preferences.Set(IslandLooks.DefaultsKey, stored);
        IslandLooks.MoveToGraphiteOnce(preferences);
        Assert.Equal(expected, IslandLooks.Current(preferences));
        Assert.Equal(stored, preferences.GetString(IslandLooks.DefaultsKey));
    }

    [Fact]
    public void ThePickerOffersGraphiteFirstWithFrenchNames()
    {
        Assert.Equal(IslandLook.Graphite, IslandLooks.Choices[0]);
        Assert.Equal(4, IslandLooks.Choices.Count);
        Assert.Equal(new[] { "Graphite", "Verre", "Fondu", "Noir" }, IslandLooks.Choices.Select(look => look.Title()));
        Assert.All(IslandLooks.Choices, look => Assert.Equal(look, IslandLooks.FromRawValue(look.RawValue())));
        Assert.All(IslandLooks.Choices, look => Assert.False(string.IsNullOrWhiteSpace(look.Footnote())));
    }
}

public class IslandBadgeTests
{
    [Fact]
    public void AFinishedAgentWaitsUntilThePanelOpens()
    {
        var tracker = new IslandBadgeTracker();
        Assert.Equal(IslandBadge.None, tracker.Current(needsAction: false));
        // Running: nothing waits yet.
        tracker.ObserveAgent("t1", "running", isRunning: true);
        Assert.Equal(IslandBadge.None, tracker.Current(false));
        tracker.ObserveAgent("t1", "completed", isRunning: false);
        Assert.Equal(IslandBadge.Unread, tracker.Current(false));
        tracker.MarkSeen();
        Assert.Equal(IslandBadge.None, tracker.Current(false));
        // The same result mirrored again stays read; a new one waits again.
        tracker.ObserveAgent("t1", "completed", isRunning: false);
        Assert.Equal(IslandBadge.None, tracker.Current(false));
        tracker.ObserveAgent("t2", "completed", isRunning: false);
        Assert.Equal(IslandBadge.Unread, tracker.Current(false));
    }

    [Fact]
    public void AFollowUpInTheSameThreadWithTheSameStatusIsUnreadAgain()
    {
        var tracker = new IslandBadgeTracker();
        tracker.ObserveAgent("t1", "completed", isRunning: false);
        tracker.MarkSeen();
        tracker.ObserveAgent("t1", "completed", isRunning: false);
        Assert.Equal(IslandBadge.None, tracker.Current(false));
        // A follow-up reuses the thread: it runs, then finishes with the same status.
        tracker.ObserveAgent("t1", "completed", isRunning: true);
        Assert.Equal(IslandBadge.None, tracker.Current(false));
        tracker.ObserveAgent("t1", "completed", isRunning: false);
        Assert.Equal(IslandBadge.Unread, tracker.Current(false));
    }

    [Fact]
    public void AnActionNeededOutranksAWaitingResult()
    {
        var tracker = new IslandBadgeTracker();
        tracker.ObserveAgent("t1", "completed", isRunning: false);
        Assert.Equal(IslandBadge.Attention, tracker.Current(needsAction: true));
        Assert.Equal(IslandBadge.Unread, tracker.Current(needsAction: false));
        tracker.ObserveAgent("", "", isRunning: false);
        Assert.True(tracker.HasUnread);
    }

    [Fact]
    public void TheIslandReadsTheScreenPauseFromThePrivacySetting()
    {
        // Settings → Privacy → Screen, and the tray menu.
        Assert.Equal(OpenClicky.Core.ScreenUnderstanding.ScreenPrivacySettings.PausedKey, IslandModel.ScreenPausedPreferenceKey);
        Assert.Equal("Pley ne regarde pas l’écran", IslandTexts.Text(IslandTexts.ScreenPausedKey));
    }
}
