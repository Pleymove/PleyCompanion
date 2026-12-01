//
//  ClipLauncherProvider.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  The history in Alt + Espace (Launcher/LauncherProviders.cs). What was copied never shows in the
//  ordinary search, where anyone behind the screen would see it appear while an app is typed: it
//  shows only after a keyword, « pp », « presse-papiers » or « clip » (« pp facture » searches
//  "facture"). The ordinary search offers two commands: open the history window, and clear it.
//
//  Enter pastes into the window that was in front (ClipDelivery), Ctrl + Entrée copies, Ctrl + P pins,
//  Ctrl + E opens the copy in the history window, Ctrl + Maj + Suppr removes it (asked first).
//  Search runs on an index rebuilt only when the history changes.
//

using System.Globalization;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Snippets;

namespace OpenClicky.Core.ClipHistory;

public sealed class ClipLauncherProvider : ILauncherProvider
{
    public const string ProviderId = LauncherProviderIds.Clipboard;
    public const string CategoryName = "Presse-papiers";
    public const string HistoryGlyph = "";  // ClipboardList
    public const string ClearGlyph = "";    // Delete

    /// <summary>The keywords that list the history: « pp facture » searches "facture" in the copies.</summary>
    public static readonly IReadOnlySet<string> ScopeKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "pp", "presse-papiers", "presse-papier", "pressepapiers", "clip", "clips", "clipboard",
    };

    /// <summary>Rows when the keyword is typed alone or with a search.</summary>
    public const int MaxRows = 50;

    private readonly ClipHistoryStore store;
    private readonly ClipDelivery delivery;
    private readonly Action<Guid?> openWindow;
    private readonly Func<DateTimeOffset> now;
    private readonly object indexLock = new();
    private IReadOnlyList<ClipSearch.Entry>? index;

    /// <param name="openWindow">Opens the history window, on a copy when an id is given (any thread).</param>
    public ClipLauncherProvider(ClipHistoryStore store, ClipDelivery delivery, Action<Guid?> openWindow, Func<DateTimeOffset>? now = null)
    {
        this.store = store;
        this.delivery = delivery;
        this.openWindow = openWindow;
        this.now = now ?? (() => DateTimeOffset.Now);
        store.Changed += () => { lock (indexLock) index = null; };
    }

    public string Id => ProviderId;

    public int Order => 50;

    /// <summary>Raised after each paste or copy, with the French sentence to show.</summary>
    public event Action<ClipDeliveryResult>? Delivered;

    /// <summary>True when the query starts with one of <see cref="ScopeKeywords"/>: only the history answers it.</summary>
    public static bool IsScoped(LauncherQuery query) => ScopeKeywords.Contains(query.Keyword);

    /// <summary>Launcher contract v2: « pp … » gives the launcher to the history alone (up to MaxPerScope rows).</summary>
    public bool ClaimsQuery(LauncherQuery query) => IsScoped(query);

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        if (IsScoped(query)) return Scoped(query.Argument);
        return Commands(query);
    }

    private List<LauncherItem> Scoped(string text)
    {
        var rows = new List<LauncherItem>();
        // Pinned first, then newest first; the registry's sort by score is stable, so equal scores keep this order.
        foreach (var (item, score) in ClipSearch.Search(Index(), text, MaxRows))
            rows.Add(Row(item, score));
        if (rows.Count == 0)
        {
            rows.Add(new LauncherItem($"{ProviderId}:empty",
                store.Count == 0 ? "L’historique est vide" : "Aucune copie ne correspond",
                store.Count == 0 ? "Copiez du texte, une image ou des fichiers : ils apparaîtront ici." : "Essayez un autre mot.",
                HistoryGlyph, CategoryName, 30, new LauncherAction("Ouvrir l’historique", _ => openWindow(null))));
        }
        return rows;
    }

    private IReadOnlyList<ClipSearch.Entry> Index()
    {
        lock (indexLock) return index ??= ClipSearch.Index(store.Items);
    }

    private LauncherItem Row(ClipItem item, int score)
    {
        var id = item.Id;
        var details = new List<string> { item.KindLabel };
        if (item.SourceName is { Length: > 0 } source) details.Add(source);
        details.Add(When(item.CopiedAt, now()));
        if (item.Pinned) details.Add("épinglé");
        LauncherAction[] actions =
        [
            item.Pinned
                ? new LauncherAction("Désépingler", _ => store.SetPinned(id, false), KeepOpen: true)
                    { Shortcut = LauncherShortcut.Pin, Glyph = "", Done = "Copie désépinglée." }
                : new LauncherAction("Épingler", _ => store.SetPinned(id, true), KeepOpen: true)
                    { Shortcut = LauncherShortcut.Pin, Glyph = "", Done = "Copie épinglée : elle restera dans l’historique." },
            new LauncherAction("Aperçu complet", _ => openWindow(id)) { Shortcut = LauncherShortcut.Preview, Glyph = "" },
            new LauncherAction("Supprimer de l’historique", _ => store.Delete(id), KeepOpen: true)
            {
                Shortcut = LauncherShortcut.Delete,
                IsDestructive = true,
                Confirm = new LauncherConfirmation($"Supprimer « {ClipItem.FirstLine(item.Title, 50)} » de l’historique ?",
                    "La copie est effacée de ce PC. Le presse-papiers actuel n’est pas modifié."),
                Done = "Copie supprimée de l’historique.",
            },
        ];
        return new LauncherItem($"{ProviderId}:{id:N}", item.Title, string.Join(" · ", details), item.Glyph, CategoryName, score,
            new LauncherAction("Coller", invocation => Deliver(id, invocation.TargetWindow, ClipDeliveryMode.Paste)),
            new LauncherAction("Copier", invocation => Deliver(id, invocation.TargetWindow, ClipDeliveryMode.Copy)))
        {
            Actions = store.IsReadOnly ? [actions[1]] : actions,
            // Never remembered by the launcher (frequents, favourites, aliases): a copy's text never reaches launcher.json.
            IsPrivate = true,
            Preview = item.Kind == ClipKind.Image ? null : Preview(item, details),
            LoadPreview = item.Kind == ClipKind.Image ? cancellation => Task.Run(() => ImagePreview(item, details), cancellation) : null,
        };
    }

    private static LauncherPreview Preview(ClipItem item, IReadOnlyList<string> details) =>
        new(Text: item.PreviewText()) { Title = item.Kind == ClipKind.Files ? item.Title : null, Facts = Facts(item, details) };

    /// <summary>Worker thread: the thumbnail is a file, so its presence is checked off the UI thread.</summary>
    private LauncherPreview? ImagePreview(ClipItem item, IReadOnlyList<string> details) =>
        new(Text: store.Storage.ThumbnailPath(item.Id) is null ? "Aperçu indisponible." : null, ImagePath: store.Storage.ThumbnailPath(item.Id))
        {
            Facts = Facts(item, details),
        };

    private static IReadOnlyList<LauncherFact> Facts(ClipItem item, IReadOnlyList<string> details)
    {
        var facts = new List<LauncherFact> { new("Type", item.KindLabel) };
        if (item.SourceName is { Length: > 0 } source) facts.Add(new("Copié depuis", source));
        facts.Add(new("Copié", details[^1] == "épinglé" ? details[^2] : details[^1]));
        if (item.CopyCount > 1) facts.Add(new("Copié", $"{item.CopyCount} fois"));
        if (item.Pinned) facts.Add(new("Épinglé", "Oui, gardé sans limite"));
        return facts;
    }

    private IEnumerable<LauncherItem> Commands(LauncherQuery query)
    {
        if (query.IsEmpty) yield break;
        var text = SnippetRules.Fold(query.Trimmed);
        int Best(params string[] names) =>
            text.Length >= 3 && names.Max(name => LauncherSearch.Score(SnippetRules.Fold(name), text)) is var score && score >= 60 ? score : 0;
        var open = Best("Historique du presse-papiers", "Presse-papiers", "Clipboard", "Copies récentes");
        if (open > 0)
            yield return new LauncherItem($"{ProviderId}:open", "Historique du presse-papiers",
                "Commande · Tapez « pp » puis un mot pour chercher dans vos copies", HistoryGlyph, CategoryName, open,
                new LauncherAction("Ouvrir", _ => openWindow(null)));
        var clear = Best("Effacer l’historique du presse-papiers", "Vider le presse-papiers", "Effacer le presse-papiers");
        if (clear > 0 && !store.IsReadOnly)
            yield return new LauncherItem($"{ProviderId}:clear", "Effacer l’historique du presse-papiers",
                "Commande · Supprime toutes les copies gardées, épinglées comprises", ClearGlyph, CategoryName, clear,
                new LauncherAction("Tout effacer", _ => store.Clear(), KeepOpen: true)
                {
                    IsDestructive = true,
                    Confirm = new LauncherConfirmation("Effacer tout l’historique du presse-papiers ?",
                        "Toutes les copies gardées sur ce PC sont supprimées, épinglées comprises. Cette action est définitive.", "Tout effacer"),
                    Done = "Historique du presse-papiers effacé.",
                });
    }

    /// <summary>« à l’instant », « il y a 5 min », « il y a 2 h », « hier », « 3 déc. ».</summary>
    public static string When(DateTimeOffset at, DateTimeOffset now)
    {
        var elapsed = now - at;
        if (elapsed < TimeSpan.FromMinutes(1)) return "à l’instant";
        if (elapsed < TimeSpan.FromHours(1)) return $"il y a {(int)elapsed.TotalMinutes} min";
        if (elapsed < TimeSpan.FromHours(24) && at.ToLocalTime().Date == now.ToLocalTime().Date) return $"il y a {(int)elapsed.TotalHours} h";
        if (at.ToLocalTime().Date == now.ToLocalTime().Date.AddDays(-1)) return "hier";
        var format = at.Year == now.Year ? "d MMM" : "d MMM yyyy";
        return at.ToLocalTime().ToString(format, ClipItem.French);
    }

    private async void Deliver(Guid id, nint targetWindow, ClipDeliveryMode mode)
    {
        // async void: the launcher's action is synchronous; every failure is caught here or in DeliverAsync.
        if (store.Get(id) is not { } item) return;
        try
        {
            var result = await delivery.DeliverAsync(item, targetWindow, mode);
            Delivered?.Invoke(result);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"clipboard history: launcher action failed ({error.GetType().Name})");
        }
    }
}

