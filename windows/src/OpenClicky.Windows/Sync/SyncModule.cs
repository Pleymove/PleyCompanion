//
//  SyncModule.cs
//  PleyCompanion (Pley Sync)
//
//  Pley Sync's owner in the app: builds the SyncEngine on the categories of « Mes données » (the same store instances
//  the windows show), synchronises in a task while it is on (30 seconds after start, then every 3 minutes, and 15
//  seconds after another PC wrote its file in the folder), and opens the Pley Sync window. Off by default: nothing
//  runs and nothing is watched until the person connects a folder.
//
//  Never on the interface thread: the engine runs in a task, one synchronisation at a time; the categories marshal
//  their store calls to the dispatcher themselves.
//

using System.IO;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Sync;
using CoreDataLibrary = OpenClicky.Core.DataLibrary.DataLibrary;

namespace OpenClicky.Windows.Sync;

internal sealed class SyncModule : IDisposable
{
    public static readonly TimeSpan FirstSyncDelay = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan AfterRemoteWriteDelay = TimeSpan.FromSeconds(15);

    private readonly Dispatcher dispatcher;
    private readonly Preferences preferences;
    private readonly DispatcherTimer timer;
    private readonly DispatcherTimer debounce;
    private readonly List<IDisposable> observations = [];
    private readonly CancellationTokenSource stopping = new();
    private FileSystemWatcher? watcher;
    private string? watchedFolder;
    private SyncWindow? window;
    private int running;
    private bool disposed;

