//
//  SyncContracts.cs
//  PleyCompanion (Pley Sync)
//
//  What a category of « Mes données » offers Pley Sync: its items as identities with a fingerprint of their content,
//  its entry for the shared folder (the same small JSON a backup holds), and three changes applied item by item
//  (put this version, put it and keep mine beside as a copy, remove). ItemCategory<T> implements it once for every
//  content category (notes, snippets, quicklinks, words, routines) and the settings, through the stores' own methods,
//  so an item that arrives from another PC follows the rules of an item typed by hand.
//

namespace OpenClicky.Core.Sync;

/// <summary>One item as the synchronisation sees it.</summary>
/// <param name="Key">Its identity (a note's id).</param>
/// <param name="Hash">A fingerprint of everything a sync carries (title, text, favourite…), never empty.</param>
/// <param name="Title">Its name for the person (a short line).</param>
public sealed record SyncItem(string Key, string Hash, string Title);

/// <summary>This PC's items of one category, and its entry for the shared folder.</summary>
/// <param name="Items">The items written to <paramref name="Entry"/>.</param>
/// <param name="LeftOutKeys">Items kept on this PC on purpose (their text looks like a key): never sent, never removed elsewhere.</param>
/// <param name="Entry">The category's JSON (the same shape as in a backup).</param>
public sealed record SyncSnapshot(IReadOnlyList<SyncItem> Items, IReadOnlyCollection<string> LeftOutKeys, byte[] Entry);

/// <summary>A category's entry read from another PC, checked item by item as if typed by hand.</summary>
public abstract class SyncPayload
{
    /// <summary>The items it holds, by identity.</summary>
    public abstract IReadOnlyDictionary<string, SyncItem> Items { get; }

    /// <summary>Items refused while reading (too long, an address that isn't http…), in French.</summary>
    public abstract IReadOnlyList<string> Rejected { get; }
}

public enum SyncActionKind
{
    /// <summary>The other PC's version replaces this PC's (or is added when this PC has none).</summary>
    Put,
    /// <summary>Both PCs changed the item: the other PC's version takes its place, this PC's is kept beside as a copy.</summary>
    PutKeepingCopy,
    /// <summary>The item was removed on the other PC (notes go to the bin).</summary>
    Remove,
}

public sealed record SyncAction(string Key, SyncActionKind Kind);

/// <summary>What one change did; a refused change is retried at the next synchronisation. A result with an empty key
/// only carries a problem to show (a routine kept in memory but not written…).</summary>
public sealed record SyncActionResult(string Key, bool Succeeded, string? Problem = null)
{
    /// <summary>The store accepted the item but keeps it under another identity (one already taken here).</summary>
    public bool KeyMissing { get; init; }
}

/// <summary>Finds the copies of a damaged file that a store set aside beside it.</summary>
public static class SetAsideFiles
{
    /// <summary>At most this many copies are looked at (the newest by name).</summary>
    public const int MaxCopies = 100;

    /// <summary>The names of the files matching <paramref name="pattern"/> in the folder of <paramref name="filePath"/>,
    /// sorted; empty when none, null when the folder can't be read (nothing is concluded then). Every name counts, not
    /// only the newest: a clock set back can give a new copy an older name.</summary>
    public static IReadOnlyList<string>? All(string filePath, string pattern)
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (directory is null) return null;
            if (!Directory.Exists(directory)) return [];
            return Directory.EnumerateFiles(directory, pattern).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal).TakeLast(MaxCopies).ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>« name.illisible-*.ext » beside « name.ext » (snippets, links).</summary>
    public static IReadOnlyList<string>? UnreadableCopies(string filePath) =>
        All(filePath, $"{Path.GetFileNameWithoutExtension(filePath)}.illisible-*{Path.GetExtension(filePath)}");
}

/// <summary>A category that can be synchronised between PCs.</summary>
public interface ISyncableCategory : DataLibrary.IDataCategory
{
    /// <summary>Whether two versions of one item can live side by side (false for the settings: the newest wins).</summary>
    bool SupportsSyncCopies { get; }

    /// <summary>False while its store can't be trusted (notes that failed to load, routines not started yet): the category
    /// is skipped, so an empty store is never read as « everything was removed ».</summary>
    bool CanSync { get; }

    /// <summary>When CanSync is false because another mechanism carries this category between PCs (the notes kept in
    /// the Obsidian vault travel with the vault's own synchronisation), a French sentence saying so; null otherwise.
    /// Such a category is not reported as a problem.</summary>
    string? SyncedElsewhere { get; }

    /// <summary>Names the copies of a damaged file that the store set aside before starting empty (empty when there are
    /// none, null when they can't be listed). When a new one appears, Pley Sync takes this category's items back from
    /// the other PCs instead of sending their removal: what a damaged file lost is never removed elsewhere, even after
    /// a restart.</summary>
    IReadOnlyList<string>? SyncRecoveryMarks { get; }

    /// <summary>This PC's items and entry; called off the interface thread (the category marshals to its store).</summary>
    SyncSnapshot TakeSyncSnapshot(bool includeSecretLooking, CancellationToken cancellationToken);

    /// <summary>Reads another PC's entry; null with a French reason when it can't be read at all.</summary>
    (SyncPayload? Payload, string? Problem) ReadSyncEntry(byte[] entry);

    /// <summary>Applies changes taken from <paramref name="payload"/>, in order, through the store's own methods.</summary>
    IReadOnlyList<SyncActionResult> ApplySync(SyncPayload payload, IReadOnlyList<SyncAction> actions, CancellationToken cancellationToken);
}
