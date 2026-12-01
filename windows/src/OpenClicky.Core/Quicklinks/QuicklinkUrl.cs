// The only gate between a saved quicklink and the browser. A quicklink opens a web page and nothing else:
// http and https only, a real host, no user name or password in the address, and the search text can
// only land in the path, the query or the fragment, never in the scheme or the host. The address is
// checked when it is saved and again, whole, every time it is opened (a hand-edited file proves nothing).

using System.Text.RegularExpressions;

namespace OpenClicky.Core.Quicklinks;

/// <summary>The outcome of <see cref="QuicklinkUrl.Check"/>.</summary>
/// <param name="Template">The address to save ("https://" added when it was left out), or null when invalid.</param>
/// <param name="Error">Why it was refused, in French, or null.</param>
public sealed record QuicklinkUrlCheck(string? Template, string? Error)
{
    public bool IsValid => Template is not null;
}

public static partial class QuicklinkUrl
{
    /// <summary>Replaced by the search text, URL-encoded.</summary>
    public const string Placeholder = "{query}";

    public const int MaxLength = 2048;

    /// <summary>Stands for the placeholder while the address is parsed: letters only, so it parses anywhere.</summary>
    private const string Marker = "pleyquerymarker";

    [GeneratedRegex(@"^(?<scheme>[A-Za-z][A-Za-z0-9+.\-]*):(?<rest>.*)$", RegexOptions.Singleline)]
    private static partial Regex SchemePrefix();

    public static bool HasPlaceholder(string? template) =>
        template is not null && template.Contains(Placeholder, StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks an address typed in the editor and returns the form to save.</summary>
    public static QuicklinkUrlCheck Check(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0) return Refused("Saisissez l’adresse du site.");
        if (text.Length > MaxLength) return Refused($"L’adresse ne doit pas dépasser {MaxLength} caractères.");
        if (text.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))) return Refused("L’adresse ne doit contenir ni espace ni retour à la ligne.");
        if (text.Contains('\\')) return Refused("L’adresse ne doit pas contenir de barre oblique inversée (\\).");

        text = WithPlaceholderSpelledOneWay(text);
        text = WithScheme(text, out var schemeError);
        if (schemeError is not null) return Refused(schemeError);

        var parsed = text.Replace(Placeholder, Marker, StringComparison.Ordinal);
        if (!Uri.TryCreate(parsed, UriKind.Absolute, out var uri)) return Refused("Cette adresse n’est pas valide.");
        var structural = StructuralError(uri);
        if (structural is not null) return Refused(structural);
        if (uri.Authority.Contains(Marker, StringComparison.OrdinalIgnoreCase))
            return Refused("Le texte recherché {query} ne peut pas remplacer le nom du site : placez-le après la barre oblique.");
        return new QuicklinkUrlCheck(text, null);
    }

    /// <summary>
    /// The address to open: the template with the search text URL-encoded in place of {query}, checked
    /// again whole. Null when the saved address is not (or no longer) acceptable.
    /// </summary>
    public static Uri? Resolve(string? template, string? query)
    {
        var check = Check(template);
        if (!check.IsValid) return null;
        var encoded = Uri.EscapeDataString((query ?? "").Trim());
        var text = check.Template!.Replace(Placeholder, encoded, StringComparison.Ordinal);
        if (text.Length > MaxLength * 2) return null;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || StructuralError(uri) is not null) return null;
        // The search text cannot move the page to another site.
        var expected = new Uri(check.Template.Replace(Placeholder, "", StringComparison.Ordinal));
        if (!string.Equals(uri.Host, expected.Host, StringComparison.OrdinalIgnoreCase) || uri.Port != expected.Port) return null;
        return uri;
    }

    /// <summary>"youtube.com" for "https://www.youtube.com/results?search_query={query}"; "" when unreadable.</summary>
    public static string DisplayHost(string? template)
    {
        var check = Check(template);
        if (!check.IsValid) return "";
        var uri = new Uri(check.Template!.Replace(Placeholder, Marker, StringComparison.Ordinal));
        var host = uri.Host;
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }

    /// <summary>True when the launcher's text looks like a web address worth offering to save ("github.com/x", "https://…").</summary>
    public static bool LooksLikeAddress(string? text)
    {
        var trimmed = (text ?? "").Trim();
        if (trimmed.Length < 4 || trimmed.Contains(' ')) return false;
        var hasScheme = trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!hasScheme)
        {
            // A bare name needs a dot followed by letters ("site.fr"), so "3.5" or "v1.2" stay out.
            var host = trimmed.Split('/', 2)[0];
            var lastDot = host.LastIndexOf('.');
            if (lastDot <= 0 || lastDot == host.Length - 1 || !host[(lastDot + 1)..].All(char.IsAsciiLetter)) return false;
            // "rapport.pdf" is a file the launcher is looking for, not a site.
            if (!trimmed.Contains('/') && FileExtensions.Contains(host[(lastDot + 1)..])) return false;
        }
        return Check(trimmed).IsValid;
    }

    private static readonly HashSet<string> FileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "txt", "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "csv", "json", "xml", "md", "log", "ini",
        "exe", "msi", "lnk", "bat", "cmd", "ps1", "dll", "zip", "rar", "png", "jpg", "jpeg", "gif", "bmp", "svg", "webp",
        "mp3", "mp4", "wav", "mkv", "avi", "mov", "cs", "py", "js", "ts", "html", "htm", "css",
    };

    private static QuicklinkUrlCheck Refused(string error) => new(null, error);

    /// <summary>{QUERY} or {Query} are read as {query}.</summary>
    private static string WithPlaceholderSpelledOneWay(string text) =>
        text.Replace(Placeholder, Placeholder, StringComparison.OrdinalIgnoreCase);

    /// <summary>Adds https:// when no scheme was typed; refuses any scheme but http and https.</summary>
    private static string WithScheme(string text, out string? error)
    {
        error = null;
        var match = SchemePrefix().Match(text);
        if (!match.Success) return "https://" + text;
        var scheme = match.Groups["scheme"].Value;
        var rest = match.Groups["rest"].Value;
        // "localhost:8080/x" or "site.fr:443": a host and a port, not a scheme.
        if (rest.Length > 0 && char.IsAsciiDigit(rest[0]) && !scheme.Equals("http", StringComparison.OrdinalIgnoreCase) && !scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            return "https://" + text;
        if (scheme.Equals("http", StringComparison.OrdinalIgnoreCase) || scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            if (!rest.StartsWith("//", StringComparison.Ordinal)) { error = "Écrivez l’adresse complète, par exemple https://exemple.fr."; return text; }
            return scheme.ToLowerInvariant() + ":" + rest;
        }
        error = "Seules les adresses web (http ou https) sont autorisées.";
        return text;
    }

    /// <summary>What makes a parsed address unacceptable, whatever the text around it.</summary>
    private static string? StructuralError(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return "Seules les adresses web (http ou https) sont autorisées.";
        if (uri.IsUnc || uri.IsFile) return "Seules les adresses web (http ou https) sont autorisées.";
        if (string.IsNullOrEmpty(uri.Host)) return "L’adresse doit contenir le nom d’un site.";
        if (uri.UserInfo.Length > 0) return "Pour votre sécurité, l’adresse ne doit pas contenir d’identifiant ni de mot de passe.";
        return null;
    }
}
