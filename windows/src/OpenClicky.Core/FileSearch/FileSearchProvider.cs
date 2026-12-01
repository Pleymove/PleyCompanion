// The launcher's « Fichiers et dossiers » rows (provider id "files", asynchronous: AsyncLauncherProviders.cs).
//
// Each search asks the Windows index first (IFileIndex, a few tens of milliseconds, nothing indexed by PleyCompanion).
// When the index can't answer, the provider falls back to FolderScan, built on that first search only, and tries the
// index again a minute later. Results are ranked here (FileSearchRanking), never by the order the index returns.
//
// Actions: Entrée opens (a program or a script is confirmed first), Ctrl + Entrée shows it in its folder,
// Ctrl + Maj + C copies the path, and the Ctrl + K menu adds « Ouvrir avec… » and « Exclure … de la recherche ».
// The preview pane beside the selected row shows its facts and the start of a text file, a picture or a folder.

using System.Diagnostics;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.FileSearch;

/// <summary>The preferences of the file search.</summary>
public static class FileSearchSettings
{
    /// <summary>bool, true when absent: files appear in the launcher.</summary>
    public const string Enabled = "launcher.files.enabled";

    /// <summary>string[]: folders never shown (FileExclusions). Absent means FileExclusions.Defaults.</summary>
    public const string Excluded = "launcher.files.excluded";
}

/// <summary>The Windows index, seen from Core.</summary>
public interface IFileIndex
{
    /// <summary>The rows of a Windows Search SQL query (FileSearchSql), or null when the index can't answer.</summary>
    Task<IReadOnlyList<FileHit>?> QueryAsync(string sql, CancellationToken token);
}

/// <summary>What the launcher does with a file. Each method throws InvalidOperationException with a French message on failure.</summary>
public interface IFileActions
{
    void Open(string path);
    void OpenWith(string path);
    void Reveal(string path);
}

public enum FileSearchSource
{
    None,
    Index,
    Folders,
}

/// <summary>One search, for the logs and the latency probe.</summary>
public sealed record FileSearchMeasure(string Query, FileSearchSource Source, TimeSpan Elapsed, int Found, int Shown);

public sealed class FileSearchProvider : IAsyncLauncherProvider
{
    public const string Category = "Fichiers et dossiers";

    /// <summary>Row ids are this prefix and the full path: stable, so the launcher can remember them.</summary>
    public const string IdPrefix = "files:";

    /// <summary>The rows listing the excluded folders (typed « exclus »).</summary>
    public const string ExclusionIdPrefix = "files-excluded:";
    public static readonly TimeSpan IndexRetryDelay = TimeSpan.FromMinutes(1);

    private readonly IFileIndex index;
    private readonly FolderScan scan;
    private readonly IFileActions actions;
    private readonly Func<string[]?> storedExclusions;
    private readonly Action<string[]> saveExclusions;
    private readonly Func<bool> enabled;
    private readonly string? home;
    private readonly Func<DateTimeOffset> clock;
    private readonly Action<string>? log;
    private readonly object gate = new();
    private DateTimeOffset indexRetryAt = DateTimeOffset.MinValue;
    private string? exclusionKey;
    private FileExclusions exclusions = FileExclusions.FromPreferences(null);

    public FileSearchProvider(IFileIndex index, FolderScan scan, IFileActions actions, Func<string[]?> storedExclusions,
        Action<string[]> saveExclusions, Func<bool>? enabled = null, string? home = null, Func<DateTimeOffset>? clock = null,
        Action<string>? log = null)
    {
        this.index = index;
        this.scan = scan;
        this.actions = actions;
        this.storedExclusions = storedExclusions;
        this.saveExclusions = saveExclusions;
        this.enabled = enabled ?? (() => true);
        this.home = home;
        this.clock = clock ?? (() => DateTimeOffset.Now);
        this.log = log;
    }

    public string Id => LauncherProviderIds.Files;
    public int Order => 100;
    public int MinimumQueryLength => FileSearchQuery.MinimumLength;
    public TimeSpan Debounce => TimeSpan.FromMilliseconds(120);

    /// <summary>Rows returned at most; the launcher keeps fewer outside its files mode.</summary>
    public int Limit { get; init; } = 50;

    /// <summary>The last finished search.</summary>
    public FileSearchMeasure? Last { get; private set; }

    /// <summary>The exclusions in force, read again from the preferences when they changed.</summary>
    public FileExclusions Exclusions
    {
        get
        {
            var stored = storedExclusions();
            var key = stored is null ? "\0defaults" : string.Join('\n', stored);
            lock (gate)
            {
                if (key == exclusionKey) return exclusions;
                var changed = exclusionKey is not null;
                exclusionKey = key;
                exclusions = FileExclusions.FromPreferences(stored);
                if (changed) scan.Invalidate();
                return exclusions;
            }
        }
    }

