// The launcher's shared contract for result providers (Pley Notes, Quicklinks, Snippets, and later modules).
//
// A module never edits LauncherWindow: it implements ILauncherProvider in its own folder, and AppComposition
// registers it once. The launcher asks every provider on each keystroke (on the UI thread), merges the items
// by category, and runs the chosen action after it has hidden itself and given the focus back to the window
// that was active before Alt + Espace (LauncherInvocation.TargetWindow).
//
// Rules for providers:
// - Search is synchronous and in memory: no disk, network or process call, at most a few milliseconds.
//   Load and cache your data elsewhere (at startup or when it changes).
// - Score on LauncherSearch.Score's scale (0 = hidden, 100 = exact match). An empty query is allowed:
//   return favourites or recent items with a low score (1 to 10), or nothing.
// - Titles, subtitles and hints are in French. Glyph is a Segoe Fluent Icons code point ("").
// - Run must never start an arbitrary process or command from user data. Text is inserted only into
//   LauncherInvocation.TargetWindow, and only if it is still the foreground window.

namespace OpenClicky.Core.Launcher;

/// <summary>What the person typed, already split for keyword-style commands ("g météo paris").</summary>
public sealed record LauncherQuery(string Text)
{
    /// <summary>The trimmed text.</summary>
    public string Trimmed { get; } = Text.Trim();

    /// <summary>The first word, or the whole text when there is no space ("g" in "g météo paris").</summary>
    public string Keyword => Trimmed.Split(' ', 2)[0];

    /// <summary>Everything after the first word, trimmed ("météo paris"), or "" when there is none.</summary>
    public string Argument => Trimmed.Split(' ', 2) is { Length: 2 } parts ? parts[1].Trim() : "";

    public bool IsEmpty => Trimmed.Length == 0;
}

/// <summary>Where an action runs from: the window that was in front before the launcher opened.</summary>
public sealed record LauncherInvocation(nint TargetWindow, LauncherQuery Query);

/// <summary>One thing the launcher can do with an item.</summary>
/// <param name="Hint">Shown at the bottom of the launcher, after the key ("Ouvrir", "Coller", "Copier").</param>
/// <param name="KeepOpen">True keeps the launcher open and focused (for actions that change the query).</param>
public sealed record LauncherAction(string Hint, Action<LauncherInvocation> Run, bool KeepOpen = false);

/// <summary>One row in the launcher.</summary>
/// <param name="Id">Stable and unique across providers, prefixed by the provider ("notes:3f2a…").</param>
/// <param name="Category">The heading the row appears under ("Notes", "Liens rapides", "Extraits").</param>
/// <param name="Primary">Enter, or a double click.</param>
/// <param name="Secondary">Ctrl + Enter, when there is one.</param>
public sealed record LauncherItem(
    string Id,
    string Title,
    string Subtitle,
    string Glyph,
    string Category,
    int Score,
    LauncherAction Primary,
    LauncherAction? Secondary = null)
{
    /// <summary>Optional picture shown instead of the glyph: a local file path (an .ico, .png or .exe), never a URL.</summary>
    public string? IconPath { get; init; }
}

/// <summary>A source of launcher rows, registered once in AppComposition.</summary>
public interface ILauncherProvider
{
    /// <summary>Short and unique ("notes", "quicklinks", "snippets").</summary>
    string Id { get; }

    /// <summary>Where the provider's rows appear among the categories: lower comes first.</summary>
    int Order { get; }

    /// <summary>Synchronous and in memory; see the rules at the top of this file.</summary>
    IEnumerable<LauncherItem> Search(LauncherQuery query);
}

/// <summary>The launcher's providers, asked in order. A failing provider is logged and skipped.</summary>
public sealed class LauncherProviderRegistry
{
    /// <summary>Rows kept per provider: a few when nothing is typed, more while searching.</summary>
    public const int MaxPerProviderEmpty = 4;
    public const int MaxPerProvider = 8;

    private readonly List<ILauncherProvider> providers = [];

    public IReadOnlyList<ILauncherProvider> Providers => providers;

    public void Register(ILauncherProvider provider)
    {
        if (providers.Any(p => p.Id == provider.Id))
            throw new InvalidOperationException($"A launcher provider named {provider.Id} is already registered.");
        providers.Add(provider);
        providers.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    /// <summary>Every provider's best rows, grouped by provider order, best score first within a provider.</summary>
    public IReadOnlyList<LauncherItem> Search(LauncherQuery query, Action<string>? log = null)
    {
        var limit = query.IsEmpty ? MaxPerProviderEmpty : MaxPerProvider;
        var rows = new List<LauncherItem>();
        foreach (var provider in providers)
        {
            try
            {
                rows.AddRange(provider.Search(query)
                    .Where(item => item.Score > 0)
                    .OrderByDescending(item => item.Score)
                    .Take(limit));
            }
            catch (Exception error)
            {
                log?.Invoke($"launcher provider {provider.Id} failed: {error.GetType().Name}: {error.Message}");
            }
        }
        return rows;
    }
}
