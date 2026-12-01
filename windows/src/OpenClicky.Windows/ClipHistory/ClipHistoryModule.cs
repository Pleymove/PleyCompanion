//
//  ClipHistoryModule.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  Everything the clipboard history needs, built in one call for AppComposition:
//
//      clipHistory = ClipHistory.ClipHistoryModule.Create(platform, preferences, dispatcher);
//      launcherProviders.Register(clipHistory.LauncherProvider);
//      …
//      clipHistory.Dispose();   // when the app quits
//
//  It owns the store (%LOCALAPPDATA%\PleyCompanion\clipboard, encrypted with DPAPI), the watcher
//  (its own clipboard listener and STA thread), the launcher provider (« pp … ») and the history
//  window, where its settings live. The list is read in the background at start (never on the UI
//  thread), the watcher starts once it is read, and changes are saved in the background a moment
//  after they happen. Retention is applied at start, when a setting changes and once an hour.
//

using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.ClipHistory;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenUnderstanding;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.ClipHistory;

public sealed class ClipHistoryModule : IDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);

    private readonly Preferences preferences;
    private readonly Dispatcher dispatcher;
    private readonly ClipDeliveryHost host;
    private readonly ClipboardWatcher? watcher;
    private readonly List<IDisposable> observations = [];
    private readonly Timer saveTimer;
    private readonly Timer pruneTimer;
    private readonly object settingsLock = new();
    private ClipHistorySettings settings;
    private IReadOnlyList<string> screenExcluded;
    private ClipHistoryWindow? window;
    private volatile bool loaded;
    private volatile bool disposed;

    private ClipHistoryModule(ClipHistoryStore store, ClipDeliveryHost host, Preferences preferences, Dispatcher dispatcher,
                              Func<ClipHistoryModule, ClipboardWatcher?> watcherFactory)
    {
        Store = store;
        this.host = host;
        this.preferences = preferences;
        this.dispatcher = dispatcher;
        settings = ClipHistorySettings.Load(preferences);
        screenExcluded = ScreenExcludedApps(preferences);
        LauncherProvider = new ClipLauncherProvider(store, new ClipDelivery(host), id => dispatcher.BeginInvoke(() => OpenWindow(id)));
        LauncherProvider.Delivered += result => AppLog.Write($"clipboard history: {result.Outcome}");
        saveTimer = new Timer(_ => SaveNow(), null, Timeout.Infinite, Timeout.Infinite);
        pruneTimer = new Timer(_ => Prune(), null, PruneInterval, PruneInterval);
        store.Changed += ScheduleSave;
        foreach (var key in ClipHistorySettings.AllKeys.Append(ScreenPrivacySettings.ExcludedAppsKey))
            observations.Add(preferences.Observe(key, ReloadSettings));
        watcher = watcherFactory(this);
    }

    public ClipHistoryStore Store { get; }

    /// <summary>To register in the launcher (Id "clipboard", Order 50, category « Presse-papiers », keyword « pp »).</summary>
    public ClipLauncherProvider LauncherProvider { get; }

    /// <summary>The settings now (any thread).</summary>
    public ClipHistorySettings Settings
    {
        get { lock (settingsLock) return settings; }
    }

    /// <summary>The screen's « Applications jamais regardées », also ignored here.</summary>
    public IReadOnlyList<string> ScreenExcluded
    {
        get { lock (settingsLock) return screenExcluded; }
    }

    /// <summary>True once the saved list was read (the watcher starts then).</summary>
    public bool IsLoaded => loaded;

    internal ClipboardWatcher? Watcher => watcher;

    internal ClipHistoryWindow? Window => window;

    /// <summary>Raised on the UI thread once the saved list was read.</summary>
    public event Action? Loaded;

    public static ClipHistoryModule Create(PlatformServices platform, Preferences preferences, Dispatcher dispatcher)
    {
        var store = new ClipHistoryStore(new FileClipHistoryStorage(FileClipHistoryStorage.DefaultDirectory, new DpapiClipProtector()));
        var module = new ClipHistoryModule(store, Host(store, platform, dispatcher), preferences, dispatcher,
            self => new ClipboardWatcher(store, () => self.Settings, () => self.ScreenExcluded, platform.Clipboard, platform.TextInserter));
        module.StartLoading();
        return module;
    }

    /// <summary>
    /// A module on a given store, pasting nowhere (copies only) and without a watcher unless asked: for the CI probe
    /// (ClipHistoryProbe), which must not type into the runner's desktop.
    /// </summary>
    internal static ClipHistoryModule CreateDetached(ClipHistoryStore store, Preferences preferences, Dispatcher dispatcher,
                                                     IClipboard? clipboard = null, ITextInserter? inserter = null)
    {
        var host = new ClipDeliveryHost
        {
            ForegroundWindow = () => 0,
            ProcessIdOfWindow = _ => 0,
            ReadFocusedFieldAsync = _ => Task.FromResult(FocusedFieldSnapshot.Unknown),
            PutOnClipboard = item => inserter is null || PutOnClipboard(store, inserter, clipboard, item),
            SendPaste = () => TextInsertionOutcome.LeftOnClipboard,
            OwnProcessId = Environment.ProcessId,
        };
        var module = new ClipHistoryModule(store, host, preferences, dispatcher,
            self => clipboard is null || inserter is null ? null
                : new ClipboardWatcher(store, () => self.Settings, () => self.ScreenExcluded, clipboard, inserter));
        module.StartLoading();
        return module;
    }

    private static ClipDeliveryHost Host(ClipHistoryStore store, PlatformServices platform, Dispatcher dispatcher) => new()
    {
        ForegroundWindow = NativeMethods.GetForegroundWindow,
        ProcessIdOfWindow = NativeMethods.ProcessIdOf,
        ReadFocusedFieldAsync = platform.FocusedElements.SnapshotAsync,
        PutOnClipboard = item => dispatcher.CheckAccess() ? PutOnClipboard(store, platform.TextInserter, platform.Clipboard, item)
            : dispatcher.Invoke(() => PutOnClipboard(store, platform.TextInserter, platform.Clipboard, item)),
        SendPaste = SendPaste,
        OwnProcessId = Environment.ProcessId,
    };

    /// <summary>
    /// UI thread. Texts go through the dictation's clipboard writer (it also cancels a pending restore), which
    /// reports nothing: the clipboard is read back, so a clipboard held by another app is a failure, never a
    /// Ctrl + V of the previous copy.
    /// </summary>
    internal static bool PutOnClipboard(ClipHistoryStore store, ITextInserter inserter, IClipboard? clipboard, ClipItem item)
    {
        try
        {
            switch (item.Kind)
            {
                case ClipKind.Text or ClipKind.Link:
                {
                    var text = item.Text ?? "";
                    inserter.CopyToClipboard(text);
                    return clipboard is null || clipboard.GetText() == text;
                }
                case ClipKind.Files:
                {
                    var list = new System.Collections.Specialized.StringCollection();
                    list.AddRange([.. item.Paths ?? []]);
                    Clipboard.SetFileDropList(list);
                    return true;
                }
                case ClipKind.Image:
                {
                    if (store.ReadImage(item.Id) is not { } png) return false;
                    var frame = BitmapFrame.Create(new System.IO.MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    var data = new DataObject();
                    data.SetImage(frame);
                    // Apps that read "PNG" (browsers, Office) keep the transparency.
                    data.SetData("PNG", new System.IO.MemoryStream(png), false);
                    Clipboard.SetDataObject(data, copy: true);
                    return true;
                }
                default:
                    return false;
            }
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or InvalidOperationException
                                          or NotSupportedException or System.IO.IOException)
        {
            AppLog.Write($"clipboard history: clipboard not written ({error.GetType().Name})");
            return false;
        }
    }

    /// <summary>Ctrl + V to the app in front (the copy is already on the clipboard).</summary>
    private static TextInsertionOutcome SendPaste()
    {
        if (!FrontAppTextInserter.CanSendInputToForeground()) return TextInsertionOutcome.LeftOnClipboard;
        var inputs = new List<NativeMethods.INPUT>();
        var controlWasDown = FrontAppTextInserter.IsPhysicallyDown(VirtualKeys.LeftControl) || FrontAppTextInserter.IsPhysicallyDown(VirtualKeys.RightControl);
        if (!controlWasDown) inputs.Add(NativeMethods.VirtualKeyInput(VirtualKeys.LeftControl, keyUp: false));
        inputs.Add(NativeMethods.VirtualKeyInput(VirtualKeys.V, keyUp: false));
        inputs.Add(NativeMethods.VirtualKeyInput(VirtualKeys.V, keyUp: true));
        if (!controlWasDown) inputs.Add(NativeMethods.VirtualKeyInput(VirtualKeys.LeftControl, keyUp: true));
        return NativeMethods.Send([.. inputs]) == inputs.Count ? TextInsertionOutcome.Typed : TextInsertionOutcome.LeftOnClipboard;
    }

    private void StartLoading() => Task.Run(() =>
    {
        try
        {
            Store.Load();
            Store.Prune(Settings);
            Store.RemoveOrphanImages();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"clipboard history: load failed ({error.GetType().Name})");
        }
        loaded = true;
        if (Store.Problem != ClipStoreProblem.None) AppLog.Write($"clipboard history: {Store.Problem}");
        dispatcher.BeginInvoke(() =>
        {
            if (disposed) return;
            watcher?.SetEnabled(Settings.Enabled);
            Loaded?.Invoke();
        });
    });

    /// <summary>Puts a copy back on the clipboard (the window's « Copier »). UI thread.</summary>
    internal bool Copy(ClipItem item) => host.PutOnClipboard(item);

    /// <summary>Saves the settings the window changed (UI thread); the observers apply them.</summary>
    public void SaveSettings(ClipHistorySettings changed) => changed.Save(preferences);

    private void ReloadSettings()
    {
        ClipHistorySettings now;
        lock (settingsLock)
        {
            settings = ClipHistorySettings.Load(preferences);
            screenExcluded = ScreenExcludedApps(preferences);
            now = settings;
        }
        if (!loaded || disposed) return;
        dispatcher.BeginInvoke(() => { if (!disposed) watcher?.SetEnabled(now.Enabled); });
        Task.Run(Prune);
    }

    private static IReadOnlyList<string> ScreenExcludedApps(Preferences preferences) =>
        preferences.GetStringArray(ScreenPrivacySettings.ExcludedAppsKey) ?? ScreenPrivacySettings.DefaultExcludedApps;

    private void Prune()
    {
        if (!loaded || disposed) return;
        try { Store.Prune(Settings); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"clipboard history: prune failed ({error.GetType().Name})");
        }
    }

    private void ScheduleSave()
    {
        if (disposed) return;
        try { saveTimer.Change(SaveDelay, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    private readonly object saveLock = new();

    private void SaveNow()
    {
        lock (saveLock)
        {
            try { Store.Save(); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Write($"clipboard history: save failed ({error.GetType().Name})");
            }
        }
    }

    /// <summary>Opens (or brings forward) the history window, on a copy when an id is given. UI thread.</summary>
    public void OpenWindow(Guid? id = null)
    {
        if (disposed) return;
        if (window is null)
        {
            window = new ClipHistoryWindow(this);
            window.Closed += (_, _) => window = null;
            window.Show();
        }
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        if (id is { } selected) window.Select(selected);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var observation in observations) observation.Dispose();
        Store.Changed -= ScheduleSave;
        watcher?.Dispose();
        pruneTimer.Dispose();
        saveTimer.Dispose();
        if (loaded) SaveNow();
        if (dispatcher.CheckAccess()) window?.Close();
        else dispatcher.Invoke(() => window?.Close());
    }
}
