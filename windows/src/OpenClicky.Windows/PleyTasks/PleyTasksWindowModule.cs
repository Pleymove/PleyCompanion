// The Pley Tasks manager on Windows (lot 2): implements IPleyTasksWindow for the island, the floating widget, the
// launcher and the assistant (PleyTasksHub.Window), and keeps one manager window at a time. The window is created on
// first use only (nothing at startup), on the interface thread; the service is the engine's (PleyTasksHub.Service).
//
// Integration (in AppComposition, after the engine is created; the second line once lot 4 is merged):
//     PleyTasks.PleyTasksWindowModule.Install(pleyTasks, preferences, dispatcher);   // just after pleyTasks.Start()
//     PleyTasksWindowModule.TaskFocused = id => TaskAssistantHub.Current?.Focus(id);

using System.Windows;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Windows.PleyTasks;

internal sealed class PleyTasksWindowModule : IPleyTasksWindow
{
    private readonly IPleyTaskService service;
    private readonly Preferences preferences;
    private readonly Dispatcher dispatcher;
    private PleyTasksWindow? window;

    private PleyTasksWindowModule(IPleyTaskService service, Preferences preferences, Dispatcher dispatcher)
    {
        this.service = service;
        this.preferences = preferences;
        this.dispatcher = dispatcher;
    }

    /// <summary>Told the task the person opened or selected in the manager (on the interface thread), so the voice
    /// commands « termine cette tâche », « reporte-la à demain » act on it (lot 4's TaskAssistantHub).</summary>
    public static Action<string>? TaskFocused { get; set; }

    /// <summary>Makes the manager reachable from every module (PleyTasksHub.Window).</summary>
    public static PleyTasksWindowModule Install(IPleyTaskService service, Preferences preferences, Dispatcher dispatcher)
    {
        var module = new PleyTasksWindowModule(service, preferences, dispatcher);
        PleyTasksHub.Window = module;
        return module;
    }

    public void Show(string? viewId = null) => OnWindow(manager => manager.ShowView(viewId));

    public void ShowTask(string id) => OnWindow(manager => manager.ShowTask(id));

    public void ShowQuickAdd() => OnWindow(manager => manager.FocusQuickAdd());

    public void ShowConnectBase() => OnWindow(manager => manager.ShowConnectBase());

    /// <summary>Closes the window (app quitting).</summary>
    public void Close() => dispatcher.InvokeAsync(() => window?.Close());

    private void OnWindow(Action<PleyTasksWindow> action)
    {
        if (dispatcher.HasShutdownStarted) return;
        dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (window is null)
                {
                    window = new PleyTasksWindow(service, preferences);
                    window.Closed += (_, _) => window = null;
                }
                window.Present();
                action(window);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                // A failure here must never leave half a window behind.
                AppLog.Write($"tasks manager: window failed ({error.GetType().Name})");
                window?.Close();
                window = null;
            }
        });
    }
}
