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
//
// Contract v2 (night of 1 December 2026):
// - LauncherItem.Preview: text, a local picture and a few facts, shown in a pane beside the selected row.
// - ClaimsQuery: a provider may take the whole launcher for a keyword of its own (« pp … »): only its rows show, up to
//   MaxPerScope, without applications, commands or calculator.
// - IAsyncLauncherProvider (AsyncLauncherProviders.cs): slow sources (Windows Search) answer after a pause, off the UI thread.
// - LauncherProviderIds: a provider registered under "files" or "calculator" replaces the launcher's built-in one.
// - Find / FindAsync: the launcher finds a remembered row (favourite, frequent, alias, shortcut) again by its stable id,
//   even after a rename. Rows built from what was typed (« Nouvelle note « … » ») are IsPrivate: never remembered.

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

    /// <summary>
    /// Replaces what is typed in the launcher, for a <see cref="LauncherAction.KeepOpen"/> action that narrows the search
    /// (« Fenêtres de cette application » → « fen Code »). Set by the launcher; does nothing unless given (tests, tools).
    /// </summary>
    public Action<string> SetQuery { get; init; } = _ => { };

    /// <summary>
    /// Shows a short sentence in the launcher's status line after a <see cref="LauncherAction.KeepOpen"/> action whose
    /// result is only known once it ran (« Volume : 40 % »). Set by the launcher; does nothing unless given.
    /// </summary>
    public Action<string> Notify { get; init; } = _ => { };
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

    /// <summary>Ctrl + Y: a full preview (like Quick Look). Left to the search field (redo) on rows that have none.</summary>
    Preview,
}

/// <summary>Ids that replace one of the launcher's built-in sources when a provider registers under them.</summary>
public static class LauncherProviderIds
{
    /// <summary>Replaces the built-in file search, and is the only source of the « Rechercher des fichiers » mode.</summary>
    public const string Files = "files";

    /// <summary>Replaces the built-in calculator row (Core/Launcher/Calculator.cs).</summary>
    public const string Calculator = "calculator";

    public const string Clipboard = "clipboard";
}

/// <summary>One line of a preview's facts (« Taille » · « 2,4 Mo »).</summary>
public sealed record LauncherFact(string Label, string Value);

/// <summary>
/// What the pane beside the selected row shows. Everything is optional; give at least one of them.
/// The launcher draws it read-only: text is never run or rendered as markup, and a picture is a local file only.
/// </summary>
/// <param name="Text">Plain text, several lines allowed; the launcher shows the first few thousand characters.</param>
/// <param name="ImagePath">A local PNG, JPG, BMP or GIF file, decoded small; never a URL.</param>
public sealed record LauncherPreview(string? Text = null, string? ImagePath = null)
{
    public IReadOnlyList<LauncherFact> Facts { get; init; } = [];

    /// <summary>The heading of the pane; the row's title when null.</summary>
    public string? Title { get; init; }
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

    /// <summary>Shown in a pane beside the row while it is selected. Build it cheaply, or lazily from data already in memory.</summary>
    public LauncherPreview? Preview { get; init; }

    /// <summary>
    /// A preview read only when the row is selected (the start of a file): called on a worker thread after a short
    /// pause and cancelled when the selection moves. Used when <see cref="Preview"/> is null.
    /// </summary>
    public Func<CancellationToken, Task<LauncherPreview?>>? LoadPreview { get; init; }

    /// <summary>
    /// Never remembered by the launcher (frequents, favourites, aliases, shortcuts): clipboard contents, anything
    /// sensitive, and rows that only exist for what was typed (create « … », open the typed address), which could not
    /// be found again later. Its title then never reaches launcher.json.
    /// </summary>
    public bool IsPrivate { get; init; }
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

    /// <summary>
    /// True when the query is this provider's own keyword (« pp », « clip »): the launcher then shows only this
    /// provider's rows, up to <see cref="LauncherProviderRegistry.MaxPerScope"/>. Search still gets the whole query.
    /// </summary>
    bool ClaimsQuery(LauncherQuery query) => false;

    /// <summary>
    /// The row with this stable id as it is now (renamed, moved), or null when it no longer exists. Used for the
    /// launcher's favourites, frequents, aliases and shortcuts. Without it, the launcher searches the remembered title
    /// and keeps only a row with the same id and the same title.
    /// </summary>
    LauncherItem? Find(string id) => null;

    /// <summary>
    /// The launcher is opening (on the UI thread, before the first search): start reading what Search will need on a
    /// worker (the open windows), and return at once. Never block here.
    /// </summary>
    void Prepare() { }
}

/// <summary>The launcher's providers, asked in order. A failing provider is logged and skipped.</summary>
public sealed class LauncherProviderRegistry
{
    /// <summary>Rows kept per provider: a few when nothing is typed, more while searching.</summary>
    public const int MaxPerProviderEmpty = 4;
    public const int MaxPerProvider = 8;

