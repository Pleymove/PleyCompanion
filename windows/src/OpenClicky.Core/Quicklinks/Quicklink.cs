// Quicklinks (Raycast-style): a name, a web address and a few keywords, opened from Alt + Espace.
// An address may hold {query}, replaced by what is typed after the keyword ("yt chats" → YouTube's
// search for "chats"). Everything stays on this PC; only http and https addresses are ever opened.

using System.Text.Json.Serialization;

namespace OpenClicky.Core.Quicklinks;

/// <summary>One saved link. Immutable: the store replaces it on every change.</summary>
public sealed record Quicklink
{
    /// <summary>A GUID ("N" format), stable across renames.</summary>
    public required string Id { get; init; }

    public required string Name { get; init; }

    /// <summary>The address as saved, possibly holding <see cref="QuicklinkUrl.Placeholder"/>.</summary>
    public required string Url { get; init; }

    /// <summary>A key of <see cref="QuicklinkIcons"/> ("web", "search", "video"…).</summary>
    public string Icon { get; init; } = QuicklinkIcons.Default;

    /// <summary>Lower-case words that find the link and introduce its search text ("yt", "video").</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    public bool Favorite { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public DateTimeOffset? LastOpenedAt { get; init; }

    public int OpenCount { get; init; }

    /// <summary>True when the address takes a search text.</summary>
    [JsonIgnore]
    public bool TakesQuery => QuicklinkUrl.HasPlaceholder(Url);

    /// <summary>The site's host ("youtube.com"), for subtitles; "" when the address does not parse.</summary>
    [JsonIgnore]
    public string Host => QuicklinkUrl.DisplayHost(Url);

    public bool Equals(Quicklink? other) =>
        other is not null && Id == other.Id && Name == other.Name && Url == other.Url && Icon == other.Icon &&
        Keywords.SequenceEqual(other.Keywords) && Favorite == other.Favorite && CreatedAt == other.CreatedAt &&
        UpdatedAt == other.UpdatedAt && LastOpenedAt == other.LastOpenedAt && OpenCount == other.OpenCount;

    public override int GetHashCode() => HashCode.Combine(Id, Name, Url, Favorite, UpdatedAt);
}

/// <summary>What the editor sends: the fields as typed, checked by <see cref="QuicklinkDraft.Validate"/>.</summary>
public sealed record QuicklinkDraft(string Name, string Url, string Keywords = "", string? Icon = null, bool Favorite = false)
{
    public const int MaxNameLength = 80;
    public const int MaxKeywords = 10;
    public const int MaxKeywordLength = 32;

    /// <summary>Checks every field; the messages are in French, one per faulty field.</summary>
    public QuicklinkValidation Validate()
    {
        var errors = new Dictionary<QuicklinkField, string>();
        var name = (Name ?? "").Trim();
        if (name.Length == 0) errors[QuicklinkField.Name] = "Donnez un nom au lien.";
        else if (name.Length > MaxNameLength) errors[QuicklinkField.Name] = $"Le nom ne doit pas dépasser {MaxNameLength} caractères.";
        else if (name.Any(char.IsControl)) errors[QuicklinkField.Name] = "Le nom contient un caractère non autorisé.";

        var url = QuicklinkUrl.Check(Url);
        if (!url.IsValid) errors[QuicklinkField.Url] = url.Error!;

        var keywords = ParseKeywords(Keywords);
        if (keywords.Count > MaxKeywords) errors[QuicklinkField.Keywords] = $"{MaxKeywords} mots-clés au maximum.";
        else if (keywords.FirstOrDefault(k => k.Length > MaxKeywordLength) is { } tooLong)
            errors[QuicklinkField.Keywords] = $"Le mot-clé « {tooLong[..12]}… » est trop long ({MaxKeywordLength} caractères au maximum).";

        var icon = string.IsNullOrWhiteSpace(Icon) ? (url.IsValid ? QuicklinkIcons.Suggest(url.Template!) : QuicklinkIcons.Default) : Icon.Trim();
        if (!QuicklinkIcons.IsKnown(icon)) icon = QuicklinkIcons.Default;

        return new QuicklinkValidation(errors, name, url.Template, keywords, icon, Favorite);
    }

