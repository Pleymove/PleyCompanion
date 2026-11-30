// The in-app updater: checks the feed by hand or on its own (never during startup itself), downloads
// with progress, and installs on request. Stages: Idle → Checking → UpToDate | Available → Downloading
// → ReadyToInstall → Restarting, and Failed from Checking or Downloading, which Retry repeats.
// The engine (Velopack on Windows) does the work; this class owns the state, the French wording of
// failures (UpdateErrors), the automatic schedule, the "new version" notification and the channel
// (Stable or Beta, 0.12.10): a version the channel does not accept is never offered (UpdateChannels).

using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Updates;

public sealed class UpdateController : IAppUpdater, IDisposable
{
    // The keys of the earlier Velopack updater, kept so a choice made then still holds.
    public const string AutomaticallyChecksKey = "openclicky.updates.automaticallyChecks";
    public const string LastCheckKey = "openclicky.updates.lastCheck";
    /// <summary>The last version a notification was shown for: each new version is announced once.</summary>
    public const string NotifiedVersionKey = "pley.updates.notifiedVersion";

    /// <summary>The first automatic check waits this long after launch, so it never slows startup.</summary>
    public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(45);
    /// <summary>How often the automatic schedule looks whether a check is due.</summary>
    public static readonly TimeSpan TickInterval = TimeSpan.FromHours(1);
    /// <summary>An automatic check runs when the last successful one is older than this.</summary>
    public static readonly TimeSpan AutomaticInterval = TimeSpan.FromHours(20);

    private readonly IUpdateEngine? engine;
    private readonly Preferences preferences;
    private readonly Action<Action> post;
    private readonly Func<DateTimeOffset> now;
    private readonly object gate = new();
    private UpdateStatus status;
    private CancellationTokenSource? download;
    private Timer? timer;
    private bool isWorking;

