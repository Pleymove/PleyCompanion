//
//  ItemCategory.cs
//  PleyCompanion (Mes données)
//
//  The shared shape of a content category made of items with an identity (a note, a snippet, a link): exported as
//  one JSON entry, parsed back with each item checked, then compared with this PC's items.
//
//  An incoming item is « identical » when this PC has the same identity with the same content, or another item with
//  the same content (a note restored twice is not doubled); « new » when neither; a « conflict » when the identity is
//  here with other content. Restoring adds the new ones, skips the identical ones, and settles conflicts by the
//  duplicate policy. The store is only touched through its own methods, on its own thread (StoreThread).
//

using OpenClicky.Core.Sync;

namespace OpenClicky.Core.DataLibrary;

/// <summary>Runs an action on the thread that owns a store (the interface's dispatcher), and waits for it.</summary>
public delegate void StoreThread(Action action);

public static class StoreThreads
{
    /// <summary>The caller's own thread (tests, stores without thread affinity).</summary>
    public static StoreThread Inline { get; } = action => action();

    public static T Run<T>(this StoreThread thread, Func<T> function)
    {
        T result = default!;
        thread(() => result = function());
        return result;
    }
}

/// <summary>Items read from a backup entry, and those refused (French reasons).</summary>
public sealed record ParsedItems<T>(IReadOnlyList<T> Items, IReadOnlyList<string> Rejected, string? Problem = null);

public abstract class ItemCategory<T> : IDataCategory, ISyncableCategory where T : class
{
    protected ItemCategory(StoreThread storeThread) => StoreThread = storeThread;

    protected StoreThread StoreThread { get; }

    public abstract string Id { get; }
    public abstract string Title { get; }
    public abstract string Description { get; }
    public abstract string Glyph { get; }
    public virtual DataCategoryKind Kind => DataCategoryKind.Content;
    public bool CanBackUp => true;
    public virtual bool CanClear => true;
    public abstract string ClearWarning { get; }

    /// <summary>False when two versions of one item can't live side by side (a setting): « keep both » keeps this PC's.</summary>
    protected virtual bool SupportsKeepBoth => true;

    /// <summary>The entry this category writes (« notes/notes.json »).</summary>
    protected string EntryPath => $"{Id}/{Id}.json";

    /// <summary>The files measured for its size.</summary>
    protected abstract IReadOnlyList<string> Files { get; }

    /// <summary>This PC's items (run on the store's thread).</summary>
    protected abstract IReadOnlyList<T> CurrentItems();

    /// <summary>The entry's bytes for these items.</summary>
    protected abstract byte[] Serialize(IReadOnlyList<T> items);

    /// <summary>Reads an entry; every item is checked as if typed by hand. Never throws on bad content.</summary>
    protected abstract ParsedItems<T> Parse(byte[] bytes);

    /// <summary>Its identity (a note's id).</summary>
    protected abstract string KeyOf(T item);

    /// <summary>What makes two items the same for the person (title and text), compared without regard to identity.</summary>
    protected abstract string ContentOf(T item);

    /// <summary>Everything a restore can bring back (content plus favourite, keywords…): two items with the same identity
    /// are identical only when this matches, so « Remplacer » can recover a changed favourite or abbreviation.</summary>
    protected virtual string VersionOf(T item) => ContentOf(item);

    /// <summary>Its name in the preview.</summary>
    protected abstract string TitleOf(T item);

    /// <summary>The text searched for something that looks like a key.</summary>
    protected virtual string SensitiveTextOf(T item) => ContentOf(item);

    /// <summary>Adds an incoming item (store thread); false when the store refused it.</summary>
    protected abstract bool Add(T incoming, bool beside);

    /// <summary>Replaces this PC's item by the incoming one (store thread).</summary>
    protected abstract bool Replace(T mine, T incoming);

    private List<string>? restoreProblems;

