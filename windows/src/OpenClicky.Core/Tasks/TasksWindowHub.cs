// The way into the Pley Tasks manager window from anywhere (the island, the floating widget, the launcher rows, the
// spoken commands), without those knowing the window: the Windows module sets TasksWindowHub.Window once at startup,
// like PleyMemoryHub.Window. Every method may be called from any thread; the window marshals to its dispatcher, never
// steals focus from a full-screen app on its own, and does nothing once the app is closing. Null until the module is
// created (a caller then does nothing, or says the manager is not ready).

namespace OpenClicky.Core.Tasks;

/// <summary>The Pley Tasks manager window, as the other modules see it.</summary>
public interface ITasksWindow
{
    /// <summary>Opens the manager (or brings it to the front) on the view it showed last.</summary>
    void Show();

    /// <summary>Opens the manager on « Connecter une base » (choose an Obsidian base and a view, or create the Pley Tasks base).</summary>
    void ShowConnect();

    /// <summary>Opens the manager with this task selected and its details open; on the list alone when the id is unknown.</summary>
    void ShowTask(string taskId);

    /// <summary>Opens the manager with the quick-add field focused, holding this text when given (« Appeler Marc demain 14 h »).</summary>
    void ShowQuickAdd(string? text = null);
}

/// <summary>Set by the Windows module at startup; read by the island, the widget, the launcher and the voice tools.</summary>
public static class TasksWindowHub
{
    public static ITasksWindow? Window { get; set; }
}
