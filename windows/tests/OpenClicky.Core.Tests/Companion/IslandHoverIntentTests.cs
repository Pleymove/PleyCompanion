using OpenClicky.Core.Companion;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Companion;

/// <summary>0.12.9: the island opens when the pointer rests on it, not when it brushes past on its way to a tab.</summary>
public class IslandHoverIntentTests
{
    private static IslandHoverSample At(double seconds, bool inZone = true, double x = 100, double y = 2, bool button = false,
        bool fullScreen = false, bool blocked = false) => new(seconds, inZone, x, y, button, fullScreen, blocked);

    /// <summary>Polls every 50 ms from <paramref name="from"/> to <paramref name="to"/> with the pointer still in the zone.</summary>
    private static void Rest(IslandHoverIntent intent, double from, double to)
    {
        for (var time = from; time <= to + 1e-9; time += 0.05) intent.Update(At(time));
    }

    [Fact]
    public void APointerPassingThroughShowsNothing()
    {
        var intent = new IslandHoverIntent();
        Rest(intent, 0, 0.1);
        Assert.Equal(IslandHoverPhase.Intent, intent.Phase);
        Assert.Equal(0, intent.Progress);
        intent.Update(At(0.15, inZone: false));
        Assert.Equal(IslandHoverPhase.Resting, intent.Phase);
        Assert.False(intent.ShouldOpen);
        Assert.Equal("left", intent.LastCancelReason);
    }

    [Fact]
    public void RestingFillsTheGaugeLinearlyThenOpens()
    {
        var intent = new IslandHoverIntent();
        intent.Update(At(0));
        intent.Update(At(0.1));
        Assert.Equal(0, intent.Progress);
        intent.Update(At(0.375));
        Assert.Equal(IslandHoverPhase.Charging, intent.Phase);
        Assert.Equal(0.5, intent.Progress, 3);
        intent.Update(At(0.55));
        Assert.False(intent.ShouldOpen);
        intent.Update(At(0.6));
        Assert.True(intent.ShouldOpen);
        Assert.Equal(1, intent.Progress);
    }

    [Fact]
    public void LeavingWhileChargingCancels()
    {
        var intent = new IslandHoverIntent();
        Rest(intent, 0, 0.4);
        Assert.Equal(IslandHoverPhase.Charging, intent.Phase);
        intent.Update(At(0.45, inZone: false));
        Assert.Equal(IslandHoverPhase.Resting, intent.Phase);
        Assert.Equal(0, intent.Progress);
        Assert.Equal("left", intent.LastCancelReason);
    }

    [Fact]
    public void AClickCancelsAndNothingRearmsUntilThePointerLeaves()
    {
        var intent = new IslandHoverIntent();
        Rest(intent, 0, 0.3);
        intent.Update(At(0.35, button: true));
        Assert.Equal(IslandHoverPhase.IgnoredUntilExit, intent.Phase);
        Assert.Equal("click", intent.LastCancelReason);
        Rest(intent, 0.4, 2);
        Assert.False(intent.ShouldOpen);
        intent.Update(At(2.05, inZone: false));
        Rest(intent, 2.1, 2.8);
        Assert.True(intent.ShouldOpen);
    }

    [Fact]
    public void SweepingAlongTheEdgeRestartsTheWait()
    {
        var intent = new IslandHoverIntent();
        intent.Update(At(0, x: 100));
        intent.Update(At(0.4, x: 110));
        Assert.Equal(IslandHoverPhase.Charging, intent.Phase);
        intent.Update(At(0.45, x: 140));
        Assert.Equal(IslandHoverPhase.Intent, intent.Phase);
        intent.Update(At(0.7, x: 140));
        Assert.False(intent.ShouldOpen);
        intent.Update(At(1.05, x: 140));
        Assert.True(intent.ShouldOpen);
    }

