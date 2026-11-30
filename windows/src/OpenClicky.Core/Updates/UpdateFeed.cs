// Where updates come from. Always the GitHub releases of Pleymove/PleyCompanion, read anonymously
// (no token ships with the app). Only an update test build (compiled with PLEY_UPDATE_TEST_FEED,
// never published) reads PLEY_UPDATE_FEED, and only for this PC: a loopback http:// address or a
// local folder. A public build ignores the variable entirely.

namespace OpenClicky.Core.Updates;

public static class UpdateFeed
{
    /// <summary>The Velopack channel every Windows x64 package is built for (vpk pack --channel).</summary>
    public const string Channel = "pleycompanion-win-x64";

    /// <summary>The environment variable the update tests set; read only by an update test build, and only when it names this PC.</summary>
    public const string OverrideVariable = "PLEY_UPDATE_FEED";

    /// <summary>
    /// "github:http://127.0.0.1:8766/Pleymove/PleyCompanion": the channel test's GitHub releases API on
    /// this PC, read through Velopack's GithubSource (prereleases included or not, like the real feed).
    /// </summary>
    public const string TestGithubPrefix = "github:";

    /// <summary>
    /// The test feed named by <paramref name="value"/> when it is allowed: http:// on 127.0.0.1,
    /// localhost or [::1] (optionally behind TestGithubPrefix), or a rooted local folder (not a network
    /// share). Anything else is null.
    /// </summary>
    public static string? AllowedOverride(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (trimmed.StartsWith(TestGithubPrefix, StringComparison.Ordinal))
        {
            var api = trimmed[TestGithubPrefix.Length..];
            return Uri.TryCreate(api, UriKind.Absolute, out var apiUri) && apiUri.Scheme is "http" && apiUri.IsLoopback && string.IsNullOrEmpty(apiUri.UserInfo)
                ? trimmed
                : null;
        }
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            return uri.IsLoopback && string.IsNullOrEmpty(uri.UserInfo) ? trimmed : null;
        }
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal)) return null;
        var isRootedLocal = trimmed.Length >= 3 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':' && trimmed[2] is '\\' or '/';
        var isRootedUnix = !OperatingSystem.IsWindows() && trimmed.StartsWith('/');
        return isRootedLocal || isRootedUnix ? trimmed : null;
    }
}
