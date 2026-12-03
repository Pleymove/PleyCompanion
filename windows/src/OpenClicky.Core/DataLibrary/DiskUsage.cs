//
//  DiskUsage.cs
//  PleyCompanion (Mes données)
//
//  Measuring folders and files without following links out of them, and erasing a folder's files one by one so a
//  file in use (today's log, a cache Edge holds) is skipped and named instead of stopping the whole erase.
//

namespace OpenClicky.Core.DataLibrary;

public static class DiskUsage
{
    /// <summary>The bytes and number of files under <paramref name="paths"/> (files or folders); missing ones count 0.
    /// Reparse points (junctions, links) are not followed.</summary>
    public static (long Bytes, int Files, bool Complete) Measure(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        long bytes = 0;
        var files = 0;
        var complete = true;
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (File.Exists(path))
                {
                    bytes += new FileInfo(path).Length;
                    files++;
                    continue;
                }
                if (!Directory.Exists(path)) continue;
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                    ReturnSpecialDirectories = false,
                };
                foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        bytes += file.Length;
                        files++;
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        complete = false;
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                complete = false;
            }
        }
        return (bytes, files, complete);
    }

    /// <summary>Deletes the files under <paramref name="folder"/> (and its emptied sub-folders), keeping the folder itself.
    /// Files in use are skipped. <paramref name="keep"/> spares files by full path (today's log).</summary>
    public static (int Removed, int Skipped) EmptyFolder(string folder, Func<string, bool>? keep = null)
    {
        var removed = 0;
        var skipped = 0;
        if (!Directory.Exists(folder)) return (0, 0);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(folder, "*", options).ToList())
        {
            if (keep?.Invoke(file) == true) continue;
            try
            {
                File.Delete(file);
                removed++;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                skipped++;
            }
        }
        foreach (var directory in Directory.EnumerateDirectories(folder, "*", options).OrderByDescending(path => path.Length).ToList())
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return (removed, skipped);
    }
}

/// <summary>A category that is only files on disk: measured, and erased by emptying its folders (logs, caches).</summary>
public sealed class FolderCategory : IDataCategory
{
    private readonly Func<IReadOnlyList<string>> folders;
    private readonly Func<string, bool>? keep;

    public FolderCategory(string id, string title, string description, string glyph, DataCategoryKind kind,
                          Func<IReadOnlyList<string>> folders, string? clearWarning = null, Func<string, bool>? keep = null)
    {
        Id = id;
        Title = title;
        Description = description;
        Glyph = glyph;
        Kind = kind;
        this.folders = folders;
        this.keep = keep;
        ClearWarning = clearWarning ?? $"Effacer « {title} » ? Les fichiers en cours d’utilisation sont gardés.";
        CanClear = clearWarning is not null || kind is DataCategoryKind.Cache;
    }

    public string Id { get; }
    public string Title { get; }
    public string Description { get; }
    public string Glyph { get; }
    public DataCategoryKind Kind { get; }
    public bool CanBackUp => false;
    public bool CanClear { get; init; }
    public string ClearWarning { get; }

    public DataUsage Measure(CancellationToken cancellationToken)
    {
        var (bytes, files, complete) = DiskUsage.Measure(folders(), cancellationToken);
        return new DataUsage(bytes, files, complete ? null : "Certains fichiers n’ont pas pu être mesurés");
    }

    public CategoryExportResult Export(BackupWriter writer, CancellationToken cancellationToken) => new(0, []);
    public CategoryPreview Preview(BackupContents backup, CancellationToken cancellationToken) =>
        CategoryPreview.Failed(Id, Title, "Cette catégorie n’est pas restaurée.");
    public CategoryRestoreResult Restore(BackupContents backup, DuplicatePolicy policy, CancellationToken cancellationToken) =>
        new(Id, Title, 0, 0, 0, []);

    public DataClearResult Clear()
    {
        if (!CanClear) return DataClearResult.Nothing;
        int removed = 0, skipped = 0;
        foreach (var folder in folders())
        {
            if (File.Exists(folder))
            {
                if (keep?.Invoke(folder) == true) continue;
                try { File.Delete(folder); removed++; }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { skipped++; }
                continue;
            }
            var (r, s) = DiskUsage.EmptyFolder(folder, keep);
            removed += r;
            skipped += s;
        }
        return new DataClearResult(removed, skipped == 0 ? null
            : skipped == 1 ? "1 fichier en cours d’utilisation a été gardé." : $"{skipped} fichiers en cours d’utilisation ont été gardés.");
    }
}
