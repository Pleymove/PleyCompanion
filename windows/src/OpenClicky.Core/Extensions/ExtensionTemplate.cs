// Templates of declarative commands: {query} is what was typed after the keyword, {setting:key} one of the
// extension's settings. In an address every value is URL-encoded and can only land after the site's name: the
// scheme and the host are fixed by the manifest, so no typed text can send the browser somewhere else.

using System.Text.RegularExpressions;

namespace OpenClicky.Core.Extensions;

public static partial class ExtensionTemplate
{
    public const string QueryPlaceholder = "{query}";

    [GeneratedRegex(@"\{setting:([a-zA-Z0-9]{1,32})\}")]
    private static partial Regex SettingPlaceholder();

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex AnyPlaceholder();

    /// <summary>The settings a template refers to.</summary>
    public static IEnumerable<string> SettingKeys(string template) =>
        SettingPlaceholder().Matches(template ?? "").Select(match => match.Groups[1].Value);

    /// <summary>Fills a template. <paramref name="encode"/> URL-encodes each inserted value.</summary>
    public static string Fill(string template, string query, Func<string, string> setting, bool encode)
    {
        string Value(string raw) => encode ? Uri.EscapeDataString(raw) : raw;
        var withSettings = SettingPlaceholder().Replace(template ?? "", match => Value(setting(match.Groups[1].Value)));
        return withSettings.Replace(QueryPlaceholder, Value(query ?? ""), StringComparison.Ordinal);
    }

    /// <summary>
    /// An address template a manifest may hold: http or https, a fixed host without placeholders, no user name or
    /// password. The placeholders are allowed only in the path, the query and the fragment.
    /// </summary>
    public static bool IsSafeUrlTemplate(string? template)
    {
        var text = (template ?? "").Trim();
        if (text.Length == 0 || text.Length > 2048 || text.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))) return false;
        string rest;
        if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) rest = text[8..];
        else if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) rest = text[7..];
        else return false;
        var authorityEnd = rest.IndexOfAny(['/', '?', '#']);
        var authority = authorityEnd < 0 ? rest : rest[..authorityEnd];
        if (authority.Length == 0 || authority.Contains('{') || authority.Contains('}') || authority.Contains('@') || authority.Contains('\\')) return false;
        var sample = AnyPlaceholder().Replace(text, "x");
        return IsSafeUrl(sample, out _);
    }

    /// <summary>A filled address that may be opened: absolute http or https, a host, no credentials.</summary>
    public static bool IsSafeUrl(string? text, out Uri? url)
    {
        url = null;
        if (!Uri.TryCreate((text ?? "").Trim(), UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp) return false;
        if (parsed.Host.Length == 0 || parsed.UserInfo.Length > 0) return false;
        url = parsed;
        return true;
    }

    /// <summary>The host the template names (lower case), to check that a filled address stayed on it.</summary>
    public static string? TemplateHost(string template) =>
        IsSafeUrl(AnyPlaceholder().Replace(template ?? "", "x"), out var url) ? url!.Host.ToLowerInvariant() : null;
}
