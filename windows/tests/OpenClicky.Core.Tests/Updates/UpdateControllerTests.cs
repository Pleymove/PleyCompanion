using System.Net;
using System.Net.Http;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Updates;
using Xunit;

namespace OpenClicky.Core.Tests.Updates;

/// <summary>An engine whose answers the test sets, and which records what it was asked.</summary>
internal sealed class FakeUpdateEngine : IUpdateEngine
{
    public bool IsInstalled { get; set; } = true;
    public string? CurrentVersion { get; set; } = "0.12.8";
    public UpdateRelease? PendingRestart { get; set; }
    public Func<UpdateRelease?> OnCheck { get; set; } = () => null;
    public Func<UpdateRelease, Action<int>, CancellationToken, Task> OnDownload { get; set; } = (_, progress, _) =>
    {
        progress(50);
        progress(100);
        return Task.CompletedTask;
    };
    public int Checks { get; private set; }
    public int Downloads { get; private set; }
    public List<string> Applied { get; } = [];

    /// <summary>When set, answers by channel (a feed with prereleases); otherwise OnCheck answers.</summary>
    public Func<UpdateChannel, UpdateRelease?>? OnCheckFor { get; set; }
    public List<UpdateChannel> CheckedChannels { get; } = [];

    public Task<UpdateRelease?> CheckAsync(UpdateChannel channel, CancellationToken cancellationToken)
    {
        Checks++;
        CheckedChannels.Add(channel);
        return Task.FromResult(OnCheckFor is { } byChannel ? byChannel(channel) : OnCheck());
    }

    public Task DownloadAsync(UpdateRelease release, Action<int> progress, CancellationToken cancellationToken)
    {
        Downloads++;
        return OnDownload(release, progress, cancellationToken);
    }

    public void ApplyAndRestart(UpdateRelease release) => Applied.Add(release.Version);
}

public sealed class UpdateControllerTests
{
    private static readonly UpdateRelease Next = new("0.12.9", "## Nouveautés\n- Mises à jour intégrées", 120_000_000, 4_000_000);
    private static readonly DateTimeOffset Noon = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private static (UpdateController Controller, FakeUpdateEngine Engine, Preferences Preferences) Make(Action<FakeUpdateEngine>? setup = null)
    {
        var engine = new FakeUpdateEngine();
        setup?.Invoke(engine);
        var preferences = Preferences.InMemory();
        return (new UpdateController(engine, preferences, now: () => Noon), engine, preferences);
    }

    [Fact]
    public void ADevelopmentBuildHasNoUpdates()
    {
        var (controller, _, _) = Make(engine => engine.IsInstalled = false);
        Assert.False(controller.IsConfigured);
        Assert.Equal(UpdateStage.Disabled, controller.Status.Stage);
        Assert.False(controller.AutomaticallyChecks);
        Assert.Equal("Mises à jour indisponibles", UpdateText.Present(controller.Status, controller.CurrentVersion).Title);
    }

    [Fact]
    public void AutomaticChecksAreOnUntilTurnedOff()
    {
        var (controller, _, preferences) = Make();
        Assert.True(controller.AutomaticallyChecks);
        controller.AutomaticallyChecks = false;
        Assert.False(controller.AutomaticallyChecks);
        Assert.False(preferences.GetOptionalBool(UpdateController.AutomaticallyChecksKey));
    }

    [Fact]
    public async Task UpToDateRecordsTheCheck()
    {
        var (controller, engine, _) = Make();
        await controller.CheckAsync(automatic: false);
        Assert.Equal(UpdateStage.UpToDate, controller.Status.Stage);
        Assert.Equal(1, engine.Checks);
        Assert.Equal(Noon, controller.LastCheck);
        Assert.StartsWith("Dernière vérification : ", controller.LastCheckDescription);
    }

