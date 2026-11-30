// Velopack behind Core's UpdateController. The feed is the GitHub releases of Pleymove/PleyCompanion,
// read anonymously (no token ships with the app; draft releases stay invisible), on the
// pleycompanion-win-x64 channel. Only an update test build (compiled with PLEY_UPDATE_TEST_FEED by
// build-release.ps1 -UpdateTestFeed, never published) may name another feed, and only on this PC
// (UpdateFeed.OverrideVariable): in a public build no variable or argument can change the feed. Velopack verifies every package's size and SHA-256 against the
// feed, tries the delta packages first and falls back to the full one when a delta fails.

using System.IO;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Updates;
using Velopack;
using Velopack.Exceptions;
using Velopack.Sources;

namespace OpenClicky.Windows.Companion;

public sealed class VelopackUpdateEngine : IUpdateEngine
{
    private readonly UpdateManager? manager;
    private readonly Action requestExit;
    private readonly bool silentApply;

    /// <param name="requestExit">Quits the app once Velopack's updater waits for it (it applies the update, then starts the app again).</param>
    /// <param name="silentApply">Hides Velopack's own progress window while it applies (the headless update test).</param>
    /// <summary>True in an update test build, which never ships (see the comment at the top).</summary>
    public const bool IsUpdateTestBuild =
#if PLEY_UPDATE_TEST_FEED
        true;
#else
        false;
#endif

    public VelopackUpdateEngine(Action requestExit, bool silentApply = false)
    {
        this.requestExit = requestExit;
        this.silentApply = silentApply;
        var requested = Environment.GetEnvironmentVariable(UpdateFeed.OverrideVariable);
#if PLEY_UPDATE_TEST_FEED
        var feedOverride = UpdateFeed.AllowedOverride(requested);
        if (requested is { Length: > 0 } && feedOverride is null)
        {
            AppLog.Write($"updates: {UpdateFeed.OverrideVariable} ignored (only a feed on this PC is allowed)");
        }
#else
        string? feedOverride = null;
        if (requested is { Length: > 0 }) AppLog.Write($"updates: {UpdateFeed.OverrideVariable} ignored (public build: GitHub releases only)");
#endif
        FeedDescription = feedOverride is null ? AppIdentity.RepositoryUrl + "/releases" : $"{feedOverride} (update test build)";
        try
        {
            IUpdateSource source = feedOverride switch
            {
                null => new GithubSource(AppIdentity.RepositoryUrl, accessToken: null, prerelease: false),
                var url when url.StartsWith("http", StringComparison.OrdinalIgnoreCase) => new SimpleWebSource(url),
                var folder => new SimpleFileSource(new DirectoryInfo(folder)),
            };
            var candidate = new UpdateManager(source, new UpdateOptions { ExplicitChannel = UpdateFeed.Channel });
            manager = candidate.IsInstalled ? candidate : null;
            AppLog.Write(manager is null
                ? "updates: not installed by Velopack, updates are off"
                : $"updates: {candidate.CurrentVersion} installed, feed {FeedDescription}, channel {UpdateFeed.Channel}");
        }
        catch (Exception error)
        {
            AppLog.Write($"updates: no update manager ({error.GetType().Name}: {error.Message})");
        }
    }

    public string FeedDescription { get; }

    public bool IsInstalled => manager is not null;

    public string? CurrentVersion => manager?.CurrentVersion?.ToString();

    public UpdateRelease? PendingRestart => manager?.UpdatePendingRestart is { } asset ? Release(asset) : null;

    public async Task<UpdateRelease?> CheckAsync(CancellationToken cancellationToken)
    {
        if (manager is null) return null;
        var info = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
        if (info is null) return null;
        var target = info.TargetFullRelease;
        var deltaBytes = info.BaseRelease is not null ? info.DeltasToTarget.Sum(delta => delta.Size) : 0;
        // Velopack only tries the deltas when they weigh less than the full package.
        if (deltaBytes > target.Size) deltaBytes = 0;
        return new UpdateRelease(target.Version.ToString(), target.NotesMarkdown ?? "", target.Size, deltaBytes, info);
    }

    public async Task DownloadAsync(UpdateRelease release, Action<int> progress, CancellationToken cancellationToken)
    {
        if (manager is null) throw new InvalidOperationException("Updates are off for this build.");
        if (release.Handle is not UpdateInfo info) throw new InvalidOperationException("This release did not come from Velopack's feed.");
        try
        {
            await manager.DownloadUpdatesAsync(info, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (ChecksumFailedException error)
        {
            throw new UpdateIntegrityException(error.Message, error);
        }
        // Velopack keeps the package only once it matched; check that it did.
        if (manager.UpdatePendingRestart?.Version != info.TargetFullRelease.Version)
        {
            throw new UpdateIntegrityException($"The verified package for {release.Version} is missing after the download.");
        }
    }

    public void ApplyAndRestart(UpdateRelease release)
    {
        if (manager is null) throw new InvalidOperationException("Updates are off for this build.");
        VelopackAsset asset = release.Handle switch
        {
            UpdateInfo info => info.TargetFullRelease,
            VelopackAsset local => local,
            _ => throw new InvalidOperationException("This release did not come from Velopack's feed."),
        };
        // Velopack's updater waits for this process to quit (up to a minute), applies, then starts the new version.
        manager.WaitExitThenApplyUpdates(asset, silent: silentApply, restart: true);
        AppLog.Write($"updates: updater started for {asset.Version}; quitting");
        requestExit();
    }

    private static UpdateRelease Release(VelopackAsset asset) =>
        new(asset.Version.ToString(), asset.NotesMarkdown ?? "", asset.Size, 0, asset);
}