    public UpdateController(IUpdateEngine? engine, Preferences preferences, Action<Action>? post = null, Func<DateTimeOffset>? now = null)
    {
        this.engine = engine is { IsInstalled: true } ? engine : null;
        this.preferences = preferences;
        this.post = post ?? (action => action());
        this.now = now ?? (() => DateTimeOffset.UtcNow);
        status = this.engine is null ? UpdateStatus.Disabled : UpdateStatus.Idle;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised (through post) when an automatic check finds a version not announced before.</summary>
    public event Action<UpdateRelease>? NewVersionFound;

    public bool IsConfigured => engine is not null;

    public UpdateStatus Status => status;

    public string CurrentVersion => engine?.CurrentVersion ?? AppVersion.ShortVersion;

    /// <summary>
    /// Stable (the default) or Beta. Changing it forgets the version found on the other channel and checks
    /// again; a package already downloaded stays ready only when the new channel accepts it. Never a
    /// downgrade: back on Stable, an installed beta stays until a newer stable version is published.
    /// While a check, a download or the restart runs, the choice is saved and applies to the next check.
    /// </summary>
    public UpdateChannel Channel
    {
        get => UpdateChannels.Parse(preferences.GetString(UpdateChannels.PreferenceKey));
        set
        {
            if (value == Channel) return;
            preferences.Set(UpdateChannels.PreferenceKey, UpdateChannels.Name(value));
            AppLog.Write($"updates: channel {UpdateChannels.Name(value)}");
            Raise();
            if (engine is null) return;
            bool recheck;
            lock (gate)
            {
                if (isWorking) return;
                var keep = status is { Stage: UpdateStage.ReadyToInstall, Release: { } ready } && UpdateChannels.Accepts(value, ready.Version);
                recheck = !keep && status.Stage != UpdateStage.Idle;
            }
            if (recheck)
            {
                SetStatus(UpdateStatus.Idle);
                CheckNow();
            }
        }
    }

    /// <summary>The last version the feed offered that the channel turned down (a prerelease on Stable), for the log and the tests.</summary>
    public string? IgnoredVersion { get; private set; }

    /// <summary>On unless turned off (null, never set, counts as on).</summary>
    public bool AutomaticallyChecks
    {
        get => IsConfigured && preferences.GetOptionalBool(AutomaticallyChecksKey) != false;
        set
        {
            preferences.Set(AutomaticallyChecksKey, value);
            Raise();
        }
    }

    public DateTimeOffset? LastCheck =>
        preferences.GetString(LastCheckKey) is { } raw && DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;

    public string LastCheckDescription => IsConfigured ? UpdateText.LastCheck(LastCheck, now()) : "";

    /// <summary>True when an automatic check should run now (pure, for the schedule and the tests).</summary>
    public static bool IsAutomaticCheckDue(DateTimeOffset now, DateTimeOffset? lastCheck) =>
        lastCheck is not { } last || now - last >= AutomaticInterval || last > now + TimeSpan.FromHours(1);

    /// <summary>
    /// Picks up an update downloaded in an earlier session, then starts the automatic schedule: the
    /// first look after StartupDelay, then every TickInterval. Nothing here blocks.
    /// </summary>
    public void Start()
    {
        if (engine is null) return;
        try
        {
            if (engine.PendingRestart is { } pending && UpdateChannels.Accepts(Channel, pending.Version))
            {
                SetStatus(UpdateStatus.Ready(pending));
                AppLog.Write($"updates: {pending.Version} already downloaded");
            }
        }
        catch (Exception error)
        {
            AppLog.Write($"updates: couldn't read the downloaded update ({error.GetType().Name})");
        }
        timer = new Timer(_ => _ = TickAsync(), null, StartupDelay, TickInterval);
    }

    /// <summary>One look of the automatic schedule: checks when it is on and a check is due.</summary>
    public Task TickAsync()
    {
        if (!AutomaticallyChecks || !IsAutomaticCheckDue(now(), LastCheck)) return Task.CompletedTask;
        return CheckAsync(automatic: true);
    }

    public void CheckNow() => _ = CheckAsync(automatic: false);

    public void Download() => _ = DownloadAsync();

    public void Retry() => _ = RetryAsync();

    public Task RetryAsync() =>
        status is { Stage: UpdateStage.Failed, Failure.FailedDuring: UpdateStage.Downloading, Release: not null }
            ? DownloadAsync()
            : CheckAsync(automatic: false);

    public void CancelDownload()
    {
        lock (gate) download?.Cancel();
    }

    public async Task CheckAsync(bool automatic)
    {
        if (engine is null || !TryBegin(allowed: [UpdateStage.Idle, UpdateStage.UpToDate, UpdateStage.Available, UpdateStage.Failed])) return;
        var previous = status;
        try
        {
            SetStatus(UpdateStatus.Checking);
            var channel = Channel;
            var found = await engine.CheckAsync(channel, CancellationToken.None).ConfigureAwait(false);
            preferences.Set(LastCheckKey, now().ToString("O", CultureInfo.InvariantCulture));
            // The channel read again: it may have changed during the check.
            if (found is not null && !UpdateChannels.Accepts(Channel, found.Version))
            {
                IgnoredVersion = found.Version;
                AppLog.Write($"updates: {found.Version} ignored, a prerelease is never offered on the stable channel");
                found = null;
            }
            if (found is null)
            {
                AppLog.Write($"updates: {(automatic ? "automatic" : "manual")} check on the {UpdateChannels.Name(channel)} channel, up to date ({CurrentVersion})");
                SetStatus(UpdateStatus.UpToDate);
                return;
            }
            AppLog.Write($"updates: {(automatic ? "automatic" : "manual")} check on the {UpdateChannels.Name(channel)} channel, {found.Version} available ({CurrentVersion} installed, " +
                         $"full {found.FullSizeBytes} bytes, delta {found.DeltaSizeBytes} bytes)");
            if (SafePending() is { } pending && pending.Version == found.Version)
            {
                SetStatus(UpdateStatus.Ready(pending));
                return;
            }
            SetStatus(UpdateStatus.Available(found));
            if (automatic && preferences.GetString(NotifiedVersionKey) != found.Version)
            {
                preferences.Set(NotifiedVersionKey, found.Version);
                post(() => NewVersionFound?.Invoke(found));
            }
        }
        catch (Exception error)
        {
            var failure = UpdateErrors.Classify(error, UpdateStage.Checking);
            AppLog.Write($"updates: {(automatic ? "automatic" : "manual")} check failed, {failure.Kind} ({error.GetType().Name}: {error.Message})");
            // An automatic check that fails says nothing in the panel unless it was already showing a failure:
            // the next one runs within the hour.
            SetStatus(automatic && previous.Stage != UpdateStage.Failed ? previous : UpdateStatus.Failed(failure));
        }
        finally
        {
            End();
        }
    }

    public async Task DownloadAsync()
    {
        if (engine is null) return;
        var release = status.Release;
        if (release is null || !TryBegin(allowed: [UpdateStage.Available, UpdateStage.Failed])) return;
        var cancellation = new CancellationTokenSource();
        lock (gate) download = cancellation;
        try
        {
            SetStatus(UpdateStatus.Downloading(release, 0));
            AppLog.Write($"updates: downloading {release.Version}");
            await engine.DownloadAsync(release, percent =>
            {
                if (!cancellation.IsCancellationRequested) SetStatus(UpdateStatus.Downloading(release, percent));
            }, cancellation.Token).ConfigureAwait(false);
            cancellation.Token.ThrowIfCancellationRequested();
            AppLog.Write($"updates: {release.Version} downloaded and verified");
            SetStatus(UpdateStatus.Ready(release));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            AppLog.Write($"updates: download of {release.Version} cancelled");
            SetStatus(UpdateStatus.Available(release));
        }
        catch (Exception error)
        {
            var failure = UpdateErrors.Classify(error, UpdateStage.Downloading);
            AppLog.Write($"updates: download of {release.Version} failed, {failure.Kind} ({error.GetType().Name}: {error.Message})");
            SetStatus(UpdateStatus.Failed(failure, release));
        }
        finally
        {
            lock (gate) download = null;
            cancellation.Dispose();
            End();
        }
    }

    public void InstallAndRestart()
    {
        if (engine is null || status is not { Stage: UpdateStage.ReadyToInstall, Release: { } release }) return;
        if (!UpdateChannels.Accepts(Channel, release.Version)) return;
        if (!TryBegin(allowed: [UpdateStage.ReadyToInstall])) return;
        try
        {
            SetStatus(UpdateStatus.Restarting(release));
            AppLog.Write($"updates: installing {release.Version} and restarting");
            engine.ApplyAndRestart(release);
        }
        catch (Exception error)
        {
            var failure = UpdateErrors.Classify(error, UpdateStage.ReadyToInstall);
            AppLog.Write($"updates: install of {release.Version} failed ({error.GetType().Name}: {error.Message})");
            SetStatus(UpdateStatus.Failed(failure with { FailedDuring = UpdateStage.Checking }, release));
            End();
        }
    }

    private UpdateRelease? SafePending()
    {
        try { return engine?.PendingRestart; }
        catch (Exception) { return null; }
    }

    private bool TryBegin(UpdateStage[] allowed)
    {
        lock (gate)
        {
            if (isWorking || !allowed.Contains(status.Stage)) return false;
            isWorking = true;
            return true;
        }
    }

    private void End()
    {
        lock (gate) isWorking = false;
    }

    private void SetStatus(UpdateStatus newStatus)
    {
        if (Equals(status, newStatus)) return;
        status = newStatus;
        Raise(nameof(Status));
        Raise(nameof(LastCheckDescription));
    }

    private void Raise([CallerMemberName] string? name = null) => post(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)));

    public void Dispose()
    {
        timer?.Dispose();
        lock (gate) download?.Cancel();
    }
}
