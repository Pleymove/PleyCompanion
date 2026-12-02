//
//  SyncLedger.cs
//  PleyCompanion (Pley Sync)
//
//  How two PCs agree without a server. Each PC keeps a ledger: for every item it ever synchronised, the fingerprint of
//  its last version (empty once removed), when that version was made, on which PC, and the version it was made from.
//  Each PC publishes its ledger with its items in its own file of the shared folder, and reads the others' files.
//
//  For one item, the newest version wins (its time, then the PC's id, so every PC picks the same one), with two
//  exceptions that never lose anyone's work:
//    - both PCs changed the item since they last agreed: the newest takes the item's place and the other is kept
//      beside as a « (copie en conflit) » on the PC that made it (once, and it then synchronises like any new item);
//    - one PC removed the item while another changed it: the change wins, the item comes back.
//  A PC that joins a folder stamps what it already had as old (the folder's version wins, its own items are added).
//
//  Pure logic, no file: SyncEngine reads and writes the ledgers.
//

namespace OpenClicky.Core.Sync;

/// <summary>One item's last known version.</summary>
/// <param name="Hash">Its fingerprint; empty once removed (a tombstone, so the removal reaches the other PCs).</param>
/// <param name="ChangedAt">When this version was made (UTC).</param>
/// <param name="By">The id of the PC that made it.</param>
/// <param name="Base">The fingerprint it was made from (null for an item first seen), to tell a follow-up change from a
/// change made at the same time on two PCs.</param>
public sealed record LedgerEntry(string Hash, DateTimeOffset ChangedAt, string By, string? Base)
{
    public bool IsDeleted => Hash.Length == 0;

    /// <summary>Taken from another PC, but the store here keeps it under another identity: never removed elsewhere because
    /// it is missing here.</summary>
    public bool Ghost { get; init; }

    /// <summary>The versions before <see cref="Base"/>, newest first (short fingerprints, at most
    /// <see cref="SyncMerge.MaxEarlier"/>; null when none): a PC that missed several changes, or a change then a removal,
    /// still sees that the version it holds is an ancestor, not a change made at the same time.</summary>
    public IReadOnlyList<string>? Earlier { get; init; }
}

/// <summary>What to do with an item another PC published.</summary>
public enum SyncDecision
{
    /// <summary>Nothing (this PC's version is the newest, or the other PC's file lacks the item).</summary>
    None,
    /// <summary>Same content: only the ledger takes the other PC's stamp, so every PC holds the same one.</summary>
    Adopt,
    Put,
    PutKeepingCopy,
    Remove,
    /// <summary>Removed elsewhere but changed here: kept, and stamped again so it comes back on the other PCs.</summary>
    KeepMine,
}

/// <summary>What a scan of this PC's items changed in its ledger.</summary>
/// <param name="Changed">Items new or changed since the last scan.</param>
/// <param name="Removed">Items removed since the last scan (tombstones written).</param>
/// <param name="HeldRemovals">Removals not written because too many items disappeared at once (a damaged or emptied
/// store must not empty the other PCs): the person confirms or gets them back.</param>
public sealed record ScanResult(int Changed, int Removed, IReadOnlyList<string> HeldRemovals);

public static class SyncMerge
{
    /// <summary>A removal of at least this many items, and at least half of them, waits for the person's go.</summary>
    public const int MassRemovalThreshold = 10;

    /// <summary>How many versions before the one an item was made from are remembered.</summary>
    public const int MaxEarlier = 8;

    /// <summary>Length of a fingerprint in <see cref="LedgerEntry.Earlier"/> (64 bits are plenty to recognise an ancestor).</summary>
    public const int ShortHashLength = 16;

    /// <summary>Tombstones are forgotten after this long (a PC away longer may bring a removed item back).</summary>
    public static readonly TimeSpan TombstoneLifetime = TimeSpan.FromDays(180);

    /// <summary>Whether <paramref name="a"/> is newer than <paramref name="b"/>: its time, then its PC's id, then its
    /// fingerprint, so every PC orders two versions the same way.</summary>
    public static bool IsNewer(LedgerEntry a, LedgerEntry b)
    {
        if (a.ChangedAt != b.ChangedAt) return a.ChangedAt > b.ChangedAt;
        var by = string.CompareOrdinal(a.By, b.By);
        if (by != 0) return by > 0;
        return string.CompareOrdinal(a.Hash, b.Hash) > 0;
    }

    /// <summary>Brings the ledger up to date with this PC's items.</summary>
    /// <param name="ledger">The category's ledger, changed in place.</param>
    /// <param name="items">This PC's items now.</param>
    /// <param name="leftOut">Items kept here on purpose (they look like a key): neither published nor counted as removed.</param>
    /// <param name="joining">True the first time this category is scanned while other PCs already share it: what this PC
    /// already had is stamped as old, so the folder's versions win (and this PC's own items are still added there).</param>
    /// <param name="allowMassRemoval">The person confirmed a large removal.</param>
    public static ScanResult Scan(Dictionary<string, LedgerEntry> ledger, IReadOnlyList<SyncItem> items, IReadOnlyCollection<string> leftOut,
        string thisDevice, DateTimeOffset now, bool joining = false, bool allowMassRemoval = false)
    {
        var changed = 0;
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (!present.Add(item.Key)) continue;
            if (!ledger.TryGetValue(item.Key, out var known))
            {
                ledger[item.Key] = new LedgerEntry(item.Hash, joining ? DateTimeOffset.UnixEpoch : now, thisDevice, null);
                changed++;
            }
            else if (known.Hash != item.Hash)
            {
                ledger[item.Key] = Follow(known, item.Hash, now, thisDevice);
                changed++;
            }
            else if (known.Ghost)
            {
                // The item is here now under its identity: an ordinary item again.
                ledger[item.Key] = known with { Ghost = false };
            }
        }

