//
//  SyncEngine.cs
//  PleyCompanion (Pley Sync)
//
//  Synchronises the chosen categories of « Mes données » (notes, snippets, quicklinks, dictation words, routines, and the
//  settings if the person ticks them) between the person's PCs, through a folder they already synchronise themselves:
//  OneDrive, Dropbox, Google Drive, a NAS share, Syncthing, a USB key… No account, no server, nothing to pay.
//
//  The folder (« PleyCompanion Sync ») holds:
//      pleysync.json              the salt and rounds of the passphrase's key, and a sealed check of the key
//      appareils\<id>.pleysync    one file per PC, written only by that PC: its items and its ledger, encrypted
//  Each PC writes only its own file, so the storage service never has two PCs writing the same file (no « conflict
//  copies » of the service's own). A synchronisation: scan this PC's items (SyncMerge.Scan), read the files the other PCs
//  changed, decide item by item (SyncMerge.Decide), apply through the categories (the stores' own rules), then write this
//  PC's file again if anything in it changed. Local state: %LOCALAPPDATA%\PleyCompanion\sync (etat.json, cle.dat).
//
//  Blocking, never on the interface thread: the Windows module runs it in a task. One synchronisation at a time.
//

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Sync;

/// <summary>A PC of the folder, as the window lists it.</summary>
public sealed record SyncDevice(string Id, string Name, DateTimeOffset? WrittenAt, string? AppVersion, bool IsThisPc, string? Problem = null);

/// <summary>Removals not sent because many items disappeared at once from this PC.</summary>
public sealed record HeldRemoval(string CategoryId, string Title, int Count);

/// <summary>What one synchronisation did.</summary>
public sealed record SyncReport
{
    public required DateTimeOffset At { get; init; }
    /// <summary>Why it could not run at all (French), null when it ran.</summary>
    public string? Problem { get; init; }
    /// <summary>Another synchronisation was already running: nothing was done.</summary>
    public bool Skipped { get; init; }
    public int Added { get; init; }
    public int Updated { get; init; }
    public int Removed { get; init; }
    public int Copies { get; init; }
    /// <summary>Items changed on this PC and sent to the folder.</summary>
    public int Sent { get; init; }
    public IReadOnlyList<string> Problems { get; init; } = [];
    public IReadOnlyList<HeldRemoval> Held { get; init; } = [];

    public bool Succeeded => Problem is null && !Skipped;

    public string Summary
    {
        get
        {
            if (Skipped) return "Une synchronisation est déjà en cours.";
            if (Problem is not null) return Problem;
            var parts = new List<string>();
            if (Added > 0) parts.Add(Added == 1 ? "1 élément ajouté" : $"{Added} éléments ajoutés");
            if (Updated > 0) parts.Add(Updated == 1 ? "1 mis à jour" : $"{Updated} mis à jour");
            if (Removed > 0) parts.Add(Removed == 1 ? "1 supprimé" : $"{Removed} supprimés");
            if (Copies > 0) parts.Add(Copies == 1 ? "1 copie en conflit gardée" : $"{Copies} copies en conflit gardées");
            if (Sent > 0) parts.Add(Sent == 1 ? "1 changement envoyé" : $"{Sent} changements envoyés");
            var text = parts.Count == 0 ? "Tout est à jour." : "Synchronisé : " + string.Join(", ", parts) + ".";
            if (Held.Count > 0) text += " Des suppressions attendent votre accord.";
            if (Problems.Count > 0) text += Problems.Count == 1 ? " 1 problème." : $" {Problems.Count} problèmes.";
            return text;
        }
    }
}

/// <summary>What connecting this PC to a folder did.</summary>
/// <param name="Joined">True when the folder already existed (this PC joined the others), false when it was created.</param>
public sealed record SyncSetupResult(bool Succeeded, string? Problem, bool Joined = false);

public sealed class SyncEngine
{
    public const string FolderName = "PleyCompanion Sync";
    public const string HeaderFileName = "pleysync.json";
    public const string DevicesFolderName = "appareils";
    public const string DeviceExtension = ".pleysync";
    public const string HeaderFormat = "pleycompanion-sync";
    public const string DeviceFormat = "pleycompanion-sync-device";
    public const int FormatVersion = 1;
    public const int MaxRemoteEntries = 200_000;

    /// <summary>Damaged-file copies remembered per category (older ones are long handled).</summary>
    public const int MaxRecoveryMarks = 10;

    /// <summary>How long a recovery keeps reading every other PC's file while one stays unreadable.</summary>
    public static readonly TimeSpan PendingRecoveryLifetime = TimeSpan.FromDays(7);

    private static readonly byte[] CheckText = "pleycompanion-sync-check"u8.ToArray();

    private readonly Preferences preferences;
    private readonly Func<IReadOnlyList<ISyncableCategory>> categories;
    private readonly ISyncKeyProtector protector;
    private readonly Func<DateTimeOffset> now;
    private readonly object gate = new();
    private readonly HashSet<string> confirmedRemovals = new(StringComparer.Ordinal);
    private readonly HashSet<string> recoveries = new(StringComparer.Ordinal);

    /// <param name="categories">The categories of « Mes données » that can be synchronised (read at each synchronisation).</param>
    /// <param name="protector">Keeps the folder's key on this PC (DPAPI in the app).</param>
    /// <param name="stateDirectory">%LOCALAPPDATA%\PleyCompanion\sync by default.</param>
    public SyncEngine(Preferences preferences, Func<IReadOnlyList<ISyncableCategory>> categories, ISyncKeyProtector protector,
        string? stateDirectory = null, string? appVersion = null, Func<DateTimeOffset>? now = null)
    {
        this.preferences = preferences;
        this.categories = categories;
        this.protector = protector;
        StateDirectory = stateDirectory ?? DefaultStateDirectory;
        AppVersion = appVersion;
        this.now = now ?? (() => DateTimeOffset.UtcNow);
    }

