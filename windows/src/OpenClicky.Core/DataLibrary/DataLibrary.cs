//
//  DataLibrary.cs
//  PleyCompanion (Mes données)
//
//  The registry of everything PleyCompanion keeps on this PC, and what the « Mes données » window does with it:
//  measure each category, back up the chosen ones to one file, open a backup and preview what restoring it would
//  change, restore the chosen categories (after an automatic backup of what they replace), erase one category, and
//  prune histories past their retention.
//
//  Nothing here runs on the interface thread: the window calls these methods from a task. Categories whose store
//  belongs to the interface thread marshal themselves (StoreThread).
//

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.DataLibrary;

/// <summary>What a backup wrote.</summary>
public sealed record BackupResult(string Path, long Bytes, IReadOnlyList<(string Title, CategoryExportResult Result)> Categories, string? Problem = null)
{
    public bool Succeeded => Problem is null;
    public int Items => Categories.Sum(category => category.Result.Items);
    public IReadOnlyList<string> LeftOut => Categories.SelectMany(category => category.Result.LeftOut).ToList();
}

/// <summary>A checked backup and what restoring each of its categories would do here.</summary>
public sealed record RestorePlan(BackupContents Contents, IReadOnlyList<CategoryPreview> Categories, IReadOnlyList<string> UnknownCategories) : IDisposable
{
    public DateTimeOffset CreatedAt => Contents.Manifest.CreatedAt;
    public string? AppVersion => Contents.Manifest.AppVersion;
    public void Dispose() => Contents.Dispose();
}

/// <summary>What a restore did, and where the automatic backup made before it is.</summary>
public sealed record RestoreResult(IReadOnlyList<CategoryRestoreResult> Categories, string? SafetyBackupPath, string? Problem = null)
{
    public bool Succeeded => Problem is null;
}

public sealed class DataLibrary
{
    private readonly List<IDataCategory> categories = [];
    private readonly object gate = new();

    /// <param name="preferences">Where the retention of histories is kept.</param>
    /// <param name="safetyBackupDirectory">Where the automatic backups made before a restore go
    /// (%LOCALAPPDATA%\PleyCompanion\Sauvegardes by default).</param>
    public DataLibrary(Preferences preferences, string? safetyBackupDirectory = null, string? appVersion = null, Func<DateTimeOffset>? now = null)
    {
        Preferences = preferences;
        SafetyBackupDirectory = safetyBackupDirectory ?? DefaultSafetyBackupDirectory;
        AppVersion = appVersion;
        this.now = now ?? (() => DateTimeOffset.Now);
    }

    private readonly Func<DateTimeOffset> now;

    public static string DefaultSafetyBackupDirectory => Path.Combine(OpenClickyPaths.AppDataDirectory, "Sauvegardes");

    /// <summary>The automatic backups kept before the oldest is removed.</summary>
    public const int SafetyBackupsKept = 5;

    public Preferences Preferences { get; }
    public string SafetyBackupDirectory { get; }
    public string? AppVersion { get; }

    /// <summary>Adds a category (a module adds its own); a second one with the same id is refused.</summary>
    public void Register(IDataCategory category)
    {
        if (!BackupFormat.IsSafeCategoryId(category.Id)) throw new ArgumentException($"Not a category id: {category.Id}");
        lock (gate)
        {
            if (categories.Any(known => known.Id == category.Id)) throw new ArgumentException($"Category registered twice: {category.Id}");
            categories.Add(category);
        }
    }

    /// <summary>Every category, in the order they were registered.</summary>
    public IReadOnlyList<IDataCategory> Categories
    {
        get { lock (gate) return categories.ToList(); }
    }

    public IDataCategory? Find(string id) => Categories.FirstOrDefault(category => category.Id == id);

    /// <summary>The categories a backup can hold.</summary>
    public IReadOnlyList<IDataCategory> BackedUp => Categories.Where(category => category.CanBackUp).ToList();

    // MARK: - Measuring

    /// <summary>Each category's size and count. A category that fails is reported with its problem, never thrown.</summary>
    public IReadOnlyList<(IDataCategory Category, DataUsage Usage)> Measure(CancellationToken cancellationToken = default)
    {
        var results = new List<(IDataCategory, DataUsage)>();
        foreach (var category in Categories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DataUsage usage;
            try { usage = category.Measure(cancellationToken); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                AppLog.Write($"data: measuring {category.Id} failed: {error.GetType().Name}");
                usage = new DataUsage(0, null, "Mesure impossible");
            }
            results.Add((category, usage));
        }
        return results;
    }

