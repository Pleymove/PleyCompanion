// Saved drawings in the launcher (Alt + Espace), through the shared ILauncherProvider contract
// (Launcher/LauncherProviders.cs): each drawing of the library by its title, and the command that opens the
// library window. Search reads only the entries DrawingLibraryIndex keeps in memory (it is refreshed in the
// background), never the disk. Enter puts the drawing back on the screen (its project, read as untrusted data);
// files are only ever opened from the library folder, and only as the kinds it saves (.html, .mp4, .png).

using OpenClicky.Core.Launcher;
using OpenClicky.Core.Quicklinks;

namespace OpenClicky.Core.Plugins.DrawStage;

/// <summary>What the launcher's drawing rows do outside Core: the library window, Explorer and the recycle bin
/// (OpenClicky.Windows/Plugins/DrawStage/DrawingLibraryModule). Called on the UI thread.</summary>
public interface IDrawingLibraryHost
{
    /// <summary>The library window, <paramref name="name"/>'s drawing selected (and being renamed, with
    /// <paramref name="rename"/>) when given.</summary>
    void ShowLibrary(string? name = null, bool rename = false);

    /// <summary>Puts the drawing back on the screen, drawn again with its voice; or drawn at once and saved as
    /// <paramref name="thenSave"/>.</summary>
    void Open(string projectPath, DrawingSaveKind? thenSave = null);

    /// <summary>Opens a saved file (an animation, a video or a picture) with the app Windows uses for it.</summary>
    bool OpenFile(string path);

    /// <summary>Selects the file in Explorer.</summary>
    void Reveal(string path);

    /// <summary>Sends the files to the recycle bin; false when one couldn't go.</summary>
    bool Recycle(IReadOnlyList<string> paths);
}

/// <summary>A drawing could not be opened; the message is in French, for the launcher's status line.</summary>
public sealed class DrawingOpenException(string message) : Exception(message);

public sealed class DrawingsLauncherProvider(DrawingLibraryIndex index, IDrawingLibraryHost host) : ILauncherProvider
{
    public const string ProviderId = "drawings";
    public const string Category = "Dessins";

    private const string DrawingGlyph = "";
    private const string LibraryGlyph = "";

    private static readonly System.Globalization.CultureInfo French = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    public string Id => ProviderId;

    public int Order => 60;

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        // The library changes only when a drawing is saved, renamed or deleted (each refreshes it); this catches the rest.
        index.RefreshIfOlderThan(TimeSpan.FromMinutes(2));
        if (query.IsEmpty) yield break;
        var term = QuicklinkSearch.Normalize(query.Trimmed);
        if (term.Length < 2) yield break;

        // « dessins », « mes dessins », « animations »: the latest drawings, under the library command.
        var listing = IsLibraryWord(term);
        var library = CommandScore(term, "Bibliothèque des dessins", "Mes dessins", "Dessins enregistrés", "Animations enregistrées",
            "Drawings library");
        if (library > 0 || listing)
            yield return new LauncherItem($"{ProviderId}:library", "Bibliothèque des dessins", "Commande · Ouvrir, renommer, exporter, supprimer",
                LibraryGlyph, Category, Math.Max(library, 80), new LauncherAction("Ouvrir", _ => host.ShowLibrary()));

        var entries = index.Entries;
        var shown = 0;
        foreach (var entry in entries)
        {
            var score = listing ? Math.Max(10, 60 - shown) : LauncherSearch.Score(QuicklinkSearch.Normalize(entry.Title), term);
            if (score <= 0) continue;
            shown++;
            yield return Row(entry, score);
        }
    }

    private LauncherItem Row(DrawingLibraryEntry entry, int score)
    {
        var actions = new List<LauncherAction>();
        if (entry.AnimationPath is { } animation)
            actions.Add(new LauncherAction("Lire l’animation", _ => OpenFile(animation)) { Glyph = "" });
        if (entry.VideoPath is { } video)
            actions.Add(new LauncherAction("Lire la vidéo", _ => OpenFile(video)) { Glyph = "" });
        if (entry.ProjectPath is { } project)
        {
            actions.Add(new LauncherAction("Exporter en vidéo", _ => host.Open(project, DrawingSaveKind.Video)) { Glyph = "" });
            actions.Add(new LauncherAction("Exporter l’animation", _ => host.Open(project, DrawingSaveKind.Animation)) { Glyph = "" });
        }
        actions.Add(new LauncherAction("Renommer", _ => host.ShowLibrary(entry.Name, rename: true)) { Shortcut = LauncherShortcut.Edit });
        actions.Add(new LauncherAction("Afficher dans le dossier", _ => host.Reveal(Main(entry))) { Shortcut = LauncherShortcut.CopyMore, Glyph = "" });
        var count = entry.Files.Count;
        actions.Add(new LauncherAction("Supprimer le dessin", _ => Delete(entry), KeepOpen: true)
        {
            Shortcut = LauncherShortcut.Delete,
            IsDestructive = true,
            Confirm = new LauncherConfirmation($"Supprimer le dessin « {entry.Title} » ?",
                count == 1 ? "Son fichier ira dans la corbeille de Windows." : $"Ses {count} fichiers iront dans la corbeille de Windows."),
            Done = $"Dessin « {entry.Title} » mis à la corbeille.",
        });
        var subtitle = $"Dessin · {entry.Saved.ToString("d MMM yyyy, HH:mm", French)} · {entry.Kinds}";
        var primary = entry.ProjectPath is { } path
            ? new LauncherAction("Ouvrir à l’écran", _ => host.Open(path))
            : new LauncherAction("Ouvrir", _ => OpenFile(Main(entry)));
        return new LauncherItem($"{ProviderId}:{entry.Name}", entry.Title, subtitle, DrawingGlyph, Category, score, primary,
            new LauncherAction("Copier le chemin", invocation => invocation.CopyText(Main(entry))))
        {
            Actions = actions,
        };
    }

    /// <summary>The file that stands for the drawing: its animation, else its video, picture or project.</summary>
    public static string Main(DrawingLibraryEntry entry) => entry.AnimationPath ?? entry.VideoPath ?? entry.PicturePath ?? entry.ProjectPath!;

    private void OpenFile(string path)
    {
        if (!host.OpenFile(path)) throw new DrawingOpenException("Ce fichier n’a pas pu s’ouvrir.");
    }

    private void Delete(DrawingLibraryEntry entry)
    {
        var done = host.Recycle(entry.Files);
        // Gone from the rows at once (the launcher searches again straight after), then listed again from the disk.
        if (done) index.Forget(entry.Name);
        _ = index.RefreshAsync();
        if (!done) throw new DrawingOpenException("Certains fichiers du dessin n’ont pas pu aller dans la corbeille.");
    }

    /// <summary>« dessins », « mes animations »… (the term is upper case without accents, QuicklinkSearch.Normalize).</summary>
    private static bool IsLibraryWord(string term) =>
        term is "DESSIN" or "DESSINS" or "MES DESSINS" or "ANIMATION" or "ANIMATIONS" or "MES ANIMATIONS" or "DRAWINGS" or "MY DRAWINGS";

    /// <summary>The command appears only for a typed word that fits it well, never on a fuzzy hit.</summary>
    private static int CommandScore(string term, params string[] names)
    {
        if (term.Length < 3) return 0;
        var best = names.Max(name => LauncherSearch.Score(QuicklinkSearch.Normalize(name), term));
        return best >= 60 ? Math.Min(best, 80) : 0;
    }
}
