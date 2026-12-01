// Quicklinks in the launcher (Alt + Espace), through the shared ILauncherProvider contract
// (Launcher/LauncherProviders.cs). Rows: the matching links, "open this address" and "save it as a
// quicklink" when a web address is typed, and the two commands that open the manager window.
// Opening goes through IDesktopActionExecutor.OpenUrl, which itself refuses anything but http(s):
// a quicklink can never start a program or a command.

using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Quicklinks;

/// <summary>The manager window, implemented in OpenClicky.Windows/Quicklinks. Called on the UI thread.</summary>
public interface IQuicklinkEditor
{
    /// <summary>The list of every link (create, edit, delete, star).</summary>
    void ShowManager();

    /// <summary>A new link, its address (and name) filled in when given.</summary>
    void ShowNew(string? url = null, string? name = null);

    void ShowEdit(string id);
}

/// <summary>A quicklink could not be opened; the message is in French, for the launcher's status line.</summary>
public sealed class QuicklinkOpenException(string message) : Exception(message);

public sealed class QuicklinksLauncherProvider : ILauncherProvider
{
    public const string ProviderId = "quicklinks";
    public const string Category = "Liens rapides";

    private const string NewGlyph = "";
    private const string ManageGlyph = "";
    private const string OpenAddressGlyph = "";

    private readonly QuicklinkStore store;
    private readonly IDesktopActionExecutor desktop;
    private readonly IQuicklinkEditor? editor;

    public QuicklinksLauncherProvider(QuicklinkStore store, IDesktopActionExecutor desktop, IQuicklinkEditor? editor = null)
    {
        this.store = store;
        this.desktop = desktop;
        this.editor = editor;
    }

    public string Id => ProviderId;

    public int Order => 30;

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        var links = store.Links;
        foreach (var match in QuicklinkSearch.Find(links, query.Trimmed))
            yield return Row(match);
        if (query.IsEmpty) yield break;

        if (QuicklinkUrl.LooksLikeAddress(query.Trimmed) && QuicklinkUrl.Check(query.Trimmed).Template is { } address)
        {
            var host = QuicklinkUrl.DisplayHost(address);
            // Built from the typed address: never remembered by the launcher (IsPrivate).
            yield return new LauncherItem($"{ProviderId}:open-address", $"Ouvrir {host}", address, OpenAddressGlyph, Category, 95,
                new LauncherAction("Ouvrir", _ => OpenAddress(address))) { IsPrivate = true };
            if (editor is not null && !links.Any(link => SameAddress(link.Url, address)))
                yield return new LauncherItem($"{ProviderId}:save-address", "Enregistrer comme lien rapide", address, NewGlyph, Category, 90,
                    new LauncherAction("Créer", _ => editor.ShowNew(address, host))) { IsPrivate = true };
        }

