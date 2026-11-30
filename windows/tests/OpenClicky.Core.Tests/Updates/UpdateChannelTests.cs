using OpenClicky.Core.Configuration;
using OpenClicky.Core.Updates;
using Xunit;

namespace OpenClicky.Core.Tests.Updates;

/// <summary>The Stable and Beta channels (0.12.10): what each one is offered, switching, and no downgrade.</summary>
public sealed class UpdateChannelTests
{
    private static readonly UpdateRelease Beta = new("0.12.11-beta.1", "## Bêta\n- À tester", 120_000_000, 4_000_000);
    private static readonly UpdateRelease Stable = new("0.12.11", "## Nouveautés\n- Stable", 120_000_000);

    private static (UpdateController Controller, FakeUpdateEngine Engine, Preferences Preferences) Make(Action<FakeUpdateEngine>? setup = null,
        string? channel = null)
    {
        var engine = new FakeUpdateEngine { CurrentVersion = "0.12.10" };
        setup?.Invoke(engine);
        var preferences = Preferences.InMemory();
        if (channel is not null) preferences.Set(UpdateChannels.PreferenceKey, channel);
        return (new UpdateController(engine, preferences), engine, preferences);
    }

    /// <summary>A GitHub feed with a stable release and a newer prerelease: Velopack reads the prerelease only on Beta.</summary>
    private static UpdateRelease? FeedWithABeta(UpdateChannel channel) => channel == UpdateChannel.Beta ? Beta : null;

    [Theory]
    [InlineData(null, UpdateChannel.Stable)]
    [InlineData("", UpdateChannel.Stable)]
    [InlineData("stable", UpdateChannel.Stable)]
    [InlineData("nightly", UpdateChannel.Stable)]
    [InlineData("beta", UpdateChannel.Beta)]
    [InlineData(" Beta ", UpdateChannel.Beta)]
    public void AnythingButBetaIsStable(string? value, UpdateChannel expected) => Assert.Equal(expected, UpdateChannels.Parse(value));

    [Theory]
    [InlineData("0.12.11", false)]
    [InlineData("0.12.11+build.7", false)]
    [InlineData("0.12.11-beta.1", true)]
    [InlineData("0.12.11-updatetest.1", true)]
    [InlineData("0.12.11-beta.1+build.7", true)]
    [InlineData("", false)]
    public void APrereleaseHasALabel(string version, bool expected) => Assert.Equal(expected, UpdateChannels.IsPrerelease(version));

    [Fact]
    public void StableAcceptsOnlyStableVersionsAndBetaAcceptsBoth()
    {
        Assert.True(UpdateChannels.Accepts(UpdateChannel.Stable, "0.12.11"));
        Assert.False(UpdateChannels.Accepts(UpdateChannel.Stable, "0.12.11-beta.1"));
        Assert.True(UpdateChannels.Accepts(UpdateChannel.Beta, "0.12.11"));
        Assert.True(UpdateChannels.Accepts(UpdateChannel.Beta, "0.12.11-beta.1"));
    }

    [Fact]
    public async Task EveryProfileStartsOnStable()
    {
        var (controller, engine, preferences) = Make(engine => engine.OnCheckFor = FeedWithABeta);
        Assert.Equal(UpdateChannel.Stable, controller.Channel);
        await controller.CheckAsync(automatic: false);
        Assert.Equal([UpdateChannel.Stable], engine.CheckedChannels);
        Assert.Equal(UpdateStage.UpToDate, controller.Status.Stage);
        Assert.Null(preferences.GetString(UpdateChannels.PreferenceKey));
    }

    [Fact]
    public async Task StableNeverOffersAPrereleaseEvenPublishedByMistake()
    {
        // The feed returns a beta although Stable was asked: a prerelease published as a normal release.
        var (controller, _, _) = Make(engine => engine.OnCheck = () => Beta);
        await controller.CheckAsync(automatic: true);
        Assert.Equal(UpdateStage.UpToDate, controller.Status.Stage);
        Assert.Equal(Beta.Version, controller.IgnoredVersion);
        Assert.Equal("PleyCompanion est à jour", UpdateText.Present(controller.Status, controller.CurrentVersion).Title);
    }

