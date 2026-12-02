using OpenClicky.Core.Sync;
using Xunit;

namespace OpenClicky.Core.Tests.Sync;

public sealed class SyncMergeTests
{
    private const string Me = "11111111111111111111111111111111";
    private const string Other = "22222222222222222222222222222222";
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly string H1 = SyncHash.Of("un");
    private static readonly string H2 = SyncHash.Of("deux");
    private static readonly string H3 = SyncHash.Of("trois");

    private static Dictionary<string, LedgerEntry> Ledger(params (string Key, LedgerEntry Entry)[] entries) =>
        entries.ToDictionary(entry => entry.Key, entry => entry.Entry, StringComparer.Ordinal);

    [Fact]
    public void ScanStampsNewChangedAndRemovedItems()
    {
        var ledger = Ledger(("a", new LedgerEntry(H1, T0, Me, null)), ("b", new LedgerEntry(H1, T0, Me, null)));
        var now = T0.AddMinutes(5);
        var result = SyncMerge.Scan(ledger, [new SyncItem("a", H2, "A"), new SyncItem("c", H3, "C")], [], Me, now);
        Assert.Equal(2, result.Changed);
        Assert.Equal(1, result.Removed);
        Assert.Equal(new LedgerEntry(H2, now, Me, H1), ledger["a"]);
        Assert.Equal(new LedgerEntry(H3, now, Me, null), ledger["c"]);
        Assert.True(ledger["b"].IsDeleted);
        Assert.Equal(H1, ledger["b"].Base);
    }

    [Fact]
    public void JoiningStampsWhatThisPcHadAsOld()
    {
        var ledger = Ledger();
        SyncMerge.Scan(ledger, [new SyncItem("a", H1, "A")], [], Me, T0, joining: true);
        Assert.Equal(DateTimeOffset.UnixEpoch, ledger["a"].ChangedAt);
    }

    [Fact]
    public void LeftOutItemsAreNeitherPublishedNorRemoved()
    {
        var ledger = Ledger(("secret", new LedgerEntry(H1, T0, Me, null)));
        var result = SyncMerge.Scan(ledger, [], ["secret"], Me, T0.AddMinutes(1));
        Assert.Equal(0, result.Removed);
        Assert.False(ledger["secret"].IsDeleted);
    }

    [Fact]
    public void AMassRemovalIsHeldUntilConfirmed()
    {
        var ledger = Ledger(Enumerable.Range(0, 12).Select(i => ($"n{i}", new LedgerEntry(H1, T0, Me, null))).ToArray());
        var keep = new[] { new SyncItem("n0", H1, "0") };
        var held = SyncMerge.Scan(ledger, keep, [], Me, T0.AddMinutes(1));
        Assert.Equal(11, held.HeldRemovals.Count);
        Assert.Equal(0, held.Removed);
        Assert.DoesNotContain(ledger.Values, entry => entry.IsDeleted);

        var confirmed = SyncMerge.Scan(ledger, keep, [], Me, T0.AddMinutes(2), allowMassRemoval: true);
        Assert.Equal(11, confirmed.Removed);
        Assert.Empty(confirmed.HeldRemovals);
    }

    [Fact]
    public void AnEmptiedStoreIsHeldEvenWhenSmall()
    {
        var ledger = Ledger(("a", new LedgerEntry(H1, T0, Me, null)), ("b", new LedgerEntry(H1, T0, Me, null)), ("c", new LedgerEntry(H1, T0, Me, null)));
        var result = SyncMerge.Scan(ledger, [], [], Me, T0.AddMinutes(1));
        Assert.Equal(3, result.HeldRemovals.Count);
        Assert.DoesNotContain(ledger.Values, entry => entry.IsDeleted);
    }

    [Fact]
    public void AFewRemovalsAreSentAtOnce()
    {
        var ledger = Ledger(Enumerable.Range(0, 12).Select(i => ($"n{i}", new LedgerEntry(H1, T0, Me, null))).ToArray());
        var items = Enumerable.Range(3, 9).Select(i => new SyncItem($"n{i}", H1, "")).ToList();
        var result = SyncMerge.Scan(ledger, items, [], Me, T0.AddMinutes(1));
        Assert.Equal(3, result.Removed);
        Assert.Empty(result.HeldRemovals);
    }