    // MARK: - Backing up

    /// <summary>Writes the chosen categories to <paramref name="path"/> (a temporary file first, renamed when complete,
    /// so a failed backup never leaves half a file under the chosen name).</summary>
    public BackupResult Backup(string path, IEnumerable<string> categoryIds, bool includeSecretLookingContent = false, CancellationToken cancellationToken = default)
    {
        var chosen = categoryIds.Select(Find).OfType<IDataCategory>().Where(category => category.CanBackUp).ToList();
        if (chosen.Count == 0) return new BackupResult(path, 0, [], "Choisissez au moins une catégorie à sauvegarder.");
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        var results = new List<(string, CategoryExportResult)>();
        try
        {
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new BackupWriter(stream, AppVersion, now()) { IncludeSecretLookingContent = includeSecretLookingContent })
            {
                foreach (var category in chosen)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    CategoryExportResult result;
                    try { result = category.Export(writer, cancellationToken); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception error) when (error is not ArgumentException)
                    {
                        AppLog.Write($"data: exporting {category.Id} failed: {error.GetType().Name}");
                        result = new CategoryExportResult(0, [$"{category.Title} : l’export a échoué, cette catégorie manque dans la sauvegarde."]);
                    }
                    writer.AddCategory(category.Id, category.Title, result.Items);
                    results.Add((category.Title, result));
                }
                writer.Complete();
            }
            File.Move(temporary, path, overwrite: true);
            return new BackupResult(path, new FileInfo(path).Length, results);
        }
        catch (OperationCanceledException)
        {
            return new BackupResult(path, 0, results, "Sauvegarde annulée.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"data: backup failed: {error.GetType().Name}");
            return new BackupResult(path, 0, results, "La sauvegarde n’a pas pu être écrite à cet endroit (disque plein ou accès refusé).");
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // MARK: - Restoring

    /// <summary>Opens and checks a backup, and previews each of its categories this PC knows. Dispose the plan.</summary>
    public (RestorePlan? Plan, string? Problem) Open(string path, CancellationToken cancellationToken = default)
    {
        var (contents, problem) = BackupReader.Open(path, cancellationToken);
        if (contents is null) return (null, problem);
        try
        {
            var previews = new List<CategoryPreview>();
            var unknown = new List<string>();
            foreach (var listed in contents.Categories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var category = Find(listed.Id);
                if (category is null || !category.CanBackUp)
                {
                    unknown.Add(string.IsNullOrWhiteSpace(listed.Title) ? listed.Id : listed.Title);
                    continue;
                }
                CategoryPreview preview;
                try { preview = category.Preview(contents, cancellationToken); }
                catch (OperationCanceledException) { throw; }
                catch (Exception error)
                {
                    AppLog.Write($"data: preview of {category.Id} failed: {error.GetType().Name}");
                    preview = CategoryPreview.Failed(category.Id, category.Title, "Cette partie de la sauvegarde est illisible.");
                }
                previews.Add(preview);
            }
            return (new RestorePlan(contents, previews, unknown), null);
        }
        catch
        {
            contents.Dispose();
            throw;
        }
    }

    /// <summary>Restores the chosen categories of an opened backup. Before anything changes, the same categories as they
    /// are now are backed up to <see cref="SafetyBackupDirectory"/>; if that fails, nothing is restored.</summary>
    public RestoreResult Restore(RestorePlan plan, IEnumerable<string> categoryIds, DuplicatePolicy policy, CancellationToken cancellationToken = default)
    {
        var chosen = categoryIds
            .Where(id => plan.Categories.Any(preview => preview.CategoryId == id && preview.Problem is null))
            .Select(Find).OfType<IDataCategory>().Where(category => category.CanBackUp).ToList();
        if (chosen.Count == 0) return new RestoreResult([], null, "Choisissez au moins une catégorie à restaurer.");

        var safetyPath = Path.Combine(SafetyBackupDirectory, $"Avant restauration {now():yyyy-MM-dd HH.mm.ss}{BackupFormat.Extension}");
        var safety = Backup(safetyPath, chosen.Select(category => category.Id), includeSecretLookingContent: true, cancellationToken);
        if (!safety.Succeeded)
            return new RestoreResult([], null, "La copie de sécurité de vos données actuelles a échoué : rien n’a été restauré. " + safety.Problem);
        PruneSafetyBackups();

        var results = new List<CategoryRestoreResult>();
        foreach (var category in chosen)
        {
            if (cancellationToken.IsCancellationRequested) break;
            try
            {
                results.Add(category.Restore(plan.Contents, policy, cancellationToken));
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception error)
            {
                AppLog.Write($"data: restoring {category.Id} failed: {error.GetType().Name}");
                results.Add(new CategoryRestoreResult(category.Id, category.Title, 0, 0, 0, ["La restauration de cette catégorie a échoué."]));
            }
        }
        return new RestoreResult(results, safetyPath, cancellationToken.IsCancellationRequested ? "Restauration interrompue : les catégories déjà faites sont restaurées." : null);
    }

    /// <summary>Keeps the newest automatic backups only.</summary>
    public void PruneSafetyBackups()
    {
        try
        {
            if (!Directory.Exists(SafetyBackupDirectory)) return;
            var old = new DirectoryInfo(SafetyBackupDirectory).GetFiles("Avant restauration *" + BackupFormat.Extension)
                .OrderByDescending(file => file.LastWriteTimeUtc).Skip(SafetyBackupsKept);
            foreach (var file in old) file.Delete();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"data: pruning safety backups failed: {error.GetType().Name}");
        }
    }

    // MARK: - Erasing and retention

    /// <summary>Erases one category (the window has asked for confirmation).</summary>
    public DataClearResult Clear(string categoryId)
    {
        var category = Find(categoryId);
        if (category is null || !category.CanClear) return new DataClearResult(0, "Cette catégorie ne peut pas être effacée ici.");
        try { return category.Clear(); }
        catch (Exception error)
        {
            AppLog.Write($"data: clearing {category.Id} failed: {error.GetType().Name}");
            return new DataClearResult(0, "L’effacement a échoué.");
        }
    }

    /// <summary>The days a history is kept (its preference, else its default; a value not offered reads as the default).</summary>
    public int RetentionDays(IRetainedDataCategory category)
    {
        if (!Preferences.Contains(category.RetentionKey)) return category.DefaultRetentionDays;
        var days = Preferences.GetInt(category.RetentionKey, category.DefaultRetentionDays);
        return days >= 0 && days <= 3650 ? days : category.DefaultRetentionDays;
    }

    public void SetRetentionDays(IRetainedDataCategory category, int days) =>
        Preferences.Set(category.RetentionKey, Math.Clamp(days, 0, 3650));

    /// <summary>Prunes every history past its retention (at start, then once a day, and when a retention changes).</summary>
    public int PruneHistories()
    {
        var removed = 0;
        foreach (var category in Categories.OfType<IRetainedDataCategory>())
        {
            var days = RetentionDays(category);
            if (days <= 0) continue;
            try { removed += category.Prune(days, now()); }
            catch (Exception error) { AppLog.Write($"data: pruning {category.Id} failed: {error.GetType().Name}"); }
        }
        return removed;
    }
}

/// <summary>Labels shared by the window and the launcher.</summary>
public static class DataLabels
{
    /// <summary>« 1,2 Go », « 340 Ko », « 0 octet ».</summary>
    public static string Size(long bytes)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        if (bytes < 1024) return bytes <= 1 ? $"{bytes} octet" : $"{bytes} octets";
        double value = bytes;
        string[] units = ["Ko", "Mo", "Go", "To"];
        var unit = -1;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return value < 10 ? $"{value.ToString("0.#", culture)} {units[unit]}" : $"{value.ToString("0", culture)} {units[unit]}";
    }

    /// <summary>« 7 jours », « 1 an », « Jusqu’à effacement ».</summary>
    public static string Retention(int days) => days switch
    {
        <= 0 => "Jusqu’à effacement",
        1 => "1 jour",
        365 => "1 an",
        730 => "2 ans",
        _ when days % 30 == 0 && days < 365 => days / 30 == 1 ? "1 mois" : $"{days / 30} mois",
        _ => $"{days} jours",
    };
}
