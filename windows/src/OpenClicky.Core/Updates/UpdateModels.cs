// What the in-app updater knows: a release offered by the feed, where the update stands, and why it
// failed. The engine behind it (IUpdateEngine) is Velopack on Windows and a fake in the tests.

namespace OpenClicky.Core.Updates;

/// <summary>A newer version offered by the feed.</summary>
/// <param name="Version">"0.12.9".</param>
/// <param name="NotesMarkdown">The release notes, Markdown, possibly empty.</param>
/// <param name="FullSizeBytes">The size of the full package.</param>
/// <param name="DeltaSizeBytes">The size of the delta packages from this version, or 0 when only the full package applies.</param>
/// <param name="Handle">The engine's own object for this release (Velopack's UpdateInfo).</param>
public sealed record UpdateRelease(string Version, string NotesMarkdown, long FullSizeBytes, long DeltaSizeBytes = 0, object? Handle = null)
{
    public bool HasDelta => DeltaSizeBytes > 0;

    /// <summary>What the download should weigh: the deltas when there are some, else the full package.</summary>
    public long ExpectedDownloadBytes => HasDelta ? DeltaSizeBytes : FullSizeBytes;
}

public enum UpdateStage
{
    /// <summary>Not an installed build (a development run): no feed.</summary>
    Disabled,
    /// <summary>Nothing checked yet in this session.</summary>
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    /// <summary>Downloaded and verified; waits for Install and restart.</summary>
    ReadyToInstall,
    /// <summary>Install and restart was pressed: the app is about to quit.</summary>
    Restarting,
    Failed,
}

public enum UpdateFailureKind
{
    /// <summary>No connection, a timeout, a download cut short, GitHub's rate limit: trying again later can work.</summary>
    Network,
    /// <summary>The downloaded package does not match the size or SHA-256 the feed announced.</summary>
    Integrity,
    Other,
}

/// <summary>Why the last step failed, in French, and which step it was (a retry repeats it).</summary>
public sealed record UpdateFailure(UpdateFailureKind Kind, string Message, UpdateStage FailedDuring);

/// <summary>Where the update stands. Percent is 0…100 while downloading.</summary>
public sealed record UpdateStatus
{
    public required UpdateStage Stage { get; init; }
    public UpdateRelease? Release { get; init; }
    public int Percent { get; init; }
    public UpdateFailure? Failure { get; init; }

    public bool IsBusy => Stage is UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Restarting;

    public static UpdateStatus Disabled { get; } = new() { Stage = UpdateStage.Disabled };
    public static UpdateStatus Idle { get; } = new() { Stage = UpdateStage.Idle };
    public static UpdateStatus Checking { get; } = new() { Stage = UpdateStage.Checking };
    public static UpdateStatus UpToDate { get; } = new() { Stage = UpdateStage.UpToDate };
    public static UpdateStatus Available(UpdateRelease release) => new() { Stage = UpdateStage.Available, Release = release };
    public static UpdateStatus Downloading(UpdateRelease release, int percent) => new() { Stage = UpdateStage.Downloading, Release = release, Percent = Math.Clamp(percent, 0, 100) };
    public static UpdateStatus Ready(UpdateRelease release) => new() { Stage = UpdateStage.ReadyToInstall, Release = release, Percent = 100 };
    public static UpdateStatus Restarting(UpdateRelease release) => new() { Stage = UpdateStage.Restarting, Release = release, Percent = 100 };
    public static UpdateStatus Failed(UpdateFailure failure, UpdateRelease? release = null) => new() { Stage = UpdateStage.Failed, Failure = failure, Release = release };
}

/// <summary>Raised by an engine when a downloaded package does not match the feed's size or SHA-256.</summary>
public sealed class UpdateIntegrityException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Checks, downloads and applies updates (Velopack's UpdateManager on Windows). Everything it raises is
/// turned into an UpdateFailure by UpdateErrors.
/// </summary>
public interface IUpdateEngine
{
    /// <summary>False for a development build that Velopack did not install.</summary>
    bool IsInstalled { get; }

    /// <summary>The installed version ("0.12.8"), or null when not installed.</summary>
    string? CurrentVersion { get; }

    /// <summary>A release already downloaded and verified in an earlier session, waiting to be applied.</summary>
    UpdateRelease? PendingRestart { get; }

    /// <summary>
    /// The newer release on the feed, or null when the installed version is the newest. On Beta the feed
    /// includes the GitHub prereleases; on Stable it does not. Never a version older than the installed one.
    /// </summary>
    Task<UpdateRelease?> CheckAsync(UpdateChannel channel, CancellationToken cancellationToken);

    /// <summary>Downloads and verifies <paramref name="release"/> (deltas first when possible, else the full package).</summary>
    Task DownloadAsync(UpdateRelease release, Action<int> progress, CancellationToken cancellationToken);

    /// <summary>Hands <paramref name="release"/> to the updater, which applies it once the app has quit and starts it again.</summary>
    void ApplyAndRestart(UpdateRelease release);
}
