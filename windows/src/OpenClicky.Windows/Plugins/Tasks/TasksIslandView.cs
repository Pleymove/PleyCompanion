//
//  TasksIslandView.cs
//  PleyCompanion (Pley Tasks, lot 3 : le module Tâches de l'encoche)
//
//  The Tasks module in the open island: the chosen view's name and the number of tasks left, then its first tasks to tick
//  off, the add field, « Ouvrir le gestionnaire » and « Épingler le widget ». With no base connected it says so, with
//  « Connecter une base » and « Créer ma base automatiquement ». The island never takes the keyboard on its own (a
//  non-activating window): the add field borrows it like the Notes pad does (IslandWindow.BeginComponentTyping), and
//  Échap, Entrée or the island closing hands it back.
//

using System.Windows;
using System.Windows.Controls;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Plugins.Tasks;
using OpenClicky.Core.TaskWidget;
using OpenClicky.Windows.Island;
using OpenClicky.Windows.TaskWidget;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Plugins.Tasks;

internal sealed class TasksIslandView : Grid, IIslandContent
{
    /// <summary>The preferences the module reads (the app's; a probe's own profile).</summary>
    public static Func<Preferences> Preferences { get; set; } = () => Core.Configuration.Preferences.Shared;

    private readonly TasksIslandSettings settings;
    private readonly TaskBoardView board;
    private readonly TextBlock title;
    private readonly TextBlock count;
    private readonly Border pinButton;
    private IslandWindow? typingWindow;

    public TasksIslandView()
    {
        settings = new TasksIslandSettings(Preferences());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var paint = TaskPaint.Dark;

        title = TaskUi.Text("", 12, paint.Text, FontWeights.SemiBold);
        count = TaskUi.Text("", 12, paint.Secondary);
        count.Margin = new Thickness(6, 0, 0, 0);
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        titleRow.Children.Add(title);
        titleRow.Children.Add(count);

        board = new TaskBoardView(paint, () => new TaskBoardOptions(settings.ViewId, settings.MaxVisible, settings.Fields), BeginTyping, EndTyping);
        board.Rebuilt += UpdateHeader;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(TaskUi.IconButton("", "Ajouter une tâche", board.ShowQuickAdd, paint));
        buttons.Children.Add(TaskUi.IconButton("", "Ouvrir le gestionnaire de tâches", () => TaskActions.OpenManager(settings.ViewId), paint));
        pinButton = TaskUi.IconButton("", "Épingler le widget flottant", TogglePin, paint);
        buttons.Children.Add(pinButton);
        var header = new DockPanel { Height = 28, LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        header.Children.Add(titleRow);
        SetRow(header, 0);
        SetRow(board, 1);
        Children.Add(header);
        Children.Add(board);

        // A click inside the module is the module's, not a click on the island that would close it.
        MouseLeftButtonDown += (_, eventArgs) => eventArgs.Handled = true;
        MouseLeftButtonUp += (_, eventArgs) => eventArgs.Handled = true;
        // Its view, number or details changed in Paramètres while it is open: redrawn at once (Revue Codex).
        IDisposable? settingsObservation = null;
        Loaded += (_, _) => settingsObservation ??= settings.Observe(() => Dispatcher.BeginInvoke(board.Refresh));
        Unloaded += (_, _) =>
        {
            settingsObservation?.Dispose();
            settingsObservation = null;
            EndTyping();
        };
        UpdatePin();
    }

    /// <summary>The list (Windows probe).</summary>
    internal TaskBoardView Board => board;

    private void UpdateHeader()
    {
        if (board.Board is not { } current) return;
        title.Text = current.ViewName;
        count.Text = current.IsConnected && current.Remaining > 0 ? current.CountLabel : "";
        UpdatePin();
    }

    private void TogglePin()
    {
        TaskWidgetManager.Pin();
        UpdatePin();
    }

    private void UpdatePin()
    {
        var pinned = TaskWidgetManager.IsPinned;
        if (pinButton.Child is TextBlock glyph)
        {
            glyph.Text = pinned ? "" : "";
            glyph.Foreground = pinned ? DS.HUD.PointerBrush : DS.HUD.Text2Brush;
        }
        var label = pinned ? "Le widget flottant est épinglé" : "Épingler le widget flottant";
        pinButton.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(pinButton, label);
    }

    private void BeginTyping()
    {
        if (typingWindow is not null || Window.GetWindow(this) is not IslandWindow window) return;
        typingWindow = window;
        window.BeginComponentTyping();
    }

    private void EndTyping()
    {
        if (typingWindow is not { } window) return;
        typingWindow = null;
        window.EndComponentTyping();
    }

    /// <summary>The module follows the engine on its own (TaskBoardSource); the companion's changes are none of its.</summary>
    public void Refresh() { }

    public void Tick() { }
}
