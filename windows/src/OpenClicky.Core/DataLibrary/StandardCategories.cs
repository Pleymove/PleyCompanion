//
//  StandardCategories.cs
//  PleyCompanion (Mes données)
//
//  The categories PleyCompanion registers at start, in the window's order, from the stores the app already has.
//  A module that keeps data of its own registers its category after these:
//  `DataLibrary.Register(new MyCategory(…))`. Anything in %LOCALAPPDATA%\PleyCompanion no category claims is
//  measured under « Autres fichiers », so the total is always the real one.
//

using OpenClicky.Core.ClipHistory;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Extensions;
using OpenClicky.Core.Notes;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.Quicklinks;
using OpenClicky.Core.Routines;
using OpenClicky.Core.Snippets;

namespace OpenClicky.Core.DataLibrary;

/// <summary>The app's stores and folders, as the composition has them. A null store leaves its category out.</summary>
public sealed record StandardDataSources
{
    public required Preferences Preferences { get; init; }
    public required StoreThread StoreThread { get; init; }
    public string AppDataDirectory { get; init; } = OpenClickyPaths.AppDataDirectory;
    public string ShellSettingsFile { get; init; } = OpenClickyPaths.ShellSettingsFile;
    public Action? ShellSettingsChanged { get; init; }
    public PleyNotesStore? Notes { get; init; }
    public SnippetStore? Snippets { get; init; }
    public QuicklinkStore? Quicklinks { get; init; }
    public DictationSpaceStore? Words { get; init; }
    public Func<string>? DrawingsFolder { get; init; }
    public Func<IReadOnlyList<string>, bool>? RecycleFiles { get; init; }
    public ClipHistoryStore? ClipboardHistory { get; init; }
    public string? ClipboardHistoryDirectory { get; init; }
    public Func<TakeStore?>? DictationHistory { get; init; }
    public string DictationDatabaseFile { get; init; } = OpenClickyPaths.DictationDatabaseFile;
    public TakeAudioStore? FailedTakes { get; init; }
    /// <summary>The routines' live store and the actions they run through (both may be built after the library).</summary>
    public Func<RoutineStore?>? Routines { get; init; }
    public Func<ActionRegistry?>? RoutineActions { get; init; }
    public string RoutinesFile { get; init; } = RoutineStore.DefaultFilePath;
    /// <summary>The voice assistant's live conversation history (may be built after the library).</summary>
    public Func<ConversationStore?>? Conversations { get; init; }
    public string ConversationsFile { get; init; } = ConversationFileStorage.DefaultPath;
    /// <summary>Pley Memory's memories (may be built after the library).</summary>
    public Func<MemoryStore?>? Memory { get; init; }
    public string MemoryFile { get; init; } = MemoryFileStorage.DefaultPath;
}

public static class StandardCategories
{
    /// <summary>A library with every standard category the sources allow, and « Autres fichiers » last.</summary>
    public static DataLibrary Create(StandardDataSources sources, string? appVersion = null)
    {
        var library = new DataLibrary(sources.Preferences, Path.Combine(sources.AppDataDirectory, "Sauvegardes"), appVersion);
        var thread = sources.StoreThread;
        if (sources.Notes is { } notes) library.Register(new NotesDataCategory(notes, thread));
        if (sources.Snippets is { } snippets) library.Register(new SnippetsDataCategory(snippets, thread));
        if (sources.Quicklinks is { } quicklinks) library.Register(new QuicklinksDataCategory(quicklinks, thread));
        if (sources.DrawingsFolder is { } drawings) library.Register(new DrawingsDataCategory(drawings, sources.RecycleFiles));
        if (sources.Words is { } words) library.Register(new WordsDataCategory(words, thread));
        if (sources.Routines is { } routines && sources.RoutineActions is { } actions) library.Register(new RoutinesDataCategory(routines, actions, StoreThreads.Inline));
        if (sources.Memory is { } memory) library.Register(new MemoryDataCategory(memory, sources.MemoryFile, thread));
        library.Register(new SettingsDataCategory(sources.Preferences, sources.ShellSettingsFile, thread, sources.ShellSettingsChanged));

        if (sources.ClipboardHistory is { } clipboard && sources.ClipboardHistoryDirectory is { } clipboardDirectory)
            library.Register(new ClipboardHistoryDataCategory(clipboard, clipboardDirectory, sources.Preferences, thread));
        if (sources.DictationHistory is { } takes) library.Register(new DictationHistoryDataCategory(takes, sources.DictationDatabaseFile));
        if (sources.FailedTakes is { } failed) library.Register(new FailedTakesDataCategory(failed));
        if (sources.Conversations is { } conversations) library.Register(new ConversationsDataCategory(conversations, sources.ConversationsFile, thread));

        var root = sources.AppDataDirectory;
        library.Register(new FolderCategory("logs", "Journaux", "Le journal technique de l’application, utile pour signaler un problème. Sans texte dicté ni clé.",
            "", DataCategoryKind.Cache, () => [Path.Combine(root, "Logs")]));
        library.Register(new FolderCategory("drawing-cache", "Cache des dessins", "Les fichiers temporaires du moteur d’affichage des dessins (WebView2). Refait au besoin.",
            "", DataCategoryKind.Cache, () => [Path.Combine(root, "DrawStage")]));
        library.Register(new FolderCategory("safety-backups", "Copies de sécurité", "Les copies faites automatiquement avant chaque restauration (les 5 dernières).",
            "", DataCategoryKind.Cache, () => [library.SafetyBackupDirectory]));
        library.Register(new FolderCategory("models", "Modèles vocaux", "Parakeet, Estelle et les autres voix téléchargées. Gérés dans Paramètres › Modèles.",
            "", DataCategoryKind.Models, () => [Path.Combine(root, "Models")]) { CanClear = false });
        library.Register(new OtherFilesCategory(root, () => ClaimedPaths(sources, library)));
        return library;
    }

