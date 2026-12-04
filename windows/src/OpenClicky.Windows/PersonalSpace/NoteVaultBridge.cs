// Keeps Pley Notes and the Obsidian vault in agreement while the notes live there (Espace personnel, 0.14).
//
// A pass (NoteVaultReconciler) runs a moment after a note changes here, a moment after a file changes in the notes'
// folder (FileSystemWatcher), every two minutes as a safety net, and when the app starts. The store is read and
// changed on the interface thread; every file is read and written on a background thread. One pass at a time: a
// change during a pass asks for another one after it. Nothing runs while the notes are kept on this PC.

using System.IO;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Notes;
using OpenClicky.Core.PersonalSpace;
using OpenClicky.Core.PleyMemory;

namespace OpenClicky.Windows.PersonalSpace;

internal sealed class NoteVaultBridge : IDisposable
{
    private static readonly TimeSpan LocalDelay = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan FileDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SafetyInterval = TimeSpan.FromMinutes(2);

    private readonly PleyNotesStore store;
    private readonly Preferences preferences;
    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer soon;
    private readonly DispatcherTimer safety;
    private readonly List<IDisposable> observations = [];
    private FileSystemWatcher? watcher;
    private string? watchedFolder;
    private bool running;
    private bool again;
    private bool confirmRemovals;
    private bool migrating;
    private bool disposed;

