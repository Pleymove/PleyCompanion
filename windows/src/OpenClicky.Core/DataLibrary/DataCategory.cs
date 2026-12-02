//
//  DataCategory.cs
//  PleyCompanion (Mes données)
//
//  The contract every kind of data PleyCompanion keeps on this PC follows, so one window can measure it, back it up,
//  restore it and erase it. A module adds its data by registering one IDataCategory with the DataLibrary: notes,
//  snippets, quicklinks, drawings, dictation words and settings are content (exported and restored); clipboard and
//  dictation histories, failed takes, logs and caches are measured and erased only; the voice models are measured.
//
//  A category never reads the backup file itself: the archive (BackupArchive) has already checked every entry's
//  name, size and SHA-256 before a category sees it, and gives it only its own entries ("notes/…").
//

namespace OpenClicky.Core.DataLibrary;

/// <summary>What a category holds, which decides what the window offers for it.</summary>
public enum DataCategoryKind
{
    /// <summary>What the person made (notes, snippets, links, drawings, words): exported and restored.</summary>
    Content,
    /// <summary>Their settings, without keys or tokens: exported and restored.</summary>
    Settings,
    /// <summary>What was kept along the way (clipboard, dictations, conversations): erased, kept for a set time, never exported.</summary>
    History,
    /// <summary>What can be made again (logs, caches, automatic backups): erased.</summary>
    Cache,
    /// <summary>Downloaded voice models: measured here, managed on the models page.</summary>
    Models,
}

/// <summary>What to do with an item that is already here under the same identity but differs.</summary>
public enum DuplicatePolicy
{
    /// <summary>Keep this PC's version and skip the imported one (the default: nothing is overwritten).</summary>
    KeepMine,
    /// <summary>Keep both: the imported one is added beside (a new identity, a « (importé) » mark where it helps).</summary>
    KeepBoth,
    /// <summary>The imported version replaces this PC's.</summary>
    ReplaceMine,
}

/// <summary>A category's size on disk and number of items, measured off the interface thread.</summary>
/// <param name="Bytes">Bytes on disk of everything it keeps.</param>
/// <param name="Items">How many items it holds, null when it doesn't count (a cache, a log).</param>
/// <param name="Problem">Why it could not be measured whole (French), null when it was.</param>
public sealed record DataUsage(long Bytes, int? Items, string? Problem = null)
{
    public static DataUsage Empty { get; } = new(0, 0);
}

/// <summary>What one category of a backup would do on this PC.</summary>
/// <param name="CategoryId">The category ("notes").</param>
/// <param name="Title">Its name for the person ("Notes").</param>
/// <param name="Incoming">Items the backup holds for it.</param>
/// <param name="New">Items this PC doesn't have: added.</param>
/// <param name="Identical">Items this PC already has the same: skipped.</param>
/// <param name="Conflicts">Items this PC has under the same identity but different: decided by the duplicate policy.</param>
/// <param name="Rejected">Items refused (malformed, too long, a key in a setting…), with why, in French.</param>
/// <param name="Examples">A few titles of what would be added or changed, for the preview.</param>
public sealed record CategoryPreview(
    string CategoryId,
    string Title,
    int Incoming,
    int New,
    int Identical,
    int Conflicts,
    IReadOnlyList<string> Rejected,
    IReadOnlyList<string> Examples)
{
    /// <summary>Why the whole category can't be restored (French), null when it can.</summary>
    public string? Problem { get; init; }

    /// <summary>Whether restoring it would change anything here.</summary>
    public bool HasChanges => Problem is null && (New > 0 || Conflicts > 0);

    /// <summary>« 3 nouveaux, 2 identiques, 1 en double » for the preview's line.</summary>
    public string Summary
    {
        get
        {
            if (Problem is not null) return Problem;
            var parts = new List<string>();
            if (New > 0) parts.Add(New == 1 ? "1 nouveau" : $"{New} nouveaux");
            if (Conflicts > 0) parts.Add(Conflicts == 1 ? "1 en double, différent" : $"{Conflicts} en double, différents");
            if (Identical > 0) parts.Add(Identical == 1 ? "1 déjà présent" : $"{Identical} déjà présents");
            if (Rejected.Count > 0) parts.Add(Rejected.Count == 1 ? "1 refusé" : $"{Rejected.Count} refusés");
            return parts.Count == 0 ? "Rien à restaurer" : string.Join(", ", parts);
        }
    }

    public static CategoryPreview Failed(string categoryId, string title, string problem) =>
        new(categoryId, title, 0, 0, 0, 0, [], []) { Problem = problem };
}