    /// <summary>"yt, vidéo  YT" → ["yt", "vidéo"]: commas or spaces, lower case, no repeats.</summary>
    public static IReadOnlyList<string> ParseKeywords(string? text) =>
        (text ?? "").Split([',', ';', ' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(k => k.ToLowerInvariant())
            .Where(k => !k.Any(char.IsControl))
            .Distinct(StringComparer.Ordinal)
            .ToList();
}

public enum QuicklinkField { Name, Url, Keywords }

/// <summary>The draft once checked: either errors, or the cleaned fields ready to save.</summary>
public sealed record QuicklinkValidation(
    IReadOnlyDictionary<QuicklinkField, string> Errors,
    string Name,
    string? Url,
    IReadOnlyList<string> Keywords,
    string Icon,
    bool Favorite)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>The fixed set of pictures a link can wear (Segoe Fluent Icons). Nothing is fetched from the web.</summary>
public static class QuicklinkIcons
{
    public const string Default = "web";

    /// <summary>Key → (French label, glyph), in the editor's order.</summary>
    public static IReadOnlyList<(string Key, string Label, string Glyph)> All { get; } =
    [
        ("web", "Site web", ""),
        ("search", "Recherche", ""),
        ("video", "Vidéo", ""),
        ("music", "Musique", ""),
        ("mail", "Courriel", ""),
        ("calendar", "Agenda", ""),
        ("document", "Document", ""),
        ("code", "Code", ""),
        ("map", "Carte", ""),
        ("shop", "Achats", ""),
        ("news", "Actualités", ""),
        ("translate", "Traduction", ""),
        ("star", "Favori", ""),
        ("ai", "Assistant", ""),
    ];

    public static bool IsKnown(string? key) => key is not null && All.Any(icon => icon.Key == key);

    /// <summary>The glyph for a key; the globe for an unknown one.</summary>
    public static string Glyph(string? key) => All.FirstOrDefault(icon => icon.Key == key).Glyph ?? All[0].Glyph;

    public static string Label(string? key) => All.FirstOrDefault(icon => icon.Key == key).Label ?? All[0].Label;

    /// <summary>A sensible picture for an address the person did not pick one for.</summary>
    public static string Suggest(string url)
    {
        var host = QuicklinkUrl.DisplayHost(url);
        if (host.Length == 0) return Default;
        static bool Is(string host, params string[] sites) => sites.Any(site => host == site || host.EndsWith("." + site, StringComparison.Ordinal));
        if (Is(host, "youtube.com", "youtu.be", "vimeo.com", "dailymotion.com", "twitch.tv")) return "video";
        if (Is(host, "spotify.com", "deezer.com", "music.apple.com", "soundcloud.com")) return "music";
        if (Is(host, "github.com", "gitlab.com", "stackoverflow.com", "learn.microsoft.com")) return "code";
        if (Is(host, "maps.google.com", "openstreetmap.org", "maps.apple.com") || host.StartsWith("maps.", StringComparison.Ordinal)) return "map";
        if (Is(host, "translate.google.com", "deepl.com", "wordreference.com")) return "translate";
        if (Is(host, "mail.google.com", "outlook.live.com", "outlook.office.com")) return "mail";
        if (Is(host, "calendar.google.com")) return "calendar";
        if (Is(host, "amazon.fr", "amazon.com", "leboncoin.fr", "ebay.fr")) return "shop";
        if (Is(host, "claude.ai", "chatgpt.com", "perplexity.ai")) return "ai";
        if (QuicklinkUrl.HasPlaceholder(url)) return "search";
        return Default;
    }
}