    [Fact]
    public async Task ACheckFindsTheVersionThenDownloadsAndInstallsIt()
    {
        var (controller, engine, _) = Make(engine => engine.OnCheck = () => Next);
        var stages = new List<UpdateStage>();
        controller.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(UpdateController.Status)) stages.Add(controller.Status.Stage);
        };
        await controller.CheckAsync(automatic: false);
        Assert.Equal(UpdateStatus.Available(Next), controller.Status);
        await controller.DownloadAsync();
        Assert.Equal(UpdateStage.ReadyToInstall, controller.Status.Stage);
        controller.InstallAndRestart();
        Assert.Equal(["0.12.9"], engine.Applied);
        Assert.Equal(UpdateStage.Restarting, controller.Status.Stage);
        Assert.Equal([UpdateStage.Checking, UpdateStage.Available, UpdateStage.Downloading, UpdateStage.Downloading, UpdateStage.Downloading,
                      UpdateStage.ReadyToInstall, UpdateStage.Restarting], stages);
    }

    [Fact]
    public async Task AnUpdateDownloadedEarlierIsReadyAtLaunch()
    {
        var (controller, engine, _) = Make(engine => engine.PendingRestart = Next);
        controller.Start();
        controller.Dispose();
        Assert.Equal(UpdateStatus.Ready(Next), controller.Status);
        Assert.Equal(0, engine.Checks);
    }

    [Fact]
    public async Task ACheckThatFindsTheDownloadedVersionOffersToInstallIt()
    {
        var (controller, engine, _) = Make(engine => engine.OnCheck = () => Next);
        engine.PendingRestart = Next with { Handle = "local" };
        await controller.CheckAsync(automatic: false);
        Assert.Equal(UpdateStage.ReadyToInstall, controller.Status.Stage);
        Assert.Equal(0, engine.Downloads);
    }

    [Fact]
    public async Task ANetworkFailureCanBeRetried()
    {
        var calls = 0;
        var (controller, engine, _) = Make(engine => engine.OnCheck = () =>
            ++calls == 1 ? throw new HttpRequestException("No such host is known.", new System.Net.Sockets.SocketException(11001)) : Next);
        await controller.CheckAsync(automatic: false);
        Assert.Equal(UpdateStage.Failed, controller.Status.Stage);
        Assert.Equal(UpdateFailureKind.Network, controller.Status.Failure!.Kind);
        Assert.Equal(UpdateErrors.NoConnection, controller.Status.Failure.Message);
        var presentation = UpdateText.Present(controller.Status, controller.CurrentVersion);
        Assert.Equal(UpdateAction.Retry, presentation.Primary);
        Assert.Equal("Réessayer", presentation.PrimaryLabel);
        await controller.RetryAsync();
        Assert.Equal(UpdateStatus.Available(Next), controller.Status);
    }

    [Fact]
    public async Task AnInterruptedDownloadIsRetriedAsADownload()
    {
        var attempts = 0;
        var (controller, engine, _) = Make(engine =>
        {
            engine.OnCheck = () => Next;
            engine.OnDownload = (_, progress, _) =>
            {
                progress(40);
                if (++attempts == 1) throw new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely.");
                progress(100);
                return Task.CompletedTask;
            };
        });
        await controller.CheckAsync(automatic: false);
        await controller.DownloadAsync();
        Assert.Equal(UpdateStage.Failed, controller.Status.Stage);
        Assert.Equal(UpdateStage.Downloading, controller.Status.Failure!.FailedDuring);
        Assert.Equal(UpdateErrors.Interrupted, controller.Status.Failure.Message);
        Assert.Equal(Next, controller.Status.Release);
        Assert.Equal("Le téléchargement a échoué", UpdateText.Present(controller.Status, "0.12.8").Title);
        await controller.RetryAsync();
        Assert.Equal(UpdateStage.ReadyToInstall, controller.Status.Stage);
        Assert.Equal(1, engine.Checks);
        Assert.Equal(2, engine.Downloads);
    }

    [Fact]
    public async Task AnInvalidPackageIsReportedAndNothingIsInstalled()
    {
        var (controller, engine, _) = Make(engine =>
        {
            engine.OnCheck = () => Next;
            engine.OnDownload = (_, _, _) => throw new UpdateIntegrityException("SHA256 doesn't match");
        });
        await controller.CheckAsync(automatic: false);
        await controller.DownloadAsync();
        Assert.Equal(UpdateFailureKind.Integrity, controller.Status.Failure!.Kind);
        Assert.Equal(UpdateErrors.InvalidPackage, controller.Status.Failure.Message);
        controller.InstallAndRestart();
        Assert.Empty(engine.Applied);
    }

    [Fact]
    public async Task CancellingADownloadOffersTheVersionAgain()
    {
        var started = new TaskCompletionSource();
        var (controller, engine, _) = Make(engine =>
        {
            engine.OnCheck = () => Next;
            engine.OnDownload = async (_, progress, token) =>
            {
                progress(10);
                started.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            };
        });
        await controller.CheckAsync(automatic: false);
        var downloading = controller.DownloadAsync();
        await started.Task;
        controller.CancelDownload();
        await downloading;
        Assert.Equal(UpdateStatus.Available(Next), controller.Status);
    }

    [Fact]
    public async Task OnlyOneStepRunsAtATime()
    {
        var release = new TaskCompletionSource();
        var (controller, engine, _) = Make(engine =>
        {
            engine.OnCheck = () => Next;
            engine.OnDownload = (_, _, _) => release.Task;
        });
        await controller.CheckAsync(automatic: false);
        var downloading = controller.DownloadAsync();
        await controller.CheckAsync(automatic: false);
        await controller.DownloadAsync();
        controller.InstallAndRestart();
        release.SetResult();
        await downloading;
        Assert.Equal(1, engine.Checks);
        Assert.Equal(1, engine.Downloads);
        Assert.Empty(engine.Applied);
    }

    [Fact]
    public async Task AnAutomaticCheckAnnouncesEachVersionOnce()
    {
        var (controller, _, preferences) = Make(engine => engine.OnCheck = () => Next);
        var announced = new List<string>();
        controller.NewVersionFound += release => announced.Add(release.Version);
        await controller.CheckAsync(automatic: true);
        await controller.CheckAsync(automatic: true);
        await controller.CheckAsync(automatic: false);
        Assert.Equal(["0.12.9"], announced);
        Assert.Equal("0.12.9", preferences.GetString(UpdateController.NotifiedVersionKey));
    }

    [Fact]
    public async Task AFailedAutomaticCheckStaysQuiet()
    {
        var (controller, _, _) = Make(engine => engine.OnCheck = () => throw new TaskCanceledException("timeout"));
        await controller.CheckAsync(automatic: true);
        Assert.Equal(UpdateStage.Idle, controller.Status.Stage);
        Assert.Null(controller.LastCheck);
    }

    [Fact]
    public async Task TheScheduleChecksOnlyWhenOnAndDue()
    {
        var (controller, engine, preferences) = Make();
        await controller.TickAsync();
        Assert.Equal(1, engine.Checks);
        await controller.TickAsync();
        Assert.Equal(1, engine.Checks);
        preferences.Set(UpdateController.LastCheckKey, Noon.AddHours(-21).ToString("O"));
        controller.AutomaticallyChecks = false;
        await controller.TickAsync();
        Assert.Equal(1, engine.Checks);
        controller.AutomaticallyChecks = true;
        await controller.TickAsync();
        Assert.Equal(2, engine.Checks);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(-1.0, false)]
    [InlineData(-19.9, false)]
    [InlineData(-20.0, true)]
    [InlineData(3.0, true)]
    public void AnAutomaticCheckIsDueAfterTwentyHours(double? hoursAgo, bool isDue)
    {
        DateTimeOffset? last = hoursAgo is { } hours ? Noon.AddHours(hours) : null;
        Assert.Equal(isDue, UpdateController.IsAutomaticCheckDue(Noon, last));
    }
}

