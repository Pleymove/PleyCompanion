// One task as a compact line, shared by the notch's Tasks module and the floating widget (and free for the manager to
// reuse): a round box to tick it off, the title, the priority marks, and under it, when asked, the due day (amber when
// late), the project, the tags, the sub-tasks done and a repeat mark. A click on the box ticks it off (or back) through
// the engine; a click on the title opens the task in the manager; a right click offers « Reporter à demain » and
// « Ouvrir dans Obsidian ». A task PleyCompanion cannot write back shows a lock and says why instead.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskWidget;

namespace OpenClicky.Windows.TaskWidget;

internal sealed class TaskRowView : Border
{
    public const double BoxSize = 16;

    private readonly TaskLine line;
    private readonly TaskPaint paint;
    private readonly Grid box;
    private readonly Ellipse ring;
    private readonly TextBlock tick;
    private bool ticked;

    /// <param name="fields">What shows under the title.</param>
    /// <param name="onOpen">A click on the title (the manager by default).</param>
    public TaskRowView(TaskLine line, TaskPaint paint, TaskWidgetFields fields, Action<string>? onOpen = null)
    {
        this.line = line;
        this.paint = paint;
        ticked = line.IsFinished;
        Background = Brushes.Transparent;
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(6, 5, 8, 5);
        Focusable = false;
        AutomationProperties.SetName(this, line.SpokenName);

        // The box.
        ring = new Ellipse { Width = BoxSize, Height = BoxSize, StrokeThickness = 1.5 };
        tick = TaskUi.Glyph("", 9, paint.OnCheck);
        box = new Grid { Width = BoxSize + 8, Height = BoxSize + 8, Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top };
        box.Children.Add(ring);
        box.Children.Add(tick);
        if (line.Status == PleyTaskStatus.InProgress)
            box.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = paint.Accent, IsHitTestVisible = false });
        var boxLabel = !line.IsWritable ? $"Lecture seule : {line.ReadOnlyReason ?? "cette tâche ne peut pas être modifiée ici"}"
            : line.IsFinished ? "Remettre à faire" : "Marquer comme terminée";
        box.ToolTip = boxLabel;
        AutomationProperties.SetName(box, boxLabel);
        if (!line.IsWritable) box.Children.Add(TaskUi.Glyph("", 8, paint.Tertiary));
        PaintBox(hover: false);
        box.MouseEnter += (_, _) => PaintBox(hover: true);
        box.MouseLeave += (_, _) => PaintBox(hover: false);
        box.MouseLeftButtonDown += (_, eventArgs) => eventArgs.Handled = true;
        box.MouseLeftButtonUp += (_, eventArgs) =>
        {
            eventArgs.Handled = true;
            Toggle();
        };

        // The title and its details.
        var title = TaskUi.Text(line.Title, 13, line.IsFinished ? paint.Tertiary : paint.Text);
        if (line.IsFinished) title.TextDecorations = TextDecorations.Strikethrough;
        var titleRow = new DockPanel { LastChildFill = true };
        if (line.PriorityMark is { } mark)
        {
            var priority = TaskUi.Text(mark, 12, line.Priority >= PleyTaskPriority.High ? paint.Overdue : paint.Accent, FontWeights.Bold);
            priority.Margin = new Thickness(6, 0, 0, 0);
            priority.ToolTip = $"Priorité {PleyTaskWords.Priority(line.Priority).ToLowerInvariant()}";
            DockPanel.SetDock(priority, Dock.Right);
            if (fields.HasFlag(TaskWidgetFields.Priority)) titleRow.Children.Add(priority);
        }
        titleRow.Children.Add(title);

        var details = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 0) };
        void Detail(string text, Brush brush, string? glyph = null)
        {
            if (details.Children.Count > 0) details.Children.Add(TaskUi.Text("  ·  ", 11, paint.Tertiary));
            if (glyph is not null)
            {
                var icon = TaskUi.Glyph(glyph, 9, brush);
                icon.Margin = new Thickness(0, 1, 4, 0);
                details.Children.Add(icon);
            }
            details.Children.Add(TaskUi.Text(text, 11, brush));
        }
        if (fields.HasFlag(TaskWidgetFields.Due) && line.DueLabel is { } due)
            Detail(due, line.IsOverdue ? paint.Overdue : line.IsDueToday ? paint.Accent : paint.Secondary, line.IsOverdue ? "" : null);
        if (line.SubtaskCount > 0) Detail($"{line.SubtasksDone}/{line.SubtaskCount}", paint.Secondary, "");
        if (line.IsRecurring && fields.HasFlag(TaskWidgetFields.Due)) Detail("répétée", paint.Secondary, "");
        if (fields.HasFlag(TaskWidgetFields.Project) && line.Project is { Length: > 0 } project) Detail(project, paint.Secondary);
        if (fields.HasFlag(TaskWidgetFields.Tags) && line.Tags.Count > 0)
            Detail(string.Join(" ", line.Tags.Take(3).Select(tag => "#" + tag)), paint.Tertiary);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 2, 0, 0) };
        text.Children.Add(titleRow);
        if (details.Children.Count > 0) text.Children.Add(details);
        var textHost = new Border { Child = text, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Ouvrir la tâche" };
        textHost.MouseLeftButtonDown += (_, eventArgs) => eventArgs.Handled = true;
        textHost.MouseLeftButtonUp += (_, eventArgs) =>
        {
            eventArgs.Handled = true;
            (onOpen ?? TaskActions.OpenTask)(line.Id);
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(textHost, 1);
        grid.Children.Add(box);
        grid.Children.Add(textHost);
        Child = grid;

        MouseEnter += (_, _) => Background = paint.Hover;
        MouseLeave += (_, _) => Background = Brushes.Transparent;
        MouseRightButtonUp += (_, eventArgs) =>
        {
            eventArgs.Handled = true;
            ShowMenu();
        };
    }

    public string TaskId => line.Id;

    /// <summary>The box (Windows probe: real clicks).</summary>
    internal FrameworkElement Box => box;

    private void PaintBox(bool hover)
    {
        var writable = line.IsWritable;
        ring.Stroke = ticked ? paint.Check : hover && writable ? paint.Accent : paint.Secondary;
        ring.Fill = ticked ? paint.Check : hover && writable ? paint.Hover : Brushes.Transparent;
        tick.Visibility = ticked || (hover && writable) ? Visibility.Visible : Visibility.Collapsed;
        tick.Foreground = ticked ? paint.OnCheck : paint.Accent;
    }

    /// <summary>Ticks at once (the engine confirms by a new snapshot; a refusal shows in the notice line and the box goes
    /// back on the next refresh).</summary>
    private void Toggle()
    {
        if (!line.IsWritable || TaskActions.IsBusy(line.Id)) return;
        ticked = !ticked;
        PaintBox(hover: true);
        _ = TaskActions.ToggleAsync(line.Id, line.IsFinished);
    }

    private void ShowMenu()
    {
        var menu = TaskUi.Menu();
        menu.Items.Add(TaskUi.Item(line.IsFinished ? "Remettre à faire" : "Marquer comme terminée", Toggle, isEnabled: line.IsWritable));
        menu.Items.Add(TaskUi.Item("Reporter à demain", () => _ = TaskActions.PostponeAsync(line.Id), isEnabled: line.IsWritable && !line.IsFinished));
        menu.Items.Add(TaskUi.Divider());
        menu.Items.Add(TaskUi.Item("Ouvrir dans le gestionnaire", () => TaskActions.OpenTask(line.Id)));
        menu.Items.Add(TaskUi.Item("Ouvrir dans Obsidian", () => TaskActions.OpenInObsidian(line.Id)));
        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }
}
