// The list part shared by the notch's Tasks module and the floating widget: a warning when the vault is momentarily
// unreadable, the first tasks of the chosen view (TaskRowView), « N autres tâches » that opens the manager, the quick add
// field, the line that says what just happened with « Annuler », and, when there is nothing to list, why, with the
// buttons that fit (« Connecter une base », « Créer ma base automatiquement »). The host draws its own header.
// It reads the engine's in-memory snapshot (TaskBoardSource) on the interface thread and rebuilds at each change.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskWidget;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.TaskWidget;

/// <summary>What the host wants listed.</summary>
internal sealed record TaskBoardOptions(string ViewId, int MaxLines, TaskWidgetFields Fields);

internal sealed class TaskBoardView : Grid
{
    private readonly Func<TaskBoardOptions> options;
    private readonly Action? beginTyping;
    private readonly Action? endTyping;
    private readonly StackPanel rows = new();
    private readonly ScrollViewer scroller;
    private readonly StackPanel top = new();
    private readonly StackPanel bottom = new();
    private readonly Border addBox;
    private readonly TextBox addField;
    private readonly TextBlock addPlaceholder;
    private readonly Border noticeBar;
    private readonly TextBlock noticeText;
    private readonly Border noticeUndo;
    private readonly DispatcherTimer noticeTimer;
    private TaskPaint paint;
    private IDisposable? listening;
    private PleyTaskUndo? shownUndo;
    private bool typing;

