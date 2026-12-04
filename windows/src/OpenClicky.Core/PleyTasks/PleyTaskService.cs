// Pley Tasks' engine: reads the connected Obsidian base from the vault chosen in Pley Memory, keeps an immutable
// snapshot in memory, watches the vault for changes made in Obsidian (or by a sync tool), and writes every change
// straight into the Markdown file it concerns. The files are the only source of truth: nothing is stored elsewhere,
// and Pley Sync never carries tasks.
//
// Every write is a merge: the fields the interface changed are compared with the version it read and with the file as
// it is now; a field changed on both sides is a conflict, and nothing is written. A file is replaced only if it still
// holds what was just read (else the merge runs again once). Nothing is ever logged but counts.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyMemory;

namespace OpenClicky.Core.PleyTasks;

public sealed partial class PleyTaskService : IPleyTaskService, IDisposable
{
    public const int MaximumBases = 200;
    public const int VersionMemory = 4000;
    public static readonly TimeSpan WatchDelay = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan PeriodicReload = TimeSpan.FromMinutes(15);

    private readonly Preferences preferences;
    private readonly Func<DateTimeOffset> now;
    private readonly bool runsInBackground;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly object stateGate = new();
    private readonly Dictionary<string, PleyTaskFileRead> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PleyTask> versions = new(StringComparer.Ordinal);
    private readonly Queue<string> versionOrder = new();
    private readonly HashSet<string> dirtyPaths = new(StringComparer.OrdinalIgnoreCase);
    private PleyTaskSnapshot snapshot = PleyTaskSnapshot.Empty(PleyTaskConnection.Off);
    private PleyTasksSettings settings = new();
    private ObsidianBaseFile? baseFile;
    private PleyTaskVaultReader? reader;
    private bool truncated;
    private bool fullReloadPending;
    private FileSystemWatcher? watcher;
    private string? watchedVault;
    private Timer? watchTimer;
    private Timer? periodicTimer;
    private Timer? preferenceTimer;
    private bool isDisposed;

    /// <param name="runsInBackground">False in tests: no watcher, no timers; reads happen when asked.</param>
    public PleyTaskService(Preferences preferences, Func<DateTimeOffset>? now = null, bool runsInBackground = true)
    {
        this.preferences = preferences;
        this.now = now ?? (() => DateTimeOffset.Now);
        this.runsInBackground = runsInBackground;
        preferences.Changed += OnPreferenceChanged;
    }

    public PleyTaskSnapshot Snapshot => Volatile.Read(ref snapshot);

    public event EventHandler<PleyTasksChangedEventArgs>? Changed;

    /// <summary>Reads the vault off the interface thread, then watches it.</summary>
    public void Start()
    {
        if (runsInBackground)
        {
            _ = Task.Run(() => RefreshAsync());
            periodicTimer = new Timer(_ => { if (!isDisposed) _ = RefreshAsync(); }, null, PeriodicReload, PeriodicReload);
        }
    }