        if (editor is null) yield break;
        var create = CommandScore(query.Trimmed, "Créer un lien rapide", "Nouveau lien rapide", "Ajouter un lien", "Quicklink");
        if (create > 0)
            yield return new LauncherItem($"{ProviderId}:new", "Créer un lien rapide", "Commande · Liens rapides", NewGlyph, Category, create,
                new LauncherAction("Créer", _ => editor.ShowNew()));
        var manage = CommandScore(query.Trimmed, "Gérer les liens rapides", "Liens rapides", "Modifier les liens", "Quicklinks");
        if (manage > 0)
            yield return new LauncherItem($"{ProviderId}:manage", "Gérer les liens rapides", "Commande · Créer, modifier, supprimer", ManageGlyph, Category, manage,
                new LauncherAction("Ouvrir", _ => editor.ShowManager()));
    }

    /// <summary>A saved link by its launcher id (« quicklinks:… »), even renamed; the commands are found by their title.</summary>
    public LauncherItem? Find(string id)
    {
        var prefix = ProviderId + ":";
        if (!id.StartsWith(prefix, StringComparison.Ordinal)) return null;
        return store.Find(id[prefix.Length..]) is { } link ? Row(new QuicklinkMatch(link, "", 100)) : null;
    }

    /// <summary>Opens a link with its search text. Throws <see cref="QuicklinkOpenException"/> when it cannot.</summary>
    public void Open(Quicklink link, string? argument)
    {
        var uri = QuicklinkUrl.Resolve(link.Url, argument)
            ?? throw new QuicklinkOpenException($"L’adresse de « {link.Name} » n’est pas autorisée. Modifiez le lien rapide.");
        if (!desktop.OpenUrl(uri)) throw new QuicklinkOpenException("Le navigateur par défaut n’a pas pu s’ouvrir.");
        store.RecordOpened(link.Id);
    }

    private LauncherItem Row(QuicklinkMatch match)
    {
        var link = match.Link;
        var host = link.Host;
        string title = link.Name, subtitle;
        if (match.Argument.Length > 0)
        {
            title = $"{link.Name} : {match.Argument}";
            subtitle = $"Rechercher « {match.Argument} » sur {host}";
        }
        else if (link.TakesQuery && link.Keywords.Count > 0)
            subtitle = $"Lien rapide · {host} · Tapez « {link.Keywords[0]} » suivi de votre recherche";
        else
            subtitle = $"Lien rapide · {host}";
        if (link.Favorite) subtitle = "★ " + subtitle;
        var id = link.Id;
        var argument = match.Argument;
        // Ctrl + K (Launcher/LauncherActions.cs): Enter opens, Ctrl + Enter copies the address, then edit, star, delete.
        var actions = new List<LauncherAction>();
        if (editor is not null)
            actions.Add(new LauncherAction("Modifier", _ => editor.ShowEdit(id)) { Shortcut = LauncherShortcut.Edit });
        actions.Add(link.Favorite
            ? new LauncherAction("Retirer des favoris", _ => store.SetFavorite(id, false), KeepOpen: true)
                { Shortcut = LauncherShortcut.Favorite, Glyph = "\uE8D9", Done = $"« {link.Name} » retiré des favoris." }
            : new LauncherAction("Ajouter aux favoris", _ => store.SetFavorite(id, true), KeepOpen: true)
                { Shortcut = LauncherShortcut.Favorite, Glyph = "\uE734", Done = $"« {link.Name} » ajouté aux favoris." });
        actions.Add(new LauncherAction("Supprimer le lien rapide", _ => store.Remove(id), KeepOpen: true)
        {
            Shortcut = LauncherShortcut.Delete,
            IsDestructive = true,
            Confirm = new LauncherConfirmation($"Supprimer le lien rapide « {link.Name} » ?",
                "Cette action est définitive. Ses mots-clés ne fonctionneront plus."),
            Done = $"Lien rapide « {link.Name} » supprimé.",
        });
        return new LauncherItem($"{ProviderId}:{id}", title, subtitle, QuicklinkIcons.Glyph(link.Icon), Category, match.Score,
            new LauncherAction("Ouvrir", _ => Open(store.Find(id) ?? link, argument)),
            new LauncherAction("Copier l’adresse", invocation => invocation.CopyText(AddressToCopy(store.Find(id) ?? link, argument))))
        {
            Actions = actions,
        };
    }

    /// <summary>The address Ctrl + Enter copies: the search address when something was typed after the keyword, else the saved one.</summary>
    public static string AddressToCopy(Quicklink link, string? argument) =>
        QuicklinkUrl.Resolve(link.Url, argument)?.AbsoluteUri ?? link.Url;

    private void OpenAddress(string address)
    {
        var uri = QuicklinkUrl.Resolve(address, null) ?? throw new QuicklinkOpenException("Cette adresse n’est pas autorisée.");
        if (!desktop.OpenUrl(uri)) throw new QuicklinkOpenException("Le navigateur par défaut n’a pas pu s’ouvrir.");
    }

    private static bool SameAddress(string saved, string typed) =>
        string.Equals(QuicklinkUrl.Check(saved).Template?.TrimEnd('/'), typed.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Commands appear only for a typed word that fits them well, never on a fuzzy hit.</summary>
    private static int CommandScore(string text, params string[] names)
    {
        var term = QuicklinkSearch.Normalize(text);
        if (term.Length < 3) return 0;
        var best = names.Max(name => LauncherSearch.Score(QuicklinkSearch.Normalize(name), term));
        return best >= 60 ? Math.Min(best, 80) : 0;
    }
}