    /// <param name="beginTyping">Called before the add field takes the keyboard (the host borrows it from the app in front).</param>
    /// <param name="endTyping">Called when typing ends (the host hands the keyboard back).</param>
    public TaskBoardView(TaskPaint paint, Func<TaskBoardOptions> options, Action? beginTyping = null, Action? endTyping = null)
    {
        this.paint = paint;
        this.options = options;
        this.beginTyping = beginTyping;
        this.endTyping = endTyping;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        scroller = new ScrollViewer
        {
            Content = rows,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Background = Brushes.Transparent,
        };
        TaskUi.UsePleyScrollBar(scroller);
        SetRow(top, 0);
        SetRow(scroller, 1);
        SetRow(bottom, 2);
        Children.Add(top);
        Children.Add(scroller);
        Children.Add(bottom);

        // Quick add.
        addField = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = DS.Fonts.Ui,
            FontSize = 13,
            Padding = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
            MaxLength = 300,
        };
        AutomationProperties.SetName(addField, "Nouvelle tâche");
        addPlaceholder = TaskUi.Text("Nouvelle tâche (ex. : demain 14 h #courses)", 13, paint.Tertiary);
        var addGrid = new Grid { Margin = new Thickness(30, 0, 8, 0) };
        addGrid.Children.Add(addField);
        addGrid.Children.Add(addPlaceholder);
        var plus = TaskUi.Glyph("", 11, paint.Accent);
        plus.HorizontalAlignment = HorizontalAlignment.Left;
        plus.Margin = new Thickness(10, 0, 0, 0);
        var addLayer = new Grid();
        addLayer.Children.Add(plus);
        addLayer.Children.Add(addGrid);
        addBox = new Border { Child = addLayer, Height = 32, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        addField.TextChanged += (_, _) => addPlaceholder.Visibility = addField.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        addField.PreviewKeyDown += (_, eventArgs) =>
        {
            if (eventArgs.Key == Key.Enter)
            {
                eventArgs.Handled = true;
                var title = addField.Text;
                addField.Clear();
                // Entrée adds the task and gives the keyboard back to the app in front (« + » again for another one).
                HideQuickAdd();
                _ = TaskActions.CreateAsync(title, options().ViewId);
            }
            else if (eventArgs.Key == Key.Escape)
            {
                eventArgs.Handled = true;
                HideQuickAdd();
            }
        };
        addField.LostKeyboardFocus += (_, _) => { if (addField.Text.Length == 0) HideQuickAdd(); };

        // What just happened.
        noticeText = TaskUi.Text("", 12, paint.Secondary);
        noticeText.TextWrapping = TextWrapping.Wrap;
        noticeText.TextTrimming = TextTrimming.None;
        noticeUndo = TaskUi.TextButton("Annuler", () =>
        {
            var undo = shownUndo;
            HideNotice();
            _ = TaskActions.UndoAsync(undo);
        }, paint, isPrimary: false);
        noticeUndo.Margin = new Thickness(8, 0, 0, 0);
        noticeUndo.VerticalAlignment = VerticalAlignment.Center;
        var noticeDock = new DockPanel();
        DockPanel.SetDock(noticeUndo, Dock.Right);
        noticeDock.Children.Add(noticeUndo);
        noticeDock.Children.Add(noticeText);
        noticeBar = new Border { Child = noticeDock, Padding = new Thickness(8, 6, 6, 6), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(noticeText, AutomationLiveSetting.Polite);
        noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        noticeTimer.Tick += (_, _) => HideNotice();

        bottom.Children.Add(addBox);
        bottom.Children.Add(noticeBar);
        ApplyPaint();

        Loaded += (_, _) =>
        {
            listening ??= TaskBoardSource.Listen(Refresh);
            TaskActions.Noticed -= OnNoticed;
            TaskActions.Noticed += OnNoticed;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            listening?.Dispose();
            listening = null;
            TaskActions.Noticed -= OnNoticed;
            noticeTimer.Stop();
            if (typing) EndTyping();
        };
    }

    /// <summary>The board drawn last (Windows probe, the host's header and counter).</summary>
    public TaskBoard? Board { get; private set; }

    /// <summary>The rows on screen (Windows probe: real clicks on the boxes).</summary>
    internal IEnumerable<TaskRowView> Rows => rows.Children.OfType<TaskRowView>();

    /// <summary>The add field (Windows probe).</summary>
    internal TextBox AddField => addField;

    /// <summary>The line under the list, while it shows (Windows probe).</summary>
    internal string NoticeMessage => noticeBar.Visibility == Visibility.Visible ? noticeText.Text : "";

    /// <summary>« Annuler » on that line (Windows probe: a real click).</summary>
    internal Border UndoButton => noticeUndo;

    public bool IsTyping => typing;

    /// <summary>Raised after each rebuild: the host may need another size or counter.</summary>
    public event Action? Rebuilt;

    /// <summary>The colours changed (the transparent widget over a lighter or darker backdrop).</summary>
    public void SetPaint(TaskPaint newPaint)
    {
        if (newPaint.Key == paint.Key) return;
        paint = newPaint;
        ApplyPaint();
        Refresh();
    }

    /// <summary>The most the list may grow before it scrolls (the widget's room on its screen).</summary>
    public double MaxListHeight
    {
        get => scroller.MaxHeight;
        set => scroller.MaxHeight = value;
    }

    public void Refresh()
    {
        var current = options();
        var board = TaskLines.Board(TaskBoardSource.Snapshot, current.ViewId, current.MaxLines, DateTime.Now);
        Board = board;
        top.Children.Clear();
        rows.Children.Clear();
        if (board.Warning is { } warning) top.Children.Add(Banner(warning));
        if (board.Notice is { } notice && board.Lines.Count == 0)
        {
            rows.Children.Add(NoticeView(notice));
        }
        foreach (var line in board.Lines) rows.Children.Add(new TaskRowView(line, paint, current.Fields));
        if (board.Hidden > 0)
        {
            var more = TaskUi.TextButton(board.Hidden == 1 ? "1 autre tâche" : $"{board.Hidden} autres tâches", () => TaskActions.OpenManager(board.ViewId), paint, isPrimary: false);
            more.HorizontalAlignment = HorizontalAlignment.Left;
            more.BorderThickness = new Thickness(0);
            more.Margin = new Thickness(26, 2, 0, 2);
            rows.Children.Add(more);
        }
        Rebuilt?.Invoke();
    }

    /// <summary>Shows the add field and borrows the keyboard for it.</summary>
    public void ShowQuickAdd()
    {
        if (Board is { IsConnected: false })
        {
            TaskActions.ConnectBase();
            return;
        }
        addBox.Visibility = Visibility.Visible;
        if (!typing)
        {
            typing = true;
            beginTyping?.Invoke();
        }
        Dispatcher.BeginInvoke(() => addField.Focus(), DispatcherPriority.Input);
        Rebuilt?.Invoke();
    }

    public void HideQuickAdd()
    {
        if (addBox.Visibility != Visibility.Visible && !typing) return;
        addBox.Visibility = Visibility.Collapsed;
        addField.Clear();
        if (typing) EndTyping();
        Rebuilt?.Invoke();
    }

    private void EndTyping()
    {
        typing = false;
        endTyping?.Invoke();
    }

    private void OnNoticed(TaskActionNotice notice)
    {
        shownUndo = notice.Undo;
        noticeText.Text = notice.Message;
        noticeText.Foreground = notice.IsProblem ? paint.Overdue : paint.Secondary;
        noticeUndo.Visibility = notice.Undo is null ? Visibility.Collapsed : Visibility.Visible;
        noticeBar.Visibility = Visibility.Visible;
        noticeTimer.Stop();
        noticeTimer.Interval = TimeSpan.FromSeconds(notice.Undo is null ? 5 : 8);
        noticeTimer.Start();
        Rebuilt?.Invoke();
    }

    private void HideNotice()
    {
        noticeTimer.Stop();
        shownUndo = null;
        if (noticeBar.Visibility == Visibility.Collapsed) return;
        noticeBar.Visibility = Visibility.Collapsed;
        Rebuilt?.Invoke();
    }

    private void ApplyPaint()
    {
        addField.Foreground = paint.Text;
        addField.CaretBrush = paint.Accent;
        addField.SelectionBrush = paint.Accent;
        addPlaceholder.Foreground = paint.Tertiary;
        addBox.Background = paint.Hover;
        noticeBar.Background = paint.Hover;
    }

    private Border Banner(string text)
    {
        var message = TaskUi.Text(text, 11, paint.Overdue);
        message.TextWrapping = TextWrapping.Wrap;
        message.TextTrimming = TextTrimming.None;
        return new Border { Child = message, Padding = new Thickness(8, 4, 8, 6) };
    }

    private FrameworkElement NoticeView(TaskBoardNotice notice)
    {
        var panel = new StackPanel { Margin = new Thickness(8, 6, 8, 6) };
        var title = TaskUi.Text(notice.Title, 13, notice.IsProblem ? paint.Overdue : paint.Text, FontWeights.SemiBold);
        title.TextWrapping = TextWrapping.Wrap;
        var detail = TaskUi.Text(notice.Detail, 12, paint.Secondary);
        detail.TextWrapping = TextWrapping.Wrap;
        detail.TextTrimming = TextTrimming.None;
        detail.Margin = new Thickness(0, 2, 0, 0);
        panel.Children.Add(title);
        panel.Children.Add(detail);
        if (notice.OffersConnect || notice.OffersCreate)
        {
            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            if (notice.OffersConnect) buttons.Children.Add(TaskUi.TextButton("Connecter une base", TaskActions.ConnectBase, paint, isPrimary: !notice.OffersCreate));
            if (notice.OffersCreate)
            {
                var create = TaskUi.TextButton("Créer ma base automatiquement", () => _ = TaskActions.CreateBaseAsync(), paint, isPrimary: true);
                create.Margin = new Thickness(notice.OffersConnect ? 8 : 0, 0, 0, 0);
                buttons.Children.Add(create);
            }
            panel.Children.Add(buttons);
        }
        AutomationProperties.SetName(panel, $"{notice.Title}. {notice.Detail}");
        return panel;
    }
}