    [Fact]
    public async Task BetaOffersTheTestVersion()
    {
        var (controller, engine, _) = Make(engine => engine.OnCheckFor = FeedWithABeta, channel: "beta");
        await controller.CheckAsync(automatic: false);
        Assert.Equal([UpdateChannel.Beta], engine.CheckedChannels);
        Assert.Equal(UpdateStatus.Available(Beta), controller.Status);
        var presentation = UpdateText.Present(controller.Status, controller.CurrentVersion, channel: controller.Channel);
        Assert.Equal("Version 0.12.11-beta.1 (bêta) disponible", presentation.Title);
        Assert.Equal(UpdateAction.Download, presentation.Primary);
    }

    [Fact]
    public async Task TurningBetaOnSavesItAndChecksAgain()
    {
        var (controller, engine, preferences) = Make(engine => engine.OnCheckFor = FeedWithABeta);
        await controller.CheckAsync(automatic: false);
        Assert.Equal(UpdateStage.UpToDate, controller.Status.Stage);

        controller.Channel = UpdateChannel.Beta;

        Assert.Equal("beta", preferences.GetString(UpdateChannels.PreferenceKey));
        Assert.Equal([UpdateChannel.Stable, UpdateChannel.Beta], engine.CheckedChannels);
        Assert.Equal(UpdateStatus.Available(Beta), controller.Status);
    }

    [Fact]
    public async Task TurningBetaOffForgetsTheBetaAndChecksStable()
    {
        var (controller, engine, preferences) = Make(engine => engine.OnCheckFor = FeedWithABeta, channel: "beta");
        await controller.CheckAsync(automatic: false);
        Assert.Equal(UpdateStage.Available, controller.Status.Stage);

        controller.Channel = UpdateChannel.Stable;

        Assert.Equal("stable", preferences.GetString(UpdateChannels.PreferenceKey));
        Assert.Equal(UpdateChannel.Stable, engine.CheckedChannels[^1]);
        Assert.Equal(UpdateStage.UpToDate, controller.Status.Stage);
    }

    [Fact]
    public void ChoosingTheSameChannelDoesNothing()
    {
        var (controller, engine, preferences) = Make();
        controller.Channel = UpdateChannel.Stable;
        Assert.Equal(0, engine.Checks);
        Assert.Null(preferences.GetString(UpdateChannels.PreferenceKey));
    }

    [Fact]
    public void BeforeAnyCheckSwitchingOnlySavesTheChoice()
    {
        var (controller, engine, _) = Make();
        controller.Channel = UpdateChannel.Beta;
        Assert.Equal(UpdateChannel.Beta, controller.Channel);
        Assert.Equal(0, engine.Checks);
        Assert.Equal(UpdateStage.Idle, controller.Status.Stage);
    }

    [Fact]
    public async Task BackOnStableTheInstalledBetaStaysUntilANewerStable()
    {
        // Velopack never offers an older version: from 0.12.11-beta.1 on Stable, 0.12.10 is not proposed.
        var (controller, _, _) = Make(engine =>
        {
            engine.CurrentVersion = "0.12.11-beta.1";
            engine.OnCheckFor = _ => null;
        });
        await controller.CheckAsync(automatic: false);
        var presentation = UpdateText.Present(controller.Status, controller.CurrentVersion, channel: UpdateChannel.Stable);
        Assert.Equal(UpdateStage.UpToDate, controller.Status.Stage);
        Assert.Contains("vous gardez la 0.12.11-beta.1 (bêta) jusqu’à la prochaine version stable", presentation.Detail);

        var idle = UpdateText.Present(UpdateStatus.Idle, controller.CurrentVersion, channel: UpdateChannel.Stable);
        Assert.Equal("PleyCompanion 0.12.11-beta.1 (bêta)", idle.Title);
    }