    public static string DefaultStateDirectory => Path.Combine(OpenClickyPaths.AppDataDirectory, "sync");

    public string StateDirectory { get; }
    public string? AppVersion { get; }

    /// <summary>The passphrase's rounds for a new folder (tests use fewer).</summary>
    public int Iterations { get; init; } = SyncCrypto.DefaultIterations;

    private string KeyPath => Path.Combine(StateDirectory, "cle.dat");
    private string StatePath => Path.Combine(StateDirectory, "etat.json");

    /// <summary>The synchronised folder (« …\PleyCompanion Sync »), null when off.</summary>
    public string? FolderPath => SyncSettings.IsEnabled(preferences) ? preferences.GetString(SyncSettings.FolderKey) : null;

    public bool IsConfigured => FolderPath is not null && File.Exists(KeyPath);

    public SyncReport? LastReport { get; private set; }

    /// <summary>After every synchronisation that ran (any thread).</summary>
    public event Action<SyncReport>? Synced;

    /// <summary>The folder Pley Sync uses inside the one the person chose (the chosen folder itself when it already is one).</summary>
    public static string ResolveFolder(string chosen) =>
        File.Exists(Path.Combine(chosen, HeaderFileName)) ? chosen : Path.Combine(chosen, FolderName);

    /// <summary>Whether the chosen folder already holds a Pley Sync folder (this PC will join it).</summary>
    public static bool HasSyncFolder(string chosen) => File.Exists(Path.Combine(ResolveFolder(chosen), HeaderFileName));

    // MARK: - Connecting and leaving