public sealed class UpdateErrorsTests
{
    [Fact]
    public void RateLimitsAndServerErrorsAreNetworkFailures()
    {
        var limited = UpdateErrors.Classify(new HttpRequestException("rate limit", null, HttpStatusCode.Forbidden), UpdateStage.Checking);
        Assert.Equal((UpdateFailureKind.Network, UpdateErrors.RateLimited), (limited.Kind, limited.Message));
        var missing = UpdateErrors.Classify(new HttpRequestException("not found", null, HttpStatusCode.NotFound), UpdateStage.Downloading);
        Assert.Equal(UpdateFailureKind.Network, missing.Kind);
        Assert.Contains("404", missing.Message);
    }

    [Fact]
    public void WrappedFailuresAreFoundInside()
    {
        var wrapped = new AggregateException(new InvalidOperationException("outer", new UpdateIntegrityException("SHA256 doesn't match")));
        Assert.Equal(UpdateFailureKind.Integrity, UpdateErrors.Classify(wrapped, UpdateStage.Downloading).Kind);
        var cut = new IOException("The response ended prematurely, with at least 10 additional bytes expected.");
        Assert.Equal(UpdateErrors.Interrupted, UpdateErrors.Classify(cut, UpdateStage.Downloading).Message);
        var timedOut = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout");
        Assert.Equal(UpdateErrors.TimedOut, UpdateErrors.Classify(timedOut, UpdateStage.Checking).Message);
    }

    [Fact]
    public void AnythingElseSaysTheLogHasTheDetail()
    {
        var failure = UpdateErrors.Classify(new UnauthorizedAccessException("denied"), UpdateStage.Downloading);
        Assert.Equal(UpdateFailureKind.Other, failure.Kind);
        Assert.Contains("journal", failure.Message);
    }
}