    [Fact]
    public void OldTombstonesAreForgotten()
    {
        var ledger = Ledger(("old", new LedgerEntry("", T0, Me, H1)), ("recent", new LedgerEntry("", T0.AddDays(100), Me, H1)));
        SyncMerge.Scan(ledger, [], [], Me, T0.AddDays(200));
        Assert.False(ledger.ContainsKey("old"));
        Assert.True(ledger.ContainsKey("recent"));
    }

    [Fact]
    public void AChangeIsNewerThanTheVersionItFollowsEvenWithAClockBehind()
    {
        var ahead = new LedgerEntry(H1, T0.AddHours(2), Other, null);
        var ledger = Ledger(("a", ahead));
        SyncMerge.Scan(ledger, [new SyncItem("a", H2, "A")], [], Me, T0);
        Assert.True(SyncMerge.IsNewer(ledger["a"], ahead));
        Assert.Equal(H1, ledger["a"].Base);
    }

    [Fact]
    public void AnItemNeverSeenIsAdded()
    {
        Assert.Equal(SyncDecision.Put, SyncMerge.Decide(null, new LedgerEntry(H1, T0, Other, null), true, true));
        Assert.Equal(SyncDecision.Adopt, SyncMerge.Decide(null, new LedgerEntry("", T0, Other, H1), false, true));
        // Announced but missing from the file: nothing.
        Assert.Equal(SyncDecision.None, SyncMerge.Decide(null, new LedgerEntry(H1, T0, Other, null), false, true));
    }

    [Fact]
    public void AFollowUpReplacesAndAnOlderVersionDoesNothing()
    {
        var mine = new LedgerEntry(H1, T0, Me, null);
        Assert.Equal(SyncDecision.Put, SyncMerge.Decide(mine, new LedgerEntry(H2, T0.AddMinutes(1), Other, H1), true, true));
        Assert.Equal(SyncDecision.None, SyncMerge.Decide(mine, new LedgerEntry(H2, T0.AddMinutes(-1), Other, null), true, true));
        Assert.Equal(SyncDecision.Adopt, SyncMerge.Decide(mine, new LedgerEntry(H1, T0.AddMinutes(1), Other, null), true, true));
        Assert.Equal(SyncDecision.None, SyncMerge.Decide(mine, mine, true, true));
    }

    [Fact]
    public void TwoChangesAtOnceKeepBothVersions()
    {
        var mine = new LedgerEntry(H2, T0.AddMinutes(1), Me, H1);
        var theirs = new LedgerEntry(H3, T0.AddMinutes(2), Other, H1);
        Assert.Equal(SyncDecision.PutKeepingCopy, SyncMerge.Decide(mine, theirs, true, supportsCopies: true));
        // A setting can't be doubled: the newest wins.
        Assert.Equal(SyncDecision.Put, SyncMerge.Decide(mine, theirs, true, supportsCopies: false));
        // On the other PC, this PC's older change does nothing: the copy is made once, by the PC that loses.
        Assert.Equal(SyncDecision.None, SyncMerge.Decide(theirs, mine, true, true));
    }

    [Fact]
    public void ARemovalFollowsUnlessTheItemChangedHere()
    {
        var mine = new LedgerEntry(H1, T0, Me, null);
        Assert.Equal(SyncDecision.Remove, SyncMerge.Decide(mine, new LedgerEntry("", T0.AddMinutes(1), Other, H1), false, true));
        var changed = new LedgerEntry(H2, T0.AddMinutes(1), Me, H1);
        Assert.Equal(SyncDecision.KeepMine, SyncMerge.Decide(changed, new LedgerEntry("", T0.AddMinutes(2), Other, H1), false, true));
        // Removed here, changed there: the change comes back.
        var removed = new LedgerEntry("", T0.AddMinutes(1), Me, H1);
        Assert.Equal(SyncDecision.Put, SyncMerge.Decide(removed, new LedgerEntry(H2, T0.AddMinutes(2), Other, H1), true, true));
    }

