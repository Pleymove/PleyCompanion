// Where the voice models live, how much room they take, and moving them to another folder (another drive) without
// losing anything: every file is copied, then checked (size and SHA-256) before the app switches to the new folder,
// and the old copy is removed only after the switch. On the same drive the folder is simply renamed (instant).

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Speech.Catalog;

public sealed record ModelMoveProgress(long CopiedBytes, long TotalBytes, string? CurrentFile)
{
    public double Fraction => TotalBytes <= 0 ? 1 : Math.Clamp(CopiedBytes / (double)TotalBytes, 0, 1);
}

public static class ModelStorage
{
    /// <summary>The folder created inside the one a person picks, so their own files are never mixed with the models.</summary>
    public const string FolderName = "PleyCompanion Models";

    /// <summary>Applies shell.json's modelsDirectory (start-up, and after a move).</summary>
    public static void ApplyStoredFolder()
    {
        var stored = StoredFolder(OpenClickyConfiguration.Settings.ModelsDirectory);
        if (stored is not null && !Directory.Exists(stored))
        {
            // A drive that is not plugged in: the default folder for now, shell.json untouched (back on the next start).
            AppLog.Write("models: chosen folder not found, default folder used");
            stored = null;
        }
        else if (OpenClickyConfiguration.Settings.ModelsDirectory is { Length: > 0 } && stored is null)
        {
            AppLog.Write("models: chosen folder unreadable, default folder used");
        }
        OpenClickyPaths.UseModelsDirectory(stored);
        StoredFolderApplied = true;
    }

    /// <summary>
    /// True once start-up applied the stored folder. The page offers to move the models only then: without it, a moved
    /// folder would be looked for in the default place after the next start.
    /// </summary>
    public static bool StoredFolderApplied { get; private set; }

    /// <summary>The stored folder when it is usable, else null (the default folder).</summary>
    public static string? StoredFolder(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;
        try
        {
            var full = Path.GetFullPath(stored);
            return Path.IsPathFullyQualified(full) ? full : null;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    public static string CurrentFolder => OpenClickyPaths.ModelsDirectory;

    public static bool IsDefaultFolder => PathsEqual(CurrentFolder, OpenClickyPaths.DefaultModelsDirectory);

    /// <summary>Bytes used by <paramref name="folder"/> and everything inside (0 when absent or unreadable).</summary>
    public static long SizeOf(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return 0;
            return new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Sum(file => file.Length);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>The folder the models would go to when a person picks <paramref name="picked"/>.</summary>
    public static string TargetFor(string picked)
    {
        var full = Path.GetFullPath(picked).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(Path.GetFileName(full), FolderName, StringComparison.OrdinalIgnoreCase) ? full : Path.Combine(full, FolderName);
    }

    /// <summary>Null when the models can move to <paramref name="target"/>, else why not (French).</summary>
    public static string? CheckTarget(string current, string target, long neededBytes, Func<string, long>? freeSpace = null)
    {
        if (!Path.IsPathFullyQualified(target)) return "Choisissez un dossier complet, avec sa lettre de lecteur.";
        if (PathsEqual(current, target)) return "Les modèles sont déjà dans ce dossier.";
        if (IsInside(target, current) || IsInside(current, target)) return "Le nouveau dossier ne peut pas être dans l’ancien, ni l’inverse.";
        if (File.Exists(target)) return "Un fichier porte déjà ce nom.";
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            return "Ce dossier contient déjà des fichiers. Choisissez un dossier vide.";
        try
        {
            Directory.CreateDirectory(target);
            var probe = Path.Combine(target, ".pley-write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return "PleyCompanion ne peut pas écrire dans ce dossier.";
        }
        if (!SameVolume(current, target))
        {
            var available = (freeSpace ?? (path => ModelDownload.FreeSpace(path)))(target);
            if (available > 0 && available < neededBytes + ResumableDownload.SafetyMargin)
                return $"Espace disque insuffisant : {SizeText.Format(neededBytes + ResumableDownload.SafetyMargin)} nécessaires, {SizeText.Format(available)} disponibles.";
        }
        return null;
    }

    /// <summary>
    /// Moves every model from <paramref name="current"/> to <paramref name="target"/> and returns once the new folder holds
    /// a verified copy. The caller unloads the models first, then saves the new folder (SaveFolder) and removes the old
    /// one (RemoveOld). On failure the new copy is removed and the old folder is untouched.
    /// </summary>
    public static async Task MoveAsync(string current, string target, IProgress<ModelMoveProgress>? progress, CancellationToken cancellationToken,
        bool forceCopy = false)
    {
        if (!Directory.Exists(current) || !Directory.EnumerateFileSystemEntries(current).Any())
        {
            Directory.CreateDirectory(target);
            return;
        }
        if (!forceCopy && SameVolume(current, target))
        {
            // One rename on the same drive: nothing is copied, nothing can be half-moved.
            if (Directory.Exists(target)) Directory.Delete(target);
            Directory.Move(current, target);
            progress?.Report(new ModelMoveProgress(1, 1, null));
            return;
        }

        var files = new DirectoryInfo(current).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(file => !file.Name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var total = files.Sum(file => file.Length);
        long copied = 0;
        try
        {
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(current, file.FullName);
                var destination = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                await using (var source = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true))
                await using (var copy = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
                {
                    var buffer = new byte[1 << 20];
                    int read;
                    while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await copy.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        copied += read;
                        progress?.Report(new ModelMoveProgress(copied, total, relative));
                    }
                }
                var written = new FileInfo(destination);
                if (written.Length != file.Length
                    || !await ResumableDownload.MatchesAsync(destination, ModelDownload.Sha256Of(file.FullName), cancellationToken).ConfigureAwait(false))
                    throw new IOException($"Copie incorrecte de {relative}.");
            }
        }
        catch
        {
            TryDeleteFolder(target);
            throw;
        }
    }

    /// <summary>Saves the new folder in shell.json and uses it at once (null: back to the default folder).</summary>
    public static void SaveFolder(string target)
    {
        var stored = PathsEqual(target, OpenClickyPaths.DefaultModelsDirectory) ? null : target;
        OpenClickyConfiguration.Update(shell => shell.ModelsDirectory = stored);
        OpenClickyPaths.UseModelsDirectory(stored);
    }

    /// <summary>Removes the old folder after a verified move; false when something stayed (in use), which is then left.</summary>
    public static bool RemoveOld(string old)
    {
        try
        {
            if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"models: old folder not fully removed ({error.GetType().Name})");
            return false;
        }
    }

    public static bool PathsEqual(string first, string second) =>
        string.Equals(Normalize(first), Normalize(second), StringComparison.OrdinalIgnoreCase);

    private static bool IsInside(string path, string folder)
    {
        var child = Normalize(path) + Path.DirectorySeparatorChar;
        var parent = Normalize(folder) + Path.DirectorySeparatorChar;
        return child.StartsWith(parent, StringComparison.OrdinalIgnoreCase) && child.Length > parent.Length;
    }

    private static bool SameVolume(string first, string second) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(first)), Path.GetPathRoot(Path.GetFullPath(second)), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static void TryDeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