public sealed class UpdateFeedTests
{
    [Theory]
    [InlineData("http://127.0.0.1:8765/ok/", true)]
    [InlineData("http://localhost:8765/feed", true)]
    [InlineData("http://[::1]:8765/", true)]
    [InlineData(@"C:\feeds\pley", true)]
    [InlineData("https://example.com/feed", false)]
    [InlineData("http://192.168.1.10/feed", false)]
    [InlineData("http://user:secret@127.0.0.1/feed", false)]
    [InlineData(@"\\server\share\feed", false)]
    [InlineData("feeds", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyThisPcCanReplaceTheGitHubFeed(string? value, bool isAllowed)
    {
        Assert.Equal(isAllowed, UpdateFeed.AllowedOverride(value) is not null);
    }
}

public sealed class UpdateTextTests
{
    [Fact]
    public void EveryStageHasFrenchWordsAndTheRightButton()
    {
        var release = new UpdateRelease("0.12.9", "", 125_000_000, 3_500_000);
        var cases = new (UpdateStatus Status, UpdateAction Primary)[]
        {
            (UpdateStatus.Idle, UpdateAction.Check),
            (UpdateStatus.Checking, UpdateAction.None),
            (UpdateStatus.UpToDate, UpdateAction.Check),
            (UpdateStatus.Available(release), UpdateAction.Download),
            (UpdateStatus.Downloading(release, 42), UpdateAction.Cancel),
            (UpdateStatus.Ready(release), UpdateAction.InstallAndRestart),
            (UpdateStatus.Restarting(release), UpdateAction.None),
            (UpdateStatus.Failed(new(UpdateFailureKind.Network, UpdateErrors.NoConnection, UpdateStage.Checking)), UpdateAction.Retry),
        };
        foreach (var (status, primary) in cases)
        {
            var presentation = UpdateText.Present(status, "0.12.8");
            Assert.Equal(primary, presentation.Primary);
            Assert.False(string.IsNullOrWhiteSpace(presentation.Title));
            Assert.DoesNotContain("update", presentation.Title + presentation.Detail, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal("Version 0.12.9 disponible", UpdateText.Present(UpdateStatus.Available(release), "0.12.8").Title);
        Assert.Contains("3,3 Mo", UpdateText.Present(UpdateStatus.Available(release), "0.12.8").Detail);
        Assert.Equal("42 % · 1,4 Mo sur 3,3 Mo", UpdateText.Present(UpdateStatus.Downloading(release, 42), "0.12.8").Detail);
        Assert.Contains("conservés", UpdateText.Present(UpdateStatus.Ready(release), "0.12.8").Detail);
    }

    [Fact]
    public void SizesAreFrench()
    {
        Assert.Equal("0 Ko", UpdateText.Size(0));
        Assert.Equal("1 Ko", UpdateText.Size(300));
        Assert.Equal("820 Ko", UpdateText.Size(820 * 1024));
        Assert.Equal("12,4 Mo", UpdateText.Size((long)(12.4 * 1024 * 1024)));
        Assert.Equal("119 Mo", UpdateText.Size(125_000_000));
    }

    [Fact]
    public void TheLastCheckSaysTodayYesterdayOrTheDate()
    {
        var now = new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 30)));
        Assert.Equal("Jamais vérifié", UpdateText.LastCheck(null, now));
        Assert.Equal("Dernière vérification : aujourd’hui à 9:41", UpdateText.LastCheck(now.Date.AddHours(9).AddMinutes(41), now));
        Assert.Equal("Dernière vérification : hier à 18:05", UpdateText.LastCheck(now.Date.AddDays(-1).AddHours(18).AddMinutes(5), now));
        Assert.Equal("Dernière vérification : le 3 novembre à 8:00", UpdateText.LastCheck(new DateTimeOffset(new DateTime(2026, 11, 3, 8, 0, 0)), now));
    }

    [Fact]
    public void ReleaseNotesBecomePlainText()
    {
        var notes = "# PleyCompanion 0.12.9\n\n## Nouveautés\n\n- **Mises à jour** intégrées\n- Voir [le détail](https://example.com)\n  * sous-point `code`\n\n\n1. Fin";
        Assert.Equal("PleyCompanion 0.12.9\n\nNouveautés\n\n• Mises à jour intégrées\n• Voir le détail\n  • sous-point code\n\n• Fin",
            UpdateText.NotesPlainText(notes));
        Assert.Equal("", UpdateText.NotesPlainText("  \n "));
        Assert.EndsWith("…", UpdateText.NotesPlainText(new string('a', 50), limit: 10));
    }
}