    [Fact]
    public void AKeptItemIsStampedAfterTheRemovalSoItComesBack()
    {
        var mine = new LedgerEntry(H2, T0.AddMinutes(1), Me, H1);
        var removal = new LedgerEntry("", T0.AddMinutes(10), Other, H1);
        var kept = SyncMerge.Restamp(mine, removal, Me, T0.AddMinutes(5));
        Assert.True(SyncMerge.IsNewer(kept, removal));
        // On the PC that removed it, it is a follow-up of the removal: put back, no copy.
        Assert.Equal(SyncDecision.Put, SyncMerge.Decide(removal, kept, true, true));
    }

    [Fact]
    public void APcThatMissedSeveralChangesFollowsThemWithoutConflict()
    {
        // Revue Codex : B kept H1 while A made H2, then H3, then removed the item. None of it is a change made at the same time.
        var agreed = new LedgerEntry(H1, T0, Me, null);
        var onA = Ledger(("a", agreed), ("other", new LedgerEntry(H1, T0, Other, null)));
        var still = new SyncItem("other", H1, "");
        SyncMerge.Scan(onA, [new SyncItem("a", H2, ""), still], [], Other, T0.AddMinutes(1));
        SyncMerge.Scan(onA, [new SyncItem("a", H3, ""), still], [], Other, T0.AddMinutes(2));
        Assert.Equal(SyncDecision.Put, SyncMerge.Decide(agreed, onA["a"], true, supportsCopies: true));
        SyncMerge.Scan(onA, [still], [], Other, T0.AddMinutes(3));
        Assert.True(onA["a"].IsDeleted);
        Assert.Equal(SyncDecision.Remove, SyncMerge.Decide(agreed, onA["a"], false, true));

        // A real change on B, from H1, is still at the same time as A's.
        var changedOnB = new LedgerEntry(H2, T0.AddMinutes(1), Me, H1);
        Assert.Equal(SyncDecision.KeepMine, SyncMerge.Decide(changedOnB with { Hash = SyncHash.Of("quatre") }, onA["a"], false, true));
    }

    [Fact]
    public void TheVersionsBeforeAreBounded()
    {
        var ledger = Ledger(("a", new LedgerEntry(H1, T0, Me, null)));
        for (var i = 0; i < 20; i++) SyncMerge.Scan(ledger, [new SyncItem("a", SyncHash.Of($"v{i}"), "")], [], Me, T0.AddMinutes(i + 1));
        Assert.Equal(SyncMerge.MaxEarlier, ledger["a"].Earlier!.Count);
        Assert.All(ledger["a"].Earlier!, hash => Assert.Equal(SyncMerge.ShortHashLength, hash.Length));
        // Too far back: treated as a change at the same time (a copy is kept, nothing is lost).
        Assert.Equal(SyncDecision.PutKeepingCopy, SyncMerge.Decide(new LedgerEntry(H1, T0, Me, null), ledger["a"] with { By = Other }, true, true));
    }

    [Fact]
    public void AKeptItemRemembersWhereItComesFrom()
    {
        var mine = new LedgerEntry(H2, T0.AddMinutes(1), Me, H1);
        var removal = new LedgerEntry("", T0.AddMinutes(10), Other, H1);
        var kept = SyncMerge.Restamp(mine, removal, Me, T0.AddMinutes(5));
        // A third PC that still holds H1 takes the kept version as a follow-up, without a copy.
        Assert.Equal(SyncDecision.Put, SyncMerge.Decide(new LedgerEntry(H1, T0, Other, null), kept, true, true));
    }

    [Fact]
    public void EveryPcOrdersTwoVersionsTheSameWay()
    {
        var a = new LedgerEntry(H1, T0, Me, null);
        var b = new LedgerEntry(H2, T0, Other, null);
        Assert.NotEqual(SyncMerge.IsNewer(a, b), SyncMerge.IsNewer(b, a));
    }
}
