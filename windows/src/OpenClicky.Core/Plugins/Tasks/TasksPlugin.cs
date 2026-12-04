//
//  TasksPlugin.cs
//  PleyCompanion (Pley Tasks, lot 3 : le module Tâches de l'encoche)
//
//  The island's Tasks module: the tasks of one Pley Tasks view, to tick off, add or open, with the number of tasks left
//  on the closed island's handle. The tasks are the engine's (OpenClicky.Core.PleyTasks: Markdown files of the Obsidian
//  vault); this plugin only chooses what the island shows. Its view is OpenClicky.Windows/Plugins/Tasks.
//

using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskWidget;

namespace OpenClicky.Core.Plugins.Tasks;

/// <summary>The plugin's component: a tool with its own round button in the island's band.</summary>
public static class TasksPlugin
{
    /// <summary>The slot's height: a header row, five task rows and the add field; more tasks scroll.</summary>
    public const double SlotHeight = 214;

    public static IslandComponent Component { get; } = new(
        IslandPluginRegistry.TasksId, "Tâches", "", SlotHeight, IsPlugin: true,
        SettingsDetail: "Vos tâches Pley Tasks sur l’encoche : cochez, ajoutez, ouvrez le gestionnaire ou épinglez le widget. Le nombre de tâches restantes s’affiche à côté de la poignée.");
}

/// <summary>The island module's choices (Paramètres › Encoche › Tâches). Keys « tasks.island.* »; absent keys keep the defaults.</summary>
public sealed class TasksIslandSettings(Preferences preferences)
{
    public const string ViewKey = "tasks.island.view";
    public const string MaxVisibleKey = "tasks.island.maxVisible";
    public const string FieldsKey = "tasks.island.fields";
    public const string ShowCountKey = "tasks.island.showCount";

    public static IReadOnlyList<string> Keys { get; } = [ViewKey, MaxVisibleKey, FieldsKey, ShowCountKey];

    public const int DefaultMaxVisible = 5;
    public static IReadOnlyList<int> MaxVisibleChoices { get; } = [3, 5, 8, 10, 15];

    public string ViewId
    {
        get => preferences.GetString(ViewKey) is { Length: > 0 } id ? id : PleyTaskViews.Today;
        set => preferences.Set(ViewKey, value);
    }

    public int MaxVisible
    {
        get => Math.Clamp(preferences.GetInt(MaxVisibleKey, DefaultMaxVisible), 1, 30);
        set => preferences.Set(MaxVisibleKey, Math.Clamp(value, 1, 30));
    }

    public TaskWidgetFields Fields
    {
        get => TaskWidgetSettings.ReadFields(preferences.GetStringArray(FieldsKey));
        set => preferences.Set(FieldsKey, TaskWidgetSettings.WriteFields(value));
    }

    /// <summary>The number of tasks left beside the closed island's handle. On by default once the module is on.</summary>
    public bool ShowsCount
    {
        get => preferences.GetBool(ShowCountKey, defaultValue: true);
        set => preferences.Set(ShowCountKey, value);
    }

    /// <summary>The label beside the handle: empty when the module is off, the counter is off, or nothing is left.</summary>
    public static string HandleLabel(bool moduleOn, bool showsCount, TaskBoard board) =>
        moduleOn && showsCount && board.IsConnected ? board.CountLabel : "";

    public IDisposable Observe(Action changed)
    {
        var parts = Keys.Select(key => preferences.Observe(key, changed)).ToList();
        return new Observations(parts);
    }

    private sealed class Observations(IReadOnlyList<IDisposable> parts) : IDisposable
    {
        private IReadOnlyList<IDisposable>? remaining = parts;

        public void Dispose()
        {
            var parts = Interlocked.Exchange(ref remaining, null);
            if (parts is null) return;
            foreach (var part in parts) part.Dispose();
        }
    }
}
