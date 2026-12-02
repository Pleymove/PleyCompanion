// Filters by kind of result in Alt + Espace (Mission 4, 2 December 2026).
//
// Tab and Maj + Tab move through the filters (Tout, Applications, Commandes, Fenêtres, Notes, Presse-papiers, Dessins,
// Conversations, Liens rapides, Extraits, Fichiers); typing a filter's word and a colon does the same for one search
// (« notes: budget », « fen: code », « dessins: fusée »). A filter shows only its sources' rows, up to
// LauncherProviderRegistry.MaxPerScope, without favourites or frequents.
//
// A filter names providers by id. A source that lists its rows only after its own keyword (the clipboard history after
// « pp », the windows after « fen ») gets that keyword in front of the text, so it keeps its own rules. A provider that
// is not registered (conversations before the history exists) is simply skipped.

namespace OpenClicky.Core.Launcher;

/// <summary>One source of a filter: a provider id, and the keyword it needs in front of the text, if any.</summary>
/// <param name="Keyword">Always typed in front of the text (« pp », « fen »).</param>
/// <param name="ListQuery">Sent instead of an empty text, for a source that lists its rows only after a word (« dessins »).</param>
public sealed record LauncherFilterSource(string ProviderId, string? Keyword = null, string? ListQuery = null)
{
    /// <summary>The query the provider receives for what was typed after the filter.</summary>
    public LauncherQuery QueryFor(string text)
    {
        var typed = text.Trim();
        if (typed.Length == 0 && ListQuery is { Length: > 0 } list) return new(list);
        return new(Keyword is { Length: > 0 } keyword ? $"{keyword} {typed}".TrimEnd() : typed);
    }
}

/// <param name="Label">Shown above the search field (« Notes »).</param>
/// <param name="Words">Typed before a colon to use the filter once (« notes: »); written without accents, lower case.</param>
public sealed record LauncherFilter(string Id, string Label, string Glyph, IReadOnlyList<string> Words, IReadOnlyList<LauncherFilterSource> Sources)
{
    /// <summary>Installed applications are shown (the launcher's own source).</summary>
    public bool IncludesApplications { get; init; }

    /// <summary>The launcher's own commands are shown (LocalToolRegistry).</summary>
    public bool IncludesCommands { get; init; }

    /// <summary>The launcher's files mode (« Rechercher des fichiers »).</summary>
    public bool IsFiles { get; init; }

    public bool IsAll => Id == LauncherFilters.AllId;

    /// <summary>The search field's grey hint while the filter is on.</summary>
    public string Hint => IsAll ? "Rechercher une application, une note, un fichier…" : $"Rechercher : {Label.ToLowerInvariant()}…";
}

public static class LauncherFilters
{
    public const string AllId = "all";

    public static LauncherFilter All { get; } = new(AllId, "Tout", "", ["tout", "all"], []);

    /// <summary>Every filter, in the order of Tab.</summary>
    public static IReadOnlyList<LauncherFilter> Ordered { get; } =
    [
        All,
        new("apps", "Applications", "", ["apps", "app", "applications", "application"], []) { IncludesApplications = true },
        new("commands", "Commandes", "", ["cmd", "commandes", "commande"],
            [new("system", "sys"), new("audio")]) { IncludesCommands = true },
        new("windows", "Fenêtres", "", ["fen", "fenetres", "fenetre", "win", "windows"], [new("windows", "fen")]),
        new("notes", "Notes", "", ["notes", "note"], [new("notes")]),
        new("clipboard", "Presse-papiers", "", ["pp", "clip", "presse-papiers", "clipboard"], [new(LauncherProviderIds.Clipboard, "pp")]),
        new("drawings", "Dessins", "", ["dessins", "dessin", "drawings"], [new("drawings", ListQuery: "dessins")]),
        new("conversations", "Conversations", "", ["conv", "conversations", "conversation"], [new("conversations", "conv")]),
        new("quicklinks", "Liens rapides", "", ["liens", "lien", "ql", "quicklinks"], [new("quicklinks")]),
        new("snippets", "Extraits", "", ["extraits", "extrait", "snippets"], [new("snippets")]),
        new("files", "Fichiers", "", ["fichiers", "fichier", "files"], []) { IsFiles = true },
    ];

    /// <summary>The filter with this id, or <see cref="All"/>.</summary>
    public static LauncherFilter Get(string id) => Ordered.FirstOrDefault(filter => filter.Id == id) ?? All;

    /// <summary>The next (or previous) filter after <paramref name="current"/>, wrapping around.</summary>
    public static LauncherFilter Next(LauncherFilter current, bool backwards = false, Func<LauncherFilter, bool>? available = null)
    {
        var index = Math.Max(0, Ordered.ToList().FindIndex(filter => filter.Id == current.Id));
        for (var step = 1; step <= Ordered.Count; step++)
        {
            var next = Ordered[((index + (backwards ? -step : step)) % Ordered.Count + Ordered.Count) % Ordered.Count];
            if (next.IsAll || available?.Invoke(next) != false) return next;
        }
        return All;
    }

    /// <summary>
    /// A filter typed in front of the search (« notes: budget » → Notes, « budget »), or null with the text unchanged.
    /// Only a known word right before the colon counts, so « 12:30 » or « https://… » are left alone.
    /// </summary>
    public static (LauncherFilter? Filter, string Text) Parse(string text)
    {
        var trimmed = text.TrimStart();
        var colon = trimmed.IndexOf(':');
        if (colon <= 0 || colon > 20) return (null, text);
        var word = LauncherSearch.Fold(trimmed[..colon]).ToLowerInvariant();
        if (word.Contains(' ')) return (null, text);
        var filter = Ordered.FirstOrDefault(candidate => !candidate.IsAll && candidate.Words.Contains(word));
        return filter is null ? (null, text) : (filter, trimmed[(colon + 1)..].Trim());
    }

    /// <summary>True when one of the filter's sources is there (a filter with no source of its own is always there).</summary>
    public static bool IsAvailable(LauncherFilter filter, Func<string, bool> hasProvider) =>
        filter.IsAll || filter.IncludesApplications || filter.IncludesCommands || filter.IsFiles ||
        filter.Sources.Any(source => hasProvider(source.ProviderId));
}