    [Fact]
    public async Task ANewerStableReachesABetaUserBackOnStable()
    {
        var (controller, _, _) = Make(engine =>
        {
            engine.CurrentVersion = "0.12.11-beta.1";
            engine.OnCheckFor = _ => Stable;
        });
        await controller.CheckAsync(automatic: false);
        Assert.Equal(UpdateStatus.Available(Stable), controller.Status);
    }

    [Fact]
    public void ABetaDownloadedEarlierWaitsOnStable()
    {
        var (controller, engine, _) = Make(engine => engine.PendingRestart = Beta, channel: "stable");
        controller.Start();
        controller.Dispose();
        Assert.Equal(UpdateStage.Idle, controller.Status.Stage);
        controller.InstallAndRestart();
        Assert.Empty(engine.Applied);
    }

    [Fact]
    public async Task ADownloadedBetaIsDroppedWhenBetaIsTurnedOff()
    {
        var (controller, engine, _) = Make(engine => engine.OnCheckFor = FeedWithABeta, channel: "beta");
        await controller.CheckAsync(automatic: false);
        await controller.DownloadAsync();
        Assert.Equal(UpdateStage.ReadyToInstall, controller.Status.Stage);

        controller.Channel = UpdateChannel.Stable;

        Assert.Equal(UpdateStage.UpToDate, controller.Status.Stage);
        controller.InstallAndRestart();
        Assert.Empty(engine.Applied);
    }

    [Fact]
    public async Task ADownloadedStableStaysReadyWhenBetaIsTurnedOn()
    {
        var (controller, engine, _) = Make(engine => engine.OnCheck = () => Stable);
        await controller.CheckAsync(automatic: false);
        await controller.DownloadAsync();
        var checks = engine.Checks;

        controller.Channel = UpdateChannel.Beta;

        Assert.Equal(UpdateStatus.Ready(Stable), controller.Status);
        Assert.Equal(checks, engine.Checks);
        controller.InstallAndRestart();
        Assert.Equal([Stable.Version], engine.Applied);
    }

    [Fact]
    public async Task DuringADownloadTheChoiceIsSavedForTheNextCheck()
    {
        var release = new TaskCompletionSource();
        var (controller, engine, preferences) = Make(engine =>
        {
            engine.OnCheck = () => Stable;
            engine.OnDownload = (_, _, _) => release.Task;
        });
        await controller.CheckAsync(automatic: false);
        var downloading = controller.DownloadAsync();

        controller.Channel = UpdateChannel.Beta;

        Assert.Equal("beta", preferences.GetString(UpdateChannels.PreferenceKey));
        Assert.Equal(1, engine.Checks);
        release.SetResult();
        await downloading;
        Assert.Equal(UpdateStatus.Ready(Stable), controller.Status);
    }

    [Fact]
    public void TheBetaChannelSaysSoInThePanel()
    {
        var idle = UpdateText.Present(UpdateStatus.Idle, "0.12.10", channel: UpdateChannel.Beta);
        Assert.StartsWith("Canal bêta", idle.Detail);
        var upToDate = UpdateText.Present(UpdateStatus.UpToDate, "0.12.11-beta.1", channel: UpdateChannel.Beta);
        Assert.Equal("Vous utilisez la dernière version publiée, bêta comprise (0.12.11-beta.1 (bêta)).", upToDate.Detail);
        Assert.Equal("0.12.11", UpdateText.VersionLabel("0.12.11"));
    }

    [Theory]
    [InlineData("github:http://127.0.0.1:8766/Pleymove/PleyCompanion", true)]
    [InlineData("github:http://localhost:8766/Pleymove/PleyCompanion", true)]
    [InlineData("github:https://github.com/Pleymove/PleyCompanion", false)]
    [InlineData("github:http://user@127.0.0.1:8766/Pleymove/PleyCompanion", false)]
    [InlineData("github:http://192.168.1.4:8766/Pleymove/PleyCompanion", false)]
    public void TheTestGithubApiMustBeOnThisPc(string value, bool allowed) =>
        Assert.Equal(allowed ? value : null, UpdateFeed.AllowedOverride(value));
}
