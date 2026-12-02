// The extension host in the app (Core/Extensions): built-in extensions over the modules AppComposition registered,
// local declarative extensions read from %LOCALAPPDATA%\PleyCompanion\Extensions, the management window, and the
// services the built-in actions use, sent to the UI thread where WPF or the clipboard needs it.
//
// In AppComposition: the modules still register into `providers`; ExtensionsModule.Create adopts them into the
// registry the launcher reads (same ids, same order, on by default).

using System.IO;
using System.Windows;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Extensions;
using OpenClicky.Core.FileSearch;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Settings;

namespace OpenClicky.Windows.Extensions;

internal sealed class ExtensionsModule
{
    public static string LocalDirectory => Path.Combine(OpenClickyPaths.AppDataDirectory, "Extensions");
    public static string StateFile => Path.Combine(OpenClickyPaths.AppDataDirectory, "extensions.json");

    private readonly Dispatcher dispatcher;
    private readonly Preferences preferences;
    private readonly IDesktopActionExecutor desktop;
    private ExtensionsWindow? window;

    private ExtensionsModule(ExtensionHost host, Dispatcher dispatcher, Preferences preferences, IDesktopActionExecutor desktop)
    {
        Host = host;
        this.desktop = desktop;
        this.dispatcher = dispatcher;
        this.preferences = preferences;
    }

    public ExtensionHost Host { get; }

    /// <summary>The registry the launcher reads: the modules' providers adopted by their built-in extensions.</summary>
    public LauncherProviderRegistry Launcher { get; } = new();

    /// <summary>
    /// Builds the host, adds the built-in extensions with their actions, adopts the modules' providers and reads the
    /// local extensions (a few small files, read once off the UI thread).
    /// </summary>
    public static ExtensionsModule Create(LauncherProviderRegistry modules, IDesktopActionExecutor desktop, IFileActions files,
        PleyNotesService notes, Dispatcher dispatcher, Preferences preferences, Action<string> notice, Action openSettings, Action startDictation,
        Action<string> copyText)
    {
        // extensions.json and the local manifests are read on a worker thread: nothing is read from disk at startup on the UI
        // thread. Until then built-in extensions are on (their default) and local ones off.
        var state = new ExtensionStateStore(StateFile, AppLog.Write, loadNow: false);
        var host = new ExtensionHost(state, new ActionRegistry(), AppVersion.ShortVersion, AppLog.Write)
        {
            OpenUrl = desktop.OpenUrl,
        };
        var module = new ExtensionsModule(host, dispatcher, preferences, desktop);
        Task OnUi(Action action) => dispatcher.InvokeAsync(action).Task;
        var services = new BuiltInServices
        {
            Desktop = desktop,
            Files = files,
            CreateNote = async (title, text) =>
            {
                var created = false;
                await OnUi(() => { notes.Create(text, title, open: true); created = true; });
                return created;
            },
            CopyText = text => OnUi(() => copyText(text)),
            ShowNotice = text => OnUi(() => notice(text)),
            OpenSettings = () => OnUi(openSettings),
            StartDictation = () => OnUi(startDictation),
        };
        BuiltInExtensions.AddAll(host, services);
        host.Adopt(modules, module.Launcher);
        host.Confirm = (action, description) => dispatcher.InvokeAsync(() => ExtensionsWindow.AskSensitive(action, description)).Task;
        host.Failed += message => dispatcher.BeginInvoke(() => notice(message));
        _ = Task.Run(() =>
        {
            state.Load();
            host.LoadLocal(LocalDirectory);
        }).ContinueWith(task => AppLog.Write($"extensions: loading failed: {task.Exception?.GetBaseException().GetType().Name}"), TaskContinuationOptions.OnlyOnFaulted);
        return module;
    }

    /// <summary>The management window (the launcher's « Gérer les extensions »).</summary>
    public void ShowWindow()
    {
        if (window is null)
        {
            window = new ExtensionsWindow(Host, preferences, () => OpenFolder(desktop));
            window.Closed += (_, _) => window = null;
        }
        window.Present();
    }

    /// <summary>Opens the local extensions' folder, creating it the first time.</summary>
    public static void OpenFolder(IDesktopActionExecutor desktop)
    {
        try
        {
            Directory.CreateDirectory(LocalDirectory);
            desktop.OpenFolder(LocalDirectory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"extensions: cannot open the folder: {error.GetType().Name}");
        }
    }
}
