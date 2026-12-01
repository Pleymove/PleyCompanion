// Quicklinks' Windows half: the one store, the launcher provider, and the manager window, put together.
// AppComposition registers it with a single line:
//
//     launcherProviders.Register(Quicklinks.QuicklinksModule.Create(platform.DesktopActions, preferences).Provider);
//
// The window is made on first use, then kept and brought back to the front.

using System.Windows;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Quicklinks;

namespace OpenClicky.Windows.Quicklinks;

public sealed class QuicklinksModule : IQuicklinkEditor
{
    private readonly IDesktopActionExecutor desktop;
    private readonly Preferences preferences;
    private QuicklinksWindow? window;

    private QuicklinksModule(QuicklinkStore store, IDesktopActionExecutor desktop, Preferences preferences)
    {
        Store = store;
        this.desktop = desktop;
        this.preferences = preferences;
        Provider = new QuicklinksLauncherProvider(store, desktop, this);
    }

    /// <summary>Reads %LOCALAPPDATA%\PleyCompanion\quicklinks.json once (a few kilobytes) and builds the provider.</summary>
    public static QuicklinksModule Create(IDesktopActionExecutor desktop, Preferences preferences, string? filePath = null)
    {
        var store = new QuicklinkStore(filePath ?? QuicklinkStore.DefaultFilePath);
        if (store.LoadProblem is { } problem) AppLog.Write($"quicklinks: {problem}");
        return new QuicklinksModule(store, desktop, preferences);
    }

    public QuicklinkStore Store { get; }

    /// <summary>The launcher's rows (id "quicklinks", order 30, category « Liens rapides »).</summary>
    public QuicklinksLauncherProvider Provider { get; }

    public void ShowManager() => OnUiThread(w => w.ShowList());

    public void ShowNew(string? url = null, string? name = null) => OnUiThread(w => w.ShowNew(url, name));

    public void ShowEdit(string id) => OnUiThread(w => w.ShowEdit(id));

    private void OnUiThread(Action<QuicklinksWindow> show)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        dispatcher.InvokeAsync(() =>
        {
            if (window is null)
            {
                window = new QuicklinksWindow(Store, desktop, preferences);
                window.Closed += (_, _) => window = null;
            }
            show(window);
            window.Present();
        });
    }
}