    public NoteVaultBridge(PleyNotesStore store, Preferences preferences, Dispatcher dispatcher)
    {
        this.store = store;
        this.preferences = preferences;
        this.dispatcher = dispatcher;
        soon = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = LocalDelay };
        soon.Tick += (_, _) => { soon.Stop(); _ = RunAsync(); };
        safety = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = SafetyInterval };
        safety.Tick += (_, _) => _ = RunAsync();
    }

    public PleyNotesStore Store => store;

    public NoteVaultSettings Settings => NoteVaultSettings.Load(preferences);

    public NoteVaultStatus Status { get; private set; } = NoteVaultStatus.Off;

    /// <summary>Raised on the interface thread after each pass.</summary>
    public event Action? StatusChanged;

    public bool IsBusy => running || migrating;

    public void Start()
    {
        store.Changed += OnNoteChanged;
        observations.Add(preferences.Observe(NoteVaultSettings.EnabledKey, () => dispatcher.InvokeAsync(Restart)));
        observations.Add(preferences.Observe(NoteVaultSettings.FolderKey, () => dispatcher.InvokeAsync(Restart)));
        observations.Add(preferences.Observe(MemorySettings.VaultKey, () => dispatcher.InvokeAsync(Restart)));
        Restart();
    }

    private void Restart()
    {
        if (disposed) return;
        var settings = Settings;
        store.VaultIsSource = settings.IsActive;
        if (!settings.IsActive)
        {
            StopWatching();
            safety.Stop();
            Status = NoteVaultStatus.Off;
            StatusChanged?.Invoke();
            return;
        }
        Watch(settings);
        safety.Start();
        _ = RunAsync();
    }

    private void OnNoteChanged(string noteId)
    {
        if (!store.VaultIsSource || migrating) return;
        soon.Stop();
        soon.Interval = LocalDelay;
        soon.Start();
    }

    private void Watch(NoteVaultSettings settings)
    {
        string? folder = null;
        try
        {
            if (settings.VaultPath is { } vault && ObsidianVault.Check(vault).IsUsable)
                folder = Path.GetFullPath(Path.Combine([vault, .. settings.Folder.Split('/')]));
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { }
        if (folder == watchedFolder && watcher is not null) return;
        StopWatching();
        if (folder is null || !Directory.Exists(folder)) return;
        try
        {
            watcher = new FileSystemWatcher(folder, "*.md")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            watcher.Changed += OnFileEvent;
            watcher.Created += OnFileEvent;
            watcher.Deleted += OnFileEvent;
            watcher.Renamed += OnFileEvent;
            watcher.Error += (_, _) => dispatcher.InvokeAsync(() => _ = RunAsync());
            watcher.EnableRaisingEvents = true;
            watchedFolder = folder;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            AppLog.Write($"notes vault: folder not watched ({error.GetType().Name}); the two-minute pass remains");
            StopWatching();
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs eventArgs) => dispatcher.InvokeAsync(() =>
    {
        if (disposed || migrating) return;
        soon.Stop();
        soon.Interval = FileDelay;
        soon.Start();
    });

    private void StopWatching()
    {
        if (watcher is null) return;
        watcher.EnableRaisingEvents = false;
        watcher.Changed -= OnFileEvent;
        watcher.Created -= OnFileEvent;
        watcher.Deleted -= OnFileEvent;
        watcher.Renamed -= OnFileEvent;
        watcher.Dispose();
        watcher = null;
        watchedFolder = null;
    }

    /// <summary>« Confirmer » on the Espace personnel page: the notes gone from the vault go to Pley Notes' bin.</summary>
    public Task ConfirmRemovalsAsync()
    {
        confirmRemovals = true;
        return RunAsync();
    }

    /// <summary>One pass now (on the interface thread; the files are handled off it).</summary>
    public async Task RunAsync()
    {
        if (disposed || migrating) return;
        var settings = Settings;
        if (!settings.IsActive) return;
        if (running)
        {
            again = true;
            return;
        }
        running = true;
        var rounds = 0;
        try
        {
            do
            {
                rounds++;
                again = false;
                var snapshot = store.Notes.Concat(store.Bin).ToList();
                var options = new NoteVaultPassOptions { ConfirmRemovals = confirmRemovals };
                confirmRemovals = false;
                NoteVaultPassResult result;
                try { result = await Task.Run(() => NoteVaultReconciler.Run(snapshot, settings.VaultPath, settings.Folder, options)); }
                catch (Exception error)
                {
                    AppLog.Write($"notes vault: pass failed ({error.GetType().Name})");
                    break;
                }
                if (disposed) return;
                var applied = NoteVaultApply.To(store, result.Actions);
                if (result.Planned.Count > 0 || applied.Postponed > 0)
                    AppLog.Write($"notes vault: {string.Join(", ", result.Planned.GroupBy(item => item.Change).Select(group => $"{group.Key} {group.Count()}"))}; postponed {applied.Postponed}");
                Status = result.Status;
                if (result.Status.State == NoteVaultState.Ready) Watch(settings);
                StatusChanged?.Invoke();
                if (applied.Postponed > 0) again = true;
            }
            while (again && !disposed && rounds < 4);
        }
        finally { running = false; }
    }

    /// <summary>What the migration would do, read off the interface thread.</summary>
    public Task<NoteVaultPreview> PreviewAsync(string? vaultPath, string folder)
    {
        var snapshot = store.Notes.Concat(store.Bin).ToList();
        return Task.Run(() => NoteVaultMigration.Preview(snapshot, vaultPath, folder));
    }

    /// <summary>
    /// The migration the person confirmed: backup, first pass, verification. The vault becomes the notes' source of truth
    /// only when every note was read back identical; otherwise nothing changes for the notes (they stay on this PC).
    /// </summary>
    public async Task<(NoteVaultVerification Verification, string? Backup, string? Problem)> MigrateAsync(string vaultPath, string folder)
    {
        if (migrating) return (new NoteVaultVerification(0, []), null, "Une migration est déjà en cours.");
        migrating = true;
        soon.Stop();
        try
        {
            store.SaveNow();
            var now = DateTimeOffset.Now;
            string? backup;
            try { backup = await Task.Run(() => NoteVaultMigration.Backup(store.FilePath, now)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return (new NoteVaultVerification(0, []), null, "La sauvegarde de vos notes n’a pas pu être faite : rien n’a été déplacé.");
            }
            var snapshot = store.Notes.Concat(store.Bin).ToList();
            var pass = await Task.Run(() => NoteVaultReconciler.Run(snapshot, vaultPath, folder, new NoteVaultPassOptions { CreateFolder = true }));
            if (pass.Status.State is NoteVaultState.VaultMissing or NoteVaultState.FolderMissing)
                return (new NoteVaultVerification(0, []), backup, pass.Status.Sentence);
            NoteVaultApply.To(store, pass.Actions);
            store.SaveNow();
            var after = store.Notes.Concat(store.Bin).ToList();
            var verification = await Task.Run(() => NoteVaultMigration.Verify(after, vaultPath));
            AppLog.Write($"notes vault: migration {(verification.Succeeded ? "verified" : "not verified")} ({verification.Checked} notes, {verification.Problems.Count} problems)");
            if (!verification.Succeeded) return (verification, backup, null);
            NoteVaultMigration.Activate(preferences, folder, now);
            Status = pass.Status;
            StatusChanged?.Invoke();
            return (verification, backup, null);
        }
        finally
        {
            migrating = false;
            Restart();
        }
    }

    /// <summary>« Garder mes notes sur ce PC ».</summary>
    public void Leave()
    {
        NoteVaultMigration.Leave(preferences, store);
        Restart();
    }

    public int LinkedCount => store.Notes.Count(note => note.Vault is not null);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        store.Changed -= OnNoteChanged;
        foreach (var observation in observations) observation.Dispose();
        soon.Stop();
        safety.Stop();
        StopWatching();
    }
}
