// The two update channels (0.12.10). Stable, the default, receives only stable versions (X.Y.Z). Beta,
// turned on in Settings › Général › Mises à jour, also receives the test versions published before a
// stable one (X.Y.Z-beta.N, GitHub prereleases), and every stable version: the newest wins.
//
// A stable user never gets a beta, by three independent barriers: Velopack's GithubSource skips GitHub
// prereleases unless asked for them (the engine asks only on Beta); Accepts below turns down any
// prerelease version on Stable, even one published by mistake as a normal release; and the publication
// workflow publishes X.Y.Z-beta.N only as a prerelease. Going back to Stable never downgrades: the
// installed beta stays until a stable version newer than it is published.

namespace OpenClicky.Core.Updates;

public enum UpdateChannel
{
    Stable,
    Beta,
}

public static class UpdateChannels
{
    /// <summary>The preference: "stable" or "beta". Absent (every profile before 0.12.10) means Stable.</summary>
    public const string PreferenceKey = "pley.updates.channel";

    public static UpdateChannel Parse(string? value) =>
        string.Equals(value?.Trim(), "beta", StringComparison.OrdinalIgnoreCase) ? UpdateChannel.Beta : UpdateChannel.Stable;

    public static string Name(UpdateChannel channel) => channel == UpdateChannel.Beta ? "beta" : "stable";

    /// <summary>"0.13.0-beta.1" (SemVer pre-release label) is a prerelease; "0.13.0" and "0.13.0+build" are not.</summary>
    public static bool IsPrerelease(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return false;
        var core = version.Trim();
        var plus = core.IndexOf('+');
        if (plus >= 0) core = core[..plus];
        return core.Contains('-');
    }

    /// <summary>Whether a version found on the feed may be offered on <paramref name="channel"/>.</summary>
    public static bool Accepts(UpdateChannel channel, string version) => channel == UpdateChannel.Beta || !IsPrerelease(version);
}