/// <summary>What restoring one category did.</summary>
public sealed record CategoryRestoreResult(string CategoryId, string Title, int Added, int Replaced, int Skipped, IReadOnlyList<string> Problems)
{
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Added > 0) parts.Add(Added == 1 ? "1 ajouté" : $"{Added} ajoutés");
            if (Replaced > 0) parts.Add(Replaced == 1 ? "1 remplacé" : $"{Replaced} remplacés");
            if (Skipped > 0) parts.Add(Skipped == 1 ? "1 ignoré" : $"{Skipped} ignorés");
            if (Problems.Count > 0) parts.Add(Problems.Count == 1 ? "1 problème" : $"{Problems.Count} problèmes");
            return parts.Count == 0 ? "Rien n’a changé" : string.Join(", ", parts);
        }
    }
}

/// <summary>What exporting one category wrote, and what it left out on purpose.</summary>
/// <param name="Items">Items written.</param>
/// <param name="LeftOut">What was left out and why (a setting holding a key, a note that looks like a password…), French.</param>
public sealed record CategoryExportResult(int Items, IReadOnlyList<string> LeftOut);

/// <summary>One kind of data PleyCompanion keeps. Implementations must not throw for ordinary problems (a missing
/// file, an unreadable entry): they report them in their results.</summary>
public interface IDataCategory
{
    /// <summary>Stable id, also the folder of its entries in a backup ("notes"). Lower case letters, digits and dashes.</summary>
    string Id { get; }

    /// <summary>« Notes ».</summary>
    string Title { get; }

    /// <summary>One line on what it holds, for the window (« Les notes de Pley Notes, sans la corbeille »).</summary>
    string Description { get; }

    /// <summary>A Segoe Fluent Icons glyph.</summary>
    string Glyph { get; }

    DataCategoryKind Kind { get; }

    /// <summary>Whether it can be written to a backup and restored from one (content and settings).</summary>
    bool CanBackUp { get; }

    /// <summary>Whether the window offers to erase it.</summary>
    bool CanClear { get; }

    /// <summary>The confirmation's sentence before erasing (French), naming what will be lost.</summary>
    string ClearWarning { get; }

    /// <summary>Measures it; called off the interface thread.</summary>
    DataUsage Measure(CancellationToken cancellationToken);

    /// <summary>Writes its entries ("&lt;Id&gt;/…") to the backup. Leaves out keys, tokens and anything that looks like one.</summary>
    CategoryExportResult Export(BackupWriter writer, CancellationToken cancellationToken);

    /// <summary>Reads its entries from a checked backup and says what restoring would do; changes nothing.</summary>
    CategoryPreview Preview(BackupContents backup, CancellationToken cancellationToken);

    /// <summary>Restores its entries: new items are added, identical ones skipped, the others decided by <paramref name="policy"/>.</summary>
    CategoryRestoreResult Restore(BackupContents backup, DuplicatePolicy policy, CancellationToken cancellationToken);

    /// <summary>Erases what it holds; returns how many items (or files) went, and why some could not (French).</summary>
    DataClearResult Clear();
}

/// <summary>What erasing a category did.</summary>
public sealed record DataClearResult(int Removed, string? Problem = null)
{
    public static DataClearResult Nothing { get; } = new(0);
}

/// <summary>A category of history: kept for a chosen time, then pruned.</summary>
public interface IRetainedDataCategory : IDataCategory
{
    /// <summary>The preference key that holds the number of days kept (0 = until erased by hand).</summary>
    string RetentionKey { get; }

    /// <summary>The choices offered, in days (0 = « Jusqu’à effacement »).</summary>
    IReadOnlyList<int> RetentionChoices { get; }

    /// <summary>The days kept when the preference is absent.</summary>
    int DefaultRetentionDays { get; }

    /// <summary>Removes what is older than <paramref name="days"/> (never pinned items); returns how many went.</summary>
    int Prune(int days, DateTimeOffset now);
}