    [Fact]
    public void ArrivingWithAButtonHeldNeverArms()
    {
        var intent = new IslandHoverIntent();
        intent.Update(At(0, button: true));
        Assert.Equal(IslandHoverPhase.IgnoredUntilExit, intent.Phase);
        Rest(intent, 0.05, 2);
        Assert.False(intent.ShouldOpen);
    }

    [Fact]
    public void AFullScreenAppNeverArms()
    {
        var intent = new IslandHoverIntent();
        for (var time = 0.0; time < 2; time += 0.05) intent.Update(At(time, fullScreen: true));
        Assert.False(intent.ShouldOpen);
        Assert.Equal("fullscreen", intent.LastCancelReason);
    }

    [Fact]
    public void OffLeavesTheOldBehaviourToTheCaller()
    {
        var intent = new IslandHoverIntent { OpensOnRest = false };
        Rest(intent, 0, 2);
        Assert.Equal(IslandHoverPhase.Resting, intent.Phase);
        Assert.False(intent.ShouldOpen);
    }

    [Theory]
    [InlineData("short", 0.35)]
    [InlineData("normal", 0.6)]
    [InlineData(null, 0.6)]
    [InlineData("long", 1.0)]
    public void DelaysAreRespected(string? choice, double delay)
    {
        var intent = new IslandHoverIntent { DelaySeconds = IslandHoverIntent.DelayFor(choice) };
        intent.Update(At(0));
        intent.Update(At(delay - 0.01));
        Assert.False(intent.ShouldOpen);
        intent.Update(At(delay));
        Assert.True(intent.ShouldOpen);
    }

    [Fact]
    public void ABlockedIslandNeverArms()
    {
        var intent = new IslandHoverIntent();
        for (var time = 0.0; time < 2; time += 0.05) intent.Update(At(time, blocked: true));
        Assert.False(intent.ShouldOpen);
    }

    [Fact]
    public void RestOpenWhileHoveringOpensTheFullPanel()
    {
        var resting = IslandExpansionRules.Target(new IslandExpansionInputs(IsHovering: true, IsRestOpen: true));
        Assert.Equal((IslandExpansion.Full, true), resting);
        // Without the rest, hovering still only peeks (the old behaviour, kept when "open on rest" is off).
        Assert.Equal(IslandExpansion.Peek, IslandExpansionRules.Target(new IslandExpansionInputs(IsHovering: true)).Target);
        // Leaving lets it settle after the grace period.
        Assert.True(IslandExpansionRules.SettlesAfterGrace(new IslandExpansionInputs(IsHovering: false, IsRestOpen: true)));
    }

    /// <summary>0.13.1: a panel closed under a pointer still on the handle does not open again by itself; leaving the zone
    /// and coming back rests as usual.</summary>
    [Fact]
    public void AClosedPanelDoesNotReopenUnderAStillPointer()
    {
        var intent = new IslandHoverIntent();
        Rest(intent, 0, 0.6);
        Assert.True(intent.ShouldOpen);
        intent.HoldUntilExit();
        Assert.False(intent.ShouldOpen);
        Rest(intent, 0.65, 2.0);
        Assert.Equal(IslandHoverPhase.IgnoredUntilExit, intent.Phase);
        Assert.Equal(0, intent.Progress);
        intent.Update(At(2.05, inZone: false));
        Assert.Equal(IslandHoverPhase.Resting, intent.Phase);
        Rest(intent, 2.1, 2.8);
        Assert.True(intent.ShouldOpen);
    }

    /// <summary>The rest's delays stay those of 0.12.9 (Pierre validated them).</summary>
    [Fact]
    public void TheDelaysOf0129AreKept()
    {
        Assert.Equal(0.15, IslandHoverIntent.IntentSeconds);
        Assert.Equal(0.35, IslandHoverIntent.DelayFor("short"));
        Assert.Equal(0.6, IslandHoverIntent.DelayFor(null));
        Assert.Equal(1.0, IslandHoverIntent.DelayFor("long"));
        Assert.Equal(24, IslandHoverIntent.RestartDistanceDips);
    }
}