    /// <summary>Connects this PC: joins the Pley Sync folder found in <paramref name="chosenFolder"/> (the passphrase must be
    /// that folder's), or creates one there. Turns the synchronisation on; the first one runs right after.</summary>
    public SyncSetupResult Connect(string chosenFolder, string passphrase)
    {
        if (SyncCrypto.CheckPassphrase(passphrase) is { } weak) return new(false, weak);
        if (string.IsNullOrWhiteSpace(chosenFolder) || !Path.IsPathFullyQualified(chosenFolder) || !Directory.Exists(chosenFolder))
            return new(false, "Choisissez un dossier qui existe sur ce PC.");
        lock (gate)
        {
            try
            {
                var folder = ResolveFolder(Path.GetFullPath(chosenFolder));
                var headerPath = Path.Combine(folder, HeaderFileName);
                byte[] key;
                string folderId;
                var joined = File.Exists(headerPath);
                if (joined)
                {
                    var header = ReadHeader(folder, out var problem);
                    if (header is null) return new(false, problem);
                    key = SyncCrypto.DeriveKey(passphrase, header.Salt, header.Iterations);
                    if (!CheckKey(header, key)) return new(false, "Cette phrase secrète n’est pas celle de ce dossier. Tapez celle choisie sur votre premier PC.");
                    folderId = header.FolderId;
                }
                else
                {
                    folderId = Guid.NewGuid().ToString("N");
                    var salt = SyncCrypto.NewSalt();
                    key = SyncCrypto.DeriveKey(passphrase, salt, Iterations);
                    Directory.CreateDirectory(Path.Combine(folder, DevicesFolderName));
                    var header = new JsonObject
                    {
                        ["format"] = HeaderFormat,
                        ["version"] = FormatVersion,
                        ["folderId"] = folderId,
                        ["kdf"] = "pbkdf2-sha256",
                        ["iterations"] = Iterations,
                        ["salt"] = Convert.ToBase64String(salt),
                        ["check"] = Convert.ToBase64String(SyncCrypto.Seal(key, CheckText, "check:" + folderId)),
                    };
                    AtomicFile.WriteAllBytes(headerPath, JsonSerializer.SerializeToUtf8Bytes(header, new JsonSerializerOptions { WriteIndented = true }));
                }
                Directory.CreateDirectory(Path.Combine(folder, DevicesFolderName));
                Directory.CreateDirectory(StateDirectory);
                AtomicFile.WriteAllBytes(KeyPath, protector.Protect(key));
                // A new ledger: this PC's items are scanned again, and joined as old when the folder already has others.
                SaveState(new SyncState { DeviceId = Guid.NewGuid().ToString("N"), FolderId = folderId });
                devices = null;
                preferences.Set(SyncSettings.FolderKey, folder);
                if (!preferences.Contains(SyncSettings.CategoriesKey)) preferences.Set(SyncSettings.CategoriesKey, SyncSettings.DefaultCategories);
                preferences.Set(SyncSettings.EnabledKey, true);
                AppLog.Write(joined ? "sync: joined a folder" : "sync: created a folder");
                return new(true, null, joined);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
            {
                AppLog.Write($"sync: connecting failed: {error.GetType().Name}");
                return new(false, "Le dossier n’a pas pu être préparé (accès refusé ou disque plein).");
            }
        }
    }

    /// <summary>Turns the synchronisation off on this PC: forgets its key and ledger and, unless told otherwise, removes
    /// its file from the folder. Nothing else changes: the items stay on this PC and on the others.</summary>
    public void Stop(bool removeThisPcFromFolder = true)
    {
        lock (gate)
        {
            var folder = preferences.GetString(SyncSettings.FolderKey);
            var state = LoadState();
            preferences.Set(SyncSettings.EnabledKey, false);
            preferences.Remove(SyncSettings.FolderKey);
            if (removeThisPcFromFolder && folder is not null && state?.DeviceId is { } deviceId) TryDelete(DevicePath(folder, deviceId));
            TryDelete(KeyPath);
            TryDelete(StatePath);
            LastReport = null;
            devices = null;
            lastSync = null;
            AppLog.Write("sync: stopped");
        }
    }

    /// <summary>The held removals of a category are sent at the next synchronisation.</summary>
    public void ConfirmRemovals(string categoryId)
    {
        lock (confirmedRemovals) confirmedRemovals.Add(categoryId);
    }

    /// <summary>The held removals of a category are dropped: the items come back from the other PCs at the next synchronisation.</summary>
    public void RecoverRemovals(string categoryId)
    {
        lock (confirmedRemovals) recoveries.Add(categoryId);
    }

    private volatile IReadOnlyList<SyncDevice>? devices;
    private DateTimeOffset? lastSync;

    /// <summary>This PC and the others the folder had at the last synchronisation. Read from the disk once, then kept
    /// up to date by each synchronisation (the window calls it on the interface thread).</summary>
    public IReadOnlyList<SyncDevice> Devices()
    {
        if (devices is { } known) return known;
        var state = LoadState();
        lastSync = state?.LastSync;
        return devices = DevicesOf(state);
    }

    private List<SyncDevice> DevicesOf(SyncState? state)
    {
        var list = new List<SyncDevice>();
        if (state is null) return list;
        list.Add(new SyncDevice(state.DeviceId, SyncSettings.DeviceName(preferences), state.LastWrittenAt, AppVersion, IsThisPc: true));
        foreach (var (id, remote) in state.Remotes.OrderBy(pair => pair.Value.Name, StringComparer.CurrentCultureIgnoreCase))
            list.Add(new SyncDevice(id, remote.Name ?? "PC sans nom", remote.WrittenAt, remote.AppVersion, IsThisPc: false, remote.Problem));
        return list;
    }

    // MARK: - Synchronising

    /// <summary>One synchronisation. <paramref name="force"/> reads every other PC's file again, changed or not.</summary>
    public SyncReport SyncNow(bool force = false, CancellationToken cancellationToken = default)
    {
        if (!Monitor.TryEnter(gate)) return new SyncReport { At = now(), Skipped = true };
        try
        {
            var report = Run(force, cancellationToken);
            LastReport = report;
            if (report.Problem is not null) AppLog.Write($"sync: not run ({report.Problem.Length} chars of reason)");
            try { Synced?.Invoke(report); }
            catch (Exception error) { AppLog.Write($"sync: a listener failed: {error.GetType().Name}"); }
            return report;
        }
        finally
        {
            Monitor.Exit(gate);
        }
    }

    private sealed record RemoteFile(string Id, string Path, long Length, DateTime Modified, bool Changed)
    {
        public JsonObject? Document { get; set; }
        public string? Problem { get; set; }
    }

    private SyncReport Run(bool force, CancellationToken cancellationToken)
    {
        var at = now();
        SyncReport Failed(string problem) => new() { At = at, Problem = problem };
        var folder = FolderPath;
        if (folder is null) return Failed("La synchronisation est désactivée.");
        if (!Directory.Exists(folder)) return Failed("Le dossier de synchronisation est introuvable. Vérifiez que le disque est branché ou que le service de stockage est ouvert.");
        var header = ReadHeader(folder, out var headerProblem);
        if (header is null) return Failed(headerProblem!);
        var state = LoadState();
        var key = LoadKey();
        if (state is null || key is null) return Failed("Ce PC doit être reconnecté au dossier : tapez de nouveau la phrase secrète.");
        if (header.FolderId != state.FolderId || !CheckKey(header, key))
            return Failed("Le dossier de synchronisation a été recréé avec une autre phrase secrète : reconnectez ce PC.");

        var problems = new List<string>();
        var held = new List<HeldRemoval>();
        int added = 0, updated = 0, removed = 0, copies = 0, sent = 0;
        var includeSecrets = preferences.GetBool(SyncSettings.IncludeSecretLookingKey);
        var chosenIds = SyncSettings.Categories(preferences);
        var available = categories().Where(category => chosenIds.Contains(category.Id)).ToList();
        var chosen = available.Where(category => category.CanSync).ToList();
        // A category no longer chosen forgets its ledger: chosen again later, it joins like a new PC.
        foreach (var id in state.Categories.Keys.Where(id => !chosenIds.Contains(id)).ToList()) state.Categories.Remove(id);

        try
        {
            // The other PCs' files: read when changed since the last time (or always when forced).
            var devicesFolder = Path.Combine(folder, DevicesFolderName);
            Directory.CreateDirectory(devicesFolder);
            var remotes = new List<RemoteFile>();
            foreach (var path in Directory.EnumerateFiles(devicesFolder, "*" + DeviceExtension))
            {
                var id = Path.GetFileNameWithoutExtension(path);
                if (id == state.DeviceId || !IsDeviceId(id)) continue;
                var info = new FileInfo(path);
                var changed = force || !state.Remotes.TryGetValue(id, out var known) || known.Retry
                    || known.Length != info.Length || known.Modified != info.LastWriteTimeUtc;
                remotes.Add(new RemoteFile(id, path, info.Length, info.LastWriteTimeUtc, changed));
            }
            remotes.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            foreach (var remote in remotes.Where(remote => remote.Changed))
            {
                cancellationToken.ThrowIfCancellationRequested();
                remote.Document = ReadDevice(remote, key, header.FolderId, out var problem);
                remote.Problem = problem;
            }
            // PCs whose file is gone left the folder.
            foreach (var id in state.Remotes.Keys.Where(id => remotes.All(remote => remote.Id != id)).ToList()) state.Remotes.Remove(id);

            bool RemotesShare(string categoryId) => remotes.Any(remote =>
                (remote.Document?["categories"] as JsonObject)?[categoryId] is JsonObject
                || (remote.Document is null && state.Remotes.TryGetValue(remote.Id, out var known) && known.Categories.Contains(categoryId)));

            // 1. This PC's changes since the last synchronisation.
            var snapshots = new Dictionary<string, SyncSnapshot>(StringComparer.Ordinal);
            var mergeAll = new HashSet<string>(StringComparer.Ordinal);
            foreach (var category in chosen)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var starting = !state.Categories.TryGetValue(category.Id, out var ledger);
                ledger ??= state.Categories[category.Id] = new Dictionary<string, LedgerEntry>(StringComparer.Ordinal);
                var snapshot = category.TakeSyncSnapshot(includeSecrets, cancellationToken);
                snapshots[category.Id] = snapshot;
                bool recover, confirm;
                lock (confirmedRemovals)
                {
                    recover = recoveries.Remove(category.Id);
                    confirm = confirmedRemovals.Remove(category.Id);
                }
                // A damaged file set aside since the last synchronisation (this run or before a restart): what it lost
                // comes back from the other PCs, never removed there.
                if (category.SyncRecoveryMark is { } mark && !state.HandledRecoveries(category.Id).Contains(mark, StringComparer.Ordinal))
                {
                    var handled = state.HandledRecoveries(category.Id);
                    handled.Add(mark);
                    if (handled.Count > MaxRecoveryMarks) handled.RemoveRange(0, handled.Count - MaxRecoveryMarks);
                    if (!starting)
                    {
                        recover = true;
                        AppLog.Write($"sync: {category.Id} restarted from a damaged file, taking its items back from the other PCs");
                        problems.Add($"{category.Title} : le fichier était abîmé. Les éléments des autres PC sont récupérés, rien n’y est supprimé.");
                    }
                }
                if (recover) state.PendingRecovery[category.Id] = at;
                // Until every other PC's file was read once since (one may be unreadable for a while), all of them are
                // merged again for this category, changed or not; given up after a week (a file that never reads).
                if (state.PendingRecovery.TryGetValue(category.Id, out var since))
                {
                    if (at - since > PendingRecoveryLifetime) state.PendingRecovery.Remove(category.Id);
                    else mergeAll.Add(category.Id);
                }
                if (recover)
                {
                    // Forget what disappeared here: the other PCs' versions come back as new items.
                    var present = snapshot.Items.Select(item => item.Key).Concat(snapshot.LeftOutKeys).ToHashSet(StringComparer.Ordinal);
                    foreach (var gone in ledger.Where(pair => !pair.Value.IsDeleted && !present.Contains(pair.Key)).Select(pair => pair.Key).ToList()) ledger.Remove(gone);
                    mergeAll.Add(category.Id);
                }
                var scan = SyncMerge.Scan(ledger, snapshot.Items, snapshot.LeftOutKeys, state.DeviceId, at,
                    joining: starting && RemotesShare(category.Id), allowMassRemoval: confirm);
                sent += scan.Changed + scan.Removed;
                if (scan.HeldRemovals.Count > 0) held.Add(new HeldRemoval(category.Id, category.Title, scan.HeldRemovals.Count));
                if (starting) mergeAll.Add(category.Id);
            }

            // 2. The other PCs' changes.
            var touched = new HashSet<string>(StringComparer.Ordinal);
            var unread = false;
            var failedCategories = new HashSet<string>(StringComparer.Ordinal);
            foreach (var remote in remotes)
            {
                if (remote.Document is null && remote.Changed)
                {
                    unread = true;
                    continue;
                }
                if (remote.Document is null && mergeAll.Count == 0) continue;
                var document = remote.Document ?? ReadDevice(remote, key, header.FolderId, out _);
                if (document is null)
                {
                    unread = true;
                    continue;
                }
                var failed = false;
                var name = Text(document, "deviceName") ?? "Un autre PC";
                foreach (var category in chosen)
                {
                    if (!remote.Changed && !mergeAll.Contains(category.Id)) continue;
                    if ((document["categories"] as JsonObject)?[category.Id] is not JsonObject part) continue;
                    cancellationToken.ThrowIfCancellationRequested();
                    var keptHere = snapshots.TryGetValue(category.Id, out var mineNow) ? mineNow.LeftOutKeys : [];
                    var outcome = Merge(category, part, state.Categories[category.Id], keptHere, state.DeviceId, at, cancellationToken);
                    added += outcome.Added;
                    updated += outcome.Updated;
                    removed += outcome.Removed;
                    copies += outcome.Copies;
                    failed |= outcome.Failed;
                    if (outcome.Failed) failedCategories.Add(category.Id);
                    problems.AddRange(outcome.Problems.Select(problem => $"{name} › {category.Title} : {problem}"));
                    if (outcome.Applied) touched.Add(category.Id);
                }
                if (remote.Changed) state.Remotes[remote.Id] = new RemoteState
                {
                    Length = remote.Length, Modified = remote.Modified, Name = name, Retry = failed,
                    WrittenAt = Date(document, "writtenAt"), AppVersion = Text(document, "appVersion"),
                    Categories = (document["categories"] as JsonObject)?.Select(pair => pair.Key).ToList() ?? [],
                };
            }
            foreach (var remote in remotes.Where(remote => remote.Changed && remote.Document is null))
            {
                problems.Add(remote.Problem ?? "Le fichier d’un autre PC est illisible.");
                var known = state.Remotes.GetValueOrDefault(remote.Id) ?? new RemoteState();
                state.Remotes[remote.Id] = known with { Length = remote.Length, Modified = remote.Modified, Problem = remote.Problem, Retry = false };
            }

            // A recovery is done once every other PC's file was read and applied.
            if (!unread)
                foreach (var id in state.PendingRecovery.Keys.Where(id => !failedCategories.Contains(id)).ToList()) state.PendingRecovery.Remove(id);

            // 3. What applying changed here (a conflict copy, a store's normalisation) is scanned again, then sent.
            foreach (var category in chosen.Where(category => touched.Contains(category.Id)))
            {
                var snapshot = category.TakeSyncSnapshot(includeSecrets, cancellationToken);
                snapshots[category.Id] = snapshot;
                var scan = SyncMerge.Scan(state.Categories[category.Id], snapshot.Items, snapshot.LeftOutKeys, state.DeviceId, at);
                sent += scan.Changed;
            }

            // 4. This PC's file, written again only when its content changed (or went missing).
            var write = WriteOwnFile(folder, header.FolderId, key, state, chosen, snapshots, at);
            if (write is not null) problems.Add(write);
        }
        catch (OperationCanceledException)
        {
            SaveState(state);
            return Failed("Synchronisation interrompue.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"sync: folder unavailable: {error.GetType().Name}");
            SaveState(state);
            return Failed("Le dossier de synchronisation n’est pas accessible pour le moment (fichier en cours de téléchargement, disque débranché ou accès refusé). Nouvel essai dans quelques minutes.");
        }

        state.LastSync = at;
        SaveState(state);
        lastSync = at;
        devices = DevicesOf(state);
        foreach (var category in available.Where(category => !category.CanSync))
            problems.Add($"{category.Title} : pas synchronisé pour le moment (le module n’est pas prêt).");
        return new SyncReport
        {
            At = at, Added = added, Updated = updated, Removed = removed, Copies = copies, Sent = sent,
            Problems = problems.Distinct().ToList(), Held = held,
        };
    }

    private sealed record MergeOutcome(int Added, int Updated, int Removed, int Copies, bool Failed, bool Applied, IReadOnlyList<string> Problems);

    /// <summary>Decides and applies one category of another PC's file against this PC's ledger.</summary>
    /// <param name="keptHere">Items this PC keeps to itself (they look like a key): another PC's version neither replaces
    /// nor removes them, and their ledger entry waits until they are published again.</param>
    private static MergeOutcome Merge(ISyncableCategory category, JsonObject part, Dictionary<string, LedgerEntry> ledger,
        IReadOnlyCollection<string> keptHere, string thisDevice, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        if (part["entry"] is not JsonNode entryNode || part["ledger"] is not JsonArray entries)
            return new(0, 0, 0, 0, false, false, ["la partie de ce PC est abîmée."]);
        SyncPayload? payload;
        string? problem;
        try { (payload, problem) = category.ReadSyncEntry(Encoding.UTF8.GetBytes(entryNode.ToJsonString())); }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or FormatException)
        {
            (payload, problem) = (null, "cette partie est illisible.");
        }
        if (payload is null) return new(0, 0, 0, 0, false, false, [problem ?? "cette partie est illisible."]);
        problems.AddRange(payload.Rejected);

        var actions = new List<SyncAction>();
        var incoming = new Dictionary<string, (LedgerEntry Remote, LedgerEntry? Mine)>(StringComparer.Ordinal);
        foreach (var (entryKey, remote) in ReadLedger(entries))
        {
            if (keptHere.Contains(entryKey)) continue;
            ledger.TryGetValue(entryKey, out var mine);
            // The item itself must be in the file, in the very version its ledger announces.
            var hasItem = payload.Items.TryGetValue(entryKey, out var item) && item.Hash == remote.Hash;
            switch (SyncMerge.Decide(mine, remote, hasItem, category.SupportsSyncCopies))
            {
                case SyncDecision.Adopt:
                    ledger[entryKey] = remote with { Ghost = mine?.Ghost ?? false };
                    break;
                case SyncDecision.KeepMine:
                    ledger[entryKey] = SyncMerge.Restamp(mine!, remote, thisDevice, at);
                    break;
                case SyncDecision.Put:
                    actions.Add(new SyncAction(entryKey, SyncActionKind.Put));
                    incoming[entryKey] = (remote, mine);
                    break;
                case SyncDecision.PutKeepingCopy:
                    actions.Add(new SyncAction(entryKey, SyncActionKind.PutKeepingCopy));
                    incoming[entryKey] = (remote, mine);
                    break;
                case SyncDecision.Remove:
                    actions.Add(new SyncAction(entryKey, SyncActionKind.Remove));
                    incoming[entryKey] = (remote, mine);
                    break;
            }
        }
        if (actions.Count == 0) return new(0, 0, 0, 0, false, false, problems);

        int added = 0, updated = 0, removed = 0, copies = 0;
        var failed = false;
        var results = category.ApplySync(payload, actions, cancellationToken);
        var kinds = actions.ToDictionary(action => action.Key, action => action.Kind, StringComparer.Ordinal);
        foreach (var result in results)
        {
            if (result.Key.Length == 0)
            {
                if (result.Problem is not null) problems.Add(result.Problem);
                continue;
            }
            var (remote, mine) = incoming[result.Key];
            var kind = kinds[result.Key];
            if (result.Succeeded)
            {
                ledger[result.Key] = remote with { Ghost = result.KeyMissing };
                if (kind == SyncActionKind.Remove) removed++;
                else if (mine is null || mine.IsDeleted) added++;
                else updated++;
                if (kind == SyncActionKind.PutKeepingCopy) copies++;
            }
            else if (kind == SyncActionKind.Remove && mine is not null)
            {
                // Refused here: the item stays, newest, and comes back on the other PCs rather than differing for ever.
                ledger[result.Key] = SyncMerge.Restamp(mine, remote, thisDevice, at);
                if (result.Problem is not null) problems.Add(result.Problem);
            }
            else
            {
                // Tried again at the next synchronisation.
                failed = true;
                if (result.Problem is not null) problems.Add(result.Problem);
            }
        }
        return new(added, updated, removed, copies, failed, true, problems);
    }

