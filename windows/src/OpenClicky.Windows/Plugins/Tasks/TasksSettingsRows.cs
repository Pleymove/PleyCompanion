// Paramètres › Encoche, Pley Tasks' rows (TasksSettingsItems): the base, the island's Tasks module and the floating
// widget. Each row reads and writes the same preferences as the widget's « … » menu, and redraws itself when they change
// there (or when the base connects), so the two never disagree.

using System.Windows;
using System.Windows.Controls;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Plugins;
using OpenClicky.Core.Plugins.Tasks;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.Settings;
using OpenClicky.Core.TaskWidget;
using OpenClicky.Windows.TaskWidget;

namespace OpenClicky.Windows.AppWindow;

internal sealed partial class SettingsRowFactory
{
    private TasksIslandSettings TasksIsland => new(services.Preferences);
    private TaskWidgetSettings TaskWidget => new(services.Preferences);
    private IslandComponentSettings IslandComponents => new(services.Preferences);

    private UIElement? TasksRow(SettingsItem item, string query)
    {
        switch (item.Id)
        {
            case TasksSettingsItems.BaseId:
                return new LiveContent(() => Ui.Card(TasksBaseRow(item, query)), TaskBoardSource.Listen);
            case TasksSettingsItems.IslandViewId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    TaskViewPicker(TasksIsland.ViewId, id => TasksIsland.ViewId = id))), TasksIsland.Observe, TaskBoardSource.Listen);
            case TasksSettingsItems.IslandMaxVisibleId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    Ui.Picker(ChoicesIncluding(TasksIslandSettings.MaxVisibleChoices, TasksIsland.MaxVisible).Select(count => (count, $"{count} tâches")),
                        TasksIsland.MaxVisible, count => TasksIsland.MaxVisible = count, 120))), TasksIsland.Observe);
            case TasksSettingsItems.IslandFieldsId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    TaskFieldChecks(TasksIsland.Fields, fields => TasksIsland.Fields = fields))), TasksIsland.Observe);
            case TasksSettingsItems.IslandShowCountId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    Ui.Toggle(TasksIsland.ShowsCount, isOn => TasksIsland.ShowsCount = isOn))), TasksIsland.Observe);
            case TasksSettingsItems.IslandOpeningId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    Ui.Picker(new[] { (true, "Au survol"), (false, "Au clic") }, IslandAppearance.OpensOnRest,
                        onRest => IslandAppearance.OpensOnRest = onRest, 140))), IslandAppearance.Observe);
            case TasksSettingsItems.IslandDefaultId:
                return new LiveContent(() =>
                {
                    var moduleOn = IslandComponents.EnabledPlugins.Contains(IslandPluginRegistry.TasksId);
                    var detail = moduleOn ? item.Detail : "Activez d’abord « Tâches » dans les outils de l’encoche.";
                    return Ui.Card(Ui.Row(item.Title, detail, query, Ui.Toggle(moduleOn && IslandComponents.DefaultId == IslandPluginRegistry.TasksId, isOn =>
                        IslandComponents.DefaultId = isOn ? IslandPluginRegistry.TasksId : IslandComponentRegistry.HomeId, isEnabled: moduleOn)));
                }, IslandComponentsChanges);

            case TasksSettingsItems.WidgetEnabledId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    Ui.Toggle(TaskWidget.IsEnabled, isOn => TaskWidget.IsEnabled = isOn))), TaskWidget.Observe);
            case TasksSettingsItems.WidgetModeId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, TaskWidgetSettings.Detail(TaskWidget.Mode), query,
                    Ui.Picker(TaskWidgetSettings.Modes.Select(mode => (mode, TaskWidgetSettings.Title(mode))), TaskWidget.Mode,
                        mode => TaskWidget.Mode = mode, 180))), TaskWidget.Observe);
            case TasksSettingsItems.WidgetOpacityId:
                return new LiveContent(() => TaskWidget.Mode == TaskWidgetMode.Floating
                    ? Ui.Card(Ui.Row(item.Title, item.Detail, query,
                        Ui.Picker(TasksSettingsItems.OpacityChoices, TasksSettingsItems.NearestOpacity(TaskWidget.Opacity),
                            opacity => TaskWidget.Opacity = opacity, 120)))
                    : new Border(), TaskWidget.Observe);
            case TasksSettingsItems.WidgetAnchorId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    Ui.Picker(TaskWidgetSettings.Anchors.Select(anchor => (anchor, TaskWidgetSettings.Title(anchor))), TaskWidget.Anchor,
                        anchor => TaskWidget.Anchor = anchor, 180))), TaskWidget.Observe);
            case TasksSettingsItems.WidgetPassiveId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    Ui.Toggle(TaskWidget.IsPassive, isOn => TaskWidget.IsPassive = isOn))), TaskWidget.Observe);
            case TasksSettingsItems.WidgetFullScreenId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    Ui.Toggle(TaskWidget.HidesInFullScreen, isOn => TaskWidget.HidesInFullScreen = isOn))), TaskWidget.Observe);
            case TasksSettingsItems.WidgetViewId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    TaskViewPicker(TaskWidget.ViewId, id => TaskWidget.ViewId = id))), TaskWidget.Observe, TaskBoardSource.Listen);
            case TasksSettingsItems.WidgetMaxTasksId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    Ui.Picker(ChoicesIncluding(TaskWidgetSettings.MaxTaskChoices, TaskWidget.MaxTasks).Select(count => (count, $"{count} tâches")),
                        TaskWidget.MaxTasks, count => TaskWidget.MaxTasks = count, 120))), TaskWidget.Observe);
            case TasksSettingsItems.WidgetFieldsId:
                return new LiveContent(() => Ui.Card(Ui.Row(item.Title, item.Detail, query,
                    TaskFieldChecks(TaskWidget.Fields, fields => TaskWidget.Fields = fields))), TaskWidget.Observe);
            case TasksSettingsItems.WidgetHoverDelayId:
                return new LiveContent(() =>
                {
                    var choices = TaskWidgetSettings.HoverDelayChoices.ToList();
                    if (choices.All(choice => choice.Milliseconds != TaskWidget.HoverDelayMs))
                        choices.Add((TaskWidget.HoverDelayMs, $"{TaskWidget.HoverDelayMs} ms"));
                    return Ui.Card(Ui.Row(item.Title, item.Detail, query,
                        Ui.Picker(choices, TaskWidget.HoverDelayMs, delay => TaskWidget.HoverDelayMs = delay, 160)));
                }, TaskWidget.Observe);
            default:
                return null;
        }
    }

    private Func<Action, IDisposable> IslandComponentsChanges => changed =>
    {
        var parts = IslandComponentSettings.Keys.Select(key => services.Preferences.Observe(key, changed)).ToList();
        return new TasksRowObservations(parts);
    };

    private static Grid TasksBaseRow(SettingsItem item, string query)
    {
        var connection = TaskBoardSource.Snapshot.Connection;
        var detail = connection.IsConnected
            ? $"Connectée : « {connection.BaseName ?? "Pley Tasks"} ». Vos tâches restent des fichiers Markdown de votre coffre."
            : TaskLines.ConnectionNotice(connection) is { } notice ? $"{notice.Title} {notice.Detail}".Trim() : item.Detail;
        UIElement trailing = connection.IsConnected
            ? Ui.Button("Changer de base", TaskActions.ConnectBase)
            : Ui.HStack(8,
                Ui.Button("Connecter une base", TaskActions.ConnectBase),
                Ui.Button("Créer ma base automatiquement", () => _ = TaskActions.CreateBaseAsync(), Wpf.Ui.Controls.ControlAppearance.Primary));
        return Ui.Row(item.Title, detail, query, trailing);
    }

    /// <summary>The views that can be shown: the built-in ones and the base's own, plus the stored one if it went away.</summary>
    private static ComboBox TaskViewPicker(string selected, Action<string> pick)
    {
        var views = TaskBoardSource.Snapshot.Views.Where(view => view.IsInterpretable).Select(view => (view.Id, view.Name)).ToList();
        if (views.All(view => view.Id != selected)) views.Add((selected, "Vue introuvable"));
        return Ui.Picker(views, selected, pick, 200, maxWidth: 280);
    }

    private static StackPanel TaskFieldChecks(TaskWidgetFields fields, Action<TaskWidgetFields> write)
    {
        var current = fields;
        var boxes = new (TaskWidgetFields Field, string Title)[]
        {
            (TaskWidgetFields.Due, "Échéance"), (TaskWidgetFields.Priority, "Priorité"), (TaskWidgetFields.Project, "Projet"), (TaskWidgetFields.Tags, "Étiquettes"),
        }.Select(choice =>
        {
            var box = new CheckBox { Content = choice.Title, IsChecked = fields.HasFlag(choice.Field), Cursor = System.Windows.Input.Cursors.Hand };
            box.Checked += (_, _) => write(current |= choice.Field);
            box.Unchecked += (_, _) => write(current &= ~choice.Field);
            return (UIElement)box;
        }).ToArray();
        return Ui.HStack(12, boxes);
    }

    private static IEnumerable<int> ChoicesIncluding(IReadOnlyList<int> choices, int current) =>
        choices.Contains(current) ? choices : choices.Append(current).Order();

    private sealed class TasksRowObservations(IReadOnlyList<IDisposable> parts) : IDisposable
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
