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
//
// Actions (Ctrl + K, LauncherActions.cs): Primary runs on Enter and Secondary on Ctrl + Enter, as before. Anything
// else the person can do with a row (edit, copy, favourite, pin, delete) goes in LauncherItem.Actions, each with one
// of the launcher's fixed shortcuts (LauncherShortcut). The launcher builds the Ctrl + K menu, shows the shortcuts and
// asks before every destructive action: a module never draws its own menu or binds its own keys.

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
public sealed record LauncherInvocation(nint TargetWindow, LauncherQuery Query)
{
    /// <summary>Puts text on the clipboard. Set by the launcher; does nothing unless given (tests, tools).</summary>
    public Action<string> CopyText { get; init; } = _ => { };
}

/// <summary>
/// The few keys the launcher gives to item actions. The launcher owns the list, so two modules can never bind
/// the same keys to different things, and none of them is a text-editing key of the search field.
/// </summary>
public enum LauncherShortcut
{
    /// <summary>Only in the Ctrl + K menu.</summary>
    None = 0,

    /// <summary>Entrée: the item's <see cref="LauncherItem.Primary"/>.</summary>
    Primary,

    /// <summary>Ctrl + Entrée: the item's <see cref="LauncherItem.Secondary"/> (usually « Copier »).</summary>
    Secondary,

    /// <summary>Ctrl + E: edit the item (or open it where it is edited).</summary>
    Edit,

    /// <summary>Ctrl + Maj + C: a second copy (an address, a path) when Ctrl + Entrée already does something else.</summary>
    CopyMore,

    /// <summary>Ctrl + D: add to or remove from the favourites.</summary>
    Favorite,

    /// <summary>Ctrl + P: keep above other windows, or stop (like Ctrl + P in a note).</summary>
    Pin,

    /// <summary>Ctrl + Maj + Suppr: delete. Always asked first, never while text is selected in the search field.</summary>
    Delete,
}

/// <summary>The question the launcher asks before a destructive action.</summary>
/// <param name="Question">« Supprimer le lien rapide « Météo » ? »</param>
/// <param name="Detail">What happens next, in one sentence (« Cette action est définitive. »).</param>
/// <param name="Accept">The confirming button (« Supprimer »).</param>
public sealed record LauncherConfirmation(string Question, string Detail = "", string Accept = "Supprimer");

/// <summary>One thing the launcher can do with an item.</summary>
/// <param name="Hint">Its name: shown at the bottom of the launcher after the key, and in the Ctrl + K menu ("Ouvrir", "Copier").</param>
/// <param name="KeepOpen">True keeps the launcher open and focused (for actions that change the query or the item).</param>
public sealed record LauncherAction(string Hint, Action<LauncherInvocation> Run, bool KeepOpen = false)
{
    /// <summary>Segoe Fluent Icons code point shown in the Ctrl + K menu; a default is chosen from the shortcut when null.</summary>
    public string? Glyph { get; init; }

    /// <summary>The key that runs it without opening the menu. Ignored on Primary and Secondary, which keep Enter and Ctrl + Enter.</summary>
    public LauncherShortcut Shortcut { get; init; }

    /// <summary>Deletes or loses something: shown last and in the danger colour, and always confirmed first.</summary>
    public bool IsDestructive { get; init; }

    /// <summary>The question asked first. A destructive action without one gets « Supprimer « titre » ? ».</summary>
    public LauncherConfirmation? Confirm { get; init; }

    /// <summary>Shown in the launcher's status line after a <see cref="KeepOpen"/> action (« Ajouté aux favoris. »).</summary>
    public string? Done { get; init; }
}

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

    /// <summary>Everything else the person can do with this row, in the Ctrl + K menu after Primary and Secondary.</summary>
    public IReadOnlyList<LauncherAction> Actions { get; init; } = [];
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
