// Velopack behind Core's UpdateController. The feed is the GitHub releases of Pleymove/PleyCompanion,
// read anonymously (no token ships with the app; draft releases stay invisible), on the
// pleycompanion-win-x64 channel. Only an update test build (compiled with PLEY_UPDATE_TEST_FEED by
// build-release.ps1 -UpdateTestFeed, never published) may name another feed, and only on this PC
// (UpdateFeed.OverrideVariable): in a public build no variable or argument can change the feed. Velopack verifies every package's size and SHA-256 against the
// feed, tries the delta packages first and falls back to the full one when a delta fails.
// Channels (0.12.10): one Velopack channel for all; on Beta the GitHub prereleases are read too
// (GithubSource prerelease: true), on Stable they are skipped. One UpdateManager per channel, made
// when first needed; a release remembers the manager that found it. No downgrade is ever allowed.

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
    private readonly Func<bool, IUpdateSource>? makeSource;
    private readonly Dictionary<UpdateChannel, UpdateManager> managers = [];
    private readonly Action requestExit;
    private readonly bool silentApply;

    /// <summary>What a release found by CheckAsync carries: the update and the manager (channel) that found it.</summary>
    private sealed record Found(UpdateManager Manager, UpdateInfo Info);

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
            Func<bool, IUpdateSource> source = feedOverride switch
            {
                null => prerelease => new GithubSource(AppIdentity.RepositoryUrl, accessToken: null, prerelease),
#if PLEY_UPDATE_TEST_FEED
                var github when github.StartsWith(UpdateFeed.TestGithubPrefix, StringComparison.Ordinal) =>
                    prerelease => new LocalGithubSource(github[UpdateFeed.TestGithubPrefix.Length..], prerelease),
#endif
                var url when url.StartsWith("http", StringComparison.OrdinalIgnoreCase) => _ => new SimpleWebSource(url),
                var folder => _ => new SimpleFileSource(new DirectoryInfo(folder)),
            };
            var candidate = NewManager(source(false));
            manager = candidate.IsInstalled ? candidate : null;
            if (manager is not null)
            {
                makeSource = source;
                managers[UpdateChannel.Stable] = manager;
            }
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

    public async Task<UpdateRelease?> CheckAsync(UpdateChannel channel, CancellationToken cancellationToken)
    {
        if (manager is null) return null;
        var channelManager = ManagerFor(channel);
        var info = await channelManager.CheckForUpdatesAsync().ConfigureAwait(false);
        if (info is null) return null;
        var target = info.TargetFullRelease;
        var deltaBytes = info.BaseRelease is not null ? info.DeltasToTarget.Sum(delta => delta.Size) : 0;
        // Velopack only tries the deltas when they weigh less than the full package.
        if (deltaBytes > target.Size) deltaBytes = 0;
        return new UpdateRelease(target.Version.ToString(), target.NotesMarkdown ?? "", target.Size, deltaBytes, new Found(channelManager, info));
    }

    private static UpdateManager NewManager(IUpdateSource source) =>
        // AllowVersionDowngrade stays off: leaving Beta never installs an older stable version.
        new(source, new UpdateOptions { ExplicitChannel = UpdateFeed.Channel, AllowVersionDowngrade = false });

    private UpdateManager ManagerFor(UpdateChannel channel)
    {
        lock (managers)
        {
            if (!managers.TryGetValue(channel, out var channelManager))
            {
                channelManager = NewManager(makeSource!(channel == UpdateChannel.Beta));
                managers[channel] = channelManager;
            }
            return channelManager;
        }
    }

    public async Task DownloadAsync(UpdateRelease release, Action<int> progress, CancellationToken cancellationToken)
    {
        if (manager is null) throw new InvalidOperationException("Updates are off for this build.");
        if (release.Handle is not Found(var channelManager, var info)) throw new InvalidOperationException("This release did not come from Velopack's feed.");
        try
        {
            await channelManager.DownloadUpdatesAsync(info, progress, cancellationToken).ConfigureAwait(false);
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
            Found found => found.Info.TargetFullRelease,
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

#if PLEY_UPDATE_TEST_FEED
/// <summary>
/// GitHub's releases API served on this PC by the channel test (windows/scripts/github-api-server.py):
/// Velopack's own GithubSource, prerelease filter included, with the API base on the test server's
/// port (GithubSource keeps only the host of a non-github.com address). Update test builds only.
/// </summary>
internal sealed class LocalGithubSource(string repositoryUrl, bool prerelease) : GithubSource(repositoryUrl, accessToken: null, prerelease)
{
    protected override Uri GetApiBaseUrl(Uri repoUrl) => new(repoUrl.GetLeftPart(UriPartial.Authority) + "/api/v3/");
}
#endif