    /// <summary>During a restore: a problem to show in its summary (a change kept in memory but not written…), said once.</summary>
    protected void ReportProblem(string problem) => restoreProblems?.Add(problem);

    /// <summary>Called on the store's thread before the first and after the last change of a restore (to write once).</summary>
    protected virtual void BeginRestore() { }
    protected virtual void EndRestore() { }

    /// <summary>Removes every item (store thread); how many went.</summary>
    protected abstract int RemoveAll();

    public virtual DataUsage Measure(CancellationToken cancellationToken)
    {
        var (bytes, _, complete) = DiskUsage.Measure(Files, cancellationToken);
        var count = StoreThread.Run(() => CurrentItems().Count);
        return new DataUsage(bytes, count, complete ? null : "Certains fichiers n’ont pas pu être mesurés");
    }

    public virtual CategoryExportResult Export(BackupWriter writer, CancellationToken cancellationToken)
    {
        var items = StoreThread.Run(CurrentItems);
        var leftOut = new List<string>();
        var kept = new List<T>();
        foreach (var item in items)
        {
            if (!writer.IncludeSecretLookingContent && SecretFilter.LooksLikeSecret(SensitiveTextOf(item)))
            {
                leftOut.Add($"{Title} : « {Shorten(TitleOf(item))} » semble contenir une clé ou un mot de passe, elle n’a pas été exportée.");
                continue;
            }
            kept.Add(item);
        }
        writer.Add(EntryPath, Serialize(kept));
        return new CategoryExportResult(kept.Count, leftOut);
    }

    private enum Fate { New, Identical, Conflict }

