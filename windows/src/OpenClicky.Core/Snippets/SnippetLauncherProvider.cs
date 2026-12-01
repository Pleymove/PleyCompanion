//
//  SnippetLauncherProvider.cs
//  PleyCompanion (Extraits de texte)
//
//  The snippets in Alt + Espace (Launcher/LauncherProviders.cs). Enter inserts the snippet into the
//  window that was in front before the launcher opened (only if it is still in front with a text box,
//  see SnippetDelivery), Ctrl + Enter copies it. Typing "extrait …" (or "snippet …") lists snippets
//  only. Two commands open the management window. Search runs on an index rebuilt only when the
//  snippets change, so a keystroke costs a few comparisons per snippet.
//

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Snippets;

public sealed class SnippetLauncherProvider : ILauncherProvider
{
    public const string ProviderId = "snippets";
    public const string CategoryName = "Extraits";
    public const string SnippetGlyph = "";   // Paste
    public const string FavoriteGlyph = "";  // FavoriteStarFill
    public const string ManageGlyph = "";    // Edit
    public const string NewGlyph = "";       // Add

    /// <summary>"extrait facture" or "snippet facture": snippets only, searching "facture".</summary>
    public static readonly IReadOnlySet<string> ScopeKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "extrait", "extraits", "snippet", "snippets",
    };

    private readonly SnippetStore store;
    private readonly SnippetDelivery delivery;
    private readonly Action<Guid?> openManager;
    private readonly Action createNew;
    private readonly object indexLock = new();
    private IReadOnlyList<SnippetSearchEntry>? index;

    /// <param name="openManager">Opens the management window, on a snippet when an id is given.</param>
    /// <param name="createNew">Opens the management window on a new, empty snippet.</param>
    public SnippetLauncherProvider(SnippetStore store, SnippetDelivery delivery, Action<Guid?> openManager, Action createNew)
    {
        this.store = store;
        this.delivery = delivery;
        this.openManager = openManager;
        this.createNew = createNew;
        store.Changed += () => { lock (indexLock) index = null; };
    }

    public string Id => ProviderId;

    public int Order => 40;

    /// <summary>Raised after each insert or copy, with the French sentence to show (on the thread that ran the action).</summary>
    public event Action<SnippetDeliveryResult>? Delivered;

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        var text = query.Trimmed;
        var scoped = ScopeKeywords.Contains(query.Keyword);
        if (scoped) text = query.Argument;

        var items = new List<LauncherItem>();
        foreach (var match in SnippetSearch.Search(Index(), text))
        {
            // Scoped: every snippet shows, best first, even with nothing typed after the keyword.
            var score = scoped ? Math.Max(match.Score, 50) : match.Score;
            items.Add(Item(match.Snippet, score));
        }
        if (scoped && text.Length == 0)
        {
            foreach (var snippet in store.All.Where(snippet => items.All(item => item.Id != ItemId(snippet))))
                items.Add(Item(snippet, 40));
        }
        items.AddRange(Commands(query, scoped));
        return items;
    }

    /// <summary>A snippet by its launcher id (« snippets:… »), even renamed; the commands are found by their title.</summary>
    public LauncherItem? Find(string id)
    {
        var prefix = ProviderId + ":";
        if (!id.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(id[prefix.Length..], "N", out var snippetId)) return null;
        return store.All.FirstOrDefault(snippet => snippet.Id == snippetId) is { } found ? Item(found, 100) : null;
    }

    private IReadOnlyList<SnippetSearchEntry> Index()
    {
        lock (indexLock) return index ??= SnippetSearch.Index(store.All);
    }

    private static string ItemId(Snippet snippet) => $"{ProviderId}:{snippet.Id:N}";

    private LauncherItem Item(Snippet snippet, int score)
    {
        var details = new List<string>();
        if (snippet.Abbreviation is { } abbreviation) details.Add($"« {abbreviation} »");
        if (snippet.Category is { } category) details.Add(category);
        details.Add(snippet.Preview(70));
        var id = snippet.Id;
        var title = snippet.Title;
        // Ctrl + K (Launcher/LauncherActions.cs): Enter inserts, Ctrl + Enter copies, then edit, star, delete.
        LauncherAction[] actions =
        [
            new LauncherAction("Modifier", _ => openManager(id)) { Shortcut = LauncherShortcut.Edit },
            snippet.IsFavorite
                ? new LauncherAction("Retirer des favoris", _ => store.SetFavorite(id, false), KeepOpen: true)
                    { Shortcut = LauncherShortcut.Favorite, Glyph = "\uE8D9", Done = $"« {title} » retiré des favoris." }
                : new LauncherAction("Ajouter aux favoris", _ => store.SetFavorite(id, true), KeepOpen: true)
                    { Shortcut = LauncherShortcut.Favorite, Glyph = FavoriteGlyph, Done = $"« {title} » ajouté aux favoris." },
            new LauncherAction("Supprimer l’extrait", _ => store.Delete(id), KeepOpen: true)
            {
                Shortcut = LauncherShortcut.Delete,
                IsDestructive = true,
                Confirm = new LauncherConfirmation($"Supprimer l’extrait « {title} » ?",
                    snippet.Abbreviation is { } typed ? $"Cette action est définitive. L’abréviation « {typed} » ne sera plus remplacée." : "Cette action est définitive."),
                Done = $"Extrait « {title} » supprimé.",
            },
        ];
        return new LauncherItem(
            ItemId(snippet), snippet.Title, string.Join(" · ", details),
            snippet.IsFavorite ? FavoriteGlyph : SnippetGlyph, CategoryName, score,
            new LauncherAction("Insérer", invocation => Deliver(id, invocation.TargetWindow, SnippetDeliveryMode.Insert)),
            new LauncherAction("Copier", invocation => Deliver(id, invocation.TargetWindow, SnippetDeliveryMode.Copy)))
        {
            // A read-only store (a newer format, an unreadable file) cannot be changed from the launcher either.
            Actions = store.IsReadOnly ? [actions[0]] : actions,
        };
    }

    private IEnumerable<LauncherItem> Commands(LauncherQuery query, bool scoped)
    {
        var text = SnippetRules.Fold(query.Trimmed);
        // Only clear matches of three letters or more (prefix, word or one typo): a stray letter must not bring them up.
        int Best(params string[] names) =>
            text.Length >= 3 && names.Max(name => LauncherSearch.Score(SnippetRules.Fold(name), text)) is var score && score >= 60 ? score : 0;
        var manage = scoped ? 45 : Best("Gérer les extraits", "Extraits", "Snippets");
        var create = scoped ? 44 : Best("Nouvel extrait", "Créer un extrait", "Nouveau snippet");
        // Not on the empty home list: the commands appear once something is typed.
        if (query.IsEmpty) yield break;
        if (manage > 0)
            yield return new LauncherItem($"{ProviderId}:manage", "Gérer les extraits", "Commande · Créer, modifier, importer, exporter",
                ManageGlyph, CategoryName, manage, new LauncherAction("Ouvrir", _ => openManager(null)));
        if (create > 0)
            yield return new LauncherItem($"{ProviderId}:new", "Nouvel extrait", "Commande · Enregistrer un texte réutilisable",
                NewGlyph, CategoryName, create, new LauncherAction("Créer", _ => createNew()));
    }

    private async void Deliver(Guid id, nint targetWindow, SnippetDeliveryMode mode)
    {
        // async void: the launcher's action is synchronous; every failure is caught inside DeliverAsync.
        if (store.Get(id) is not { } snippet) return;
        try
        {
            var result = await delivery.DeliverAsync(snippet, targetWindow, mode);
            Delivered?.Invoke(result);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"snippets: launcher action failed ({error.GetType().Name})");
        }
    }
}