    private static IEnumerable<(string Key, LedgerEntry Entry)> ReadLedger(JsonArray entries)
    {
        var count = 0;
        foreach (var node in entries)
        {
            if (++count > MaxRemoteEntries) yield break;
            if (node is not JsonObject obj) continue;
            var entryKey = Text(obj, "k");
            var hash = Text(obj, "h");
            var by = Text(obj, "by");
            var changedAt = Date(obj, "t");
            var basis = Text(obj, "b");
            if (entryKey is not { Length: > 0 and <= 400 } || hash is null || !IsHash(hash) || by is null || !IsDeviceId(by) || changedAt is null) continue;
            if (basis is not null && !IsHash(basis)) continue;
            yield return (entryKey, new LedgerEntry(hash, changedAt.Value, by, basis) { Earlier = ReadEarlier(obj["e"] as JsonArray) });
        }
    }

    private string? WriteOwnFile(string folder, string folderId, byte[] key, SyncState state, IReadOnlyList<ISyncableCategory> chosen,
        Dictionary<string, SyncSnapshot> snapshots, DateTimeOffset at)
    {
        var parts = new JsonObject();
        foreach (var category in chosen)
        {
            if (!snapshots.TryGetValue(category.Id, out var snapshot)) continue;
            var ledger = state.Categories[category.Id];
            var present = snapshot.Items.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
            // Published: removals, and the items in the file. Kept back: items left out on purpose, items missing here.
            var published = new JsonArray(ledger
                .Where(pair => pair.Value.IsDeleted || present.Contains(pair.Key))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => (JsonNode)new JsonObject
                {
                    ["k"] = pair.Key,
                    ["h"] = pair.Value.Hash,
                    ["t"] = pair.Value.ChangedAt.ToUniversalTime().ToString("O"),
                    ["by"] = pair.Value.By,
                    ["b"] = pair.Value.Base,
                    ["e"] = pair.Value.Earlier is { } earlier ? new JsonArray(earlier.Select(hash => (JsonNode?)hash).ToArray()) : null,
                }).ToArray());
            JsonNode? entry;
            try { entry = JsonNode.Parse(snapshot.Entry); }
            catch (JsonException) { continue; }
            parts[category.Id] = new JsonObject { ["entry"] = entry, ["ledger"] = published };
        }
        var document = new JsonObject
        {
            ["format"] = DeviceFormat,
            ["version"] = FormatVersion,
            ["deviceId"] = state.DeviceId,
            ["deviceName"] = SyncSettings.DeviceName(preferences),
            ["appVersion"] = AppVersion,
            ["categories"] = parts,
        };
        var content = Encoding.UTF8.GetBytes(document.ToJsonString());
        var fingerprint = Convert.ToHexString(SHA256.HashData(content));
        var path = DevicePath(folder, state.DeviceId);
        if (fingerprint == state.LastWritten && File.Exists(path)) return null;
        document["writtenAt"] = at.ToUniversalTime().ToString("O");
        var sealedBytes = SyncCrypto.Seal(key, Encoding.UTF8.GetBytes(document.ToJsonString()), DeviceContext(folderId, state.DeviceId));
        if (sealedBytes.Length > SyncCrypto.MaxSealedBytes)
            return "Vos données dépassent ce que Pley Sync envoie (64 Mo compressés) : décochez une catégorie.";
        AtomicFile.WriteAllBytes(path, sealedBytes);
        state.LastWritten = fingerprint;
        state.LastWrittenAt = at;
        return null;
    }

    private static JsonObject? ReadDevice(RemoteFile remote, byte[] key, string folderId, out string? problem)
    {
        problem = null;
        byte[] bytes;
        try
        {
            if (remote.Length > SyncCrypto.MaxSealedBytes) { problem = "Le fichier d’un autre PC est trop volumineux : il est ignoré."; return null; }
            bytes = File.ReadAllBytes(remote.Path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Still being downloaded or written by the storage service: read next time.
            problem = "Le fichier d’un autre PC n’est pas encore disponible : nouvel essai bientôt.";
            return null;
        }
        if (SyncCrypto.IsNewerFormat(bytes)) { problem = "Un autre PC utilise une version plus récente de PleyCompanion : mettez ce PC à jour."; return null; }
        var plain = SyncCrypto.Open(key, bytes, DeviceContext(folderId, remote.Id));
        if (plain is null) { problem = "Le fichier d’un autre PC est illisible (abîmé, ou chiffré avec une autre phrase secrète)."; return null; }
        try
        {
            if (JsonNode.Parse(plain, documentOptions: new JsonDocumentOptions { MaxDepth = 64 }) is not JsonObject document
                || Text(document, "format") != DeviceFormat || Text(document, "deviceId") != remote.Id)
            {
                problem = "Le fichier d’un autre PC a un format inconnu.";
                return null;
            }
            if (document["version"] is JsonValue version && version.TryGetValue<int>(out var number) && number > FormatVersion)
            {
                problem = "Un autre PC utilise une version plus récente de PleyCompanion : mettez ce PC à jour.";
                return null;
            }
            return document;
        }
        catch (JsonException)
        {
            problem = "Le fichier d’un autre PC est illisible.";
            return null;
        }
    }

    // MARK: - Folder header

    private sealed record Header(string FolderId, byte[] Salt, int Iterations, byte[] Check);

    private static Header? ReadHeader(string folder, out string? problem)
    {
        problem = null;
        var path = Path.Combine(folder, HeaderFileName);
        try
        {
            if (!File.Exists(path)) { problem = "Ce dossier ne contient plus de synchronisation PleyCompanion (pleysync.json manque)."; return null; }
            if (new FileInfo(path).Length > 64 * 1024) { problem = "Le fichier pleysync.json du dossier est abîmé."; return null; }
            if (JsonNode.Parse(File.ReadAllBytes(path)) is not JsonObject obj || Text(obj, "format") != HeaderFormat)
            { problem = "Le fichier pleysync.json du dossier est abîmé."; return null; }
            if (obj["version"] is not JsonValue v || !v.TryGetValue<int>(out var version) || version > FormatVersion)
            { problem = "Ce dossier vient d’une version plus récente de PleyCompanion : mettez ce PC à jour."; return null; }
            var folderId = Text(obj, "folderId");
            var iterations = obj["iterations"] is JsonValue i && i.TryGetValue<int>(out var rounds) ? rounds : 0;
            var salt = Base64(Text(obj, "salt"));
            var check = Base64(Text(obj, "check"));
            if (folderId is null || !IsDeviceId(folderId) || Text(obj, "kdf") != "pbkdf2-sha256" || iterations is < SyncCrypto.MinIterations or > SyncCrypto.MaxIterations
                || salt is not { Length: >= 16 and <= 64 } || check is null)
            { problem = "Le fichier pleysync.json du dossier est abîmé."; return null; }
            return new Header(folderId, salt, iterations, check);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            problem = "Le fichier pleysync.json du dossier est illisible pour le moment.";
            return null;
        }
    }

    private static bool CheckKey(Header header, byte[] key) =>
        SyncCrypto.Open(key, header.Check, "check:" + header.FolderId) is { } text && text.AsSpan().SequenceEqual(CheckText);

    // MARK: - Local state

    private sealed record RemoteState
    {
        [JsonPropertyName("length")] public long Length { get; init; }
        [JsonPropertyName("modified")] public DateTime Modified { get; init; }
        [JsonPropertyName("name")] public string? Name { get; init; }
        [JsonPropertyName("writtenAt")] public DateTimeOffset? WrittenAt { get; init; }
        [JsonPropertyName("appVersion")] public string? AppVersion { get; init; }
        [JsonPropertyName("categories")] public List<string> Categories { get; init; } = [];
        [JsonPropertyName("retry")] public bool Retry { get; init; }
        [JsonPropertyName("problem")] public string? Problem { get; init; }
    }

    private sealed class EntryState
    {
        [JsonPropertyName("h")] public string Hash { get; set; } = "";
        [JsonPropertyName("t")] public DateTimeOffset ChangedAt { get; set; }
        [JsonPropertyName("by")] public string By { get; set; } = "";
        [JsonPropertyName("b")] public string? Base { get; set; }
        [JsonPropertyName("g")] public bool Ghost { get; set; }
        [JsonPropertyName("e")] public List<string>? Earlier { get; set; }
    }

    private sealed class StateFile
    {
        [JsonPropertyName("format")] public string Format { get; set; } = "pleycompanion-sync-state";
        [JsonPropertyName("version")] public int Version { get; set; } = 1;
        [JsonPropertyName("deviceId")] public string DeviceId { get; set; } = "";
        [JsonPropertyName("folderId")] public string FolderId { get; set; } = "";
        [JsonPropertyName("categories")] public Dictionary<string, Dictionary<string, EntryState>> Categories { get; set; } = [];
        [JsonPropertyName("remotes")] public Dictionary<string, RemoteState> Remotes { get; set; } = [];
        [JsonPropertyName("lastWritten")] public string? LastWritten { get; set; }
        [JsonPropertyName("lastWrittenAt")] public DateTimeOffset? LastWrittenAt { get; set; }
        [JsonPropertyName("lastSync")] public DateTimeOffset? LastSync { get; set; }
        [JsonPropertyName("recovered")] public Dictionary<string, List<string>>? Recovered { get; set; }
        [JsonPropertyName("pendingRecovery")] public Dictionary<string, DateTimeOffset>? PendingRecovery { get; set; }
    }

    private sealed class SyncState
    {
        public string DeviceId { get; init; } = "";
        public string FolderId { get; init; } = "";
        public Dictionary<string, Dictionary<string, LedgerEntry>> Categories { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, RemoteState> Remotes { get; } = new(StringComparer.Ordinal);
        public string? LastWritten { get; set; }
        public DateTimeOffset? LastWrittenAt { get; set; }
        public DateTimeOffset? LastSync { get; set; }

        /// <summary>Per category, the damaged-file copies already recovered from (ISyncableCategory.SyncRecoveryMark).</summary>
        public Dictionary<string, List<string>> Recovered { get; } = new(StringComparer.Ordinal);

        /// <summary>Categories taking their items back from the other PCs, until every file was read once.</summary>
        public Dictionary<string, DateTimeOffset> PendingRecovery { get; } = new(StringComparer.Ordinal);

        public List<string> HandledRecoveries(string categoryId) =>
            Recovered.TryGetValue(categoryId, out var marks) ? marks : Recovered[categoryId] = [];
    }

    /// <summary>When this PC last synchronised, null when never.</summary>
    public DateTimeOffset? LastSync
    {
        get
        {
            _ = Devices();
            return lastSync;
        }
    }

    private SyncState? LoadState()
    {
        try
        {
            if (!File.Exists(StatePath)) return null;
            var file = JsonSerializer.Deserialize<StateFile>(File.ReadAllBytes(StatePath));
            if (file is null || !IsDeviceId(file.DeviceId) || !IsDeviceId(file.FolderId)) return null;
            var state = new SyncState { DeviceId = file.DeviceId, FolderId = file.FolderId, LastWritten = file.LastWritten, LastWrittenAt = file.LastWrittenAt, LastSync = file.LastSync };
            foreach (var (id, entries) in file.Categories)
            {
                var ledger = new Dictionary<string, LedgerEntry>(StringComparer.Ordinal);
                foreach (var (entryKey, entry) in entries)
                    ledger[entryKey] = new LedgerEntry(entry.Hash, entry.ChangedAt, entry.By, entry.Base)
                    {
                        Ghost = entry.Ghost,
                        Earlier = entry.Earlier is { Count: > 0 } earlier ? earlier.Where(IsShortHash).Take(SyncMerge.MaxEarlier).ToArray() : null,
                    };
                state.Categories[id] = ledger;
            }
            foreach (var (id, remote) in file.Remotes) state.Remotes[id] = remote;
            foreach (var (id, since) in file.PendingRecovery ?? []) state.PendingRecovery[id] = since;
            foreach (var (id, marks) in file.Recovered ?? []) state.Recovered[id] = marks.Where(mark => mark.Length is > 0 and <= 260).TakeLast(MaxRecoveryMarks).ToList();
            return state;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            AppLog.Write($"sync: state unreadable: {error.GetType().Name}");
            return null;
        }
    }

    private void SaveState(SyncState state)
    {
        var file = new StateFile
        {
            DeviceId = state.DeviceId, FolderId = state.FolderId, LastWritten = state.LastWritten, LastWrittenAt = state.LastWrittenAt, LastSync = state.LastSync,
            Categories = state.Categories.ToDictionary(pair => pair.Key, pair => pair.Value.ToDictionary(entry => entry.Key, entry => new EntryState
            {
                Hash = entry.Value.Hash, ChangedAt = entry.Value.ChangedAt, By = entry.Value.By, Base = entry.Value.Base, Ghost = entry.Value.Ghost,
                Earlier = entry.Value.Earlier?.ToList(),
            })),
            Remotes = new Dictionary<string, RemoteState>(state.Remotes),
            Recovered = state.Recovered.Where(pair => pair.Value.Count > 0).ToDictionary(pair => pair.Key, pair => pair.Value.ToList()),
            PendingRecovery = state.PendingRecovery.Count > 0 ? new Dictionary<string, DateTimeOffset>(state.PendingRecovery) : null,
        };
        try
        {
            AtomicFile.WriteAllBytes(StatePath, JsonSerializer.SerializeToUtf8Bytes(file));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"sync: state not written: {error.GetType().Name}");
        }
    }

    private byte[]? LoadKey()
    {
        try
        {
            if (!File.Exists(KeyPath)) return null;
            var key = protector.Unprotect(File.ReadAllBytes(KeyPath));
            return key.Length == SyncCrypto.KeyBytes ? key : null;
        }
        catch (Exception error)
        {
            AppLog.Write($"sync: key unreadable: {error.GetType().Name}");
            return null;
        }
    }

    // MARK: - Helpers

    private static string DevicePath(string folder, string deviceId) => Path.Combine(folder, DevicesFolderName, deviceId + DeviceExtension);

    private static string DeviceContext(string folderId, string deviceId) => $"device:{folderId}:{deviceId}";

    private static bool IsDeviceId(string? id) => id is { Length: 32 } && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool IsHash(string hash) => hash.Length == 0 || (hash.Length == 32 && hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'));

    private static bool IsShortHash(string? hash) =>
        hash is not null && (hash.Length == 0 || (hash.Length == SyncMerge.ShortHashLength && hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')));

    /// <summary>Another PC's list of earlier versions; a damaged one is dropped (the item then only looks newer or
    /// concurrent, never lost).</summary>
    private static IReadOnlyList<string>? ReadEarlier(JsonArray? array)
    {
        if (array is null || array.Count == 0) return null;
        var earlier = new List<string>();
        foreach (var node in array.Take(SyncMerge.MaxEarlier))
        {
            var hash = node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
            if (!IsShortHash(hash)) return null;
            earlier.Add(hash!);
        }
        return earlier;
    }

    private static string? Text(JsonObject obj, string name) =>
        obj[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static DateTimeOffset? Date(JsonObject obj, string name) =>
        Text(obj, name) is { } text && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out var date) ? date : null;

    private static byte[]? Base64(string? text)
    {
        if (text is null) return null;
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { return null; }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { AppLog.Write($"sync: a file could not be removed: {error.GetType().Name}"); }
    }
}