    private SyncModule(SyncEngine engine, Preferences preferences, Dispatcher dispatcher)
    {
        Engine = engine;
        this.preferences = preferences;
        this.dispatcher = dispatcher;
        Provider = new SyncLauncherProvider(() => Show(), () => SyncSoon(force: true), () => Engine.IsConfigured);
        timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = FirstSyncDelay };
        timer.Tick += (_, _) =>
        {
            timer.Interval = SyncSettings.Interval;
            SyncSoon();
        };
        debounce = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = AfterRemoteWriteDelay };
        debounce.Tick += (_, _) =>
        {
            debounce.Stop();
            SyncSoon();
        };
    }

    public SyncEngine Engine { get; }

    /// <summary>« Pley Sync » and « Synchroniser maintenant » in Alt + Espace.</summary>
    public SyncLauncherProvider Provider { get; }

    /// <summary>The app's module, for the Settings row (Confidentialité › Pley Sync); null in probes and tests.</summary>
    public static SyncModule? Current { get; private set; }

    /// <summary>Whether a synchronisation is running now.</summary>
    public bool IsRunning => Volatile.Read(ref running) == 1;

    /// <summary>A synchronisation started or ended (any thread): the window redraws its state.</summary>
    public event Action? StateChanged;

    public static SyncModule Create(CoreDataLibrary library, Preferences preferences, Dispatcher dispatcher)
    {
        var engine = new SyncEngine(preferences, () => library.Categories.OfType<ISyncableCategory>().ToList(), new DpapiSyncKeyProtector(),
            appVersion: AppVersion.ShortVersion);
        return new SyncModule(engine, preferences, dispatcher);
    }

    public void Start()
    {
        Current = this;
        observations.Add(preferences.Observe(SyncSettings.EnabledKey, () => dispatcher.BeginInvoke(Reconfigure)));
        observations.Add(preferences.Observe(SyncSettings.FolderKey, () => dispatcher.BeginInvoke(Reconfigure)));
        observations.Add(preferences.Observe(SyncSettings.CategoriesKey, () => dispatcher.BeginInvoke(() => SyncSoon())));
        Reconfigure();
        // The PCs of the folder are read from the disk once, off the interface thread, before the window asks for them.
        if (Engine.IsConfigured) _ = Task.Run(() =>
        {
            try { Engine.Devices(); }
            catch (Exception error) { AppLog.Write($"sync: state not read: {error.GetType().Name}"); }
        });
    }

    /// <summary>Starts or stops the timer and the folder's watcher to match the preferences (interface thread).</summary>
    private void Reconfigure()
    {
        if (disposed) return;
        var folder = Engine.IsConfigured ? Engine.FolderPath : null;
        if (folder is null)
        {
            timer.Stop();
            debounce.Stop();
            StopWatching();
            return;
        }
        if (!timer.IsEnabled)
        {
            timer.Interval = FirstSyncDelay;
            timer.Start();
        }
        if (!string.Equals(folder, watchedFolder, StringComparison.OrdinalIgnoreCase)) Watch(folder);
    }

    private void Watch(string folder)
    {
        StopWatching();
        try
        {
            var devices = Path.Combine(folder, SyncEngine.DevicesFolderName);
            if (!Directory.Exists(devices)) return;
            var created = new FileSystemWatcher(devices, "*" + SyncEngine.DeviceExtension)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false,
            };
            created.Changed += OnFolderChanged;
            created.Created += OnFolderChanged;
            created.Renamed += OnFolderChanged;
            created.Deleted += OnFolderChanged;
            created.Error += (_, _) => dispatcher.BeginInvoke(() => { watchedFolder = null; Reconfigure(); });
            created.EnableRaisingEvents = true;
            watcher = created;
            watchedFolder = folder;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // A folder that can't be watched (some network shares): the timer still synchronises every 3 minutes.
            AppLog.Write($"sync: folder not watched: {error.GetType().Name}");
        }
    }

    private void StopWatching()
    {
        if (watcher is { } current)
        {
            current.EnableRaisingEvents = false;
            current.Changed -= OnFolderChanged;
            current.Created -= OnFolderChanged;
            current.Renamed -= OnFolderChanged;
            current.Deleted -= OnFolderChanged;
            current.Dispose();
        }
        watcher = null;
        watchedFolder = null;
    }

    // A storage service writes a file in several steps: one synchronisation once it has been quiet for 15 seconds.
    private void OnFolderChanged(object sender, FileSystemEventArgs e) => dispatcher.BeginInvoke(() =>
    {
        if (disposed) return;
        debounce.Stop();
        debounce.Start();
    });

    /// <summary>Synchronises in a task (any thread); does nothing while one is running or when it is off.</summary>
    public Task<SyncReport?> SyncSoon(bool force = false)
    {
        if (disposed || !Engine.IsConfigured) return Task.FromResult<SyncReport?>(null);
        if (Interlocked.Exchange(ref running, 1) == 1) return Task.FromResult<SyncReport?>(null);
        RaiseStateChanged();
        return Task.Run<SyncReport?>(() =>
        {
            try
            {
                return Engine.SyncNow(force, stopping.Token);
            }
            catch (Exception error)
            {
                AppLog.Write($"sync: failed: {error.GetType().Name}");
                return null;
            }
            finally
            {
                Interlocked.Exchange(ref running, 0);
                RaiseStateChanged();
            }
        });
    }

    private void RaiseStateChanged()
    {
        try { StateChanged?.Invoke(); }
        catch (Exception error) { AppLog.Write($"sync: a listener failed: {error.GetType().Name}"); }
    }

    /// <summary>Opens the window (any thread).</summary>
    public void Show()
    {
        void Present()
        {
            if (disposed) return;
            if (window is null)
            {
                // Closed, not hidden: the next Show builds a fresh one.
                var created = new SyncWindow(this, preferences);
                created.Closed += (_, _) => { if (window == created) window = null; };
                window = created;
            }
            window.Present();
        }
        if (dispatcher.CheckAccess()) Present();
        else dispatcher.BeginInvoke(Present);
    }

    /// <summary>After Connect or Stop (from the window): timer and watcher follow, and a first synchronisation runs.</summary>
    public void Reconnected()
    {
        dispatcher.BeginInvoke(() =>
        {
            Reconfigure();
            _ = SyncSoon(force: true);
        });
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        stopping.Cancel();
        timer.Stop();
        debounce.Stop();
        StopWatching();
        foreach (var observation in observations) observation.Dispose();
        observations.Clear();
        if (Current == this) Current = null;
        window?.Close();
        window = null;
        StateChanged = null;
        // A synchronisation still running stops at its next check (and its token's disposal is caught there).
        stopping.Dispose();
    }
}