/// <summary>The history's search, shared by the launcher and the history window.</summary>
public static class ClipSearch
{
    /// <summary>One copy with its folded title and words (accents and case removed), built once per change.</summary>
    public sealed record Entry(ClipItem Item, string Title, string Words);

    /// <summary>Pinned first, then newest first.</summary>
    public static IReadOnlyList<Entry> Index(IEnumerable<ClipItem> items) => items
        .OrderByDescending(item => item.Pinned)
        .ThenByDescending(item => item.CopiedAt)
        .Select(item => new Entry(item, SnippetRules.Fold(item.Title), Collapse(SnippetRules.Fold(item.SearchText))))
        .ToArray();

    /// <summary>The matching copies in index order with their score (90 for all when nothing is typed).</summary>
    public static IEnumerable<(ClipItem Item, int Score)> Search(IReadOnlyList<Entry> index, string text, int max = int.MaxValue)
    {
        var term = Collapse(SnippetRules.Fold(text.Trim()));
        var count = 0;
        foreach (var entry in index)
        {
            if (count >= max) yield break;
            var score = term.Length == 0 ? 90 : Match(entry.Title, entry.Words, term);
            if (score <= 0) continue;
            count++;
            yield return (entry.Item, score);
        }
    }

    /// <summary>Word starts and contained text only: a scattered-letters match would find any query in a long copy.</summary>
    public static int Match(string title, string words, string term)
    {
        if (title == term) return 100;
        if (title.StartsWith(term, StringComparison.Ordinal)) return 85;
        if (words.StartsWith(term, StringComparison.Ordinal) || words.Contains(" " + term, StringComparison.Ordinal)) return 75;
        if (words.Contains(term, StringComparison.Ordinal)) return 65;
        // Several words typed: all present.
        var parts = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 && parts.All(part => words.Contains(part, StringComparison.Ordinal)) ? 55 : 0;
    }

    private static string Collapse(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
