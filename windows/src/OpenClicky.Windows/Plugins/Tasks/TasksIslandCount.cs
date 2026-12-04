//
//  TasksIslandCount.cs
//  PleyCompanion (Pley Tasks, lot 3 : le compteur de l'encoche fermée)
//
//  The number beside the closed island's handle: how many tasks are left in the module's view. Empty when the Tasks
//  module is off (Paramètres › Extensions), when its counter is switched off, when no base is connected or when nothing
//  is left. It follows the engine (TaskBoardSource), the module's settings and the plugin switch, and is only computed
//  while a handle shows it (the first listener starts it, the last one stops it).
//

using System.Windows;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Plugins;
using OpenClicky.Core.Plugins.Tasks;
using OpenClicky.Core.TaskWidget;
using OpenClicky.Windows.TaskWidget;

namespace OpenClicky.Windows.Plugins.Tasks;

internal static class TasksIslandCount
{
    private static readonly List<Action> listeners = [];
    private static readonly List<IDisposable> sources = [];
    private static string label = "";

    /// <summary>The label to show now (computed when the first listener arrives, then on each change).</summary>
    public static string Label => label;

    /// <summary>Calls <paramref name="changed"/> on the interface thread whenever the label changes. Dispose to stop.</summary>
    public static IDisposable Listen(Action changed)
    {
        listeners.Add(changed);
        if (listeners.Count == 1) Start();
        return new Listener(changed);
    }

    private static void Start()
    {
        var preferences = TasksIslandView.Preferences();
        sources.Add(TaskBoardSource.Listen(Recompute));
        sources.Add(new TasksIslandSettings(preferences).Observe(RecomputeOnUi));
        sources.Add(preferences.Observe(IslandComponentSettings.PluginsKey, RecomputeOnUi));
        label = Compute();
    }

    private static void Stop()
    {
        foreach (var source in sources) source.Dispose();
        sources.Clear();
        label = "";
    }

    private static string Compute()
    {
        var preferences = TasksIslandView.Preferences();
        var moduleOn = new IslandComponentSettings(preferences).EnabledPlugins.Contains(IslandPluginRegistry.TasksId);
        var settings = new TasksIslandSettings(preferences);
        if (!moduleOn || !settings.ShowsCount) return "";
        var board = TaskLines.Board(TaskBoardSource.Snapshot, settings.ViewId, 1, DateTime.Now);
        return TasksIslandSettings.HandleLabel(moduleOn, settings.ShowsCount, board);
    }

    private static void Recompute()
    {
        if (listeners.Count == 0) return;
        var next = Compute();
        if (next == label) return;
        label = next;
        foreach (var listener in listeners.ToArray()) listener();
    }

    private static void RecomputeOnUi()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) Recompute();
        else dispatcher.BeginInvoke(Recompute);
    }

    private sealed class Listener(Action changed) : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            listeners.Remove(changed);
            if (listeners.Count == 0) Stop();
        }
    }
}