    /// <summary>The files and folders the other categories measure, so « Autres fichiers » counts only the rest.</summary>
    private static IEnumerable<string> ClaimedPaths(StandardDataSources sources, DataLibrary library)
    {
        var root = sources.AppDataDirectory;
        yield return Path.Combine(root, "Logs");
        yield return Path.Combine(root, "DrawStage");
        yield return Path.Combine(root, "Models");
        yield return library.SafetyBackupDirectory;
        yield return sources.ShellSettingsFile;
        yield return sources.Preferences.FilePath;
        yield return sources.DictationDatabaseFile;
        yield return sources.DictationDatabaseFile + "-wal";
        yield return sources.DictationDatabaseFile + "-shm";
        if (sources.Notes is { } notes) yield return Path.GetDirectoryName(notes.FilePath)!;
        if (sources.Snippets is { } snippets) yield return Path.GetDirectoryName(snippets.FilePath)!;
        if (sources.Quicklinks is { } quicklinks) yield return quicklinks.FilePath;
        if (sources.Words is { } words) yield return words.DirectoryPath;
        if (sources.ClipboardHistoryDirectory is { } clipboard) yield return clipboard;
        if (sources.FailedTakes is { } failed) yield return failed.DirectoryPath;
        if (sources.Routines is not null) yield return sources.RoutinesFile;
        if (sources.Conversations is not null) yield return sources.ConversationsFile;
        if (sources.Memory is not null) yield return sources.MemoryFile;
    }
}

/// <summary>What is in the data folder that no category claims (the skills library, the island's shelf, launcher
/// memory…): measured so the total is true, never erased from here.</summary>
public sealed class OtherFilesCategory(string root, Func<IEnumerable<string>> claimed) : IDataCategory
{
    public string Id => "other";
    public string Title => "Autres fichiers";
    public string Description => "Le reste du dossier de données : mémoire du lanceur, étagère de l’encoche, compétences, fichiers techniques.";
    public string Glyph => "";
    public DataCategoryKind Kind => DataCategoryKind.Cache;
    public bool CanBackUp => false;
    public bool CanClear => false;
    public string ClearWarning => "";

    public DataUsage Measure(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root)) return DataUsage.Empty;
        var taken = claimed().Select(path => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(root))
            {
                if (taken.Contains(Path.GetFullPath(entry).TrimEnd(Path.DirectorySeparatorChar))) continue;
                paths.Add(entry);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new DataUsage(0, null, "Le dossier n’a pas pu être lu");
        }
        var (bytes, _, complete) = DiskUsage.Measure(paths, cancellationToken);
        return new DataUsage(bytes, null, complete ? null : "Certains fichiers n’ont pas pu être mesurés");
    }

    public CategoryExportResult Export(BackupWriter writer, CancellationToken cancellationToken) => new(0, []);
    public CategoryPreview Preview(BackupContents backup, CancellationToken cancellationToken) => CategoryPreview.Failed(Id, Title, "Cette catégorie n’est pas restaurée.");
    public CategoryRestoreResult Restore(BackupContents backup, DuplicatePolicy policy, CancellationToken cancellationToken) => new(Id, Title, 0, 0, 0, []);
    public DataClearResult Clear() => DataClearResult.Nothing;
}
