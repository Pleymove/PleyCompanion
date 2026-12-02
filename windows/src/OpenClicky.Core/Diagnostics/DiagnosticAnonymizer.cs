// Takes personal data out of diagnostic text before it leaves the PC (0.13.0). A diagnostic is meant to be pasted into
// an issue or sent to whoever helps, so it must not carry the person's name, the machine's name, their folders, their
// e-mail, keys or tokens, private addresses, or the words they dictated. The rules lean towards masking too much:
// a diagnostic that says "<chemin>" is still useful, a leaked path is not.

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Diagnostics;

/// <summary>What is personal on this PC: the names and folders <see cref="DiagnosticAnonymizer"/> looks for.</summary>
public sealed record DiagnosticScrubContext(
    string? UserName,
    string? MachineName,
    string? HomeDirectory,
    string? LocalAppDataDirectory,
    string? AppDataDirectory)
{
    /// <summary>The context of the running session (Windows user, machine, profile, %LOCALAPPDATA%, PleyCompanion data).</summary>
    public static DiagnosticScrubContext Current() => new(
        Safe(() => Environment.UserName),
        Safe(() => Environment.MachineName),
        Safe(() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
        Safe(() => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
        Safe(() => OpenClickyPaths.AppDataDirectory));

    private static string? Safe(Func<string?> read)
    {
        try
        {
            var value = read();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (Exception exception) when (exception is InvalidOperationException or PlatformNotSupportedException
                                              or System.Security.SecurityException or ArgumentException)
        {
            return null;
        }
    }
}

public static class DiagnosticAnonymizer
{
    public const string PleyToken = "%PLEY%";
    public const string LocalAppDataToken = "%LOCALAPPDATA%";
    public const string UserProfileToken = "%USERPROFILE%";
    public const string PathPlaceholder = "<chemin>";
    public const string UserPlaceholder = "<utilisateur>";
    public const string MachinePlaceholder = "<machine>";
    public const string EmailPlaceholder = "<e-mail>";
    public const string SecretPlaceholder = "<secret>";
    public const string IpPlaceholder = "<ip>";
    public const string UrlPlaceholder = "<url>";
    public const string QuotePlaceholder = "«<texte>»";

    /// <summary>Returned whole when a rule runs out of time on a pathological text: better nothing than a leak.</summary>
    public const string UnreadablePlaceholder = "<texte masqué>";

    /// <summary>Quoted text longer than this is treated as content (a transcription, text read on screen) and hidden.</summary>
    public const int MaxQuotedLength = 24;

    private static readonly TimeSpan RuleTimeout = TimeSpan.FromSeconds(2);
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static readonly string[] PublicHosts =
    [
        "github.com", "api.github.com", "objects.githubusercontent.com", "api.anthropic.com", "huggingface.co",
        "api.openai.com", "generativelanguage.googleapis.com", "localhost", "127.0.0.1", "[::1]",
    ];

    // A path runs until a quote, a colon (no Windows path holds one past the drive), an unbalanced parenthesis, a comma
    // or semicolon followed by a space (how a log lists things), or the end of the line. Spaces, brackets and a comma
    // or semicolon inside a name are part of it: "C:\Users\Jean Dupont\x.txt" and "D:\Dossiers\[2026] bilan;v2.txt"
    // are masked whole. An apostrophe between letters (o'brien) and any balanced parenthesis,
    // "(x86)" or "(VIH).txt" (Codex review, PR #47), stay inside. A URL after a space ends it.
    private const string PathPiece = @"(?:(?!\s[A-Za-z][A-Za-z0-9+.\-]{0,15}://)[^\r\n""'():<>|*?,;]|[,;](?!\s)|(?<=[\p{L}\p{N}])'(?=[\p{L}\p{N}])|\([^()\r\n""]*\))";

    private static readonly Regex TruncatedPathPattern = new(
        Regex.Escape(PathPlaceholder) + @"[\p{L}\p{N}(\[._\-]", Options, RuleTimeout);

    private static readonly Regex EnvironmentPathPattern = new(
        @"(?<prefix>%(?:USERPROFILE|LOCALAPPDATA|APPDATA|HOMEPATH|TEMP|TMP|ONEDRIVE)%)[\\/]+(?<rest>" + PathPiece + "+)",
        Options | RegexOptions.IgnoreCase, RuleTimeout);

    private static readonly Regex DrivePathPattern = new(
        @"(?<![\p{L}\p{N}_%])[A-Za-z]:[\\/]" + PathPiece + "*", Options, RuleTimeout);

    private static readonly Regex UncPathPattern = new(
        @"(?<![\p{L}\p{N}_\\])\\\\[^\\/\s""'<>|]+[\\/]" + PathPiece + "*", Options, RuleTimeout);

    private static readonly Regex UrlPattern = new(
        @"(?<![A-Za-z0-9+.\-])(?<scheme>[A-Za-z][A-Za-z0-9+.\-]{1,15})://(?<rest>[^\s""'<>()\[\]{}|\\^`]*)",
        Options, RuleTimeout);

    private static readonly Regex EmailPattern = new(
        @"(?<![A-Za-z0-9._%+\-])[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}",
        Options, RuleTimeout);

    private const string SecretValue = @"(?<value>[^\s<&""',;)\]}]+)";
    private const string SecretNames =
        @"x-goog-api-key|x-api-key|api[_\-]?key|apikey|access[_\-]?token|refresh[_\-]?token|id[_\-]?token|auth[_\-]?token|"
        + @"client[_\-]?secret|token|key|password|passwd|pwd|secret";

    /// <summary>Patterns whose whole match is a secret.</summary>
    private static readonly Regex[] WholeSecretPatterns =
    [
        // JSON Web Tokens.
        new(@"(?<![A-Za-z0-9_\-])eyJ[A-Za-z0-9_\-]{5,}\.[A-Za-z0-9_\-]{5,}\.[A-Za-z0-9_\-]*", Options, RuleTimeout),
        // Anthropic, OpenAI and similar keys.
        new(@"(?<![A-Za-z0-9])sk-ant-[A-Za-z0-9_\-]+", Options, RuleTimeout),
        new(@"(?<![A-Za-z0-9])sk-[A-Za-z0-9_\-]{17,}", Options, RuleTimeout),
        // GitHub tokens.
        new(@"(?<![A-Za-z0-9])(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})", Options, RuleTimeout),
        // Google API keys.
        new(@"(?<![A-Za-z0-9])AIza[A-Za-z0-9_\-]{30,}", Options, RuleTimeout),
        // Long hexadecimal runs (keys, hashes, session ids).
        new(@"(?<![A-Za-z0-9])[0-9A-Fa-f]{32,}(?![A-Za-z0-9])", Options, RuleTimeout),
    ];

    /// <summary>A long base64-looking run; masked only when it mixes digits, capitals and small letters (see <see cref="IsRandomLooking"/>).</summary>
    private static readonly Regex Base64Pattern = new(
        @"(?<![A-Za-z0-9+/_\-])[A-Za-z0-9+/_\-]{32,}={0,2}", Options, RuleTimeout);

    /// <summary>Patterns whose group "value" is a secret and the rest is kept (so the reader sees which key it was).</summary>
    private static readonly Regex[] ValueSecretPatterns =
    [
        new(@"(?<![A-Za-z0-9])(?:Bearer|Basic)\s+" + SecretValue, Options | RegexOptions.IgnoreCase, RuleTimeout),
        new(@"(?<![A-Za-z0-9])Authorization\s*[:=]\s*(?!(?:Bearer|Basic)\s)" + SecretValue, Options | RegexOptions.IgnoreCase, RuleTimeout),
        new(@"(?<![A-Za-z0-9])(?:x-goog-api-key|x-api-key|api[_\-]?key|apikey|password|client[_\-]?secret)\s*:\s*""?" + SecretValue,
            Options | RegexOptions.IgnoreCase, RuleTimeout),
        new(@"(?<![A-Za-z0-9_\-])(?:" + SecretNames + @")\s*=\s*""?" + SecretValue, Options | RegexOptions.IgnoreCase, RuleTimeout),
        new(@"""(?:" + SecretNames + @")""\s*:\s*""" + SecretValue, Options | RegexOptions.IgnoreCase, RuleTimeout),
    ];

    private static readonly Regex Ipv4Pattern = new(
        @"(?<![\d\p{L}])(?<!\d\.)(?<![Vv]ersion\s?[=:]?\s?)(?<a>\d{1,3})\.(?<b>\d{1,3})\.(?<c>\d{1,3})\.(?<d>\d{1,3})(?!\d)(?!\.\d)",
        Options, RuleTimeout);

    private static readonly Regex Ipv6CandidatePattern = new(
        @"(?<![0-9A-Za-z:.])(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4}(?![0-9A-Za-z:])", Options, RuleTimeout);

    // Quoted text, in one left-to-right pass so a short pair is consumed and never pairs up with the next quote.
    // A single quote opens only when no letter precedes it and closes only when no letter follows (l'école stays inside).
    private static readonly Regex QuotePattern = new(
        @"«(?<text>[^»\r\n]*)»|(?<![\p{L}\p{N}])'(?<text>(?:[^'\r\n]|'(?=[\p{L}\p{N}]))*)'(?![\p{L}\p{N}])|""(?<text>[^""\r\n]*)""",
        Options, RuleTimeout);

    private static readonly Regex GenericProfilePattern = new(
        @"(?<![A-Za-z0-9])[A-Za-z]:[\\/]+(?:Users|Documents and Settings)[\\/]+[^\\/\s""'<>%]+",
        Options | RegexOptions.IgnoreCase, RuleTimeout);

    private static readonly string[] Placeholders =
    [
        PathPlaceholder, UserPlaceholder, MachinePlaceholder, EmailPlaceholder, SecretPlaceholder, IpPlaceholder,
        UrlPlaceholder, QuotePlaceholder, UnreadablePlaceholder, PleyToken, LocalAppDataToken, UserProfileToken,
    ];

    private static readonly object CacheLock = new();
    private static (DiagnosticScrubContext Context, ContextPatterns Patterns)? cachedPatterns;

    /// <summary>The text with personal data replaced by placeholders. Null gives an empty string.</summary>
    public static string Scrub(string? text, DiagnosticScrubContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrEmpty(text)) return "";
        try
        {
            var patterns = PatternsFor(context);
            var result = patterns.ReplaceDirectories(text);
            result = MaskPaths(result);
            result = UrlPattern.Replace(result, MaskUrl);
            result = EmailPattern.Replace(result, EmailPlaceholder);
            result = MaskSecrets(result);
            result = Ipv4Pattern.Replace(result, MaskIpv4);
            result = Ipv6CandidatePattern.Replace(result, MaskIpv6);
            result = patterns.ReplaceNames(result);
            result = QuotePattern.Replace(result, MaskQuote);
            return result;
        }
        catch (RegexMatchTimeoutException)
        {
            return UnreadablePlaceholder;
        }
    }

    /// <summary>
    /// False when the text still holds the user name, the machine name, a real profile path, an e-mail address or
    /// something that looks like a key or a token: the last check before a diagnostic leaves the PC.
    /// </summary>
    public static bool LooksClean(string text, DiagnosticScrubContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrEmpty(text)) return true;
        try
        {
            // A path placeholder glued to more of a name ("<chemin>(VIH).txt") means a path was cut short: not clean.
            if (TruncatedPathPattern.IsMatch(text)) return false;

            // Placeholders become "<>": a user called "chemin" is not found in "<chemin>", and "Bearer <secret>" does
            // not turn into "Bearer" followed by the next word.
            var stripped = text;
            foreach (var placeholder in Placeholders)
            {
                stripped = stripped.Replace(placeholder, "<>", StringComparison.Ordinal);
            }

            var patterns = PatternsFor(context);
            if (patterns.ContainsNameOrDirectory(stripped)) return false;
            if (GenericProfilePattern.IsMatch(stripped)) return false;
            if (EmailPattern.IsMatch(stripped)) return false;
            foreach (var pattern in WholeSecretPatterns)
            {
                if (pattern.IsMatch(stripped)) return false;
            }

            foreach (var pattern in ValueSecretPatterns)
            {
                if (pattern.IsMatch(stripped)) return false;
            }

            foreach (Match match in Base64Pattern.Matches(stripped))
            {
                if (IsRandomLooking(match.Value)) return false;
            }

            return true;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static ContextPatterns PatternsFor(DiagnosticScrubContext context)
    {
        lock (CacheLock)
        {
            if (cachedPatterns is { } cached && cached.Context == context) return cached.Patterns;
            var patterns = new ContextPatterns(context);
            cachedPatterns = (context, patterns);
            return patterns;
        }
    }

    private static string MaskPaths(string text)
    {
        var result = EnvironmentPathPattern.Replace(text, match =>
            KeepTrailingSpace(match.Groups["rest"].Value, trimmed => trimmed.Length == 0
                ? null
                : match.Groups["prefix"].Value + @"\" + PathPlaceholder) ?? match.Value);
        result = DrivePathPattern.Replace(result, match => KeepTrailingSpace(match.Value, _ => PathPlaceholder)!);
        result = UncPathPattern.Replace(result, match => KeepTrailingSpace(match.Value, _ => PathPlaceholder)!);
        return result;
    }

    /// <summary>Replaces a path but gives back the spaces it swallowed before a delimiter, so the sentence keeps its shape.</summary>
    private static string? KeepTrailingSpace(string matched, Func<string, string?> replace)
    {
        var trimmed = matched.TrimEnd(' ', '\t');
        var replacement = replace(trimmed);
        return replacement is null ? null : replacement + matched[trimmed.Length..];
    }

    private static string MaskUrl(Match match)
    {
        var whole = match.Value;
        var trimmed = whole.TrimEnd('.', ',', ';', ':', '!', '?');
        var trailing = whole[trimmed.Length..];
        var scheme = match.Groups["scheme"].Value;
        var rest = trimmed[(scheme.Length + 3)..];

        var authorityEnd = rest.IndexOfAny(['/', '?', '#']);
        var authority = authorityEnd < 0 ? rest : rest[..authorityEnd];
        var pathAndQuery = authorityEnd < 0 ? "" : rest[authorityEnd..];
        var at = authority.LastIndexOf('@');
        var hostAndPort = at < 0 ? authority : authority[(at + 1)..];
        var host = HostOf(hostAndPort);

        if (host.Length == 0 || !PublicHosts.Contains(host, StringComparer.OrdinalIgnoreCase)) return UrlPlaceholder + trailing;
        var kept = scheme + "://" + hostAndPort;
        return kept + (pathAndQuery.Length == 0 || pathAndQuery == "/" ? pathAndQuery : "/…") + trailing;
    }

    private static string HostOf(string hostAndPort)
    {
        if (hostAndPort.StartsWith('['))
        {
            var close = hostAndPort.IndexOf(']');
            return close < 0 ? hostAndPort : hostAndPort[..(close + 1)];
        }

        var colon = hostAndPort.LastIndexOf(':');
        return colon < 0 ? hostAndPort : hostAndPort[..colon];
    }

    private static string MaskSecrets(string text)
    {
        var result = text;
        foreach (var pattern in WholeSecretPatterns)
        {
            result = pattern.Replace(result, SecretPlaceholder);
        }

        foreach (var pattern in ValueSecretPatterns)
        {
            result = pattern.Replace(result, match =>
            {
                var value = match.Groups["value"];
                return match.Value[..(value.Index - match.Index)] + SecretPlaceholder;
            });
        }

        return Base64Pattern.Replace(result, match => IsRandomLooking(match.Value) ? SecretPlaceholder : match.Value);
    }

    /// <summary>Keys and tokens mix digits, capitals and small letters; long identifiers and model names do not.</summary>
    private static bool IsRandomLooking(string value) =>
        value.Any(char.IsAsciiDigit) && value.Any(char.IsAsciiLetterUpper) && value.Any(char.IsAsciiLetterLower);

    private static string MaskIpv4(Match match)
    {
        var octets = new[] { match.Groups["a"].Value, match.Groups["b"].Value, match.Groups["c"].Value, match.Groups["d"].Value }
            .Select(int.Parse)
            .ToArray();
        if (octets.Any(octet => octet > 255)) return match.Value;
        if (octets[0] == 127 || octets.All(octet => octet == 0)) return match.Value;
        return IpPlaceholder;
    }

    private static string MaskIpv6(Match match)
    {
        var candidate = match.Value;
        if (!candidate.Contains("::", StringComparison.Ordinal) && candidate.Count(character => character == ':') != 7) return candidate;
        if (!candidate.Any(char.IsAsciiDigit)) return candidate;
        if (!IPAddress.TryParse(candidate, out var address) || address.AddressFamily != AddressFamily.InterNetworkV6) return candidate;
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.IPv6None)) return candidate;
        return IpPlaceholder;
    }

    private static string MaskQuote(Match match) =>
        match.Groups["text"].Value.Length > MaxQuotedLength ? QuotePlaceholder : match.Value;

    /// <summary>The regular expressions built from one context's names and folders.</summary>
    private sealed class ContextPatterns
    {
        private readonly List<(Regex Pattern, string Replacement)> directories = [];
        private readonly List<(Regex Pattern, string Replacement)> names = [];

        public ContextPatterns(DiagnosticScrubContext context)
        {
            var folders = new List<(string Path, string Token)>();
            AddFolder(folders, context.AppDataDirectory, PleyToken);
            AddFolder(folders, context.LocalAppDataDirectory, LocalAppDataToken);
            AddFolder(folders, context.HomeDirectory, UserProfileToken);
            foreach (var (path, token) in folders.OrderByDescending(folder => folder.Path.Length))
            {
                directories.Add((new Regex(@"(?<![\p{L}\p{N}_])" + SeparatorAgnostic(path) + @"(?![\p{L}\p{N}_\-])",
                    Options | RegexOptions.IgnoreCase, RuleTimeout), token));
            }

            // "%LOCALAPPDATA%\PleyCompanion" written literally in a log is the app's own folder too.
            var local = Trimmed(context.LocalAppDataDirectory);
            var app = Trimmed(context.AppDataDirectory);
            if (local is not null && app is not null && app.Length > local.Length
                && app.StartsWith(local, StringComparison.OrdinalIgnoreCase))
            {
                directories.Add((new Regex(Regex.Escape(LocalAppDataToken) + SeparatorAgnostic(app[local.Length..]) + @"(?![\p{L}\p{N}_\-])",
                    Options | RegexOptions.IgnoreCase, RuleTimeout), PleyToken));
            }

            var people = new List<(string Name, string Placeholder)>();
            if (Usable(context.UserName) is { } user) people.Add((user, UserPlaceholder));
            if (Usable(context.MachineName) is { } machine) people.Add((machine, MachinePlaceholder));
            foreach (var (name, placeholder) in people.OrderByDescending(person => person.Name.Length))
            {
                names.Add((new Regex(@"(?<![\p{L}\p{N}_])" + Regex.Escape(name) + @"(?![\p{L}\p{N}_])",
                    Options | RegexOptions.IgnoreCase, RuleTimeout), placeholder));
            }
        }

        public string ReplaceDirectories(string text)
        {
            foreach (var (pattern, replacement) in directories)
            {
                text = pattern.Replace(text, replacement);
            }

            return text;
        }

        public string ReplaceNames(string text)
        {
            foreach (var (pattern, replacement) in names)
            {
                text = pattern.Replace(text, match => IsInsideToken(text, match) ? match.Value : replacement);
            }

            return text;
        }

        public bool ContainsNameOrDirectory(string text) =>
            names.Any(entry => entry.Pattern.IsMatch(text)) || directories.Any(entry => entry.Pattern.IsMatch(text));

        /// <summary>A user called "machine" or "PLEY" must not eat the placeholders themselves.</summary>
        private static bool IsInsideToken(string text, Match match)
        {
            var before = match.Index > 0 ? text[match.Index - 1] : '\0';
            var afterIndex = match.Index + match.Length;
            var after = afterIndex < text.Length ? text[afterIndex] : '\0';
            return (before == '<' && after == '>') || (before == '%' && after == '%');
        }

        private static void AddFolder(List<(string Path, string Token)> folders, string? path, string token)
        {
            var trimmed = Trimmed(path);
            if (trimmed is null || folders.Any(folder => string.Equals(folder.Path, trimmed, StringComparison.OrdinalIgnoreCase))) return;
            folders.Add((trimmed, token));
        }

        /// <summary>The folder without its trailing separators, or null when too short to mean anything ("C:", "/").</summary>
        private static string? Trimmed(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var trimmed = path.Trim().TrimEnd('\\', '/');
            return trimmed.Length < 3 ? null : trimmed;
        }

        private static string? Usable(string? name)
        {
            var trimmed = name?.Trim();
            return string.IsNullOrEmpty(trimmed) || trimmed.Length < 2 ? null : trimmed;
        }

        /// <summary>The folder as a pattern that matches it written with \, / or doubled separators (JSON escapes).</summary>
        private static string SeparatorAgnostic(string path)
        {
            var builder = new StringBuilder();
            var segments = Regex.Split(path, @"[\\/]+");
            for (var index = 0; index < segments.Length; index++)
            {
                if (index > 0) builder.Append(@"[\\/]+");
                builder.Append(Regex.Escape(segments[index]));
            }

            return builder.ToString();
        }
    }
}