    public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        gate.Wait(cancellationToken);
        try { ReloadAll(PleyTaskChangeOrigin.External, cancellationToken); }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) { AppLog.Write($"tasks: reload failed ({error.GetType().Name})"); }
        finally { gate.Release(); }
    }, cancellationToken);

    // MARK: - Reading

    private DateTime LocalNow => now().LocalDateTime;

    private void ReloadAll(PleyTaskChangeOrigin origin, CancellationToken cancellationToken)
    {
        settings = PleyTasksSettings.Load(preferences);
        lock (stateGate) files.Clear();
        baseFile = null;
        reader = null;
        truncated = false;
        if (!settings.Enabled) { Publish(PleyTaskConnection.Off, origin); StopWatching(); return; }
        if (settings.VaultPath is not { } vaultPath)
        {
            Publish(new PleyTaskConnection(PleyTaskConnectionState.NoVault, Problem: "Choisissez d’abord votre coffre Obsidian (Paramètres › Mémoire › Assistant Obsidian)."), origin);
            StopWatching();
            return;
        }
        var check = ObsidianVault.Check(vaultPath);
        if (!check.IsUsable)
        {
            Publish(new PleyTaskConnection(PleyTaskConnectionState.Unavailable, vaultPath, Problem: check.Problem), origin);
            return;
        }
        reader = new PleyTaskVaultReader(vaultPath, settings, null, null, LocalNow);
        if (settings.BasePath is not { } basePath)
        {
            Publish(new PleyTaskConnection(PleyTaskConnectionState.NoBase, vaultPath, Problem: "Aucune base de tâches n’est connectée."), origin);
            Watch(vaultPath);
            return;
        }
        var baseText = basePath.EndsWith(".base", StringComparison.OrdinalIgnoreCase) ? reader.ReadText(basePath) : null;
        if (baseText is null)
        {
            Publish(new PleyTaskConnection(PleyTaskConnectionState.Unavailable, vaultPath, basePath, BaseName(basePath), settings.ViewId, $"La base « {BaseName(basePath)} » est introuvable dans le coffre."), origin);
            Watch(vaultPath);
            return;
        }
        baseFile = ObsidianBaseFile.Parse(baseText.TrimStart('﻿'));
        reader = new PleyTaskVaultReader(vaultPath, settings, baseFile, basePath, LocalNow);
        if (!baseFile.IsCompatible)
        {
            Publish(new PleyTaskConnection(PleyTaskConnectionState.Unavailable, vaultPath, basePath, BaseName(basePath), settings.ViewId, baseFile.Problem) { Incompatibilities = baseFile.Incompatibilities }, origin);
            Watch(vaultPath);
            return;
        }
        var (notes, cut) = reader.ListNotes(cancellationToken);
        truncated = cut;
        var reads = new List<PleyTaskFileRead>(notes.Count);
        foreach (var note in notes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            reads.Add(reader.ReadFile(note));
        }
        lock (stateGate)
            foreach (var read in reads)
                if (read.Tasks.Count > 0 || read.Skipped is not null) files[read.RelativePath] = read;
        AppLog.Write($"tasks: {reads.Sum(read => read.Tasks.Count)} tasks in {notes.Count} notes{(cut ? " (truncated)" : "")}");
        Publish(ConnectedState(vaultPath, basePath), origin);
        Watch(vaultPath);
    }

    private PleyTaskConnection ConnectedState(string vaultPath, string basePath)
    {
        var incompatibilities = baseFile?.Incompatibilities.ToList() ?? [];
        if (truncated) incompatibilities.Add($"Le coffre compte plus de {PleyTaskVaultReader.MaximumNotes} notes : seules les premières sont lues.");
        return new PleyTaskConnection(PleyTaskConnectionState.Connected, vaultPath, basePath, BaseName(basePath), settings.ViewId) { Incompatibilities = incompatibilities };
    }

    private static string BaseName(string basePath) => Path.GetFileNameWithoutExtension(basePath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Reads some notes again (after a write or a change seen by the watcher).</summary>
    private void RefreshFiles(IEnumerable<string> relativePaths, PleyTaskChangeOrigin origin)
    {
        if (reader is null || baseFile is null || settings.BasePath is null || settings.VaultPath is null) return;
        foreach (var path in relativePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var read = path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? reader.ReadFile(path) : PleyTaskFileRead.Nothing(path);
            lock (stateGate)
            {
                if (read.Tasks.Count > 0 || read.Skipped is not null) files[path] = read;
                else files.Remove(path);
            }
        }
        Publish(ConnectedState(settings.VaultPath, settings.BasePath), origin);
    }

    private void Publish(PleyTaskConnection connection, PleyTaskChangeOrigin origin, bool force = false)
    {
        List<PleyTaskFileRead> reads;
        lock (stateGate) reads = files.Values.OrderBy(read => read.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();

        // Identities: the first holder of an identity keeps it; a copy (a duplicated note or line) gets its own.
        var tasks = new List<PleyTask>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var renamed = new Dictionary<(string Path, string Id), string>();
        foreach (var read in reads)
        {
            foreach (var task in read.Tasks)
            {
                var id = task.Id;
                if (!seen.Add(id))
                {
                    id = task.Id + "~" + DuplicateSuffix(read.RelativePath, task.Source.Line);
                    renamed[(read.RelativePath, task.Id)] = id;
                    seen.Add(id);
                }
                var parent = task.ParentId is { } parentId && renamed.TryGetValue((read.RelativePath, parentId), out var newParent) ? newParent : task.ParentId;
                tasks.Add(task with { Id = id, ParentId = parent });
            }
            if (tasks.Count >= PleyTaskVaultReader.MaximumTasks) break;
        }

        // Parents written as links (« [[Note]] ») point to the task note of that name.
        var byName = tasks.Where(task => task.Source.Kind == PleyTaskKind.Note)
            .GroupBy(task => TaskNoteCodec.FileTitle(task.Source.RelativePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < tasks.Count; i++)
        {
            if (tasks[i].ParentId is { } parent && parent.StartsWith(TaskNoteCodec.ParentLinkPrefix, StringComparison.Ordinal))
                tasks[i] = tasks[i] with { ParentId = byName.TryGetValue(parent[TaskNoteCodec.ParentLinkPrefix.Length..], out var parentId) && parentId != tasks[i].Id ? parentId : null };
        }

        var views = new List<PleyTaskView>(PleyTaskViews.BuiltIn);
        var members = new Dictionary<string, IReadOnlySet<string>>();
        if (baseFile is not null && settings.BasePath is { } basePath && connection.State is PleyTaskConnectionState.Connected)
        {
            foreach (var view in baseFile.Views)
            {
                var id = PleyTaskViews.BaseViewId(basePath, view.Name);
                if (views.Any(existing => existing.Id == id)) continue;
                views.Add(new PleyTaskView(id, view.Name, PleyTaskViewKind.Base, view.IsInterpretable, view.Problem, view.Type)
                {
                    Limit = view.Limit,
                    Sorts = view.Sort.Select(sort => Field(sort.Property) is { } field ? new PleyTaskSort(field, sort.Descending) : null).OfType<PleyTaskSort>().ToList(),
                    GroupBy = view.GroupBy is { } group ? Field(group) : null,
                });
                if (view.IsInterpretable) members[id] = new HashSet<string>(StringComparer.Ordinal);
            }
            var noteIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var task in tasks.Where(task => task.Source.Kind == PleyTaskKind.Note)) noteIds.TryAdd(task.Source.RelativePath, task.Id);
            foreach (var read in reads)
            {
                if (!noteIds.TryGetValue(read.RelativePath, out var noteId)) continue;
                foreach (var viewId in read.Views)
                    if (members.TryGetValue(viewId, out var set)) ((HashSet<string>)set).Add(noteId);
            }
        }

        var next = new PleyTaskSnapshot(connection, tasks, views, now())
        {
            ViewMembers = members,
            Skipped = reads.Select(read => read.Skipped).OfType<string>().Take(PleyTaskVaultReader.MaximumSkipped).ToList(),
        };
        lock (stateGate)
        {
            foreach (var task in tasks) Remember(task);
        }
        var previous = Interlocked.Exchange(ref snapshot, next);
        var changed = ChangedIds(previous, next);
        if (!force && changed.Count == 0 && SameConnection(previous.Connection, next.Connection) && SameViews(previous.Views, next.Views)) return;
        try { Changed?.Invoke(this, new PleyTasksChangedEventArgs(next, origin, changed)); }
        catch (Exception error) { AppLog.Write($"tasks: listener failed ({error.GetType().Name})"); }
    }

    private static bool SameConnection(PleyTaskConnection a, PleyTaskConnection b) =>
        a.State == b.State && a.VaultPath == b.VaultPath && a.BasePath == b.BasePath && a.BaseName == b.BaseName && a.ViewId == b.ViewId
        && a.Problem == b.Problem && a.Incompatibilities.SequenceEqual(b.Incompatibilities);

    private static bool SameViews(IReadOnlyList<PleyTaskView> a, IReadOnlyList<PleyTaskView> b) =>
        a.Count == b.Count && a.Zip(b).All(pair => pair.First.Id == pair.Second.Id && pair.First.Name == pair.Second.Name
            && pair.First.IsInterpretable == pair.Second.IsInterpretable && pair.First.Problem == pair.Second.Problem && pair.First.Layout == pair.Second.Layout
            && pair.First.Limit == pair.Second.Limit && pair.First.GroupBy == pair.Second.GroupBy && pair.First.Sorts.SequenceEqual(pair.Second.Sorts));

    private static IReadOnlyCollection<string> ChangedIds(PleyTaskSnapshot before, PleyTaskSnapshot after)
    {
        var old = before.Tasks.GroupBy(task => task.Id).ToDictionary(group => group.Key, group => group.First().Version);
        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var task in after.Tasks)
        {
            if (!old.TryGetValue(task.Id, out var version) || version != task.Version) changed.Add(task.Id);
            old.Remove(task.Id);
        }
        foreach (var id in old.Keys) changed.Add(id);
        return changed;
    }

    private void Remember(PleyTask task)
    {
        if (versions.ContainsKey(task.Version + "|" + task.Id)) return;
        versions[task.Version + "|" + task.Id] = task;
        versionOrder.Enqueue(task.Version + "|" + task.Id);
        while (versionOrder.Count > VersionMemory) versions.Remove(versionOrder.Dequeue());
    }

    private PleyTask? Remembered(PleyTask task)
    {
        lock (stateGate) return versions.GetValueOrDefault(task.Version + "|" + task.Id);
    }

    /// <summary>The task field a base property sorts or groups by, or null.</summary>
    private PleyTaskSortField? Field(string property)
    {
        if (property is "file.name" or "file.basename") return PleyTaskSortField.Title;
        if (property is "file.ctime") return PleyTaskSortField.Created;
        if (ObsidianBaseFile.PropertyName(property) is not { } name) return null;
        var map = settings.FieldMap;
        bool Is(string? key) => key is not null && string.Equals(key, name, StringComparison.OrdinalIgnoreCase);
        if (Is(map.Due)) return PleyTaskSortField.Due;
        if (Is(map.Priority)) return PleyTaskSortField.Priority;
        if (Is(map.Status)) return PleyTaskSortField.Status;
        if (Is(map.Project)) return PleyTaskSortField.Project;
        if (Is(map.Created)) return PleyTaskSortField.Created;
        if (Is(map.Completed)) return PleyTaskSortField.Completed;
        if (Is(map.Title)) return PleyTaskSortField.Title;
        return null;
    }

    // MARK: - Watching

    private void Watch(string vaultPath)
    {
        if (!runsInBackground || isDisposed) return;
        var full = Path.GetFullPath(vaultPath);
        if (watcher is not null && string.Equals(watchedVault, full, StringComparison.OrdinalIgnoreCase)) return;
        StopWatching();
        try
        {
            var created = new FileSystemWatcher(full)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024,
            };
            created.Changed += (_, e) => OnFileEvent(e.FullPath, null);
            created.Created += (_, e) => OnFileEvent(e.FullPath, null);
            created.Deleted += (_, e) => OnFileEvent(e.FullPath, null);
            created.Renamed += (_, e) => OnFileEvent(e.FullPath, e.OldFullPath);
            created.Error += (_, _) => { lock (stateGate) fullReloadPending = true; ScheduleWatchWork(); };
            created.EnableRaisingEvents = true;
            watcher = created;
            watchedVault = full;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            AppLog.Write($"tasks: watcher unavailable ({error.GetType().Name})");
        }
    }

    private void StopWatching()
    {
        var old = Interlocked.Exchange(ref watcher, null);
        watchedVault = null;
        if (old is null) return;
        old.EnableRaisingEvents = false;
        old.Dispose();
    }

    private void OnFileEvent(string fullPath, string? oldFullPath)
    {
        if (watchedVault is not { } vault) return;
        foreach (var path in new[] { fullPath, oldFullPath }.OfType<string>())
        {
            string relative;
            try { relative = Path.GetRelativePath(vault, path).Replace('\\', '/'); }
            catch (ArgumentException) { continue; }
            if (relative.StartsWith("..", StringComparison.Ordinal) || relative.Split('/').Any(segment => segment.StartsWith('.'))) continue;
            lock (stateGate)
            {
                if (relative.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) dirtyPaths.Add(relative);
                else if (relative.EndsWith(".base", StringComparison.OrdinalIgnoreCase) && string.Equals(relative, settings.BasePath, StringComparison.OrdinalIgnoreCase)) fullReloadPending = true;
                else if (!Path.HasExtension(relative)) fullReloadPending = true; // A folder moved or renamed.
            }
        }
        ScheduleWatchWork();
    }

    private void ScheduleWatchWork()
    {
        if (isDisposed) return;
        var timer = watchTimer ??= new Timer(_ => _ = Task.Run(RunWatchWork), null, Timeout.Infinite, Timeout.Infinite);
        timer.Change(WatchDelay, Timeout.InfiniteTimeSpan);
    }

    private async Task RunWatchWork()
    {
        if (isDisposed) return;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<string> paths;
            bool full;
            lock (stateGate)
            {
                paths = dirtyPaths.ToList();
                dirtyPaths.Clear();
                full = fullReloadPending;
                fullReloadPending = false;
            }
            if (full) ReloadAll(PleyTaskChangeOrigin.External, CancellationToken.None);
            else if (paths.Count > 0) RefreshFiles(paths, PleyTaskChangeOrigin.External);
        }
        catch (Exception error) { AppLog.Write($"tasks: refresh failed ({error.GetType().Name})"); }
        finally { gate.Release(); }
    }

    private void OnPreferenceChanged(string key)
    {
        if (isDisposed || !runsInBackground) return;
        // Only the engine's own keys (the windows keep theirs under « tasks.manager. », « tasks.widget. »…).
        if (!PleyTasksSettings.Keys.Contains(key) && key != MemorySettings.VaultKey) return;
        var timer = preferenceTimer ??= new Timer(_ => _ = RefreshAsync(), null, Timeout.Infinite, Timeout.Infinite);
        timer.Change(TimeSpan.FromMilliseconds(300), Timeout.InfiniteTimeSpan);
    }

    // MARK: - Writing

    private Task<T> Exclusive<T>(Func<T> work, CancellationToken cancellationToken) => Task.Run(() =>
    {
        gate.Wait(cancellationToken);
        try { return work(); }
        finally { gate.Release(); }
    }, cancellationToken);

    private string? Refusal()
    {
        var connection = Snapshot.Connection;
        if (connection.State != PleyTaskConnectionState.Connected || reader is null) return connection.Problem ?? "Aucune base de tâches n’est connectée.";
        return null;
    }

    /// <summary>A task as it is in its file right now (found again by identity if the file changed or moved), with the
    /// file's text.</summary>
    private (PleyTask Task, string Text)? Locate(string id)
    {
        if (reader is null) return null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (Snapshot.Find(id) is { } known)
            {
                var path = known.Source.RelativePath;
                if (reader.ReadText(path) is { } text)
                {
                    // Read as at loading, with the file's own dates, so a filter on them keeps the note.
                    var read = reader.ReadFile(path, text, reader.Info(path));
                    // A duplicated identity (« id~xxxx ») is the copy at its own place, never the first holder.
                    if (Occurrence(read.Tasks, id) is { } found) return (found with { Id = id, ParentId = CurrentParent(found, known) }, text);
                }
            }
            if (attempt == 0) ReloadAll(PleyTaskChangeOrigin.External, CancellationToken.None);
        }
        return null;
    }

    /// <summary>The suffix that tells a copied identity apart: its file and its line.</summary>
    internal static string DuplicateSuffix(string relativePath, int? line) =>
        TaskNoteCodec.Hash(relativePath.ToLowerInvariant() + "|" + line)[..6];

    private static string BaseId(string id) => id.Contains('~') ? id[..id.IndexOf('~')] : id;

    /// <summary>The task of a file that holds <paramref name="id"/>: the first holder of a plain identity, or for a copy
    /// (« id~xxxx ») the line whose place gives that suffix. Null when the copy moved (the snapshot is read again).</summary>
    private static PleyTask? Occurrence(IEnumerable<PleyTask> tasks, string id)
    {
        var tilde = id.IndexOf('~');
        if (tilde < 0) return tasks.FirstOrDefault(task => task.Id == id);
        var baseId = id[..tilde];
        var suffix = id[(tilde + 1)..];
        return tasks.FirstOrDefault(task => task.Id == baseId && DuplicateSuffix(task.Source.RelativePath, task.Source.Line) == suffix);
    }

    /// <summary>The parent as the file says now: a link is resolved again, so a parent changed in Obsidian is seen by the
    /// merge instead of the one shown.</summary>
    private string? CurrentParent(PleyTask found, PleyTask known)
    {
        if (found.ParentId is not { } parent) return null;
        if (parent.StartsWith(TaskNoteCodec.ParentLinkPrefix, StringComparison.Ordinal))
        {
            var name = parent[TaskNoteCodec.ParentLinkPrefix.Length..];
            var match = Snapshot.Tasks
                .Where(task => task.Source.Kind == PleyTaskKind.Note && string.Equals(TaskNoteCodec.FileTitle(task.Source.RelativePath), name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(task => task.Source.RelativePath, StringComparer.OrdinalIgnoreCase)
                .Select(task => task.Id)
                .FirstOrDefault();
            return match is not null && match != known.Id ? match : null;
        }
        // A structural parent (the line or note above) keeps the identity the snapshot gave it.
        return known.ParentId is { } shown && BaseId(shown) == parent ? shown : parent;
    }

    /// <summary>Replaces a note only if it still holds <paramref name="expected"/>. Null when written, else why.</summary>
    private string? WriteIfUnchanged(string relativePath, string expected, string text)
    {
        if (reader?.FullPath(relativePath) is not { } full) return "Ce chemin n’est pas autorisé.";
        if (reader.ReadText(relativePath) != expected) return Changed_;
        try
        {
            if (File.Exists(full) && ObsidianVault.IsLink(new FileInfo(full))) return "Cette note est un lien : elle n’est pas modifiée.";
            AtomicFile.WriteAllBytes(full, Encoding.UTF8.GetBytes(text));
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return "La note n’a pas pu être écrite (fichier verrouillé ou disque indisponible).";
        }
    }

    private const string Changed_ = "\u0001changed";

    public Task<PleyTaskResult> UpdateAsync(PleyTask changed, CancellationToken cancellationToken = default) =>
        Exclusive(() => Update(changed, original: null), cancellationToken);

    private PleyTaskResult Update(PleyTask mine, PleyTask? original, string description = "Modification")
    {
        if (Refusal() is { } refused) return PleyTaskResult.Refused(refused);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (Locate(mine.Id) is not { } located) return PleyTaskResult.NotFound();
            var current = located.Task;
            var baseline = original ?? Remembered(mine) ?? (current.Version == mine.Version ? current : null);
            if (baseline is null)
                return new PleyTaskResult(PleyTaskOutcome.Conflict, current, "Cette tâche a changé dans Obsidian entre-temps : vérifiez-la, puis recommencez.")
                {
                    ConflictingFields = PleyTaskFields.Changed(current, mine).Select(PleyTaskFields.French).ToList(),
                };
            var (write, conflicts) = PleyTaskFields.Merge(baseline, current, mine);
            if (conflicts.Count > 0)
                return new PleyTaskResult(PleyTaskOutcome.Conflict, current, "Cette tâche a été modifiée dans Obsidian sur les mêmes champs : choisissez la bonne version.")
                {
                    ConflictingFields = conflicts.Select(PleyTaskFields.French).ToList(),
                };
            if (write.Count == 0) return new PleyTaskResult(PleyTaskOutcome.Succeeded, current);
            if (!current.IsWritable) return PleyTaskResult.Refused(current.ReadOnlyReason ?? "Cette tâche ne peut pas être modifiée depuis PleyCompanion.");

            var wanted = Merged(current, mine, write);
            var outcome = current.Source.Kind == PleyTaskKind.Note
                ? WriteNote(current, wanted, write, located.Text)
                : WriteCheckbox(current, wanted, write, located.Text);
            if (outcome.Problem == Changed_) continue;
            if (outcome.Problem is { } problem) return outcome.Refused ? PleyTaskResult.Refused(problem) : new PleyTaskResult(PleyTaskOutcome.Failed, current, problem);
            RefreshFiles(outcome.Paths, PleyTaskChangeOrigin.Local);
            var after = Snapshot.Find(current.Id) ?? Snapshot.Tasks.FirstOrDefault(task => task.Source.RelativePath == outcome.Paths[^1] && task.Title == wanted.Title);
            return new PleyTaskResult(PleyTaskOutcome.Succeeded, after, Undo: new PleyTaskUndo(description) { Before = current, After = after });
        }
        return new PleyTaskResult(PleyTaskOutcome.Failed, Problem: "La note change en continu : réessayez dans un instant.");
    }

    /// <summary>The current task with the fields to write taken from <paramref name="mine"/>.</summary>
    private static PleyTask Merged(PleyTask current, PleyTask mine, IReadOnlyCollection<PleyTaskField> fields)
    {
        var task = current;
        foreach (var field in fields)
        {
            task = field switch
            {
                PleyTaskField.Title => task with { Title = mine.Title },
                PleyTaskField.Status => task with { Status = mine.Status },
                PleyTaskField.Due => task with { Due = mine.Due, DueTime = mine.DueTime },
                PleyTaskField.Start => task with { Start = mine.Start },
                PleyTaskField.Scheduled => task with { Scheduled = mine.Scheduled },
                PleyTaskField.Priority => task with { Priority = mine.Priority },
                PleyTaskField.Project => task with { Project = mine.Project },
                PleyTaskField.Tags => task with { Tags = mine.Tags },
                PleyTaskField.Description => task with { Description = mine.Description },
                PleyTaskField.Parent => task with { ParentId = mine.ParentId },
                PleyTaskField.Recurrence => task with { Recurrence = mine.Recurrence },
                PleyTaskField.Reminder => task with { Reminder = mine.Reminder },
                _ => task with { Completed = mine.Completed },
            };
        }
        return task;
    }

    private readonly record struct WriteOutcome(string? Problem, bool Refused, IReadOnlyList<string> Paths)
    {
        public static WriteOutcome Done(params string[] paths) => new(null, false, paths);
        public static WriteOutcome Refuse(string problem) => new(problem, true, []);
        public static WriteOutcome Fail(string problem) => new(problem, false, []);
    }

    private string? ParentLink(string parentId) =>
        Snapshot.Find(parentId) is { Source.Kind: PleyTaskKind.Note } parent ? TaskNoteCodec.FileTitle(parent.Source.RelativePath) : null;

    private WriteOutcome WriteNote(PleyTask current, PleyTask wanted, IReadOnlyCollection<PleyTaskField> fields, string text)
    {
        if (fields.Contains(PleyTaskField.Title) && wanted.Title.Trim().Length == 0) return WriteOutcome.Refuse("Une tâche a besoin d’un titre.");
        if (fields.Contains(PleyTaskField.Parent) && wanted.ParentId is { } parentId && ParentLink(parentId) is null)
            return WriteOutcome.Refuse("La tâche parente d’une note de tâche doit être une autre note de tâche.");
        var note = MarkdownNote.Parse(text);
        TaskNoteCodec.Apply(note, wanted, fields, settings.FieldMap, ParentLink, now());

        // The title of a note named after its file is its file name: the note is renamed, never over another one.
        string? renameTo = null;
        if (fields.Contains(PleyTaskField.Title) && settings.FieldMap.Title is null)
        {
            if (TaskNoteCodec.SafeFileName(wanted.Title) is not { } name) return WriteOutcome.Refuse("Ce titre ne peut pas devenir un nom de note.");
            var folder = PleyTaskVaultReader.BaseFolder(current.Source.RelativePath)!;
            var target = (folder.Length == 0 ? "" : folder + "/") + name + ".md";
            if (!string.Equals(target, current.Source.RelativePath, StringComparison.Ordinal))
            {
                if (reader!.FullPath(target) is not { } targetFull) return WriteOutcome.Refuse("Ce titre ne peut pas devenir un nom de note.");
                if (File.Exists(targetFull) && !string.Equals(target, current.Source.RelativePath, StringComparison.OrdinalIgnoreCase))
                    return WriteOutcome.Refuse($"Une note « {name} » existe déjà dans ce dossier.");
                renameTo = target;
            }
        }

        if (WriteIfUnchanged(current.Source.RelativePath, text, note.ToText()) is { } problem) return problem == Changed_ ? new WriteOutcome(Changed_, false, []) : WriteOutcome.Fail(problem);
        if (renameTo is null) return WriteOutcome.Done(current.Source.RelativePath);
        try
        {
            File.Move(reader!.FullPath(current.Source.RelativePath)!, reader.FullPath(renameTo)!, overwrite: false);
            return WriteOutcome.Done(current.Source.RelativePath, renameTo);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The fields are written; only the file name stayed. Said, not hidden.
            RefreshFiles([current.Source.RelativePath], PleyTaskChangeOrigin.Local);
            return WriteOutcome.Fail("La tâche est enregistrée, mais la note n’a pas pu être renommée.");
        }
    }

    /// <summary>The body lines of a note and the index of a checkbox in them (found by identity).</summary>
    private (MarkdownNote Note, List<string> Lines, int Index, int End, CheckboxLine Line)? FindLine(PleyTask task, string text)
    {
        var note = MarkdownNote.Parse(text);
        var lines = note.Body.Split('\n').ToList();
        // Same reading as the snapshot (file line numbers), so a copied line is told apart by its place.
        var read = reader!.ReadFile(task.Source.RelativePath, text, reader.Info(task.Source.RelativePath));
        var found = Occurrence(read.Tasks.Where(candidate => candidate.Source.Kind == PleyTaskKind.Checkbox), task.Id);
        if (found?.Source.Line is not { } number) return null;
        var normalized = text.TrimStart('\uFEFF').Replace("\r\n", "\n");
        var offset = normalized.Length >= note.Body.Length ? normalized[..^note.Body.Length].Count(c => c == '\n') : 0;
        var index = number - 1 - offset;
        if (index < 0 || index >= lines.Count || CheckboxCodec.Parse(lines[index]) is not { } line) return null;
        var (_, end) = PleyTaskVaultReader.IndentedText(lines.ToArray(), index, line.IndentWidth);
        return (note, lines, index, end, line);
    }

    private WriteOutcome WriteCheckbox(PleyTask current, PleyTask wanted, IReadOnlyCollection<PleyTaskField> fields, string text)
    {
        if (CheckboxCodec.Unsupported(current, wanted) is { Count: > 0 } unsupported) return WriteOutcome.Refuse("Impossible ici : " + string.Join(", ", unsupported) + ".");
        if (fields.Contains(PleyTaskField.Title) && wanted.Title.Trim().Length == 0) return WriteOutcome.Refuse("Une tâche a besoin d’un titre.");
        if (FindLine(current, text) is not { } found) return new WriteOutcome(Changed_, false, []);
        var (note, lines, index, end, line) = found;
        CheckboxCodec.Apply(line, wanted, fields, settings.CheckboxTag);
        Anchor(line, current.Id);
        lines[index] = line.ToText();
        if (fields.Contains(PleyTaskField.Description))
        {
            // The description lines (indented text before any sub-task) are replaced.
            var first = index + 1;
            var last = first;
            while (last <= end && !CheckboxCodec.IsCheckbox(lines[last])) last++;
            lines.RemoveRange(first, last - first);
            var indent = line.Indent + "  ";
            var description = wanted.Description.Replace("\r\n", "\n").Split('\n').Select(part => part.Trim()).Where(part => part.Length > 0).Select(part => indent + part).ToList();
            lines.InsertRange(first, description);
        }
        note.Body = string.Join('\n', lines);
        if (WriteIfUnchanged(current.Source.RelativePath, text, note.ToText()) is { } problem) return problem == Changed_ ? new WriteOutcome(Changed_, false, []) : WriteOutcome.Fail(problem);
        return WriteOutcome.Done(current.Source.RelativePath);
    }

    /// <summary>Gives a line the « ^pley-… » anchor of its identity when it has neither « 🆔 » nor an anchor, so it keeps
    /// its identity after its words change or it moves.</summary>
    private static void Anchor(CheckboxLine line, string id)
    {
        if (line.BlockId is not null || line.HasField(CheckboxCodec.TaskId)) return;
        var baseId = id.Contains('~') ? id[..id.IndexOf('~')] : id;
        if (baseId.StartsWith('c')) line.BlockId = "pley-" + baseId[1..];
    }

    public Task<PleyTaskResult> CompleteAsync(string id, CancellationToken cancellationToken = default) => Exclusive(() =>
    {
        if (Refusal() is { } refused) return PleyTaskResult.Refused(refused);
        if (Locate(id) is not { } located) return PleyTaskResult.NotFound();
        var current = located.Task;
        if (current.IsFinished) return new PleyTaskResult(PleyTaskOutcome.Succeeded, current);
        var today = DateOnly.FromDateTime(LocalNow);
        var rule = current.Recurrence is { IsUnderstood: true } understood ? understood : null;
        var nextDay = rule?.Next(current.Due ?? current.Scheduled ?? current.Start, today);

        if (current.Source.Kind == PleyTaskKind.Note && nextDay is { } noteNext)
        {
            // A repeating note task stays one note: its dates move to the next occurrence, the day it was done is kept.
            var shift = noteNext.DayNumber - (current.Due ?? current.Scheduled ?? current.Start ?? today).DayNumber;
            var moved = current with
            {
                Status = PleyTaskStatus.Todo,
                Due = current.Due?.AddDays(shift) ?? (current.Scheduled is null && current.Start is null ? noteNext : null),
                Scheduled = current.Scheduled?.AddDays(shift),
                Start = current.Start?.AddDays(shift),
                Reminder = current.Reminder?.AddDays(shift),
                Completed = today,
            };
            var result = Update(moved, current, "Terminée (récurrente)");
            return result.Succeeded ? result with { NextOccurrence = result.Task } : result;
        }
        if (current.Source.Kind == PleyTaskKind.Checkbox && nextDay is { } lineNext)
            return CompleteRepeatingCheckbox(current, located.Text, lineNext, today);
        return Update(current with { Status = PleyTaskStatus.Done, Completed = today }, current, "Terminée");
    }, cancellationToken);

    /// <summary>As Obsidian Tasks does: the next occurrence is a new line above, the finished one is checked.</summary>
    private PleyTaskResult CompleteRepeatingCheckbox(PleyTask current, string text, DateOnly nextDay, DateOnly today)
    {
        if (!current.IsWritable) return PleyTaskResult.Refused(current.ReadOnlyReason ?? "Cette tâche ne peut pas être modifiée.");
        if (FindLine(current, text) is not { } found) return PleyTaskResult.NotFound();
        var (note, lines, index, _, line) = found;
        var shift = nextDay.DayNumber - (current.Due ?? current.Scheduled ?? current.Start ?? today).DayNumber;
        var nextLine = CheckboxCodec.Parse(lines[index])!;
        nextLine.BlockId = null;
        nextLine.SetField(CheckboxCodec.TaskId, null);
        var next = current with
        {
            Status = PleyTaskStatus.Todo,
            Due = current.Due?.AddDays(shift),
            Scheduled = current.Scheduled?.AddDays(shift),
            Start = current.Start?.AddDays(shift),
            Reminder = current.Reminder?.AddDays(shift),
            Completed = null,
        };
        if (current.Due is null && current.Scheduled is null && current.Start is null) next = next with { Due = nextDay };
        CheckboxCodec.Apply(nextLine, next, [PleyTaskField.Status, PleyTaskField.Due, PleyTaskField.Scheduled, PleyTaskField.Start, PleyTaskField.Reminder, PleyTaskField.Completed], settings.CheckboxTag);
        var nextId = "c" + RandomHex(10);
        nextLine.BlockId = "pley-" + nextId[1..];

        CheckboxCodec.Apply(line, current with { Status = PleyTaskStatus.Done, Completed = today }, [PleyTaskField.Status], settings.CheckboxTag);
        Anchor(line, current.Id);
        lines[index] = line.ToText();
        lines.Insert(index, nextLine.ToText());
        note.Body = string.Join('\n', lines);
        if (WriteIfUnchanged(current.Source.RelativePath, text, note.ToText()) is { } problem)
            return new PleyTaskResult(PleyTaskOutcome.Failed, current, problem == Changed_ ? "La note a changé pendant l’écriture : réessayez." : problem);
        RefreshFiles([current.Source.RelativePath], PleyTaskChangeOrigin.Local);
        var after = Snapshot.Find(current.Id);
        var created = Snapshot.Find(nextId);
        return new PleyTaskResult(PleyTaskOutcome.Succeeded, after, Undo: new PleyTaskUndo("Terminée (récurrente)") { Before = current, After = after, CreatedOccurrence = created })
        {
            NextOccurrence = created,
        };
    }

    public Task<PleyTaskResult> ReopenAsync(string id, CancellationToken cancellationToken = default) => Exclusive(() =>
    {
        if (Refusal() is { } refused) return PleyTaskResult.Refused(refused);
        if (Locate(id) is not { } located) return PleyTaskResult.NotFound();
        var current = located.Task;
        if (current.Status == PleyTaskStatus.Todo && current.Completed is null) return new PleyTaskResult(PleyTaskOutcome.Succeeded, current);
        return Update(current with { Status = PleyTaskStatus.Todo, Completed = null }, current, "Rouverte");
    }, cancellationToken);

    public Task<PleyTaskResult> DeleteAsync(string id, string expectedVersion, CancellationToken cancellationToken = default) => Exclusive(() =>
    {
        if (Refusal() is { } refused) return PleyTaskResult.Refused(refused);
        if (Locate(id) is not { } located) return PleyTaskResult.NotFound();
        var current = located.Task;
        // Deleted only as the person saw it: a task changed in Obsidian since (on any field) is shown again first.
        if (current.Version != expectedVersion)
        {
            var seen = Remembered(current with { Version = expectedVersion });
            var differences = seen is null ? PleyTaskFields.All.ToList() : PleyTaskFields.Changed(seen, current);
            if (differences.Count > 0)
                return new PleyTaskResult(PleyTaskOutcome.Conflict, current, "Cette tâche a changé dans Obsidian entre-temps : vérifiez-la avant de la supprimer.")
                {
                    ConflictingFields = seen is null ? [] : differences.Select(PleyTaskFields.French).ToList(),
                };
        }
        if (!current.IsWritable) return PleyTaskResult.Refused(current.ReadOnlyReason ?? "Cette tâche ne peut pas être supprimée depuis PleyCompanion.");
        return current.Source.Kind == PleyTaskKind.Note ? TrashNote(current) : RemoveLines(current, located.Text);
    }, cancellationToken);

    private PleyTaskResult TrashNote(PleyTask current)
    {
        var source = reader!.FullPath(current.Source.RelativePath);
        if (source is null) return PleyTaskResult.Refused("Ce chemin n’est pas autorisé.");
        var name = Path.GetFileName(source);
        var trash = Path.Combine(reader.Vault, ".trash");
        try
        {
            if (Directory.Exists(trash) && ObsidianVault.IsLink(new DirectoryInfo(trash))) return PleyTaskResult.Refused("La corbeille du coffre est un lien : rien n’est déplacé.");
            Directory.CreateDirectory(trash);
            var target = UniqueFile(trash, Path.GetFileNameWithoutExtension(name), ".md");
            File.Move(source, target, overwrite: false);
            RefreshFiles([current.Source.RelativePath], PleyTaskChangeOrigin.Local);
            return new PleyTaskResult(PleyTaskOutcome.Succeeded, current, Undo: new PleyTaskUndo("Suppression")
            {
                Before = current,
                TrashedRelativePath = ".trash/" + Path.GetFileName(target),
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new PleyTaskResult(PleyTaskOutcome.Failed, current, "La note n’a pas pu être mise dans la corbeille du coffre.");
        }
    }

    private PleyTaskResult RemoveLines(PleyTask current, string text)
    {
        if (FindLine(current, text) is not { } found) return PleyTaskResult.NotFound();
        var (note, lines, index, end, _) = found;
        var removed = lines.GetRange(index, end - index + 1);
        lines.RemoveRange(index, end - index + 1);
        note.Body = string.Join('\n', lines);
        if (WriteIfUnchanged(current.Source.RelativePath, text, note.ToText()) is { } problem)
            return new PleyTaskResult(PleyTaskOutcome.Failed, current, problem == Changed_ ? "La note a changé pendant l’écriture : réessayez." : problem);
        RefreshFiles([current.Source.RelativePath], PleyTaskChangeOrigin.Local);
        return new PleyTaskResult(PleyTaskOutcome.Succeeded, current, Undo: new PleyTaskUndo("Suppression")
        {
            Before = current with { Source = current.Source with { Line = index + 1 } },
            RemovedLines = removed,
        });
    }

    public Task<PleyTaskResult> UndoAsync(PleyTaskUndo undo, CancellationToken cancellationToken = default) => Exclusive(() =>
    {
        if (Refusal() is { } refused) return PleyTaskResult.Refused(refused);
        // The next occurrence a completion created is removed only as it was written: changed in Obsidian since (its
        // words, dates or new sub-tasks), it is kept and nothing is undone.
        if (undo.CreatedOccurrence is { } occurrence && Locate(occurrence.Id) is { } createdNow && createdNow.Task.Version != occurrence.Version)
            return new PleyTaskResult(PleyTaskOutcome.Conflict, createdNow.Task, "La prochaine occurrence a changé dans Obsidian : rien n’est annulé, pour ne pas perdre ces changements.");
        var result = Undo(undo);
        // Then, once the finished task is open again, its next occurrence goes (checked again: the file was rewritten).
        if (result.Succeeded && undo.CreatedOccurrence is { } created && Locate(created.Id) is { } still && still.Task.Source.Kind == PleyTaskKind.Checkbox)
        {
            if (still.Task.Version != created.Version)
                return new PleyTaskResult(PleyTaskOutcome.Conflict, still.Task, "La tâche est rouverte, mais sa prochaine occurrence a changé dans Obsidian : elle est gardée.");
            if (RemoveLines(still.Task, still.Text) is { Succeeded: false } notRemoved)
                return notRemoved with { Problem = "La tâche est rouverte, mais sa prochaine occurrence n’a pas pu être retirée : " + notRemoved.Problem, Undo = null };
            result = result with { Task = Snapshot.Find(result.Task?.Id ?? "") ?? result.Task };
        }
        return result;
    }, cancellationToken);

    private PleyTaskResult Undo(PleyTaskUndo undo)
    {
        if (undo.TrashedRelativePath is { } trashed && undo.Before is { } deleted) return RestoreNote(trashed, deleted);
        if (undo.RemovedLines is { } removedLines && undo.Before is { } removedTask) return RestoreLines(removedLines, removedTask);
        if (undo.Before is null && undo.After is { } created)
        {
            if (Locate(created.Id) is not { } located) return PleyTaskResult.NotFound();
            if (located.Task.Version != created.Version && PleyTaskFields.Changed(created, located.Task).Count > 0)
                return new PleyTaskResult(PleyTaskOutcome.Conflict, located.Task, "Cette tâche a changé depuis sa création : elle n’est pas supprimée.");
            return located.Task.Source.Kind == PleyTaskKind.Note ? TrashNote(located.Task) : RemoveLines(located.Task, located.Text);
        }
        if (undo.Before is { } before && undo.After is { } after)
        {
            var target = before with { Id = after.Id, Version = after.Version, Source = after.Source };
            var result = Update(target, after, "Annulation");
            return result with { Undo = null };
        }
        return PleyTaskResult.Refused("Rien à annuler.");
    }

    private PleyTaskResult RestoreNote(string trashedRelativePath, PleyTask before)
    {
        var from = Path.Combine(reader!.Vault, trashedRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(from)) return PleyTaskResult.Refused("La note n’est plus dans la corbeille du coffre.");
        var wanted = reader.FullPath(before.Source.RelativePath);
        if (wanted is null) return PleyTaskResult.Refused("Ce chemin n’est pas autorisé.");
        try
        {
            var folder = Path.GetDirectoryName(wanted)!;
            if (SafeFolder(PleyTaskVaultReader.BaseFolder(before.Source.RelativePath) ?? "", create: true) is null) return PleyTaskResult.Refused("Un dossier du chemin est un lien : rien n’est restauré.");
            var target = File.Exists(wanted) ? UniqueFile(folder, Path.GetFileNameWithoutExtension(wanted), ".md") : wanted;
            File.Move(from, target, overwrite: false);
            var relative = Path.GetRelativePath(reader.Vault, target).Replace('\\', '/');
            RefreshFiles([relative], PleyTaskChangeOrigin.Local);
            return new PleyTaskResult(PleyTaskOutcome.Succeeded, Snapshot.Find(before.Id));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new PleyTaskResult(PleyTaskOutcome.Failed, Problem: "La note n’a pas pu être restaurée.");
        }
    }

    private PleyTaskResult RestoreLines(IReadOnlyList<string> removed, PleyTask before)
    {
        var path = before.Source.RelativePath;
        if (reader!.ReadText(path) is not { } text) return PleyTaskResult.Refused("La note de cette tâche n’existe plus.");
        var note = MarkdownNote.Parse(text);
        var lines = note.Body.Split('\n').ToList();
        var at = Math.Clamp((before.Source.Line ?? lines.Count + 1) - 1, 0, lines.Count);
        lines.InsertRange(at, removed);
        note.Body = string.Join('\n', lines);
        if (WriteIfUnchanged(path, text, note.ToText()) is { } problem)
            return new PleyTaskResult(PleyTaskOutcome.Failed, Problem: problem == Changed_ ? "La note a changé pendant l’écriture : réessayez." : problem);
        RefreshFiles([path], PleyTaskChangeOrigin.Local);
        return new PleyTaskResult(PleyTaskOutcome.Succeeded, Snapshot.Find(before.Id));
    }

    // MARK: - Creating

    public Task<PleyTaskResult> CreateAsync(PleyTaskDraft draft, CancellationToken cancellationToken = default) => Exclusive(() => Create(draft), cancellationToken);

    private PleyTaskResult Create(PleyTaskDraft draft)
    {
        if (Refusal() is { } refused) return PleyTaskResult.Refused(refused);
        if (string.IsNullOrWhiteSpace(draft.Title)) return PleyTaskResult.Refused("Une tâche a besoin d’un titre.");
        var parent = draft.ParentId is { } parentId ? Snapshot.Find(parentId) : null;
        if (draft.ParentId is not null && parent is null) return PleyTaskResult.Refused("La tâche parente n’existe plus.");
        if (parent is not null && (parent.Source.Kind == PleyTaskKind.Checkbox || settings.ReadCheckboxes))
            return CreateLine(draft, parent);
        return CreateNote(draft);
    }

    private PleyTaskResult CreateNote(PleyTaskDraft draft)
    {
        var folder = NewTaskFolder();
        if (SafeFolder(folder, create: true) is not { } fullFolder) return PleyTaskResult.Refused("Le dossier des nouvelles tâches n’est pas utilisable.");
        var name = TaskNoteCodec.SafeFileName(draft.Title) ?? "Tâche";
        var full = UniqueFile(fullFolder, name, ".md");
        var relative = Path.GetRelativePath(reader!.Vault, full).Replace('\\', '/');
        var id = "n" + RandomHex(10);
        var title = settings.FieldMap.Title is null ? Path.GetFileNameWithoutExtension(full) : draft.Title.Trim();
        var task = TaskFrom(draft, id, title, new PleyTaskSource(PleyTaskKind.Note, relative));
        var note = TaskNoteCodec.New(task, settings.FieldMap, ParentLink, now());
        try
        {
            using (var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var bytes = Encoding.UTF8.GetBytes(note.ToText());
                stream.Write(bytes);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new PleyTaskResult(PleyTaskOutcome.Failed, Problem: "La note de la tâche n’a pas pu être créée.");
        }
        RefreshFiles([relative], PleyTaskChangeOrigin.Local);
        var created = Snapshot.Find(id);
        if (created is null)
            return new PleyTaskResult(PleyTaskOutcome.Succeeded, task, $"La tâche est créée dans « {relative} », mais les filtres de la base ne l’affichent pas.");
        return new PleyTaskResult(PleyTaskOutcome.Succeeded, created, Undo: new PleyTaskUndo("Création") { After = created });
    }

    private PleyTaskResult CreateLine(PleyTaskDraft draft, PleyTask parent)
    {
        if (!parent.IsWritable) return PleyTaskResult.Refused(parent.ReadOnlyReason ?? "La tâche parente ne peut pas être modifiée.");
        var path = parent.Source.RelativePath;
        if (reader!.ReadText(path) is not { } text) return PleyTaskResult.NotFound();
        var note = MarkdownNote.Parse(text);
        var lines = note.Body.Split('\n').ToList();
        int at;
        string indent;
        if (parent.Source.Kind == PleyTaskKind.Checkbox)
        {
            if (FindLine(parent, text) is not { } found) return PleyTaskResult.NotFound();
            at = found.End + 1;
            indent = found.Line.Indent + (found.Line.Indent.Contains('\t') || lines.Any(line => line.StartsWith('\t')) ? "\t" : "    ");
        }
        else
        {
            at = lines.Count;
            while (at > 0 && lines[at - 1].Trim().Length == 0) at--;
            indent = "";
        }
        var id = "c" + RandomHex(10);
        var task = TaskFrom(draft, id, draft.Title.Trim(), new PleyTaskSource(PleyTaskKind.Checkbox, path));
        var line = CheckboxCodec.New(task, indent, null, DateOnly.FromDateTime(LocalNow));
        line.BlockId = "pley-" + id[1..];
        lines.Insert(at, line.ToText());
        if (draft.Description.Trim().Length > 0)
            lines.InsertRange(at + 1, draft.Description.Replace("\r\n", "\n").Split('\n').Select(part => part.Trim()).Where(part => part.Length > 0).Select(part => indent + "  " + part));
        note.Body = string.Join('\n', lines);
        if (!note.Body.EndsWith('\n')) note.Body += "\n";
        if (WriteIfUnchanged(path, text, note.ToText()) is { } problem)
            return new PleyTaskResult(PleyTaskOutcome.Failed, Problem: problem == Changed_ ? "La note a changé pendant l’écriture : réessayez." : problem);
        RefreshFiles([path], PleyTaskChangeOrigin.Local);
        var created = Snapshot.Find(id);
        return new PleyTaskResult(PleyTaskOutcome.Succeeded, created ?? task, Undo: created is null ? null : new PleyTaskUndo("Création") { After = created });
    }

    private static PleyTask TaskFrom(PleyTaskDraft draft, string id, string title, PleyTaskSource source) => new()
    {
        Id = id,
        Title = title,
        Status = draft.Status,
        Due = draft.Due,
        DueTime = draft.Due is null ? null : draft.DueTime,
        Start = draft.Start,
        Scheduled = draft.Scheduled,
        Priority = draft.Priority,
        Project = string.IsNullOrWhiteSpace(draft.Project) ? null : draft.Project.Trim(),
        Tags = draft.Tags.Select(tag => tag.Trim().TrimStart('#')).Where(tag => tag.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        Description = draft.Description,
        ParentId = draft.ParentId,
        Recurrence = draft.Recurrence,
        Reminder = draft.Reminder,
        Source = source,
        Version = "",
    };

    /// <summary>Where new task notes go: the setting, else the folder the base filters on, else the base's own folder.</summary>
    private string NewTaskFolder()
    {
        if (settings.NewTaskFolder is { } chosen && ObsidianVault.CleanFolderName(chosen) is { } clean) return clean;
        if (baseFile?.Filter is { } filter && InFolder(filter) is { } folder && ObsidianVault.CleanFolderName(folder) is { } guessed) return guessed;
        return PleyTaskVaultReader.BaseFolder(settings.BasePath) ?? PleyTasksSettings.DefaultTaskFolder;
    }

    private static string? InFolder(BaseFilter filter) => filter switch
    {
        BaseFilter.Expression expression when InFolderPattern().Match(expression.Value.Source) is { Success: true } match => match.Groups["folder"].Value,
        BaseFilter.All all => all.Items.Select(InFolder).FirstOrDefault(folder => folder is not null),
        _ => null,
    };

    [GeneratedRegex(@"^\s*file\.inFolder\(\s*[""'](?<folder>[^""']+)[""']\s*\)\s*$")]
    private static partial Regex InFolderPattern();

    /// <summary>A folder of the vault, walked one segment at a time (never through a link), created when asked.</summary>
    private string? SafeFolder(string relativeFolder, bool create) => reader is null ? null : SafeFolder(reader.Vault, relativeFolder, create);

    internal static string? SafeFolder(string vault, string relativeFolder, bool create)
    {
        var current = vault;
        if (relativeFolder.Length == 0) return current;
        if (ObsidianVault.CleanFolderName(relativeFolder) is not { } clean) return null;
        try
        {
            foreach (var segment in clean.Split('/'))
            {
                current = Path.Combine(current, segment);
                var info = new DirectoryInfo(current);
                if (info.Exists) { if (ObsidianVault.IsLink(info)) return null; continue; }
                if (File.Exists(current) || !create) return null;
                Directory.CreateDirectory(current);
            }
            return current;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string UniqueFile(string folder, string name, string extension)
    {
        var path = Path.Combine(folder, name + extension);
        for (var i = 2; File.Exists(path) && i < 10_000; i++) path = Path.Combine(folder, $"{name} {i}{extension}");
        return path;
    }

    private static string RandomHex(int length) => Convert.ToHexString(RandomNumberGenerator.GetBytes((length + 1) / 2)).ToLowerInvariant()[..length];

    // MARK: - Bases

    public Task<IReadOnlyList<PleyTaskBaseInfo>> FindBasesAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<PleyTaskBaseInfo>>(() =>
    {
        var current = PleyTasksSettings.Load(preferences);
        if (current.VaultPath is not { } vaultPath || !ObsidianVault.Check(vaultPath).IsUsable) return [];
        var finder = new PleyTaskVaultReader(vaultPath, current, null, null, LocalNow);
        var (bases, _) = finder.ListFiles(".base", MaximumBases, cancellationToken);
        var result = new List<PleyTaskBaseInfo>();
        foreach (var path in bases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (finder.ReadText(path) is not { } text || text.Length > ObsidianBaseFile.MaximumBytes) continue;
            var parsed = ObsidianBaseFile.Parse(text.TrimStart('﻿'));
            var views = parsed.Views.Select(view => new PleyTaskView(PleyTaskViews.BaseViewId(path, view.Name), view.Name, PleyTaskViewKind.Base, view.IsInterpretable, view.Problem, view.Type)).ToList();
            result.Add(new PleyTaskBaseInfo(path, BaseName(path), parsed.IsCompatible, parsed.Problem, views)
            {
                Incompatibilities = parsed.Incompatibilities,
                Properties = parsed.Properties,
            });
        }
        return result;
    }, cancellationToken);

    public async Task<PleyTaskConnection> ConnectBaseAsync(string baseRelativePath, string? viewId, PleyTaskFieldMap? map = null, CancellationToken cancellationToken = default)
    {
        var problem = await Task.Run(() =>
        {
            var current = PleyTasksSettings.Load(preferences);
            if (current.VaultPath is not { } vaultPath || !ObsidianVault.Check(vaultPath).IsUsable) return "Choisissez d’abord votre coffre Obsidian.";
            var finder = new PleyTaskVaultReader(vaultPath, current, null, null, LocalNow);
            var clean = baseRelativePath.Replace('\\', '/').Trim('/');
            if (!clean.EndsWith(".base", StringComparison.OrdinalIgnoreCase) || finder.ReadText(clean) is not { } text) return "Cette base est introuvable dans le coffre.";
            var parsed = ObsidianBaseFile.Parse(text.TrimStart('﻿'));
            var chosenMap = map ?? PleyTaskFieldMap.Guess(parsed.Properties);
            preferences.Set(PleyTasksSettings.BaseKey, clean);
            preferences.Set(PleyTasksSettings.ViewKey, viewId ?? "");
            preferences.Set(PleyTasksSettings.FieldMapKey, JsonSerializer.Serialize(chosenMap));
            preferences.Set(PleyTasksSettings.EnabledKey, true);
            return null;
        }, cancellationToken).ConfigureAwait(false);
        if (problem is not null)
        {
            var current = Snapshot.Connection;
            return current with { Problem = problem };
        }
        await RefreshAsync(cancellationToken).ConfigureAwait(false);
        return Snapshot.Connection;
    }

    public async Task<PleyTaskConnection> CreateDefaultBaseAsync(CancellationToken cancellationToken = default)
    {
        var (path, problem) = await Task.Run<(string?, string?)>(() =>
        {
            var current = PleyTasksSettings.Load(preferences) with { BasePath = null };
            if (current.VaultPath is not { } vaultPath || !ObsidianVault.Check(vaultPath).IsUsable) return (null, "Choisissez d’abord votre coffre Obsidian (Paramètres › Mémoire › Assistant Obsidian).");
            var maker = new PleyTaskVaultReader(vaultPath, current, null, null, LocalNow);
            var basePath = PleyTasksSettings.DefaultBaseFolder + "/" + PleyTasksSettings.DefaultBaseFileName;
            try
            {
                if (SafeFolder(maker.Vault, PleyTasksSettings.DefaultTaskFolder, create: true) is null) return (null, "Le dossier « Pley Tasks » n’a pas pu être créé dans le coffre.");
                var full = maker.FullPath(basePath)!;
                // An existing base is reused as is, never replaced.
                if (!File.Exists(full))
                {
                    using var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    stream.Write(Encoding.UTF8.GetBytes(ObsidianBaseFile.DefaultText(PleyTasksSettings.DefaultTaskFolder, PleyTaskFieldMap.Default)));
                }
                var welcomeFolder = SafeFolder(maker.Vault, PleyTasksSettings.DefaultTaskFolder, create: false)!;
                if (!Directory.EnumerateFiles(welcomeFolder, "*.md").Any())
                {
                    var welcome = TaskNoteCodec.New(new PleyTask
                    {
                        Id = "n" + RandomHex(10),
                        Title = "Découvrir Pley Tasks",
                        Due = DateOnly.FromDateTime(LocalNow),
                        Description = "Cette tâche est une note de votre coffre. Modifiez-la ici ou dans Obsidian : PleyCompanion relit le fichier.",
                        Source = new PleyTaskSource(PleyTaskKind.Note, PleyTasksSettings.DefaultTaskFolder + "/Découvrir Pley Tasks.md"),
                        Version = "",
                    }, PleyTaskFieldMap.Default, _ => null, now());
                    using var stream = new FileStream(Path.Combine(welcomeFolder, "Découvrir Pley Tasks.md"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    stream.Write(Encoding.UTF8.GetBytes(welcome.ToText()));
                }
                return (basePath, null);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return (null, "La base Pley Tasks n’a pas pu être créée dans le coffre.");
            }
        }, cancellationToken).ConfigureAwait(false);
        if (path is null) return Snapshot.Connection with { Problem = problem };
        return await ConnectBaseAsync(path, null, PleyTaskFieldMap.Default, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        preferences.Changed -= OnPreferenceChanged;
        StopWatching();
        watchTimer?.Dispose();
        periodicTimer?.Dispose();
        preferenceTimer?.Dispose();
    }
}
