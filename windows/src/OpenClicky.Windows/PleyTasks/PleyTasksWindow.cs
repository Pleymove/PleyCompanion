// The Pley Tasks manager (lot 2 of the Pley Tasks mission, 0.14): every task of the Obsidian base, in the
// premium graphite and violet look of the shared Pley components.
//
//   left    the views (Aujourd’hui, En retard, À venir, Toutes, Terminées, then the base's own views) with their counts,
//           the projects and the tags;
//   centre  the quick add field (French: « Appeler Marc demain 14h #perso !haute »), search, filters, sort and the
//           layout (Liste, Tableau, Kanban), then the tasks;
//   right   the detail panel of the selected task (PleyTaskDetailsPanel);
//   bottom  what was just done, with « Annuler » (Ctrl + Z, the last 30 changes).
//
// The Markdown files of the vault are the source of truth: the window keeps no tasks of its own. It reads the engine's
// immutable snapshot (PleyTaskQueries.Run, in memory) and asks the engine for every change (IPleyTaskService, lot 1),
// which writes the file at once and merges with what changed in Obsidian since. The engine's Changed event comes off
// the interface thread: the window coalesces it into one repaint on its dispatcher. No modal dialog: deleting asks for a
// second click, a conflict is shown in the detail panel. Every service call is awaited; its exceptions are caught and
// shown as a French message, never left unobserved.

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskManager;
using OpenClicky.Windows.PleyMemory;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.PleyTasks.PleyTasksUi;

namespace OpenClicky.Windows.PleyTasks;

internal enum PleyTasksLayout
{
    List,
    Table,
    Board,
}

internal sealed class PleyTasksWindow : Window
{
    // Preferences of the window itself (the engine's are in PleyTasksSettings): where the person left it.
    internal const string ViewKey = "tasks.manager.view";
    internal const string LayoutKey = "tasks.manager.layout";
    internal const string SubtasksKey = "tasks.manager.showSubtasks";
    internal const string SortKey = "tasks.manager.sort";

    private const int MaxRows = 400;

    private readonly IPleyTaskService service;
    private readonly Preferences preferences;
    private readonly Func<DateTime> clock;
    private readonly TaskUndoHistory history = new();
    private readonly IDisposable appearanceObservation;

    private readonly TextBlock connectionLine;
    private readonly StackPanel viewsPanel;
    private readonly StackPanel projectsPanel;
    private readonly StackPanel tagsPanel;
    private readonly TextBox quickAdd;
    private readonly TextBlock quickAddPreview;
    private readonly TextBox search;
    private readonly PleyPicker<PleyTaskPriority?> priorityFilter;
    private readonly PleyPicker<PleyTaskSortField> sortPicker;
    private readonly ToggleButton subtasksToggle;
    private readonly Dictionary<PleyTasksLayout, ToggleButton> layoutChips = [];
    private readonly StackPanel activeFilters;
    private readonly TextBlock viewTitle;
    private readonly TextBlock viewCount;
    private readonly StackPanel banners;
    private readonly ContentControl content;
    private readonly Grid tasksArea;
    private readonly Grid body;
    private readonly ColumnDefinition detailsColumn;
    private readonly PleyTaskDetailsPanel details;
    private readonly PleyTasksConnectPanel connectPanel;
    private readonly TextBlock status;
    private readonly Button undoButton;
    private readonly DispatcherTimer deleteKeyTimer;

    private PleyTaskSnapshot snapshot;
    private string viewId;
    private PleyTasksLayout layout;
    private PleyTaskSortField sort;
    private bool sortDescending;
    private string? projectFilter;
    private string? tagFilter;
    private string? selectedId;
    private string? deleteKeyArmedFor;
    private bool repaintQueued;
    private bool connecting;
    private bool closed;
    private bool discardArmed;
    private int busy;

    public PleyTasksWindow(IPleyTaskService service, Preferences preferences, Func<DateTime>? clock = null)
    {
        this.service = service;
        this.preferences = preferences;
        this.clock = clock ?? (() => DateTime.Now);
        snapshot = service.Snapshot;
        viewId = preferences.GetString(ViewKey) is { Length: > 0 } savedView ? savedView : PleyTaskViews.Today;
        layout = preferences.GetEnum(LayoutKey, PleyTasksLayout.List);
        sort = preferences.GetEnum(SortKey, PleyTaskSortField.Smart);

        Title = "Pley Tasks · PleyCompanion";
        Width = 1180;
        Height = 760;
        MinWidth = 860;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        PleyTheme.Install(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 56, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"), UseAeroCaptionButtons = false,
        });
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(ForegroundProperty, "Pley.Text");
        SetResourceReference(FontFamilyProperty, "Pley.Font.Ui");
        FontSize = 14;
        // Every vertical scroll bar of the window (lists, Kanban lanes, details) takes the graphite Pley bar; the
        // horizontal ones keep the system template (Pley.Scrollbar only draws vertically).
        var pleyBar = (Style)FindResource("Pley.Scrollbar");
        var vertical = new Trigger { Property = ScrollBar.OrientationProperty, Value = Orientation.Vertical };
        foreach (var setter in pleyBar.Setters.OfType<Setter>()) vertical.Setters.Add(new Setter(setter.Property, setter.Value));
        var implicitBar = new Style(typeof(ScrollBar));
        implicitBar.Triggers.Add(vertical);
        Resources.Add(typeof(ScrollBar), implicitBar);