        var live = ledger.Where(pair => !pair.Value.IsDeleted && !pair.Value.Ghost).ToList();
        var gone = live.Where(pair => !present.Contains(pair.Key) && !leftOut.Contains(pair.Key)).Select(pair => pair.Key).ToList();
        var held = new List<string>();
        var massive = gone.Count >= MassRemovalThreshold && gone.Count * 2 >= live.Count;
        // Everything gone at once (a store that failed to load reads as empty) is held too, however small. Under three
        // items, emptying a category is an ordinary removal (the last snippet deleted); a store that could not be read
        // is not synchronised at all (ISyncableCategory.CanSync).
        var emptied = items.Count == 0 && leftOut.Count == 0 && gone.Count >= 3;
        if ((massive || emptied) && !allowMassRemoval)
        {
            held.AddRange(gone);
            gone.Clear();
        }
        foreach (var key in gone) ledger[key] = Follow(ledger[key], "", now, thisDevice);

        // Old tombstones are forgotten, so the ledger stays bounded.
        foreach (var key in ledger.Where(pair => pair.Value.IsDeleted && now - pair.Value.ChangedAt > TombstoneLifetime).Select(pair => pair.Key).ToList())
            ledger.Remove(key);
        return new ScanResult(changed, gone.Count, held);
    }

    /// <summary>What to do with one item another PC published.</summary>
    /// <param name="mine">This PC's ledger entry for it, null when this PC never saw it.</param>
    /// <param name="remote">The other PC's entry.</param>
    /// <param name="remoteHasItem">Whether the other PC's file holds the item itself (a removed one needs none).</param>
    /// <param name="supportsCopies">Whether two versions can live side by side (not for a setting).</param>
    public static SyncDecision Decide(LedgerEntry? mine, LedgerEntry remote, bool remoteHasItem, bool supportsCopies)
    {
        if (!remote.IsDeleted && !remoteHasItem) return SyncDecision.None;
        if (mine is null) return remote.IsDeleted ? SyncDecision.Adopt : SyncDecision.Put;
        if (mine.Hash == remote.Hash) return IsNewer(remote, mine) ? SyncDecision.Adopt : SyncDecision.None;
        if (!IsNewer(remote, mine)) return SyncDecision.None;
        // Made from this PC's version, or from a later one (this PC missed some changes): a follow-up. Made from another
        // one while this PC changed it too: at the same time.
        var concurrent = !Follows(remote, mine.Hash);
        if (remote.IsDeleted) return concurrent && !mine.IsDeleted ? SyncDecision.KeepMine : SyncDecision.Remove;
        if (concurrent && !mine.IsDeleted && supportsCopies) return SyncDecision.PutKeepingCopy;
        return SyncDecision.Put;
    }

    /// <summary>This PC's entry stamped again (kept after a removal elsewhere, or a removal refused here): it is the
    /// newest now, made on top of the removal, so the other PCs take it back.</summary>
    public static LedgerEntry Restamp(LedgerEntry mine, LedgerEntry remote, string thisDevice, DateTimeOffset now) =>
        new(mine.Hash, After(remote, After(mine, now)), thisDevice, "") { Earlier = Bound(Lineage(mine).Concat(Lineage(remote))) };

    /// <summary>Whether <paramref name="entry"/> was made from the version <paramref name="hash"/>, directly or not.</summary>
    public static bool Follows(LedgerEntry entry, string hash) =>
        entry.Base == hash || (entry.Earlier?.Contains(Short(hash), StringComparer.Ordinal) ?? false);

    /// <summary>A new version made on top of <paramref name="previous"/> (empty <paramref name="hash"/>: a removal).</summary>
    private static LedgerEntry Follow(LedgerEntry previous, string hash, DateTimeOffset now, string thisDevice) =>
        new(hash, After(previous, now), thisDevice, previous.Hash) { Earlier = Bound(Lineage(previous)) };

    /// <summary>The versions an entry was made from, newest first, short.</summary>
    private static IEnumerable<string> Lineage(LedgerEntry entry)
    {
        if (entry.Base is { } basis) yield return Short(basis);
        foreach (var earlier in entry.Earlier ?? []) yield return earlier;
    }

    private static IReadOnlyList<string>? Bound(IEnumerable<string> lineage)
    {
        var bounded = lineage.Distinct(StringComparer.Ordinal).Take(MaxEarlier).ToArray();
        return bounded.Length == 0 ? null : bounded;
    }

    public static string Short(string hash) => hash.Length > ShortHashLength ? hash[..ShortHashLength] : hash;

    /// <summary>A change is always newer than the version it follows, even when this PC's clock is behind the other's.</summary>
    public static DateTimeOffset After(LedgerEntry previous, DateTimeOffset now) =>
        now > previous.ChangedAt ? now : previous.ChangedAt.AddMilliseconds(1);
}