    /// <summary>Rows kept when a provider has the launcher to itself (its keyword, or the files mode).</summary>
    public const int MaxPerScope = 50;

    private readonly List<ILauncherProvider> providers = [];
    private readonly List<IAsyncLauncherProvider> asyncProviders = [];

    public IReadOnlyList<ILauncherProvider> Providers => providers;

    /// <summary>The slow providers, in order; the launcher asks them after the others (AsyncLauncherProviders.cs).</summary>
    public IReadOnlyList<IAsyncLauncherProvider> AsyncProviders => asyncProviders;

    public void Register(ILauncherProvider provider)
    {
        EnsureNew(provider.Id);
        providers.Add(provider);
        providers.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    public void Register(IAsyncLauncherProvider provider)
    {
        EnsureNew(provider.Id);
        asyncProviders.Add(provider);
        asyncProviders.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    /// <summary>True when a provider, quick or slow, is registered under this id (see <see cref="LauncherProviderIds"/>).</summary>
    public bool Has(string id) => providers.Any(p => p.Id == id) || asyncProviders.Any(p => p.Id == id);

    /// <summary>The quick provider registered under this id, or null (LauncherFilters).</summary>
    public ILauncherProvider? Provider(string id) => providers.FirstOrDefault(p => p.Id == id);

    /// <summary>The slow provider registered under this id, or null (LauncherFilters).</summary>
    public IAsyncLauncherProvider? AsyncProvider(string id) => asyncProviders.FirstOrDefault(p => p.Id == id);

    /// <summary>Tells every quick provider that the launcher is opening (<see cref="ILauncherProvider.Prepare"/>); failures are logged.</summary>
    public void Prepare(Action<string>? log = null)
    {
        foreach (var provider in providers)
        {
            try { provider.Prepare(); }
            catch (Exception error) { log?.Invoke($"launcher provider {provider.Id} failed to prepare: {error.GetType().Name}: {error.Message}"); }
        }
    }

    /// <summary>The first quick provider that claims this query as its own keyword, or null.</summary>
    public ILauncherProvider? Claimant(LauncherQuery query, Action<string>? log = null)
    {
        foreach (var provider in providers)
        {
            try { if (provider.ClaimsQuery(query)) return provider; }
            catch (Exception error) { log?.Invoke($"launcher provider {provider.Id} failed to claim: {error.GetType().Name}: {error.Message}"); }
        }
        return null;
    }

    /// <summary>One provider's rows when it has the launcher to itself, best first, up to <see cref="MaxPerScope"/>.</summary>
    public static IReadOnlyList<LauncherItem> SearchScoped(ILauncherProvider provider, LauncherQuery query, Action<string>? log = null)
    {
        try
        {
            return provider.Search(query).Where(item => item.Score > 0).OrderByDescending(item => item.Score).Take(MaxPerScope).ToList();
        }
        catch (Exception error)
        {
            log?.Invoke($"launcher provider {provider.Id} failed: {error.GetType().Name}: {error.Message}");
            return [];
        }
    }

    /// <summary>
    /// A remembered row found again: first through <see cref="ILauncherProvider.Find"/> of the provider named by the id's
    /// prefix ("notes:…" → notes), then by searching the remembered title and keeping a row with the same id and the same
    /// title. A private row, or a row with another id, is never returned. Null when it cannot be found now.
    /// </summary>
    public LauncherItem? Recall(string id, string title, Action<string>? log = null)
    {
        var prefix = id.Split(':', 2)[0];
        var named = providers.Where(provider => provider.Id == prefix).ToList();
        var asked = named.Count > 0 ? named : providers;
        foreach (var provider in asked)
        {
            try
            {
                if (provider.Find(id) is { } found) return found.Id == id && !found.IsPrivate ? found : null;
            }
            catch (Exception error) { log?.Invoke($"launcher provider {provider.Id} failed to find a row: {error.GetType().Name}: {error.Message}"); }
        }
        return RecallByTitle(asked, id, title, log);
    }

    private static LauncherItem? RecallByTitle(IEnumerable<ILauncherProvider> asked, string id, string title, Action<string>? log)
    {
        if (title.Trim().Length == 0) return null;
        var query = new LauncherQuery(title);
        foreach (var provider in asked)
        {
            try
            {
                if (provider.Search(query).FirstOrDefault(item => item.Id == id) is { } item)
                    return !item.IsPrivate && item.Title == title ? item : null;
            }
            catch (Exception error) { log?.Invoke($"launcher provider {provider.Id} failed: {error.GetType().Name}: {error.Message}"); }
        }
        return null;
    }

    private void EnsureNew(string id)
    {
        if (Has(id)) throw new InvalidOperationException($"A launcher provider named {id} is already registered.");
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