        // Header: brand, title and connection, actions, window buttons.
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Text("pley", "Pley.Body", "Pley.Accent", FontWeights.Bold));
        brand.Children.Add(Text(" / ", "Pley.Body", "Pley.Border"));
        brand.Children.Add(Text("tâches", "Pley.Body", "Pley.Text", FontWeights.SemiBold));
        connectionLine = Caption("");
        connectionLine.TextTrimming = TextTrimming.CharacterEllipsis;
        connectionLine.TextWrapping = TextWrapping.NoWrap;
        connectionLine.Margin = new Thickness(14, 1, 0, 0);
        var titles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(brand);
        titles.Children.Add(connectionLine);
        var refresh = IconButton("", "Relire le coffre", "Relire le coffre (F5)");
        refresh.Click += async (_, _) => await RefreshAsync();
        var baseButton = IconButton("", "Changer de base", "Connecter une autre base Obsidian");
        baseButton.Click += (_, _) => ShowConnectBase();
        var minimize = TitleButton("", "Réduire");
        minimize.Click += (_, _) => WindowState = WindowState.Minimized;
        var maximize = TitleButton("", "Agrandir");
        maximize.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        var close = TitleButton("", "Fermer");
        close.Click += (_, _) => Close();
        var headerButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in new[] { refresh, baseButton, minimize, maximize, close })
        {
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            button.Margin = new Thickness(4, 0, 0, 0);
            headerButtons.Children.Add(button);
        }
        var header = new DockPanel { Margin = new Thickness(20, 10, 10, 6), Height = 40 };
        DockPanel.SetDock(headerButtons, Dock.Right);
        header.Children.Add(headerButtons);
        header.Children.Add(titles);

        // Sidebar: views, projects, tags.
        viewsPanel = new StackPanel();
        projectsPanel = new StackPanel();
        tagsPanel = new StackPanel();
        var sidebarContent = new StackPanel();
        sidebarContent.Children.Add(viewsPanel);
        var projectsTitle = Section("Projets");
        projectsTitle.Margin = new Thickness(10, 18, 0, 6);
        sidebarContent.Children.Add(projectsTitle);
        sidebarContent.Children.Add(projectsPanel);
        var tagsTitle = Section("Étiquettes");
        tagsTitle.Margin = new Thickness(10, 18, 0, 6);
        sidebarContent.Children.Add(tagsTitle);
        sidebarContent.Children.Add(tagsPanel);
        var sidebar = new ScrollViewer
        {
            Content = sidebarContent,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(12, 6, 10, 12),
            Focusable = false,
        };
        AutomationProperties.SetName(sidebar, "Vues, projets et étiquettes");

        // Toolbar: quick add, then search, filters, sort and layout.
        quickAdd = Field(PleyTaskQuickAdd.UnderstandsFrench
            ? "Ajouter une tâche… « Appeler Marc demain 14h #perso !haute »"
            : "Ajouter une tâche… (Entrée)", "Ajouter une tâche", maxLength: 500);
        quickAdd.FontSize = 15;
        quickAdd.Padding = new Thickness(36, 9, 10, 9);
        quickAdd.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await QuickAddAsync();
        };
        quickAdd.TextChanged += (_, _) => PaintQuickAddPreview();
        var plus = Glyph("", 14, "Pley.Accent");
        plus.HorizontalAlignment = HorizontalAlignment.Left;
        plus.Margin = new Thickness(13, 0, 0, 0);
        plus.IsHitTestVisible = false;
        var quickAddBox = new Grid();
        quickAddBox.Children.Add(quickAdd);
        quickAddBox.Children.Add(plus);
        quickAddPreview = Caption("", "Pley.Text.Tertiary");
        quickAddPreview.Margin = new Thickness(4, 5, 0, 0);
        quickAddPreview.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(quickAddPreview, AutomationLiveSetting.Polite);

        search = Field("Rechercher (Ctrl + F)", "Rechercher dans les tâches", maxLength: 200);
        search.Padding = new Thickness(32, 7, 10, 7);
        search.TextChanged += (_, _) => QueueRepaint();
        var lens = Glyph("", 12, "Pley.Text.Tertiary");
        lens.HorizontalAlignment = HorizontalAlignment.Left;
        lens.Margin = new Thickness(11, 0, 0, 0);
        lens.IsHitTestVisible = false;
        var searchBox = new Grid { MinWidth = 150, MaxWidth = 340, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
        searchBox.Children.Add(search);
        searchBox.Children.Add(lens);
        priorityFilter = new PleyPicker<PleyTaskPriority?>("Priorité minimale",
        [
            (null, "Toutes priorités"),
            (PleyTaskPriority.Medium, "Moyenne et plus"),
            (PleyTaskPriority.High, "Haute et plus"),
            (PleyTaskPriority.Highest, "Urgente"),
        ], null) { Margin = new Thickness(8, 0, 0, 0), MinWidth = 150 };
        priorityFilter.Chosen += _ => QueueRepaint();
        sortPicker = new PleyPicker<PleyTaskSortField>("Trier par",
        [
            (PleyTaskSortField.Smart, "Tri intelligent"),
            (PleyTaskSortField.Due, "Échéance"),
            (PleyTaskSortField.Priority, "Priorité"),
            (PleyTaskSortField.Title, "Titre"),
            (PleyTaskSortField.Project, "Projet"),
            (PleyTaskSortField.Status, "Statut"),
            (PleyTaskSortField.Created, "Création"),
            (PleyTaskSortField.Completed, "Date de fin"),
        ], sort) { Margin = new Thickness(8, 0, 0, 0), MinWidth = 140 };
        sortPicker.Chosen += value =>
        {
            sort = value;
            sortDescending = false;
            preferences.SetEnum(SortKey, value);
            QueueRepaint();
        };
        subtasksToggle = ChoiceChip("Sous-tâches", "");
        subtasksToggle.Margin = new Thickness(8, 0, 0, 0);
        subtasksToggle.ToolTip = "Afficher aussi les sous-tâches dans la liste";
        subtasksToggle.IsChecked = preferences.GetBool(SubtasksKey);
        subtasksToggle.Click += (_, _) =>
        {
            preferences.Set(SubtasksKey, subtasksToggle.IsChecked == true);
            QueueRepaint();
        };
        var layouts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        foreach (var (value, label, glyph) in new[] { (PleyTasksLayout.List, "Liste", ""), (PleyTasksLayout.Table, "Tableau", ""), (PleyTasksLayout.Board, "Kanban", "") })
        {
            var chip = ChoiceChip(label, glyph);
            chip.Margin = new Thickness(6, 0, 0, 0);
            chip.ToolTip = $"Afficher en {label.ToLowerInvariant()}";
            chip.Click += (_, _) => SetLayout(value);
            layoutChips[value] = chip;
            layouts.Children.Add(chip);
        }
        // One line when there is room: search, priority, sort, subtasks, layouts. Narrower (smaller window, details
        // open), the layout chips drop their labels (tooltips and accessible names stay), then the pickers move to a
        // second line under the search field and « Sous-tâches » keeps only its glyph.
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(priorityFilter);
        controls.Children.Add(sortPicker);
        controls.Children.Add(subtasksToggle);
        var filters = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filters.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        filters.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        filters.Children.Add(searchBox);
        filters.Children.Add(controls);
        Grid.SetColumn(layouts, 2);
        filters.Children.Add(layouts);
        var compactLabels = (bool?)null;
        var twoLines = (bool?)null;
        void ArrangeFilters(double width)
        {
            if (width <= 0) return;
            var labels = width >= 880;
            if (labels != compactLabels)
            {
                compactLabels = labels;
                foreach (var chip in layoutChips.Values) ShowChipLabel(chip, labels);
            }
            var split = width < 720;
            if (split == twoLines) return;
            twoLines = split;
            ShowChipLabel(subtasksToggle, !split);
            Grid.SetRow(controls, split ? 1 : 0);
            Grid.SetColumn(controls, split ? 0 : 1);
            Grid.SetColumnSpan(controls, split ? 3 : 1);
            controls.Margin = split ? new Thickness(0, 8, 0, 0) : new Thickness(0);
            priorityFilter.Margin = new Thickness(split ? 0 : 8, 0, 0, 0);
        }
        filters.SizeChanged += (_, e) => ArrangeFilters(e.NewSize.Width);
        activeFilters = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };

        viewTitle = Text("", "Pley.Heading.Title");
        AutomationProperties.SetHeadingLevel(viewTitle, AutomationHeadingLevel.Level1);
        viewCount = Caption("");
        viewCount.Margin = new Thickness(10, 4, 0, 0);
        var viewLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 6) };
        viewLine.Children.Add(viewTitle);
        viewLine.Children.Add(viewCount);

        banners = new StackPanel();
        AutomationProperties.SetLiveSetting(banners, AutomationLiveSetting.Polite);
        content = new ContentControl { Focusable = false };

        var toolbar = new StackPanel();
        toolbar.Children.Add(quickAddBox);
        toolbar.Children.Add(quickAddPreview);
        toolbar.Children.Add(filters);
        toolbar.Children.Add(activeFilters);
        toolbar.Children.Add(viewLine);
        toolbar.Children.Add(banners);
        tasksArea = new Grid { Margin = new Thickness(18, 4, 18, 0) };
        tasksArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        tasksArea.RowDefinitions.Add(new RowDefinition());
        tasksArea.Children.Add(toolbar);
        Grid.SetRow(content, 1);
        tasksArea.Children.Add(content);

        details = new PleyTaskDetailsPanel(this.clock) { Visibility = Visibility.Collapsed };
        details.SaveRequested += async () => await SaveDetailsAsync();
        details.CloseRequested += () => _ = CloseDetailsAsync();
        details.DeleteRequested += async task => await DeleteAsync(task);
        details.OpenRequested += OpenInObsidian;
        details.SubtaskAdded += async (parent, text) => await AddSubtaskAsync(parent, text);
        details.SubtaskToggled += async task => await ToggleAsync(task);
        details.SubtaskOpened += task => _ = SelectAsync(task.Id, openDetails: true);
        connectPanel = new PleyTasksConnectPanel(service);
        connectPanel.Closed += () =>
        {
            connecting = false;
            QueueRepaint();
        };

        body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        detailsColumn = new ColumnDefinition { Width = new GridLength(0) };
        body.ColumnDefinitions.Add(detailsColumn);
        var sidebarFrame = new Border { Child = sidebar, BorderThickness = new Thickness(0, 0, 1, 0) };
        sidebarFrame.SetResourceReference(Border.BorderBrushProperty, "Pley.Divider");
        body.Children.Add(sidebarFrame);
        Grid.SetColumn(tasksArea, 1);
        body.Children.Add(tasksArea);
        Grid.SetColumn(connectPanel, 1);
        Grid.SetColumnSpan(connectPanel, 2);
        connectPanel.Visibility = Visibility.Collapsed;
        body.Children.Add(connectPanel);
        Grid.SetColumn(details, 2);
        body.Children.Add(details);

        // Bottom bar: what was just done, « Annuler », and where the tasks live.
        status = Caption("");
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        status.TextWrapping = TextWrapping.NoWrap;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        undoButton = Button("Pley.Button.Ghost", "", "Annuler", "Annuler la dernière modification (Ctrl + Z)");
        undoButton.Click += async (_, _) => await UndoAsync();
        var footer = new DockPanel { Margin = new Thickness(20, 6, 14, 8), LastChildFill = true };
        DockPanel.SetDock(undoButton, Dock.Right);
        footer.Children.Add(undoButton);
        footer.Children.Add(status);
        var footerFrame = new Border { Child = footer, BorderThickness = new Thickness(0, 1, 0, 0) };
        footerFrame.SetResourceReference(Border.BorderBrushProperty, "Pley.Divider");

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footerFrame, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(footerFrame);
        root.Children.Add(body);
        var frame = new Border
        {
            Child = root,
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"),
            BorderThickness = (Thickness)FindResource("Pley.Border.Hairline"),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        frame.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        Content = frame;

        deleteKeyTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        deleteKeyTimer.Tick += (_, _) => { deleteKeyTimer.Stop(); deleteKeyArmedFor = null; };

        PreviewKeyDown += OnKey;
        service.Changed += OnServiceChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        Closed += (_, _) =>
        {
            closed = true;
            service.Changed -= OnServiceChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearanceObservation.Dispose();
            deleteKeyTimer.Stop();
        };
        PaintUndo();
        Repaint();
    }

    // What the CI probe reads.
    internal string StatusText => status.Text;
    internal string ViewId => viewId;
    internal PleyTasksLayout Layout => layout;
    internal int VisibleCount { get; private set; }
    internal bool DetailsOpen => details.Visibility == Visibility.Visible;
    internal PleyTaskDetailsPanel Details => details;
    internal PleyTasksConnectPanel ConnectPanel => connectPanel;
    internal bool IsBusy => busy > 0;
    internal int UndoCount => history.Count;

    // ───────────────────────────── Entry points (IPleyTasksWindow, through the module) ─────────────────────────────

    internal void Present()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void ShowView(string? id)
    {
        if (id is { Length: > 0 }) SetView(id);
        connecting = false;
        Repaint();
    }

    internal void ShowTask(string id) => _ = SelectAsync(id, openDetails: true);

    internal void FocusQuickAdd()
    {
        connecting = false;
        Repaint();
        Dispatcher.InvokeAsync(() => { quickAdd.Focus(); Keyboard.Focus(quickAdd); }, DispatcherPriority.Input);
    }

    internal void ShowConnectBase()
    {
        connecting = true;
        Repaint();
        _ = connectPanel.LoadAsync();
    }

    internal void SetLayout(PleyTasksLayout value)
    {
        layout = value;
        preferences.SetEnum(LayoutKey, value);
        Repaint();
    }

    internal void SetView(string id)
    {
        viewId = id;
        preferences.Set(ViewKey, id);
        Repaint();
    }

    internal void SetSearch(string text) => search.Text = text;

    internal void SetQuickAddText(string text) => quickAdd.Text = text;

    // ───────────────────────────── Repaint ─────────────────────────────

    private void OnServiceChanged(object? sender, PleyTasksChangedEventArgs e)
    {
        if (closed) return;
        Dispatcher.InvokeAsync(() =>
        {
            snapshot = e.Snapshot;
            if (e.Origin == PleyTaskChangeOrigin.External && details.Current is { } shown && e.ChangedIds.Contains(shown.Id))
                OnShownTaskChangedOutside(shown.Id);
            QueueRepaint();
        });
    }

    /// <summary>One repaint for a burst of changes (typing in search, several file events).</summary>
    private void QueueRepaint()
    {
        if (repaintQueued || closed) return;
        repaintQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            repaintQueued = false;
            if (!closed) Repaint();
        }, DispatcherPriority.Background);
    }

    internal void Repaint()
    {
        snapshot = service.Snapshot;
        var connection = snapshot.Connection;
        var now = clock();
        if (snapshot.FindView(viewId) is null) viewId = PleyTaskViews.Today;

        connectionLine.Text = connection.State switch
        {
            PleyTaskConnectionState.Connected or PleyTaskConnectionState.Unavailable when connection.BaseName is { } name =>
                $"Base « {name} » · fichiers Markdown de votre coffre Obsidian · Obsidian peut rester fermé",
            PleyTaskConnectionState.Loading => "Lecture du coffre Obsidian…",
            _ => "Vos tâches restent dans les fichiers Markdown de votre coffre Obsidian.",
        };
        foreach (var (value, chip) in layoutChips) chip.IsChecked = value == layout;

        PaintSidebar(now);
        PaintFilters();

        var usable = connection.State is PleyTaskConnectionState.Connected or PleyTaskConnectionState.Unavailable;
        connectPanel.Visibility = connecting ? Visibility.Visible : Visibility.Collapsed;
        tasksArea.Visibility = connecting ? Visibility.Collapsed : Visibility.Visible;
        if (connecting) details.Visibility = Visibility.Collapsed;
        detailsColumn.Width = !connecting && details.Visibility == Visibility.Visible ? new GridLength(380) : new GridLength(0);
        quickAdd.IsEnabled = usable;

        banners.Children.Clear();
        if (!usable)
        {
            viewTitle.Text = "Pley Tasks";
            viewCount.Text = "";
            VisibleCount = 0;
            content.Content = StatePanel(connection);
            return;
        }
        if (connection.State == PleyTaskConnectionState.Unavailable)
            AddBanner(PleyMessageKind.Warning, "Le coffre est inaccessible pour l’instant",
                (connection.Problem ?? "Vérifiez que le dossier du coffre est disponible.") + " Les tâches affichées sont celles lues en dernier ; les modifications attendront son retour.");
        if (connection.Incompatibilities.Count > 0)
        {
            var list = string.Join("\n", connection.Incompatibilities.Take(5).Select(line => "• " + line));
            if (connection.Incompatibilities.Count > 5) list += $"\n… et {connection.Incompatibilities.Count - 5} autre(s).";
            AddBanner(PleyMessageKind.Info, "Une partie de la base n’est pas interprétable", list + "\nCes éléments restent intacts dans Obsidian.");
        }

        var view = snapshot.FindView(viewId)!;
        viewTitle.Text = view.Name;
        if (!view.IsInterpretable)
        {
            viewCount.Text = "";
            VisibleCount = 0;
            content.Content = Empty("", "Cette vue n’est pas interprétable",
                (view.Problem ?? "PleyCompanion ne sait pas évaluer ses filtres.") + " Ouvrez-la dans Obsidian, ou choisissez une autre vue.");
            return;
        }

        var tasks = PleyTaskQueries.Run(snapshot, BuildQuery(viewId), now);
        VisibleCount = tasks.Count;
        viewCount.Text = TaskManagerText.Count(tasks.Count);
        content.Content = layout switch
        {
            PleyTasksLayout.Table => TableView(tasks, now),
            PleyTasksLayout.Board => BoardView(tasks, now),
            _ => ListView(tasks, now),
        };

        if (details.Visibility == Visibility.Visible && details.Current is { } shown)
        {
            if (snapshot.Find(shown.Id) is { } fresh)
            {
                if (!details.IsDirty && fresh.Version != shown.Version) details.Show(fresh, snapshot);
                else details.ShowSubtasks(snapshot);
            }
            else if (!details.IsDirty)
            {
                CloseDetailsNow();
            }
        }
    }

    private PleyTaskQuery BuildQuery(string id) => new()
    {
        ViewId = id,
        Text = string.IsNullOrWhiteSpace(search.Text) ? null : search.Text,
        Project = projectFilter,
        Tags = tagFilter is null ? [] : [tagFilter],
        MinimumPriority = priorityFilter.Selected,
        IncludeSubtasks = subtasksToggle.IsChecked == true,
        Sorts = sort == PleyTaskSortField.Smart && !sortDescending ? [] : [new PleyTaskSort(sort, sortDescending)],
    };

    /// <summary>The number beside a view: what the list shows for it without search or filters, so « Aujourd’hui 6 »
    /// matches the 6 rows (subtasks only counted when « Sous-tâches » is on, finished tasks only in « Terminées »).</summary>
    private int SidebarCount(string id, DateTime now) => PleyTaskQueries.Run(snapshot, new PleyTaskQuery
    {
        ViewId = id,
        IncludeSubtasks = subtasksToggle.IsChecked == true,
        Statuses = id == PleyTaskViews.Done ? null : [PleyTaskStatus.Todo, PleyTaskStatus.InProgress],
    }, now).Count;

    private void PaintSidebar(DateTime now)
    {
        viewsPanel.Children.Clear();
        foreach (var view in snapshot.Views.Where(view => view.Kind == PleyTaskViewKind.BuiltIn))
        {
            var count = SidebarCount(view.Id, now);
            viewsPanel.Children.Add(SidebarRow(ViewGlyph(view.Id), view.Name, count, view.Id == viewId,
                view.Id == PleyTaskViews.Overdue && count > 0 ? "Pley.Danger" : null, () => SetView(view.Id)));
        }
        var baseViews = snapshot.Views.Where(view => view.Kind == PleyTaskViewKind.Base).ToList();
        if (baseViews.Count > 0)
        {
            var heading = Section(snapshot.Connection.BaseName is { } name ? $"Base « {name} »" : "Vues de la base");
            heading.Margin = new Thickness(10, 18, 0, 6);
            viewsPanel.Children.Add(heading);
            foreach (var view in baseViews)
            {
                var count = view.IsInterpretable ? SidebarCount(view.Id, now) : (int?)null;
                var row = SidebarRow("", view.Name, count, view.Id == viewId, null, () => SetView(view.Id));
                if (!view.IsInterpretable)
                {
                    row.Opacity = 0.6;
                    row.ToolTip = view.Problem ?? "Vue non interprétable";
                }
                viewsPanel.Children.Add(row);
            }
        }

        projectsPanel.Children.Clear();
        var projects = snapshot.Projects;
        if (projects.Count == 0) projectsPanel.Children.Add(Hint("Aucun projet pour l’instant."));
        foreach (var project in projects.Take(40))
        {
            var count = snapshot.Tasks.Count(task => !task.IsFinished && string.Equals(task.Project, project, StringComparison.OrdinalIgnoreCase));
            projectsPanel.Children.Add(SidebarRow("", project, count, string.Equals(projectFilter, project, StringComparison.OrdinalIgnoreCase), null,
                () => { projectFilter = string.Equals(projectFilter, project, StringComparison.OrdinalIgnoreCase) ? null : project; Repaint(); }));
        }

        tagsPanel.Children.Clear();
        var tags = snapshot.Tags;
        if (tags.Count == 0) tagsPanel.Children.Add(Hint("Aucune étiquette pour l’instant."));
        var cloud = new WrapPanel { Margin = new Thickness(6, 0, 0, 0) };
        foreach (var tag in tags.Take(60))
        {
            var chip = ChoiceChip("#" + tag);
            chip.IsChecked = string.Equals(tagFilter, tag, StringComparison.OrdinalIgnoreCase);
            chip.Click += (_, _) => { tagFilter = chip.IsChecked == true ? tag : null; Repaint(); };
            cloud.Children.Add(chip);
        }
        if (tags.Count > 0) tagsPanel.Children.Add(cloud);
    }

    private void PaintFilters()
    {
        activeFilters.Children.Clear();
        void Add(string label, Action clear)
        {
            var chip = new Button { Content = IconLabel("", label) };
            chip.SetResourceReference(StyleProperty, "Pley.Chip");
            chip.ToolTip = "Retirer ce filtre";
            AutomationProperties.SetName(chip, $"Retirer le filtre {label}");
            chip.Click += (_, _) => { clear(); Repaint(); };
            activeFilters.Children.Add(chip);
        }
        if (projectFilter is { } project) Add($"Projet : {project}", () => projectFilter = null);
        if (tagFilter is { } tag) Add($"#{tag}", () => tagFilter = null);
        activeFilters.Visibility = activeFilters.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Button SidebarRow(string glyph, string label, int? count, bool selected, string? countBrush, Action click)
    {
        var icon = Glyph(glyph, 13, selected ? "Pley.Accent" : "Pley.Text.Secondary");
        icon.Margin = new Thickness(0, 0, 10, 0);
        var name = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var number = new TextBlock { Text = count is > 0 ? count.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        number.SetResourceReference(TextBlock.ForegroundProperty, countBrush ?? "Pley.Text.Tertiary");
        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(number);
        row.Children.Add(name);
        var button = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 2) };
        button.SetResourceReference(StyleProperty, "Pley.Button.Ghost");
        button.Padding = new Thickness(10, 7, 10, 7);
        if (selected)
        {
            button.SetResourceReference(BackgroundProperty, "Pley.Selection");
            name.FontWeight = FontWeights.SemiBold;
        }
        AutomationProperties.SetName(button, count is > 0 ? $"{label}, {count}" : label);
        if (selected) AutomationProperties.SetItemStatus(button, "sélectionnée");
        button.Click += (_, _) => click();
        return button;
    }

    private static string ViewGlyph(string id) => id switch
    {
        PleyTaskViews.Today => "",
        PleyTaskViews.Overdue => "",
        PleyTaskViews.Upcoming => "",
        PleyTaskViews.Done => "",
        _ => "",
    };

    // ───────────────────────────── States without tasks ─────────────────────────────

    private FrameworkElement StatePanel(PleyTaskConnection connection)
    {
        var panel = new StackPanel { MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        switch (connection.State)
        {
            case PleyTaskConnectionState.Disabled:
            {
                var enable = Button("Pley.Button.Primary", "", "Activer Pley Tasks");
                enable.Click += async (_, _) =>
                {
                    preferences.Set(PleyTasksSettings.EnabledKey, true);
                    await RefreshAsync();
                };
                panel.Children.Add(PleyTheme.Message(PleyMessageKind.Info, "Pley Tasks est désactivé",
                    "Activez-le pour gérer les tâches de votre coffre Obsidian. Elles restent dans vos fichiers Markdown, sur ce PC : rien n’est envoyé ailleurs.", enable));
                break;
            }
            case PleyTaskConnectionState.NoVault:
            {
                var setup = Button("Pley.Button.Primary", "", "Choisir mon coffre Obsidian");
                setup.Click += (_, _) => PleyMemoryHub.Window?.ShowObsidianSetup();
                panel.Children.Add(PleyTheme.Message(PleyMessageKind.Info, "Aucun coffre Obsidian n’est choisi",
                    "Pley Tasks utilise le coffre de Pley Memory. Choisissez-le ou créez-le avec l’assistant Obsidian ; l’installation d’Obsidian reste facultative.", setup));
                break;
            }
            case PleyTaskConnectionState.Loading:
            {
                panel.Children.Add(Text("Lecture du coffre…", "Pley.Body.Secondary"));
                var progress = new ProgressBar { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 10, 0, 0), Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
                progress.SetResourceReference(StyleProperty, "Pley.ProgressBar");
                panel.Children.Add(progress);
                break;
            }
            default:
            {
                var connect = Button("Pley.Button.Secondary", "", "Connecter une base");
                connect.Click += (_, _) => ShowConnectBase();
                var create = Button("Pley.Button.Primary", "", "Créer ma base automatiquement");
                create.Margin = new Thickness(8, 0, 0, 0);
                create.Click += async (_, _) =>
                {
                    create.IsEnabled = false;
                    await connectPanel.CreateAsync();
                    create.IsEnabled = true;
                    QueueRepaint();
                };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                buttons.Children.Add(create);
                buttons.Children.Add(connect);
                panel.Children.Add(PleyTheme.Message(PleyMessageKind.Info, "Aucune base de tâches n’est connectée",
                    (connection.Problem is { Length: > 0 } problem && connection.State != PleyTaskConnectionState.NoBase ? problem + " " : "")
                    + "Choisissez une base Obsidian (.base) de votre coffre, ou laissez PleyCompanion créer la base Pley Tasks, prête à l’emploi. Aucun plugin n’est nécessaire.", buttons));
                break;
            }
        }
        return panel;
    }

    private static FrameworkElement Empty(string glyph, string heading, string detail)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420, Margin = new Thickness(0, 40, 0, 0) };
        var icon = Glyph(glyph, 30, "Pley.Accent");
        icon.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(icon);
        var title = Text(heading, "Pley.Heading.Title");
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.TextAlignment = TextAlignment.Center;
        panel.Children.Add(title);
        var text = Text(detail, "Pley.Body.Secondary");
        text.TextAlignment = TextAlignment.Center;
        text.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(text);
        return panel;
    }

    private FrameworkElement EmptyForView() => viewId switch
    {
        _ when !string.IsNullOrWhiteSpace(search.Text) || projectFilter is not null || tagFilter is not null || priorityFilter.Selected is not null =>
            Empty("", "Aucune tâche ne correspond", "Essayez d’autres mots, ou retirez un filtre."),
        PleyTaskViews.Today => Empty("", "Rien pour aujourd’hui", "Profitez-en, ou ajoutez une tâche ci-dessus."),
        PleyTaskViews.Overdue => Empty("", "Aucune tâche en retard", "Tout est à jour."),
        PleyTaskViews.Upcoming => Empty("", "Rien de prévu", "Les tâches avec une échéance après aujourd’hui apparaîtront ici."),
        PleyTaskViews.Done => Empty("", "Aucune tâche terminée", "Les tâches cochées apparaîtront ici."),
        _ => Empty("", "Aucune tâche", "Ajoutez votre première tâche ci-dessus, ou dans Obsidian."),
    };

    private void AddBanner(PleyMessageKind kind, string heading, string detail)
    {
        var message = PleyTheme.Message(kind, heading, detail);
        message.Margin = new Thickness(0, 0, 0, 10);
        banners.Children.Add(message);
    }

    private static TextBlock Hint(string text)
    {
        var hint = Caption(text, "Pley.Text.Tertiary");
        hint.Margin = new Thickness(10, 0, 0, 0);
        return hint;
    }

    // ───────────────────────────── Layouts ─────────────────────────────

    private FrameworkElement ListView(IReadOnlyList<PleyTask> tasks, DateTime now)
    {
        if (tasks.Count == 0) return EmptyForView();
        var rows = new StackPanel { Margin = new Thickness(0, 0, 6, 16) };
        AutomationProperties.SetName(rows, "Tâches");
        foreach (var task in tasks.Take(MaxRows)) rows.Children.Add(ListRow(task, now));
        if (tasks.Count > MaxRows) rows.Children.Add(Hint($"{tasks.Count - MaxRows} autres tâches : affinez la recherche pour les voir."));
        return Scroll(rows);
    }

    private FrameworkElement ListRow(PleyTask task, DateTime now)
    {
        var check = CheckButton(task);
        check.VerticalAlignment = VerticalAlignment.Top;
        check.Margin = new Thickness(0, -2, 8, 0);

        var title = new TextBlock { Text = task.Title, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, task.IsFinished ? "Pley.Text.Tertiary" : "Pley.Text");
        if (task.IsFinished) title.TextDecorations = TextDecorations.Strikethrough;
        var titleLine = new DockPanel();
        if (PriorityMark(task.Priority) is { } flag)
        {
            flag.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(flag, Dock.Right);
            titleLine.Children.Add(flag);
        }
        titleLine.Children.Add(title);

        var meta = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        if (task.Status == PleyTaskStatus.InProgress) meta.Children.Add(Badge("En cours", "Pley.SelectedText"));
        if (task.Status == PleyTaskStatus.Cancelled) meta.Children.Add(Badge("Annulée", "Pley.Text.Secondary", "Pley.Surface.Hover"));
        if (TaskManagerText.Due(task, now) is { } due) meta.Children.Add(Meta("", due, task.IsOverdue(now) ? "Pley.Danger" : "Pley.Text.Secondary"));
        if (task.Recurrence is { } rule) meta.Children.Add(Meta("", rule.IsUnderstood ? rule.ToFrench() : "Répétition", "Pley.Text.Tertiary"));
        if (task.Reminder is not null) meta.Children.Add(Meta("", "Rappel", "Pley.Text.Tertiary"));
        if (TaskProgress.Of(snapshot, task) is { } progress) meta.Children.Add(Meta("", progress, "Pley.Text.Tertiary"));
        if (task.ParentId is { } parentId && snapshot.Find(parentId) is { } parent) meta.Children.Add(Meta("", parent.Title, "Pley.Text.Tertiary"));
        if (task.Project is { } project) meta.Children.Add(Meta("", project, "Pley.Text.Secondary"));
        foreach (var tag in task.Tags.Take(4)) meta.Children.Add(Meta("", "#" + tag, "Pley.Accent"));
        if (!task.IsWritable) meta.Children.Add(Meta("", "Lecture seule", "Pley.Warning"));

        var texts = new StackPanel();
        texts.Children.Add(titleLine);
        if (meta.Children.Count > 0) texts.Children.Add(meta);
        var row = new DockPanel();
        DockPanel.SetDock(check, Dock.Left);
        row.Children.Add(check);
        row.Children.Add(texts);
        return RowFrame(task, row, new Thickness(10, 9, 12, 9));
    }

    private FrameworkElement TableView(IReadOnlyList<PleyTask> tasks, DateTime now)
    {
        var columns = new (string Title, GridLength Width, PleyTaskSortField? Sort)[]
        {
            ("", new GridLength(40), null),
            ("Titre", new GridLength(3, GridUnitType.Star), PleyTaskSortField.Title),
            ("Statut", new GridLength(1, GridUnitType.Star), PleyTaskSortField.Status),
            ("Échéance", new GridLength(1.6, GridUnitType.Star), PleyTaskSortField.Due),
            ("Priorité", new GridLength(1, GridUnitType.Star), PleyTaskSortField.Priority),
            ("Projet", new GridLength(1.2, GridUnitType.Star), PleyTaskSortField.Project),
            ("Étiquettes", new GridLength(1.3, GridUnitType.Star), null),
        };
        Grid Line()
        {
            var grid = new Grid();
            foreach (var column in columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = column.Width });
            return grid;
        }

        var header = Line();
        header.Margin = new Thickness(10, 0, 18, 4);
        for (var i = 0; i < columns.Length; i++)
        {
            var (name, _, field) = columns[i];
            if (name.Length == 0) continue;
            FrameworkElement cell;
            if (field is { } sortField)
            {
                var arrow = sort == sortField ? (sortDescending ? " ↓" : " ↑") : "";
                var button = new Button { Content = name + arrow, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(4, 2, 4, 2) };
                button.SetResourceReference(StyleProperty, "Pley.Button.Ghost");
                button.FontSize = 12;
                button.ToolTip = $"Trier par {name.ToLowerInvariant()}";
                AutomationProperties.SetName(button, $"Trier par {name.ToLowerInvariant()}");
                button.Click += (_, _) =>
                {
                    sortDescending = sort == sortField && !sortDescending;
                    sort = sortField;
                    sortPicker.Select(sortField);
                    preferences.SetEnum(SortKey, sortField);
                    Repaint();
                };
                cell = button;
            }
            else
            {
                cell = Caption(name, "Pley.Text.Tertiary");
                cell.Margin = new Thickness(4, 0, 0, 0);
            }
            Grid.SetColumn(cell, i);
            header.Children.Add(cell);
        }

        var rows = new StackPanel { Margin = new Thickness(0, 0, 6, 16) };
        AutomationProperties.SetName(rows, "Tâches en tableau");
        foreach (var task in tasks.Take(MaxRows))
        {
            var line = Line();
            var check = CheckButton(task);
            line.Children.Add(check);
            var title = new TextBlock { Text = task.Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
            if (task.IsFinished) { title.TextDecorations = TextDecorations.Strikethrough; title.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Tertiary"); }
            Cell(line, 1, title);
            Cell(line, 2, Caption(PleyTaskWords.Status(task.Status), task.Status == PleyTaskStatus.InProgress ? "Pley.Accent" : "Pley.Text.Secondary"));
            Cell(line, 3, Caption(TaskManagerText.Due(task, now) ?? "—", task.IsOverdue(now) ? "Pley.Danger" : "Pley.Text.Secondary"));
            Cell(line, 4, Caption(PleyTaskWords.Priority(task.Priority), PriorityBrush(task.Priority)));
            Cell(line, 5, Caption(task.Project ?? "—"));
            Cell(line, 6, Caption(task.Tags.Count == 0 ? "—" : string.Join(" ", task.Tags.Select(tag => "#" + tag)), "Pley.Accent"));
            rows.Children.Add(RowFrame(task, line, new Thickness(10, 6, 12, 6)));
        }
        if (tasks.Count > MaxRows) rows.Children.Add(Hint($"{tasks.Count - MaxRows} autres tâches : affinez la recherche pour les voir."));

        var panel = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(tasks.Count == 0 ? EmptyForView() : Scroll(rows));
        return panel;
    }

    private static void Cell(Grid line, int column, TextBlock text)
    {
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.TextWrapping = TextWrapping.NoWrap;
        text.VerticalAlignment = VerticalAlignment.Center;
        if (column > 1) text.Margin = new Thickness(4, 0, 8, 0);
        Grid.SetColumn(text, column);
        line.Children.Add(text);
    }

    /// <summary>
    /// Kanban: À faire, En cours, Terminées. In a built-in view other than « Terminées », the last column shows the
    /// tasks of the same filters finished in the last 7 days (the views themselves hide finished tasks). Cards move by
    /// dragging, or with « Déplacer vers… » in their menu (keyboard: the menu key or Maj + F10).
    /// </summary>
    private FrameworkElement BoardView(IReadOnlyList<PleyTask> tasks, DateTime now)
    {
        var all = tasks.ToList();
        if (snapshot.FindView(viewId) is { Kind: PleyTaskViewKind.BuiltIn } && viewId != PleyTaskViews.Done)
        {
            var since = DateOnly.FromDateTime(now).AddDays(-7);
            all.AddRange(PleyTaskQueries.Run(snapshot, BuildQuery(PleyTaskViews.Done), now)
                .Where(task => task.Completed is null || task.Completed >= since).Take(60));
        }
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        var index = 0;
        foreach (var (column, name) in TaskBoard.Columns)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var cards = new StackPanel();
            var inColumn = all.Where(task => TaskBoard.ColumnOf(task) == column).ToList();
            foreach (var task in inColumn.Take(150)) cards.Children.Add(BoardCard(task, now));
            if (inColumn.Count == 0) cards.Children.Add(Hint(column == TaskBoardColumn.Finished ? "Glissez une carte ici pour la terminer." : "Aucune tâche."));
            var heading = new DockPanel { Margin = new Thickness(4, 0, 4, 8) };
            var count = Caption(inColumn.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), "Pley.Text.Tertiary");
            DockPanel.SetDock(count, Dock.Right);
            heading.Children.Add(count);
            heading.Children.Add(Text(name, "Pley.Label"));
            var stack = new DockPanel();
            DockPanel.SetDock(heading, Dock.Top);
            stack.Children.Add(heading);
            stack.Children.Add(Scroll(cards));
            var lane = new Border
            {
                Child = stack,
                Padding = new Thickness(8, 10, 8, 8),
                Margin = new Thickness(index == 0 ? 0 : 6, 0, index == 2 ? 0 : 6, 0),
                CornerRadius = (CornerRadius)FindResource("Pley.Radius.Card"),
                AllowDrop = true,
            };
            lane.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
            AutomationProperties.SetName(lane, $"Colonne {name}");
            var target = column;
            lane.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent(typeof(string)) ? DragDropEffects.Move : DragDropEffects.None;
                lane.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Hover");
                e.Handled = true;
            };
            lane.DragLeave += (_, _) => lane.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
            lane.Drop += async (_, e) =>
            {
                lane.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
                if (e.Data.GetData(typeof(string)) is string id && snapshot.Find(id) is { } dropped) await MoveAsync(dropped, target);
            };
            Grid.SetColumn(lane, index++);
            grid.Children.Add(lane);
        }
        return grid;
    }

    private FrameworkElement BoardCard(PleyTask task, DateTime now)
    {
        var title = new TextBlock { Text = task.Title, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, MaxHeight = 60, TextTrimming = TextTrimming.CharacterEllipsis };
        if (task.IsFinished) { title.TextDecorations = TextDecorations.Strikethrough; title.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Tertiary"); }
        var meta = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        if (TaskManagerText.Due(task, now) is { } due) meta.Children.Add(Meta("", due, task.IsOverdue(now) ? "Pley.Danger" : "Pley.Text.Secondary"));
        if (PriorityMark(task.Priority) is { } flag) { flag.Margin = new Thickness(0, 0, 8, 0); meta.Children.Add(flag); }
        if (task.Project is { } project) meta.Children.Add(Meta("", project, "Pley.Text.Secondary"));
        if (TaskProgress.Of(snapshot, task) is { } progress) meta.Children.Add(Meta("", progress, "Pley.Text.Tertiary"));
        foreach (var tag in task.Tags.Take(3)) meta.Children.Add(Meta("", "#" + tag, "Pley.Accent"));
        var texts = new StackPanel();
        texts.Children.Add(title);
        if (meta.Children.Count > 0) texts.Children.Add(meta);
        var card = (Border)RowFrame(task, texts, new Thickness(12, 10, 12, 10));
        card.Margin = new Thickness(0, 0, 0, 6);
        card.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, task.Id == selectedId ? "Pley.Border.Selected" : "Pley.Divider");
        card.BorderThickness = new Thickness(1);
        Point? pressed = null;
        card.PreviewMouseLeftButtonDown += (_, e) => pressed = e.GetPosition(card);
        card.PreviewMouseMove += (_, e) =>
        {
            if (pressed is not { } start || e.LeftButton != MouseButtonState.Pressed || !task.IsWritable) return;
            var at = e.GetPosition(card);
            if (Math.Abs(at.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(at.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pressed = null;
            DragDrop.DoDragDrop(card, new DataObject(typeof(string), task.Id), DragDropEffects.Move);
        };
        card.PreviewMouseLeftButtonUp += (_, _) => pressed = null;
        var menu = new ContextMenu();
        menu.SetResourceReference(StyleProperty, "Pley.Menu");
        foreach (var (column, name) in TaskBoard.Columns)
        {
            if (column == TaskBoard.ColumnOf(task)) continue;
            var item = new MenuItem { Header = $"Déplacer vers « {name} »", IsEnabled = task.IsWritable };
            item.SetResourceReference(StyleProperty, "Pley.MenuItem");
            var target = column;
            item.Click += async (_, _) => await MoveAsync(task, target);
            menu.Items.Add(item);
        }
        card.ContextMenu = menu;
        return card;
    }

    /// <summary>The selectable frame of a row or a card: click selects and opens the details; Entrée too.</summary>
    private FrameworkElement RowFrame(PleyTask task, UIElement child, Thickness padding)
    {
        var frame = new Border
        {
            Child = child,
            Padding = padding,
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Control"),
            Margin = new Thickness(0, 0, 0, 2),
            Background = Brushes.Transparent,
            Focusable = true,
            FocusVisualStyle = null,
            Cursor = Cursors.Hand,
        };
        var selected = task.Id == selectedId;
        if (selected) frame.SetResourceReference(Border.BackgroundProperty, "Pley.Selection");
        frame.MouseEnter += (_, _) => { if (task.Id != selectedId) frame.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Hover"); };
        frame.MouseLeave += (_, _) => { if (task.Id != selectedId) frame.Background = Brushes.Transparent; };
        frame.GotKeyboardFocus += (_, _) => { frame.BorderThickness = new Thickness(1); frame.SetResourceReference(Border.BorderBrushProperty, "Pley.Focus"); };
        frame.LostKeyboardFocus += (_, _) => frame.BorderThickness = new Thickness(0);
        frame.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && FindParent<ButtonBase>(source) is not null) return;
            _ = SelectAsync(task.Id, openDetails: true);
        };
        frame.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await SelectAsync(task.Id, openDetails: true); }
            else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; await ToggleAsync(task); }
            else if (e.Key == Key.Delete) { e.Handled = true; await DeleteWithKeyAsync(task); }
        };
        frame.Tag = task.Id;
        AutomationProperties.SetName(frame, $"{task.Title}, {PleyTaskWords.Status(task.Status)}" + (TaskManagerText.Due(task, clock()) is { } due ? $", {due}" : ""));
        if (selected) AutomationProperties.SetItemStatus(frame, "sélectionnée");
        return frame;
    }

    private Button CheckButton(PleyTask task)
    {
        var glyph = task.Status switch
        {
            PleyTaskStatus.Done => "",
            PleyTaskStatus.Cancelled => "",
            _ => "",
        };
        var button = IconButton(glyph, task.IsFinished ? $"Rouvrir « {task.Title} »" : $"Terminer « {task.Title} »",
            task.IsFinished ? "Rouvrir (Espace)" : "Terminer (Espace)");
        if (button.Content is TextBlock icon) icon.SetResourceReference(TextBlock.ForegroundProperty, task.IsFinished || task.Status == PleyTaskStatus.InProgress ? "Pley.Accent" : PriorityCheckBrush(task.Priority));
        button.IsEnabled = task.IsWritable;
        button.Click += async (_, _) => await ToggleAsync(task);
        return button;
    }

    private static string PriorityCheckBrush(PleyTaskPriority priority) => priority >= PleyTaskPriority.High ? PriorityBrush(priority) : "Pley.Text.Secondary";

    private static FrameworkElement Meta(string glyph, string text, string brush)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0) };
        if (glyph.Length > 0)
        {
            var icon = Glyph(glyph, 11, brush);
            icon.Margin = new Thickness(0, 1, 5, 0);
            panel.Children.Add(icon);
        }
        var label = new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis };
        label.SetResourceReference(TextBlock.ForegroundProperty, brush);
        panel.Children.Add(label);
        return panel;
    }

    /// <summary>Shows or hides the text of a chip made by ChoiceChip(label, glyph), keeping its glyph.</summary>
    private static void ShowChipLabel(ToggleButton chip, bool visible)
    {
        if (chip.Content is not StackPanel { Children.Count: 2 } panel) return;
        panel.Children[0].SetValue(MarginProperty, new Thickness(0, 0, visible ? 8 : 0, 0));
        panel.Children[1].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private static ScrollViewer Scroll(UIElement child) => new()
    {
        Content = child,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false,
    };

    private Button TitleButton(string glyph, string name)
    {
        var button = new Button { Content = Glyph(glyph, 10) };
        button.SetResourceReference(StyleProperty, "Pley.Button.TitleBar");
        AutomationProperties.SetName(button, name);
        button.ToolTip = name;
        return button;
    }

    private static T? FindParent<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null)
        {
            if (element is T found) return found;
            element = element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return null;
    }

    // ───────────────────────────── Selection and details ─────────────────────────────

    internal async Task SelectAsync(string id, bool openDetails)
    {
        if (details.Visibility == Visibility.Visible && details.Current is { } shown && shown.Id != id && details.IsDirty)
        {
            if (!await SaveDetailsAsync()) return;
        }
        if (snapshot.Find(id) is not { } task)
        {
            Say("Cette tâche n’existe plus dans le coffre.");
            return;
        }
        connecting = false;
        selectedId = id;
        try { PleyTasksWindowModule.TaskFocused?.Invoke(id); }
        catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Write($"tasks manager: focus hook failed ({error.GetType().Name})"); }
        if (openDetails)
        {
            discardArmed = false;
            // The same task clicked again keeps what the person typed in its details.
            var editingIt = details.Visibility == Visibility.Visible && details.IsDirty && details.Current?.Id == id;
            if (!editingIt) details.Show(task, snapshot);
            details.Visibility = Visibility.Visible;
        }
        Repaint();
    }

    /// <summary>Closes the details, saving first when they were changed.</summary>
    internal async Task CloseDetailsAsync()
    {
        if (details.IsDirty && !discardArmed && !await SaveDetailsAsync())
        {
            ArmDiscard("Fermez encore les détails pour abandonner vos changements.");
            return;
        }
        discardArmed = false;
        CloseDetailsNow();
    }

    /// <summary>After a save that failed while closing: the next close leaves without saving (never a trap).</summary>
    private void ArmDiscard(string sentence)
    {
        discardArmed = true;
        Say(sentence);
    }

    private void CloseDetailsNow()
    {
        details.Visibility = Visibility.Collapsed;
        details.ClearMessages();
        selectedId = null;
        Repaint();
    }

    private void OnShownTaskChangedOutside(string id)
    {
        if (!details.IsDirty) return;
        if (snapshot.Find(id) is null)
            details.AddMessage(PleyMessageKind.Warning, "Cette tâche a été supprimée ou déplacée dans Obsidian", "Vos changements ne peuvent plus être enregistrés ici.");
        else
            details.AddMessage(PleyMessageKind.Info, "Cette tâche a changé dans Obsidian",
                "En enregistrant, PleyCompanion fusionne vos changements avec les siens, champ par champ. Un même champ changé des deux côtés vous sera signalé.");
    }

    /// <summary>Saves the detail panel. False when nothing was written (a field unreadable, a conflict, an error).</summary>
    internal async Task<bool> SaveDetailsAsync()
    {
        if (details.Current is not { } shown) return true;
        if (!details.IsDirty) return true;
        if (details.BuildChange() is not { } changed) return false;
        return await SaveChangeAsync(shown, changed);
    }

    private async Task<bool> SaveChangeAsync(PleyTask shown, PleyTask changed)
    {
        // The fields stay editable while the vault is written; what is typed meanwhile is kept (see the end).
        var revision = details.Revision;
        // Finishing goes through CompleteAsync, so a repeating task gets its next occurrence and the « ✅ » date.
        var completing = !shown.IsFinished && changed.Status == PleyTaskStatus.Done;
        var edit = completing ? changed with { Status = shown.Status, Completed = shown.Completed } : changed;
        var unchanged = edit with { Tags = shown.Tags } == shown && edit.Tags.SequenceEqual(shown.Tags, StringComparer.Ordinal);
        var result = unchanged ? new PleyTaskResult(PleyTaskOutcome.Succeeded, shown) : await RunAsync(() => service.UpdateAsync(edit));
        if (result.Outcome == PleyTaskOutcome.Conflict && result.Task is { } current)
        {
            details.ShowConflict(current, result.ConflictingFields, basis => _ = ReapplyAsync(basis));
            Say($"« {shown.Title} » n’a pas été enregistrée : elle a aussi changé dans Obsidian.");
            return false;
        }
        if (!result.Succeeded)
        {
            details.ClearMessages();
            details.AddMessage(PleyMessageKind.Error, "Cette tâche n’a pas été enregistrée", result.Problem ?? "Réessayez dans un instant. Rien n’a changé dans le fichier.");
            return false;
        }
        if (result.Undo is not null) history.Push(result.Undo, $"Modification de « {changed.Title} »");
        var saved = result.Task ?? shown;
        if (completing)
        {
            var done = await RunAsync(() => service.CompleteAsync(saved.Id));
            if (!done.Succeeded)
            {
                details.AddMessage(PleyMessageKind.Error, "La tâche n’a pas pu être terminée", done.Problem ?? "Réessayez dans un instant.");
                return false;
            }
            history.Push(done.Undo, $"« {changed.Title} » terminée");
            saved = done.Task ?? saved;
            Say(done.NextOccurrence is { } next ? Sentence($"« {changed.Title} » terminée. Prochaine : {TaskManagerText.Due(next, clock()) ?? "créée"}") : $"« {changed.Title} » terminée.");
        }
        else
        {
            Say($"« {changed.Title} » enregistrée dans {saved.Source.RelativePath}.");
        }
        snapshot = service.Snapshot;
        var written = snapshot.Find(saved.Id) ?? saved;
        if (details.Revision != revision && details.Current?.Id == written.Id) details.KeepEditsOn(written, snapshot);
        else details.Show(written, snapshot);
        PaintUndo();
        Repaint();
        return true;
    }

    /// <summary>« Réappliquer mes changements »: only the fields the person changed go onto the vault's new version, so
    /// what Obsidian changed in the other fields stays.</summary>
    internal async Task ReapplyAsync(PleyTask basis)
    {
        if (details.Current is not { } original || details.BuildOn(original) is not { } edited) return;
        details.ClearMessages();
        await SaveChangeAsync(basis, TaskEdits.Rebase(original, edited, basis));
    }

    // ───────────────────────────── Changes ─────────────────────────────

    internal async Task QuickAddAsync()
    {
        var text = quickAdd.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        var draft = PleyTaskQuickAdd.Parse(text, new DateTimeOffset(clock()));
        if (draft is null)
        {
            Say("Écrivez au moins un mot pour le titre de la tâche.");
            return;
        }
        var added = new List<string>();
        if (draft.Due is null && draft.Scheduled is null && viewId == PleyTaskViews.Today)
        {
            draft = draft with { Due = DateOnly.FromDateTime(clock()) };
            added.Add("pour aujourd’hui");
        }
        if (draft.Project is null && projectFilter is not null)
        {
            draft = draft with { Project = projectFilter };
            added.Add($"dans « {projectFilter} »");
        }
        if (tagFilter is not null && !draft.Tags.Contains(tagFilter, StringComparer.OrdinalIgnoreCase)) draft = draft with { Tags = [.. draft.Tags, tagFilter] };
        var result = await RunAsync(() => service.CreateAsync(draft));
        if (!result.Succeeded)
        {
            Say(result.Problem ?? "La tâche n’a pas été ajoutée. Réessayez dans un instant.");
            return;
        }
        quickAdd.Text = "";
        history.Push(result.Undo, $"Ajout de « {draft.Title} »");
        selectedId = result.Task?.Id;
        Say($"« {draft.Title} » ajoutée{(added.Count > 0 ? " " + string.Join(" ", added) : "")}.");
        PaintUndo();
        Repaint();
    }

    private void PaintQuickAddPreview()
    {
        if (string.IsNullOrWhiteSpace(quickAdd.Text) || !PleyTaskQuickAdd.UnderstandsFrench)
        {
            quickAddPreview.Visibility = Visibility.Collapsed;
            return;
        }
        var draft = PleyTaskQuickAdd.Parse(quickAdd.Text, new DateTimeOffset(clock()));
        if (draft is null)
        {
            quickAddPreview.Visibility = Visibility.Collapsed;
            return;
        }
        var parts = new List<string> { $"« {draft.Title} »" };
        var preview = new PleyTask { Id = "", Title = draft.Title, Due = draft.Due, DueTime = draft.DueTime, Source = new PleyTaskSource(PleyTaskKind.Note, ""), Version = "" };
        if (TaskManagerText.Due(preview, clock()) is { } due) parts.Add(due);
        if (draft.Priority != PleyTaskPriority.Normal) parts.Add($"priorité {PleyTaskWords.Priority(draft.Priority).ToLowerInvariant()}");
        if (draft.Project is { } project) parts.Add($"projet {project}");
        parts.AddRange(draft.Tags.Select(tag => "#" + tag));
        if (draft.Recurrence is { IsUnderstood: true } rule) parts.Add(rule.ToFrench().ToLowerInvariant());
        if (draft.Reminder is not null) parts.Add("avec rappel");
        quickAddPreview.Text = "Entrée pour ajouter : " + string.Join(" · ", parts);
        quickAddPreview.Visibility = Visibility.Visible;
    }

    internal async Task ToggleAsync(PleyTask task)
    {
        var current = snapshot.Find(task.Id) ?? task;
        var move = TaskBoard.Toggle(current);
        var result = await RunAsync(() => move == TaskMove.Complete ? service.CompleteAsync(current.Id) : service.ReopenAsync(current.Id));
        if (!result.Succeeded)
        {
            Say(result.Problem ?? "Le changement n’a pas été enregistré.");
            return;
        }
        if (move == TaskMove.Complete)
        {
            history.Push(result.Undo, $"« {current.Title} » terminée");
            Say(result.NextOccurrence is { } next
                ? Sentence($"« {current.Title} » terminée. Prochaine occurrence : {TaskManagerText.Due(next, clock()) ?? "créée"}")
                : $"« {current.Title} » terminée.");
        }
        else
        {
            history.Push(result.Undo, $"« {current.Title} » rouverte");
            Say($"« {current.Title} » rouverte.");
        }
        AfterChange(result);
    }

    internal async Task MoveAsync(PleyTask task, TaskBoardColumn target)
    {
        var current = snapshot.Find(task.Id) ?? task;
        var move = TaskBoard.Move(current, target);
        if (move == TaskMove.None) return;
        PleyTaskResult result;
        if (move == TaskMove.Complete) result = await RunAsync(() => service.CompleteAsync(current.Id));
        else if (move == TaskMove.Reopen) result = await RunAsync(() => service.ReopenAsync(current.Id));
        else if (current.IsFinished)
        {
            result = await RunAsync(() => service.ReopenAsync(current.Id));
            if (result.Succeeded && result.Task is { } reopened)
            {
                history.Push(result.Undo, $"« {current.Title} » rouverte");
                result = await RunAsync(() => service.UpdateAsync(reopened with { Status = TaskBoard.StatusOf(target) }));
            }
        }
        else result = await RunAsync(() => service.UpdateAsync(current with { Status = TaskBoard.StatusOf(target) }));
        if (!result.Succeeded)
        {
            Say(result.Problem ?? "Le changement n’a pas été enregistré.");
            AfterChange(result);
            return;
        }
        var column = TaskBoard.Columns.First(c => c.Column == target).Title;
        history.Push(result.Undo, $"« {current.Title} » déplacée vers {column}");
        Say($"« {current.Title} » déplacée vers « {column} ».");
        AfterChange(result);
    }

    private async Task AddSubtaskAsync(PleyTask parent, string text)
    {
        var draft = PleyTaskQuickAdd.Parse(text, new DateTimeOffset(clock())) ?? new PleyTaskDraft { Title = text };
        draft = draft with { ParentId = parent.Id, Project = draft.Project ?? parent.Project };
        var result = await RunAsync(() => service.CreateAsync(draft));
        if (!result.Succeeded)
        {
            Say(result.Problem ?? "La sous-tâche n’a pas été ajoutée.");
            return;
        }
        history.Push(result.Undo, $"Ajout de « {draft.Title} »");
        Say($"Sous-tâche « {draft.Title} » ajoutée à « {parent.Title} ».");
        AfterChange(result);
    }

    internal async Task DeleteAsync(PleyTask task)
    {
        var current = snapshot.Find(task.Id) ?? task;
        var result = await RunAsync(() => service.DeleteAsync(current.Id, current.Version));
        if (!result.Succeeded)
        {
            Say(result.Outcome == PleyTaskOutcome.Conflict
                ? $"« {current.Title} » n’a pas été supprimée : elle a changé dans Obsidian. Relisez-la, puis recommencez."
                : result.Problem ?? "La tâche n’a pas été supprimée.");
            return;
        }
        history.Push(result.Undo, $"Suppression de « {current.Title} »");
        Say(current.Source.Kind == PleyTaskKind.Note
            ? $"« {current.Title} » supprimée : sa note est dans la corbeille du coffre (.trash)."
            : $"« {current.Title} » retirée de {current.Source.RelativePath}.");
        if (details.Current?.Id == current.Id)
        {
            details.Visibility = Visibility.Collapsed;
            selectedId = null;
        }
        AfterChange(result);
    }

    private async Task DeleteWithKeyAsync(PleyTask task)
    {
        if (!task.IsWritable) return;
        if (deleteKeyArmedFor != task.Id)
        {
            deleteKeyArmedFor = task.Id;
            deleteKeyTimer.Stop();
            deleteKeyTimer.Start();
            Say($"Appuyez de nouveau sur Suppr pour supprimer « {task.Title} ».");
            return;
        }
        deleteKeyArmedFor = null;
        deleteKeyTimer.Stop();
        await DeleteAsync(task);
    }

    internal async Task UndoAsync()
    {
        if (history.Pop() is not { } entry)
        {
            Say("Rien à annuler.");
            return;
        }
        var result = await RunAsync(() => service.UndoAsync(entry.Undo));
        Say(result.Succeeded ? $"Annulé : {entry.Label}." : result.Problem ?? $"« {entry.Label} » n’a pas pu être annulée.");
        AfterChange(result);
    }

    private async Task RefreshAsync()
    {
        Say("Relecture du coffre…");
        try
        {
            await service.RefreshAsync();
            Say("Tâches relues depuis le coffre.");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"tasks manager: refresh failed ({error.GetType().Name})");
            Say("Le coffre n’a pas pu être relu. Réessayez dans un instant.");
        }
        Repaint();
    }

    private void OpenInObsidian(PleyTask task)
    {
        if (snapshot.Connection.VaultPath is not { Length: > 0 } vault)
        {
            Say("Aucun coffre Obsidian n’est choisi.");
            return;
        }
        ObsidianLauncher.OpenNote(vault, task.Source.RelativePath);
        Say(ObsidianLauncher.IsProtocolRegistered()
            ? $"Ouverture de « {task.Title} » dans Obsidian…"
            : $"Obsidian n’est pas installé : « {task.Title} » s’ouvre avec l’application des fichiers Markdown.");
    }

    /// <summary>Runs a service call; an exception becomes a failed result with a French message (logged without content).</summary>
    private async Task<PleyTaskResult> RunAsync(Func<Task<PleyTaskResult>> call)
    {
        busy++;
        try
        {
            return await call();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"tasks manager: change failed ({error.GetType().Name})");
            return new PleyTaskResult(PleyTaskOutcome.Failed, Problem: "Le fichier n’a pas pu être écrit. Réessayez dans un instant ; rien d’autre n’a changé.");
        }
        finally
        {
            busy--;
        }
    }

    private void AfterChange(PleyTaskResult result)
    {
        snapshot = service.Snapshot;
        if (details.Visibility == Visibility.Visible && details.Current is { } shown && !details.IsDirty && snapshot.Find(shown.Id) is { } fresh)
            details.Show(fresh, snapshot);
        PaintUndo();
        Repaint();
    }

    private void PaintUndo()
    {
        undoButton.IsEnabled = history.NextLabel is not null;
        undoButton.ToolTip = history.NextLabel is { } label ? $"Annuler : {label} (Ctrl + Z)" : "Rien à annuler";
    }

    private void Say(string text) => status.Text = text;

    /// <summary>Ends with one full stop (« 11 déc. » already has one).</summary>
    private static string Sentence(string text) => text.EndsWith('.') ? text : text + ".";

    // ───────────────────────────── Keyboard, appearance ─────────────────────────────

    private async void OnKey(object sender, KeyEventArgs e)
    {
        var control = Keyboard.Modifiers == ModifierKeys.Control;
        var inText = Keyboard.FocusedElement is TextBox;
        if (control && e.Key == Key.N) { e.Handled = true; FocusQuickAdd(); }
        else if (control && e.Key == Key.F) { e.Handled = true; search.Focus(); search.SelectAll(); }
        else if (control && e.Key == Key.Z && !inText) { e.Handled = true; await UndoAsync(); }
        else if (e.Key == Key.F5) { e.Handled = true; await RefreshAsync(); }
        else if (control && e.Key is >= Key.D1 and <= Key.D5)
        {
            e.Handled = true;
            SetView(PleyTaskViews.BuiltIn[e.Key - Key.D1].Id);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (connecting) { connecting = false; Repaint(); }
            else if (details.Visibility == Visibility.Visible) await CloseDetailsAsync();
            else if (Keyboard.FocusedElement == search && search.Text.Length > 0) search.Text = "";
            else if (Keyboard.FocusedElement == quickAdd && quickAdd.Text.Length > 0) quickAdd.Text = "";
        }
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance()
    {
        if (!closed) PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || discardArmed || !details.IsDirty || details.Current is null) return;
        // Unsaved details: keep the window open, save, then close; when it can't be saved, say why, and the next close
        // leaves without saving.
        e.Cancel = true;
        if (await SaveDetailsAsync())
        {
            details.Visibility = Visibility.Collapsed;
            Close();
        }
        else
        {
            ArmDiscard("Vos changements n’ont pas été enregistrés. Fermez encore pour les abandonner.");
        }
    }
}