    public async Task<IReadOnlyList<LauncherItem>> SearchAsync(LauncherQuery query, CancellationToken token)
    {
        if (!enabled() || FileSearchQuery.Parse(query.Text) is not { } parsed) return [];
        var excluded = Exclusions;
        var watch = Stopwatch.StartNew();
        IReadOnlyList<FileHit>? hits = null;
        var source = FileSearchSource.None;
        if (clock() >= IndexRetryAt)
        {
            try { hits = await index.QueryAsync(FileSearchSql.Build(parsed, excluded), token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                log?.Invoke($"files: index query failed ({error.GetType().Name}: {error.Message})");
                hits = null;
            }
            if (hits is null)
            {
                lock (gate) indexRetryAt = clock() + IndexRetryDelay;
                log?.Invoke("files: the Windows index is unavailable, searching the usual folders instead");
            }
            else source = FileSearchSource.Index;
        }
        if (hits is null)
        {
            hits = await scan.Entries(token).ConfigureAwait(false);
            source = FileSearchSource.Folders;
        }
        token.ThrowIfCancellationRequested();
        var now = clock();
        var ranked = FileSearchRanking.Rank(hits, parsed, excluded, now, Limit);
        Last = new FileSearchMeasure(query.Trimmed, source, watch.Elapsed, hits.Count, ranked.Count);
        var rows = ExclusionRows(query, excluded);
        rows.AddRange(ranked.Select(entry => Item(entry.Hit, entry.Score, now)));
        return rows;
    }

    /// <summary>
    /// Typing « exclus » (« dossiers exclus », « exclusions ») lists the excluded folders, each with « Rétablir dans la
    /// recherche »: an exclusion made by mistake from Ctrl + K is undone from the launcher itself.
    /// </summary>
    private List<LauncherItem> ExclusionRows(LauncherQuery query, FileExclusions excluded)
    {
        var rows = new List<LauncherItem>();
        if (!FileSearchText.Fold(query.Trimmed).Contains("EXCLU", StringComparison.Ordinal)) return rows;
        foreach (var entry in excluded.Entries)
        {
            var label = FileSearchText.FileName(entry) is { Length: > 0 } shortName ? shortName : entry;
            var restore = new LauncherAction("Rétablir dans la recherche", _ => Restore(entry), KeepOpen: true)
            {
                Glyph = "\uE777",
                Done = $"« {Shorten(label)} » réapparaît dans la recherche de fichiers.",
            };
            var copy = new LauncherAction("Copier", invocation => invocation.CopyText(entry)) { Glyph = "\uE8C8" };
            rows.Add(new LauncherItem(ExclusionIdPrefix + entry, $"Exclu de la recherche : {Shorten(label)}",
                excluded.Paths.Contains(entry) ? entry : "Tous les dossiers de ce nom", "\uE8D8", Category, 95, restore, copy));
        }
        return rows;
    }

    /// <summary>Removes <paramref name="entry"/> from the saved exclusions.</summary>
    public void Restore(string entry)
    {
        saveExclusions(FileExclusions.Without(storedExclusions(), entry));
        scan.Invalidate();
    }

    /// <summary>
    /// A remembered row (a favourite, a file with a shortcut) as it is now: "files:&lt;full path&gt;" when that file or
    /// folder still exists, null otherwise. The person chose it, so the exclusions don't hide it; the search switch does.
    /// </summary>
    public Task<LauncherItem?> FindAsync(string id, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!enabled() || !id.StartsWith(IdPrefix, StringComparison.Ordinal)) return Task.FromResult<LauncherItem?>(null);
        var hit = OnDisk(id[IdPrefix.Length..]);
        return Task.FromResult(hit is null ? null : (LauncherItem?)Item(hit, 50, clock()));
    }

    /// <summary>The file or folder at <paramref name="path"/> read from the disk, or null when it is gone or unreadable.</summary>
    public static FileHit? OnDisk(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!info.Exists) return null;
            return new FileHit(info.FullName, "", info is FileInfo file ? file.Length : null,
                new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero), (uint)info.Attributes);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private DateTimeOffset IndexRetryAt
    {
        get { lock (gate) return indexRetryAt; }
    }

    /// <summary>The row for one hit, with every action of the menu.</summary>
    public LauncherItem Item(FileHit hit, int score, DateTimeOffset now)
    {
        var path = hit.Path;
        var name = hit.Name;
        var open = new LauncherAction("Ouvrir", _ => actions.Open(path))
        {
            Glyph = hit.IsFolder ? "" : "",
            Confirm = !hit.IsFolder && FileFacts.StartsProgram(path)
                ? new LauncherConfirmation($"Lancer « {Shorten(name)} » ?",
                    "Ce fichier est un programme ou un script : il s’exécutera avec vos droits.", "Lancer")
                : null,
        };
        var reveal = new LauncherAction(hit.IsFolder ? "Afficher dans le dossier parent" : "Ouvrir le dossier", _ => actions.Reveal(path))
        {
            Glyph = "",
        };
        var more = new List<LauncherAction>
        {
            new("Copier le chemin", invocation => invocation.CopyText(path)) { Shortcut = LauncherShortcut.CopyMore, Glyph = "" },
        };
        if (!hit.IsFolder) more.Add(new LauncherAction("Ouvrir avec…", _ => actions.OpenWith(path)) { Glyph = "" });
        var folder = hit.IsFolder ? path : FileSearchText.DirectoryName(path);
        if (folder is { Length: > 0 })
        {
            var folderName = FileSearchText.FileName(folder) is { Length: > 0 } shortName ? shortName : folder;
            more.Add(new LauncherAction($"Exclure « {Shorten(folderName)} » de la recherche", _ => Exclude(folder), KeepOpen: true)
            {
                Glyph = "",
                Done = $"« {Shorten(folderName)} » n’apparaîtra plus dans la recherche de fichiers. Tapez « exclus » pour le rétablir.",
            });
        }
        return new LauncherItem(IdPrefix + path, name, FileFacts.Subtitle(hit, home, now), FileFacts.Glyph(hit), Category, score, open, reveal)
        {
            Actions = more,
            // Read only when the row is selected, on a worker thread (the launcher cancels it when the selection moves).
            LoadPreview = token => Task.FromResult<LauncherPreview?>(FilePreviews.Load(hit, home, clock(), token)),
        };
    }

    /// <summary>Adds <paramref name="folder"/> to the saved exclusions.</summary>
    public void Exclude(string folder)
    {
        saveExclusions(FileExclusions.With(storedExclusions(), folder));
        scan.Invalidate();
    }

    private static string Shorten(string text) => text.Length <= 40 ? text : text[..39] + "…";
}