    private (List<(T Item, Fate Fate, T? Mine)> Plan, ParsedItems<T> Parsed)? Classify(BackupContents backup)
    {
        if (!backup.Contains(EntryPath)) return null;
        var bytes = backup.Read(EntryPath);
        if (bytes is null) return (new(), new ParsedItems<T>([], [], "Cette partie de la sauvegarde est trop volumineuse ou abîmée."));
        var parsed = Parse(bytes);
        if (parsed.Problem is not null) return (new(), parsed);
        var mine = StoreThread.Run(CurrentItems);
        var byKey = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var item in mine) byKey.TryAdd(KeyOf(item), item);
        var contents = mine.Select(ContentOf).ToHashSet(StringComparer.Ordinal);
        var plan = new List<(T, Fate, T?)>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in parsed.Items)
        {
            // The same identity twice in one backup: the first one counts.
            if (!seenKeys.Add(KeyOf(item))) continue;
            if (byKey.TryGetValue(KeyOf(item), out var existing))
                plan.Add((item, VersionOf(existing) == VersionOf(item) ? Fate.Identical : Fate.Conflict, existing));
            else
                plan.Add((item, contents.Contains(ContentOf(item)) ? Fate.Identical : Fate.New, null));
        }
        return (plan, parsed);
    }

    public CategoryPreview Preview(BackupContents backup, CancellationToken cancellationToken)
    {
        var classified = Classify(backup);
        if (classified is null) return new CategoryPreview(Id, Title, 0, 0, 0, 0, [], []);
        var (plan, parsed) = classified.Value;
        if (parsed.Problem is not null) return CategoryPreview.Failed(Id, Title, parsed.Problem);
        return new CategoryPreview(Id, Title, parsed.Items.Count,
            plan.Count(entry => entry.Fate == Fate.New),
            plan.Count(entry => entry.Fate == Fate.Identical),
            plan.Count(entry => entry.Fate == Fate.Conflict),
            parsed.Rejected,
            plan.Where(entry => entry.Fate != Fate.Identical).Take(5).Select(entry => Shorten(TitleOf(entry.Item))).ToList());
    }

    public CategoryRestoreResult Restore(BackupContents backup, DuplicatePolicy policy, CancellationToken cancellationToken)
    {
        var classified = Classify(backup);
        if (classified is null) return new CategoryRestoreResult(Id, Title, 0, 0, 0, []);
        var (plan, parsed) = classified.Value;
        if (parsed.Problem is not null) return new CategoryRestoreResult(Id, Title, 0, 0, 0, [parsed.Problem]);
        int added = 0, replaced = 0, skipped = 0;
        var problems = new List<string>(parsed.Rejected);
        if (policy == DuplicatePolicy.KeepBoth && !SupportsKeepBoth) policy = DuplicatePolicy.KeepMine;
        // One store call per item: the interface's dispatcher handles input between two changes, so a long restore
        // never freezes the window (Revue Codex). Begin and end stay single calls, for the stores that write once.
        restoreProblems = problems;
        try
        {
            StoreThread(BeginRestore);
            foreach (var (item, fate, existing) in plan)
            {
                if (cancellationToken.IsCancellationRequested) break;
                switch (fate)
                {
                    case Fate.Identical:
                    case Fate.Conflict when policy == DuplicatePolicy.KeepMine:
                        skipped++;
                        break;
                    case Fate.New:
                    case Fate.Conflict when policy == DuplicatePolicy.KeepBoth:
                        var beside = fate == Fate.Conflict;
                        if (StoreThread.Run(() => Add(item, beside))) added++;
                        else problems.Add($"« {Shorten(TitleOf(item))} » n’a pas pu être ajouté.");
                        break;
                    case Fate.Conflict:
                        if (StoreThread.Run(() => Replace(existing!, item))) replaced++;
                        else problems.Add($"« {Shorten(TitleOf(item))} » n’a pas pu être remplacé.");
                        break;
                }
            }
            StoreThread(EndRestore);
        }
        finally
        {
            restoreProblems = null;
        }
        problems = problems.Distinct().ToList();
        return new CategoryRestoreResult(Id, Title, added, replaced, skipped, problems);
    }

    public virtual DataClearResult Clear() => new(StoreThread.Run(RemoveAll));

    // MARK: - Pley Sync

    /// <summary>Removes one item for Pley Sync (store thread; notes go to the bin). False when this category can't, or the
    /// store refused: the item then stays, and comes back on the other PCs.</summary>
    protected virtual bool Remove(T mine) => false;

    private bool syncCopy;

    /// <summary>The mark of an item added beside another: <paramref name="restoreMark"/> (« (importé) ») in a restore,
    /// « (copie en conflit) » when Pley Sync keeps this PC's version of an item changed on two PCs.</summary>
    protected string BesideMark(string restoreMark) => syncCopy ? "(copie en conflit)" : restoreMark;

    public bool SupportsSyncCopies => SupportsKeepBoth;

    public virtual bool CanSync => true;

    public virtual string? SyncedElsewhere => null;

    public virtual IReadOnlyList<string>? SyncRecoveryMarks => [];

    public SyncSnapshot TakeSyncSnapshot(bool includeSecretLooking, CancellationToken cancellationToken)
    {
        var items = StoreThread.Run(CurrentItems);
        var kept = new List<T>();
        var leftOut = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = KeyOf(item);
            if (!seen.Add(key)) continue;
            if (!includeSecretLooking && SecretFilter.LooksLikeSecret(SensitiveTextOf(item)))
            {
                leftOut.Add(key);
                continue;
            }
            kept.Add(item);
        }
        return new SyncSnapshot(kept.Select(SyncItemOf).ToList(), leftOut, Serialize(kept));
    }

    private SyncItem SyncItemOf(T item) => new(KeyOf(item), SyncHash.Of(VersionOf(item)), Shorten(TitleOf(item)));

    private sealed class ItemPayload(Dictionary<string, T> values, Dictionary<string, SyncItem> items, IReadOnlyList<string> rejected) : SyncPayload
    {
        public Dictionary<string, T> Values { get; } = values;
        public override IReadOnlyDictionary<string, SyncItem> Items { get; } = items;
        public override IReadOnlyList<string> Rejected { get; } = rejected;
    }

    public (SyncPayload? Payload, string? Problem) ReadSyncEntry(byte[] entry)
    {
        var parsed = Parse(entry);
        if (parsed.Problem is not null) return (null, parsed.Problem);
        var values = new Dictionary<string, T>(StringComparer.Ordinal);
        var items = new Dictionary<string, SyncItem>(StringComparer.Ordinal);
        foreach (var item in parsed.Items)
        {
            // The same identity twice: the first one counts, as in a restore.
            if (!values.TryAdd(KeyOf(item), item)) continue;
            items[KeyOf(item)] = SyncItemOf(item);
        }
        return (new ItemPayload(values, items, parsed.Rejected), null);
    }

    public IReadOnlyList<SyncActionResult> ApplySync(SyncPayload payload, IReadOnlyList<SyncAction> actions, CancellationToken cancellationToken)
    {
        if (payload is not ItemPayload own) throw new ArgumentException("A payload read by another category.", nameof(payload));
        var results = new List<SyncActionResult>();
        if (actions.Count == 0) return results;
        var problems = new List<string>();
        restoreProblems = problems;
        try
        {
            StoreThread(BeginRestore);
            var mine = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var item in StoreThread.Run(CurrentItems)) mine.TryAdd(KeyOf(item), item);
            foreach (var action in actions)
            {
                if (cancellationToken.IsCancellationRequested) break;
                mine.TryGetValue(action.Key, out var existing);
                if (action.Kind == SyncActionKind.Remove)
                {
                    var removed = existing is null || StoreThread.Run(() => Remove(existing));
                    results.Add(new SyncActionResult(action.Key, removed, removed ? null : $"« {Shorten(TitleOf(existing!))} » n’a pas pu être supprimé ici."));
                    continue;
                }
                if (!own.Values.TryGetValue(action.Key, out var incoming))
                {
                    results.Add(new SyncActionResult(action.Key, false, "Un élément annoncé par un autre PC manque dans son fichier."));
                    continue;
                }
                if (action.Kind == SyncActionKind.PutKeepingCopy && existing is not null && SupportsKeepBoth)
                {
                    // This PC's version stays beside as a copy before the other PC's takes its place; never one without the other.
                    syncCopy = true;
                    bool copied;
                    try { copied = StoreThread.Run(() => Add(existing, beside: true)); }
                    finally { syncCopy = false; }
                    if (!copied)
                    {
                        results.Add(new SyncActionResult(action.Key, false, $"« {Shorten(TitleOf(existing))} » a changé sur deux PC et sa copie n’a pas pu être gardée."));
                        continue;
                    }
                }
                var done = existing is null ? StoreThread.Run(() => Add(incoming, beside: false)) : StoreThread.Run(() => Replace(existing, incoming));
                results.Add(new SyncActionResult(action.Key, done, done ? null : $"« {Shorten(TitleOf(incoming))} » n’a pas pu être mis à jour ici."));
            }
            StoreThread(EndRestore);
        }
        finally
        {
            restoreProblems = null;
        }
        // An item the store saved under another identity (an id already taken) is said: the engine never removes it elsewhere.
        var after = StoreThread.Run(() => CurrentItems().Select(KeyOf).ToHashSet(StringComparer.Ordinal));
        for (var index = 0; index < results.Count; index++)
        {
            var result = results[index];
            // One result per action, in order, until a cancellation stops the loop.
            var wanted = actions[index].Kind != SyncActionKind.Remove;
            if (result.Succeeded && wanted && !after.Contains(result.Key)) results[index] = result with { KeyMissing = true };
        }
        foreach (var problem in problems.Distinct()) results.Add(new SyncActionResult("", true, problem));
        return results;
    }

    protected static string Shorten(string text)
    {
        var line = (text ?? "").Split('\n')[0].Trim();
        if (line.Length == 0) return "Sans titre";
        return line.Length <= 50 ? line : line[..47] + "…";
    }
}
