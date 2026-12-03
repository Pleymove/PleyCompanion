//
//  DataLibraryWindow.cs
//  PleyCompanion (Mes données)
//
//  The « Mes données » window: what PleyCompanion keeps on this PC, category by category (size, items, a bar for its
//  share of the space), erasing a category after a confirmation in its row, how long each history is kept, a backup of
//  the chosen categories to one .pleysauvegarde file, and the restore of a backup after a preview of what it would change.
//
//  Built in code on the Pley.* resources (Theme/PleyPremium.xaml), graphite and violet like the quicklinks and drawings
//  windows, with system colours in high contrast and no motion when animations are reduced. No modal dialog: erasing
//  asks in the category's row (the quicklinks' second click, made explicit). Every DataLibrary call is blocking and runs
//  in a task; the categories marshal themselves to their stores' thread, so the interface thread is never blocked
//  waiting for one (no .Wait(), no .Result). One long operation at a time; the others' buttons wait meanwhile.
//

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.DataLibrary;
using OpenClicky.Core.Dictation;
using OpenClicky.Windows.Theme;
using CoreDataLibrary = OpenClicky.Core.DataLibrary.DataLibrary;

namespace OpenClicky.Windows.DataLibrary;

internal sealed class DataLibraryWindow : Window
{
    private static readonly System.Globalization.CultureInfo French = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
    private const string SecretsReminder = "Les clés API, jetons et mots de passe ne sont jamais sauvegardés.";
    private const string BackupFilter = "Sauvegarde PleyCompanion (*.pleysauvegarde)|*.pleysauvegarde";
    private const string WarnBrush = "Pley.Island.Warn";

    private readonly CoreDataLibrary library;
    private readonly Preferences preferences;
    private readonly IDisposable appearanceObservation;
    private readonly Style quietStyle;

    private readonly TextBlock totalText;
    private readonly Button refreshButton;
    private readonly ScrollViewer scroller;
    private readonly StackPanel categoriesPanel;
    private readonly TextBlock backupHeading;
    private readonly Border backupCard;
    private readonly WrapPanel backupChoices;
    private readonly Button backupButton;
    private readonly CheckBox includeSecrets;
    private readonly StackPanel backupResult;
    private readonly TextBlock restoreHeading;
    private readonly Border restoreCard;
    private readonly StackPanel restorePreview;
    private readonly StackPanel restoreResult;
    private readonly FrameworkElement progressRow;
    private readonly ProgressBar progress;
    private readonly TextBlock progressText;
    private readonly Button cancelButton;
    private readonly TextBlock status;

    private readonly Dictionary<string, CategoryRow> rows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CheckBox> backupChecks = new(StringComparer.Ordinal);
    private readonly List<(CategoryPreview Preview, CheckBox Check)> restoreChecks = [];
    private RadioButton? keepBoth;
    private RadioButton? replaceMine;
    private Button? restoreButton;

    private IReadOnlyList<string> builtIds = [];
    private RestorePlan? plan;
    private CancellationTokenSource? operation;
    private CancellationTokenSource? measuring;
    private int measures;
    private bool closed;

    public DataLibraryWindow(CoreDataLibrary library)
    {
        this.library = library;
        preferences = library.Preferences;

        Title = "Mes données · PleyCompanion";
        Width = 720;
        Height = 760;
        MinWidth = 560;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(DataLibraryWindow).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
        });
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 52, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"), UseAeroCaptionButtons = false,
        });
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(ForegroundProperty, "Pley.Text");
        SetResourceReference(FontFamilyProperty, "Pley.Font");
        FontSize = (double)FindResource("Pley.Type.Body");

        // The quiet buttons fade when an operation holds them (Pley.QuietButton has no disabled look of its own).
        quietStyle = new Style(typeof(Button), (Style)FindResource("Pley.QuietButton"));
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(OpacityProperty, 0.45));
        quietStyle.Triggers.Add(disabled);

        // Header: brand, title, explanation, close.
        var header = new Grid { Margin = new Thickness(22, 14, 12, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Text("pley", 14, "Pley.Accent", FontWeights.Bold));
        brand.Children.Add(Text(" / ", 14, "Pley.Border"));
        brand.Children.Add(Text("données", 14, "Pley.Text", FontWeights.SemiBold));
        titles.Children.Add(brand);
        var title = Text("Mes données", 22, "Pley.Text", FontWeights.SemiBold);
        title.Margin = new Thickness(0, 8, 0, 0);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        titles.Children.Add(title);
        var subtitle = Caption("Ce que PleyCompanion garde sur ce PC, dans %LOCALAPPDATA%\\PleyCompanion et Vidéos\\PleyCompanion. Rien n’est envoyé ailleurs.");
        subtitle.TextWrapping = TextWrapping.Wrap;
        subtitle.Margin = new Thickness(0, 4, 0, 0);
        titles.Children.Add(subtitle);
        header.Children.Add(titles);
        var close = QuietButton(Glyph("", 12), "Fermer");
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Margin = new Thickness(12, 0, 0, 0);
        close.Click += (_, _) => Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);

        // Summary: the space used, refresh, the folder.
        var total = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        total.Children.Add(Caption("Espace utilisé"));
        totalText = Text("Mesure…", 18, "Pley.Text", FontWeights.SemiBold);
        totalText.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetLiveSetting(totalText, AutomationLiveSetting.Polite);
        total.Children.Add(totalText);
        refreshButton = QuietButton(IconLabel("", "Actualiser"), "Mesurer de nouveau (F5)");
        refreshButton.Click += async (_, _) => await MeasureAsync();
        var folderButton = QuietButton(IconLabel("", "Ouvrir le dossier des données"), "Ouvrir le dossier des données dans l’Explorateur de fichiers");
        folderButton.Margin = new Thickness(8, 0, 0, 0);
        folderButton.Click += (_, _) => OpenDataFolder();
        var summary = new DockPanel { Margin = new Thickness(22, 14, 22, 6), LastChildFill = true };
        var summaryButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        summaryButtons.Children.Add(refreshButton);
        summaryButtons.Children.Add(folderButton);
        DockPanel.SetDock(summaryButtons, Dock.Right);
        summary.Children.Add(summaryButtons);
        summary.Children.Add(total);

        // The categories, filled from the library (BuildCategories).
        categoriesPanel = new StackPanel();

        // « Sauvegarder ».
        backupHeading = SectionTitle("Sauvegarder");
        var backupBody = new StackPanel();
        var backupIntro = Caption("Choisissez ce que la sauvegarde contient. Elle tient dans un seul fichier .pleysauvegarde, à garder sur une clé USB, un disque externe ou un autre PC.");
        backupIntro.TextWrapping = TextWrapping.Wrap;
        backupBody.Children.Add(backupIntro);
        backupChoices = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        AutomationProperties.SetName(backupChoices, "Catégories à sauvegarder");
        backupBody.Children.Add(backupChoices);
        includeSecrets = CheckBoxFor(Wrapped("Inclure les notes et extraits qui ressemblent à une clé ou un mot de passe"), false,
            "Inclure les notes et extraits qui ressemblent à une clé ou un mot de passe");
        includeSecrets.Margin = new Thickness(0, 10, 0, 0);
        backupBody.Children.Add(includeSecrets);
        var reminder = Caption(SecretsReminder);
        reminder.TextWrapping = TextWrapping.Wrap;
        reminder.Margin = new Thickness(27, 4, 0, 0);
        backupBody.Children.Add(reminder);
        backupButton = FilledButton("", "Créer une sauvegarde…", "Pley.Accent");
        backupButton.Margin = new Thickness(0, 14, 0, 0);
        backupButton.Click += async (_, _) => await ChooseBackupFileAsync();
        backupBody.Children.Add(backupButton);
        backupResult = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 0) };
        AutomationProperties.SetLiveSetting(backupResult, AutomationLiveSetting.Polite);
        backupBody.Children.Add(backupResult);
        backupCard = Card(backupBody, new Thickness(16, 14, 16, 16));

        // « Restaurer ».
        restoreHeading = SectionTitle("Restaurer");
        var restoreBody = new StackPanel();
        var restoreIntro = Caption("Ouvrez un fichier .pleysauvegarde : PleyCompanion le vérifie et vous montre ce qu’il changerait avant de restaurer quoi que ce soit.");
        restoreIntro.TextWrapping = TextWrapping.Wrap;
        restoreBody.Children.Add(restoreIntro);
        var openBackupButton = QuietButton(IconLabel("", "Ouvrir une sauvegarde…"), "Ouvrir une sauvegarde (.pleysauvegarde)");
        openBackupButton.HorizontalAlignment = HorizontalAlignment.Left;
        openBackupButton.Margin = new Thickness(0, 14, 0, 0);
        openBackupButton.Click += async (_, _) => await ChooseBackupToOpenAsync();
        restoreBody.Children.Add(openBackupButton);
        restorePreview = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 0) };
        restoreBody.Children.Add(restorePreview);
        restoreResult = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 0) };
        AutomationProperties.SetLiveSetting(restoreResult, AutomationLiveSetting.Polite);
        restoreBody.Children.Add(restoreResult);
        restoreCard = Card(restoreBody, new Thickness(16, 14, 16, 16));

        var page = new StackPanel { Margin = new Thickness(22, 0, 22, 22) };
        page.Children.Add(categoriesPanel);
        page.Children.Add(backupHeading);
        page.Children.Add(backupCard);
        page.Children.Add(restoreHeading);
        page.Children.Add(restoreCard);
        scroller = new ScrollViewer
        {
            Content = page,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        scroller.Resources.Add(typeof(ScrollBar), new Style(typeof(ScrollBar), (Style)FindResource("Pley.Scrollbar")));

        // Footer: the running operation (with Annuler when it can stop) and the last result.
        progress = new ProgressBar { Width = 120, Height = 4, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        progress.SetResourceReference(ForegroundProperty, "Pley.Accent");
        progress.SetResourceReference(BackgroundProperty, "Pley.Surface.Hover");
        AutomationProperties.SetName(progress, "Opération en cours");
        progressText = Text("", 13, "Pley.Text");
        progressText.TextTrimming = TextTrimming.CharacterEllipsis;
        cancelButton = QuietButton(new TextBlock { Text = "Annuler" }, "Annuler l’opération en cours");
        cancelButton.Click += (_, _) =>
        {
            if (operation is null) return;
            operation.Cancel();
            cancelButton.IsEnabled = false;
            progressText.Text = "Annulation…";
        };
        var progressDock = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        DockPanel.SetDock(cancelButton, Dock.Right);
        progressDock.Children.Add(cancelButton);
        progressDock.Children.Add(progress);
        progressDock.Children.Add(progressText);
        progressRow = progressDock;
        status = Caption("");
        status.TextWrapping = TextWrapping.Wrap;
        status.MaxHeight = 54;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var footer = new StackPanel { Margin = new Thickness(22, 10, 22, 12) };
        footer.Children.Add(progressRow);
        footer.Children.Add(status);
        var footerCard = new Border { Child = footer, BorderThickness = new Thickness(0, 1, 0, 0) };
        footerCard.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(summary, Dock.Top);
        DockPanel.SetDock(footerCard, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(summary);
        root.Children.Add(footerCard);
        root.Children.Add(scroller);
        var frame = new Border
        {
            Child = root,
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"),
            BorderThickness = (Thickness)FindResource("Pley.Border.Hairline"),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        frame.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        Content = frame;

        PreviewKeyDown += OnKey;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        Closed += (_, _) =>
        {
            closed = true;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearanceObservation.Dispose();
            measuring?.Cancel();
            operation?.Cancel();
            // A running operation may still read the plan: it is disposed when that operation ends (RunAsync).
            if (operation is null) DisposePlan();
        };

        ApplyAppearance();
        BuildCategories();
    }

    // MARK: Entry point

    /// <summary>Brings the window forward and measures every category again. <paramref name="section"/> (from the
    /// launcher): Overview shows the top of the page; Backup scrolls to « Sauvegarder » and focuses « Créer une
    /// sauvegarde… »; Restore scrolls to « Restaurer » and opens the file picker once the window is drawn.</summary>
    public void Present(DataLibrarySection section = DataLibrarySection.Overview)
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        _ = MeasureAsync();
        // After the layout (the rows were just measured or built), so the scroll lands where the section really is.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (closed) return;
            switch (section)
            {
                case DataLibrarySection.Backup:
                    ScrollToBackup();
                    if (operation is null) backupButton.Focus();
                    break;
                case DataLibrarySection.Restore:
                    ScrollToRestore();
                    // The picker waits until the window is drawn and idle, and is not offered during an operation.
                    // ChooseBackupToOpenAsync never throws: the task needs no observer.
                    Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                    {
                        if (!closed && operation is null && IsVisible) _ = ChooseBackupToOpenAsync();
                    }));
                    break;
                default:
                    scroller.ScrollToTop();
                    break;
            }
        }));
    }

    // For the probe (DataLibraryProbe).
    internal bool IsMeasuring => measuring is not null;
    internal bool IsBusy => operation is not null;
    internal string TotalText => totalText.Text;
    internal string StatusText => status.Text;
    internal int RestorePreviewCount => restoreChecks.Count;
    internal FrameworkElement Frame => (FrameworkElement)Content;
    internal void ScrollToBackup() => ScrollTo(backupHeading);
    internal void ScrollToRestore() => ScrollTo(restoreHeading);

    // MARK: Categories

    /// <summary>A category's row and what the measure and the actions change in it.</summary>
    private sealed class CategoryRow(IDataCategory category, TextBlock size, TextBlock count, TextBlock problem, ColumnDefinition fill, ColumnDefinition rest)
    {
        public IDataCategory Category { get; } = category;
        public TextBlock Size { get; } = size;
        public TextBlock Count { get; } = count;
        public TextBlock Problem { get; } = problem;
        public ColumnDefinition Fill { get; } = fill;
        public ColumnDefinition Rest { get; } = rest;
        public Button? Retention { get; set; }
        public Button? Clear { get; set; }
        public Border? Confirm { get; set; }
        public Button? ConfirmCancel { get; set; }
    }

    /// <summary>One section per kind, one row per category, and the backup's choices; built again only when the
    /// registered categories change.</summary>
    private void BuildCategories()
    {
        var categories = library.Categories;
        var ids = categories.Select(category => category.Id).ToList();
        if (ids.SequenceEqual(builtIds)) return;
        builtIds = ids;

        rows.Clear();
        categoriesPanel.Children.Clear();
        foreach (var group in categories.GroupBy(category => category.Kind).OrderBy(group => group.Key))
        {
            categoriesPanel.Children.Add(SectionTitle(KindTitle(group.Key)));
            var list = new StackPanel();
            var first = true;
            foreach (var category in group)
            {
                list.Children.Add(Row(category, first));
                first = false;
            }
            categoriesPanel.Children.Add(Card(list, new Thickness(16, 2, 16, 2)));
        }
        if (categories.Count == 0)
        {
            var none = Caption("Aucune donnée n’est déclarée pour l’instant.");
            none.Margin = new Thickness(2, 18, 0, 0);
            categoriesPanel.Children.Add(none);
        }

        var wasChecked = backupChecks.ToDictionary(pair => pair.Key, pair => pair.Value.IsChecked == true, StringComparer.Ordinal);
        backupChecks.Clear();
        backupChoices.Children.Clear();
        foreach (var category in categories.Where(category => category.CanBackUp))
        {
            var check = CheckBoxFor(category.Title, wasChecked.GetValueOrDefault(category.Id, true), $"Sauvegarder « {category.Title} »");
            check.MinWidth = 190;
            check.Margin = new Thickness(0, 0, 18, 8);
            backupChecks[category.Id] = check;
            backupChoices.Children.Add(check);
        }
        if (backupChecks.Count == 0) backupChoices.Children.Add(Caption("Aucune catégorie ne peut être sauvegardée."));
    }

    private FrameworkElement Row(IDataCategory category, bool first)
    {
        var grid = new Grid { Margin = new Thickness(0, 12, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < 4; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var icon = Glyph(category.Glyph, 18);
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(0, 1, 0, 0);
        grid.Children.Add(icon);

        var texts = new StackPanel();
        var name = Text(category.Title, 14, "Pley.Text", FontWeights.SemiBold);
        name.TextWrapping = TextWrapping.Wrap;
        name.HorizontalAlignment = HorizontalAlignment.Left;
        texts.Children.Add(name);
        var description = Caption(category.Description);
        description.TextWrapping = TextWrapping.Wrap;
        description.Margin = new Thickness(0, 2, 0, 0);
        texts.Children.Add(description);
        var problem = Caption("");
        problem.TextWrapping = TextWrapping.Wrap;
        problem.Margin = new Thickness(0, 4, 0, 0);
        problem.Visibility = Visibility.Collapsed;
        problem.SetResourceReference(TextBlock.ForegroundProperty, WarnBrush);
        texts.Children.Add(problem);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        var numbers = new StackPanel { Margin = new Thickness(16, 0, 0, 0), MinWidth = 70 };
        var size = Text("Mesure…", 14, "Pley.Text", FontWeights.SemiBold);
        size.HorizontalAlignment = HorizontalAlignment.Right;
        numbers.Children.Add(size);
        var count = Caption("");
        count.HorizontalAlignment = HorizontalAlignment.Right;
        count.Visibility = Visibility.Collapsed;
        numbers.Children.Add(count);
        Grid.SetColumn(numbers, 2);
        grid.Children.Add(numbers);

        // Its share of the space used: a thin track, filled in violet.
        var track = new Grid { Height = 4, Margin = new Thickness(0, 10, 0, 0) };
        var trackFill = new Border { CornerRadius = new CornerRadius(2) };
        trackFill.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Hover");
        track.Children.Add(trackFill);
        var fill = new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) };
        var rest = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        var bar = new Grid();
        bar.ColumnDefinitions.Add(fill);
        bar.ColumnDefinitions.Add(rest);
        var share = new Border { CornerRadius = new CornerRadius(2) };
        share.SetResourceReference(Border.BackgroundProperty, "Pley.Accent");
        bar.Children.Add(share);
        track.Children.Add(bar);
        Grid.SetRow(track, 1);
        Grid.SetColumn(track, 1);
        Grid.SetColumnSpan(track, 2);
        grid.Children.Add(track);

        var row = new CategoryRow(category, size, count, problem, fill, rest);
        rows[category.Id] = row;

        // Its actions: how long a history is kept, erasing.
        var actions = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 10, 0, 0) };
        if (category is IRetainedDataCategory retained)
        {
            var keepLabel = Caption("Conserver :");
            keepLabel.Margin = new Thickness(0, 0, 8, 0);
            keepLabel.VerticalAlignment = VerticalAlignment.Center;
            var retention = QuietButton(new TextBlock(), "");
            retention.Click += (_, _) => ShowRetentionMenu(row, retained);
            row.Retention = retention;
            AutomationProperties.SetLabeledBy(retention, keepLabel);
            UpdateRetention(row, retained);
            actions.Children.Add(keepLabel);
            actions.Children.Add(retention);
        }
        if (category.CanClear)
        {
            var clear = QuietButton(IconLabel("", "Effacer…"), $"Effacer « {category.Title} »…");
            clear.SetResourceReference(ForegroundProperty, WarnBrush);
            clear.Click += (_, _) => ShowConfirm(row);
            DockPanel.SetDock(clear, Dock.Right);
            actions.Children.Add(clear);
            row.Clear = clear;
            row.Confirm = ConfirmPanel(row);
            Grid.SetRow(row.Confirm, 3);
            Grid.SetColumn(row.Confirm, 1);
            Grid.SetColumnSpan(row.Confirm, 2);
            grid.Children.Add(row.Confirm);
        }
        if (actions.Children.Count > 0)
        {
            Grid.SetRow(actions, 2);
            Grid.SetColumn(actions, 1);
            Grid.SetColumnSpan(actions, 2);
            grid.Children.Add(actions);
        }

        var container = new Border { Child = grid, BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0) };
        container.SetResourceReference(Border.BorderBrushProperty, "Pley.Divider");
        return container;
    }

    private static string KindTitle(DataCategoryKind kind) => kind switch
    {
        DataCategoryKind.Content => "Contenus",
        DataCategoryKind.Settings => "Réglages",
        DataCategoryKind.History => "Historiques",
        DataCategoryKind.Cache => "Caches et sauvegardes automatiques",
        DataCategoryKind.Models => "Modèles vocaux",
        _ => "Autres données",
    };

    // MARK: Measuring

    /// <summary>Measures every category in a task; a newer measure (or closing) makes an older one's result ignored.</summary>
    private async Task MeasureAsync()
    {
        if (closed || operation is not null) return;
        BuildCategories();
        measuring?.Cancel();
        var cancellation = new CancellationTokenSource();
        measuring = cancellation;
        var measure = ++measures;
        totalText.Text = "Mesure…";
        foreach (var row in rows.Values) row.Size.Text = "Mesure…";
        refreshButton.IsEnabled = false;
        IReadOnlyList<(IDataCategory Category, DataUsage Usage)> results;
        try
        {
            results = await Task.Run(() => library.Measure(cancellation.Token));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"data window: measuring failed ({error.GetType().Name})");
            if (measure == measures && !closed)
            {
                totalText.Text = "Mesure impossible";
                foreach (var row in rows.Values) row.Size.Text = "—";
                status.Text = "La mesure n’a pas abouti. Réessayez avec « Actualiser ».";
            }
            return;
        }
        finally
        {
            if (ReferenceEquals(measuring, cancellation))
            {
                measuring = null;
                refreshButton.IsEnabled = operation is null;
            }
            cancellation.Dispose();
        }
        if (measure != measures || closed) return;
        ShowUsage(results);
    }

    private void ShowUsage(IReadOnlyList<(IDataCategory Category, DataUsage Usage)> results)
    {
        var total = results.Sum(result => Math.Max(0, result.Usage.Bytes));
        totalText.Text = DataLabels.Size(total);
        foreach (var (category, usage) in results)
        {
            if (!rows.TryGetValue(category.Id, out var row)) continue;
            var size = DataLabels.Size(Math.Max(0, usage.Bytes));
            row.Size.Text = size;
            row.Count.Text = usage.Items is { } items ? Items(items) : "";
            row.Count.Visibility = row.Count.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            row.Problem.Text = usage.Problem ?? "";
            row.Problem.Visibility = usage.Problem is null ? Visibility.Collapsed : Visibility.Visible;
            var fraction = total > 0 ? Math.Clamp((double)Math.Max(0, usage.Bytes) / total, 0, 1) : 0;
            if (usage.Bytes > 0) fraction = Math.Max(fraction, 0.006);
            row.Fill.Width = new GridLength(fraction, GridUnitType.Star);
            row.Rest.Width = new GridLength(1 - fraction, GridUnitType.Star);
            AutomationProperties.SetName(row.Size, row.Count.Text.Length > 0 ? $"{category.Title} : {size}, {row.Count.Text}" : $"{category.Title} : {size}");
        }
    }

    // MARK: Erasing

    private Border ConfirmPanel(CategoryRow row)
    {
        var panel = new StackPanel();
        var warning = Text(row.Category.ClearWarning, 13, "Pley.Text");
        warning.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(warning);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var confirm = FilledButton("", "Effacer", WarnBrush);
        AutomationProperties.SetName(confirm, $"Confirmer l’effacement de « {row.Category.Title} »");
        confirm.Click += async (_, _) => await ClearAsync(row);
        var cancel = QuietButton(new TextBlock { Text = "Annuler" }, "Annuler l’effacement");
        cancel.Margin = new Thickness(8, 0, 0, 0);
        cancel.Click += (_, _) => HideConfirm(row, focusClear: true);
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        row.ConfirmCancel = cancel;
        var border = new Border
        {
            Child = panel,
            Padding = new Thickness(12, 10, 12, 12),
            Margin = new Thickness(0, 10, 0, 0),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
        };
        border.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        border.SetResourceReference(Border.BorderBrushProperty, WarnBrush);
        AutomationProperties.SetName(border, "Confirmation de l’effacement");
        return border;
    }

    private void ShowConfirm(CategoryRow row)
    {
        foreach (var other in rows.Values) if (!ReferenceEquals(other, row)) HideConfirm(other, focusClear: false);
        if (row.Confirm is null) return;
        row.Confirm.Visibility = Visibility.Visible;
        status.Text = $"Confirmez l’effacement de « {row.Category.Title} », ou annulez.";
        // The safe choice has the focus: Entrée doesn't erase by accident.
        Dispatcher.InvokeAsync(() => row.ConfirmCancel?.Focus(), DispatcherPriority.Input);
    }

    private static void HideConfirm(CategoryRow row, bool focusClear)
    {
        if (row.Confirm is not { Visibility: Visibility.Visible }) return;
        row.Confirm.Visibility = Visibility.Collapsed;
        if (focusClear) row.Clear?.Focus();
    }

    private async Task ClearAsync(CategoryRow row)
    {
        HideConfirm(row, focusClear: false);
        var category = row.Category;
        var (done, result) = await RunAsync($"Effacement de « {category.Title} »…", cancellable: false, _ => library.Clear(category.Id));
        if (!done || closed) return;
        var removed = result.Removed switch
        {
            <= 0 => "rien n’était à effacer",
            1 => "1 élément effacé",
            _ => $"{Number(result.Removed)} éléments effacés",
        };
        status.Text = result.Problem is { } problem ? $"« {category.Title} » : {removed}. {problem}" : $"« {category.Title} » : {removed}.";
        row.Clear?.Focus();
        await MeasureAsync();
    }

    // MARK: Retention

    private void UpdateRetention(CategoryRow row, IRetainedDataCategory category)
    {
        if (row.Retention is not { } button) return;
        var label = DataLabels.Retention(library.RetentionDays(category));
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var chevron = Glyph("", 10);
        chevron.Margin = new Thickness(8, 1, 0, 0);
        content.Children.Add(chevron);
        button.Content = content;
        AutomationProperties.SetName(button, $"Durée de conservation de « {category.Title} » : {label}");
        button.ToolTip = "Choisir combien de temps garder cet historique";
    }

    private void ShowRetentionMenu(CategoryRow row, IRetainedDataCategory category)
    {
        if (row.Retention is not { } button || operation is not null) return;
        var current = library.RetentionDays(category);
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("Pley.Menu"),
            ItemContainerStyle = (Style)FindResource("Pley.MenuItem"),
            PlacementTarget = button,
            Placement = PlacementMode.Bottom,
        };
        var choices = category.RetentionChoices.Contains(current) ? category.RetentionChoices : [.. category.RetentionChoices, current];
        foreach (var days in choices)
        {
            var label = DataLabels.Retention(days);
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            var mark = Glyph("", 12);
            mark.Margin = new Thickness(0, 0, 10, 0);
            mark.Opacity = days == current ? 1 : 0;
            header.Children.Add(mark);
            header.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var item = new MenuItem { Header = header };
            AutomationProperties.SetName(item, days == current ? $"{label}, choix actuel" : label);
            var chosen = days;
            item.Click += async (_, _) => await ChangeRetentionAsync(row, category, chosen);
            menu.Items.Add(item);
        }
        // Owned by the button, so the menu finds the window's Pley.* resources (and their high contrast versions).
        button.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private async Task ChangeRetentionAsync(CategoryRow row, IRetainedDataCategory category, int days)
    {
        if (operation is not null || closed || library.RetentionDays(category) == days) return;
        // The preference is written here, on the interface thread, like every other setting: its observers expect it.
        try { library.SetRetentionDays(category, days); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"data window: a retention couldn't be saved ({error.GetType().Name})");
            status.Text = "La durée de conservation n’a pas pu être enregistrée.";
            return;
        }
        UpdateRetention(row, category);
        var label = DataLabels.Retention(library.RetentionDays(category));
        var (done, removed) = await RunAsync("Application de la durée de conservation…", cancellable: false, _ => library.PruneHistories());
        if (!done || closed) return;
        var pruned = removed switch
        {
            <= 0 => "",
            1 => " 1 élément plus ancien a été effacé.",
            _ => $" {Number(removed)} éléments plus anciens ont été effacés.",
        };
        status.Text = $"« {category.Title} » : conservation réglée sur « {label} ».{pruned}";
        await MeasureAsync();
    }

    // MARK: Backing up

    private List<string> ChosenBackupIds() =>
        backupChecks.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key).ToList();

    private async Task ChooseBackupFileAsync()
    {
        if (operation is not null) return;
        if (ChosenBackupIds().Count == 0) { status.Text = "Cochez au moins une catégorie à sauvegarder."; return; }
        string path;
        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Créer une sauvegarde",
                Filter = BackupFilter,
                DefaultExt = BackupFormat.Extension.TrimStart('.'),
                AddExtension = true,
                OverwritePrompt = true,
                FileName = BackupFormat.SuggestedFileName(DateTime.Now),
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dialog.ShowDialog(this) != true) return;
            path = dialog.FileName;
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or System.Runtime.InteropServices.COMException)
        {
            AppLog.Write($"data window: the save dialog failed ({error.GetType().Name})");
            status.Text = "La fenêtre d’enregistrement n’a pas pu s’ouvrir.";
            return;
        }
        await CreateBackupAsync(path);
    }

    /// <summary>Writes the checked categories to <paramref name="path"/> (also the probe's entry, without the dialog).</summary>
    internal async Task CreateBackupAsync(string path)
    {
        var ids = ChosenBackupIds();
        if (ids.Count == 0) { status.Text = "Cochez au moins une catégorie à sauvegarder."; return; }
        if (!path.EndsWith(BackupFormat.Extension, StringComparison.OrdinalIgnoreCase)) path += BackupFormat.Extension;
        var include = includeSecrets.IsChecked == true;
        backupResult.Children.Clear();
        backupResult.Visibility = Visibility.Collapsed;
        var (done, result) = await RunAsync("Sauvegarde en cours…", cancellable: true, token => library.Backup(path, ids, include, cancellationToken: token));
        if (!done || closed) return;
        ShowBackupResult(result);
    }

    private void ShowBackupResult(BackupResult result)
    {
        backupResult.Children.Clear();
        backupResult.Visibility = Visibility.Visible;
        if (!result.Succeeded)
        {
            backupResult.Children.Add(Warning(result.Problem ?? "La sauvegarde n’a pas abouti."));
            status.Text = result.Problem ?? "La sauvegarde n’a pas abouti.";
            return;
        }
        var title = Text("Sauvegarde créée", 14, "Pley.Text", FontWeights.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        backupResult.Children.Add(title);
        var details = Caption($"{Path.GetFileName(result.Path)} · {DataLabels.Size(result.Bytes)} · {Items(result.Items)}");
        details.TextWrapping = TextWrapping.Wrap;
        details.Margin = new Thickness(0, 2, 0, 0);
        backupResult.Children.Add(details);
        var leftOut = result.LeftOut;
        if (leftOut.Count > 0)
        {
            var heading = Text("Laissé de côté", 13, "Pley.Text", FontWeights.SemiBold);
            heading.HorizontalAlignment = HorizontalAlignment.Left;
            heading.Margin = new Thickness(0, 10, 0, 2);
            backupResult.Children.Add(heading);
            foreach (var line in leftOut.Take(50)) backupResult.Children.Add(Bullet(line));
            if (leftOut.Count > 50) backupResult.Children.Add(Bullet($"et {Number(leftOut.Count - 50)} autres"));
        }
        var reminder = Caption(SecretsReminder);
        reminder.TextWrapping = TextWrapping.Wrap;
        reminder.Margin = new Thickness(0, 10, 0, 0);
        backupResult.Children.Add(reminder);
        var reveal = QuietButton(IconLabel("", "Afficher le fichier"), "Afficher la sauvegarde dans l’Explorateur de fichiers");
        reveal.HorizontalAlignment = HorizontalAlignment.Left;
        reveal.Margin = new Thickness(0, 10, 0, 0);
        var path = result.Path;
        reveal.Click += async (_, _) => await RevealAsync(path);
        backupResult.Children.Add(reveal);
        status.Text = leftOut.Count > 0
            ? $"Sauvegarde créée : {Items(result.Items)}, {DataLabels.Size(result.Bytes)}. Certains éléments ont été laissés de côté (détail ci-dessus)."
            : $"Sauvegarde créée : {Items(result.Items)}, {DataLabels.Size(result.Bytes)}.";
    }

    // MARK: Restoring

    private async Task ChooseBackupToOpenAsync()
    {
        if (operation is not null) return;
        string path;
        try
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Ouvrir une sauvegarde",
                Filter = BackupFilter,
                CheckFileExists = true,
                Multiselect = false,
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dialog.ShowDialog(this) != true) return;
            path = dialog.FileName;
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or System.Runtime.InteropServices.COMException)
        {
            AppLog.Write($"data window: the open dialog failed ({error.GetType().Name})");
            status.Text = "La fenêtre d’ouverture n’a pas pu s’afficher.";
            return;
        }
        await OpenBackupAsync(path);
    }

    /// <summary>Opens and checks a backup, then shows its preview (also the probe's entry, without the dialog).</summary>
    internal async Task OpenBackupAsync(string path)
    {
        if (operation is not null || closed) return;
        ClosePreview();
        restoreResult.Children.Clear();
        restoreResult.Visibility = Visibility.Collapsed;
        var (done, opened) = await RunAsync("Vérification de la sauvegarde…", cancellable: true, token => library.Open(path, token));
        if (!done) return;
        var (newPlan, problem) = opened;
        if (closed) { newPlan?.Dispose(); return; }
        if (newPlan is null)
        {
            var message = problem ?? "Cette sauvegarde n’a pas pu être lue.";
            restoreResult.Children.Add(Warning(message));
            restoreResult.Visibility = Visibility.Visible;
            status.Text = $"Sauvegarde refusée : {message}";
            return;
        }
        plan = newPlan;
        ShowPreview(newPlan);
    }

    private void ShowPreview(RestorePlan opened)
    {
        restorePreview.Children.Clear();
        restoreChecks.Clear();

        var heading = Text("Contenu de la sauvegarde", 14, "Pley.Text", FontWeights.SemiBold);
        heading.HorizontalAlignment = HorizontalAlignment.Left;
        restorePreview.Children.Add(heading);
        var created = opened.CreatedAt == default ? "date inconnue" : opened.CreatedAt.ToLocalTime().ToString("d MMMM yyyy 'à' HH:mm", French);
        var version = string.IsNullOrWhiteSpace(opened.AppVersion) ? "version inconnue" : $"PleyCompanion {opened.AppVersion}";
        var origin = Caption($"Créée le {created} · {version}");
        origin.TextWrapping = TextWrapping.Wrap;
        origin.Margin = new Thickness(0, 2, 0, 10);
        restorePreview.Children.Add(origin);

        foreach (var preview in opened.Categories)
        {
            var content = new StackPanel();
            var name = Text(preview.Title, 14, "Pley.Text", FontWeights.SemiBold);
            name.HorizontalAlignment = HorizontalAlignment.Left;
            name.TextWrapping = TextWrapping.Wrap;
            content.Children.Add(name);
            var summary = Caption(preview.Summary);
            summary.TextWrapping = TextWrapping.Wrap;
            if (preview.Problem is not null) summary.SetResourceReference(TextBlock.ForegroundProperty, WarnBrush);
            content.Children.Add(summary);
            if (preview.Examples.Count > 0)
            {
                var examples = Caption("Par exemple : " + string.Join(", ", preview.Examples.Take(5).Select(example => $"« {example} »")));
                examples.FontSize = 11.5;
                examples.TextTrimming = TextTrimming.CharacterEllipsis;
                examples.Margin = new Thickness(0, 2, 0, 0);
                examples.ToolTip = string.Join("\n", preview.Examples);
                content.Children.Add(examples);
            }
            var check = CheckBoxFor(content, preview.HasChanges, $"Restaurer « {preview.Title} » : {preview.Summary}");
            check.IsEnabled = preview.Problem is null;
            check.Margin = new Thickness(0, 6, 0, 6);
            check.Checked += (_, _) => UpdateRestoreButton();
            check.Unchecked += (_, _) => UpdateRestoreButton();
            restoreChecks.Add((preview, check));
            restorePreview.Children.Add(check);
            if (preview.Rejected.Count > 0) restorePreview.Children.Add(RejectedList(preview));
        }
        if (opened.Categories.Count == 0)
        {
            var nothing = Caption("Cette sauvegarde ne contient rien que cette version de PleyCompanion sait restaurer.");
            nothing.TextWrapping = TextWrapping.Wrap;
            restorePreview.Children.Add(nothing);
        }
        if (opened.UnknownCategories.Count > 0)
        {
            var unknown = Caption($"Ignorées par cette version : {string.Join(", ", opened.UnknownCategories)}.");
            unknown.TextWrapping = TextWrapping.Wrap;
            unknown.Margin = new Thickness(0, 6, 0, 0);
            unknown.SetResourceReference(TextBlock.ForegroundProperty, WarnBrush);
            restorePreview.Children.Add(unknown);
        }

        var duplicates = Text("Si un élément existe déjà ici avec un contenu différent", 13, "Pley.Text", FontWeights.SemiBold);
        duplicates.TextWrapping = TextWrapping.Wrap;
        duplicates.HorizontalAlignment = HorizontalAlignment.Left;
        duplicates.Margin = new Thickness(0, 14, 0, 6);
        restorePreview.Children.Add(duplicates);
        var group = $"duplicates-{Guid.NewGuid():N}";
        var keepMine = RadioFor("Garder ma version", group, true);
        keepBoth = RadioFor("Garder les deux", group, false);
        replaceMine = RadioFor("Remplacer par la sauvegarde", group, false);
        var choices = new StackPanel();
        AutomationProperties.SetName(choices, "En cas de doublon");
        AutomationProperties.SetLabeledBy(choices, duplicates);
        foreach (var radio in new[] { keepMine, keepBoth, replaceMine })
        {
            radio.Margin = new Thickness(0, 0, 0, 6);
            choices.Children.Add(radio);
        }
        restorePreview.Children.Add(choices);

        var safety = Caption("Avant de restaurer, PleyCompanion fait une copie de sécurité de vos données actuelles.");
        safety.TextWrapping = TextWrapping.Wrap;
        safety.Margin = new Thickness(0, 8, 0, 0);
        restorePreview.Children.Add(safety);

        restoreButton = FilledButton("", "Restaurer la sélection", "Pley.Accent");
        restoreButton.Click += async (_, _) => await RestoreSelectionAsync();
        var closePreview = QuietButton(new TextBlock { Text = "Fermer l’aperçu" }, "Fermer l’aperçu sans rien restaurer");
        closePreview.Margin = new Thickness(8, 0, 0, 0);
        closePreview.Click += (_, _) => { ClosePreview(); status.Text = "Aperçu fermé : rien n’a été restauré."; };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(restoreButton);
        buttons.Children.Add(closePreview);
        restorePreview.Children.Add(buttons);

        restorePreview.Visibility = Visibility.Visible;
        UpdateRestoreButton();
        status.Text = restoreChecks.Any(entry => entry.Preview.HasChanges)
            ? "Sauvegarde vérifiée. Choisissez ce que vous voulez restaurer."
            : "Sauvegarde vérifiée : elle n’apporterait rien de nouveau sur ce PC.";
    }

    private FrameworkElement RejectedList(CategoryPreview preview)
    {
        var panel = new StackPanel { Margin = new Thickness(27, 0, 0, 6) };
        var count = preview.Rejected.Count;
        var list = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var reason in preview.Rejected.Take(100)) list.Children.Add(Bullet(reason));
        if (count > 100) list.Children.Add(Bullet($"et {Number(count - 100)} autres"));
        var shown = count == 1 ? "Voir l’élément refusé" : $"Voir les {Number(count)} éléments refusés";
        var label = new TextBlock { Text = shown };
        var toggle = QuietButton(label, shown);
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        toggle.Padding = new Thickness(8, 3, 8, 3);
        toggle.Click += (_, _) =>
        {
            var open = list.Visibility != Visibility.Visible;
            list.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            label.Text = open ? "Masquer les refus" : shown;
            AutomationProperties.SetName(toggle, label.Text);
            AutomationProperties.SetItemStatus(toggle, open ? "déplié" : "replié");
        };
        AutomationProperties.SetItemStatus(toggle, "replié");
        panel.Children.Add(toggle);
        panel.Children.Add(list);
        return panel;
    }

    private void UpdateRestoreButton()
    {
        if (restoreButton is null) return;
        restoreButton.IsEnabled = restoreChecks.Any(entry => entry.Preview.Problem is null && entry.Check.IsChecked == true);
    }

    /// <summary>Restores the checked categories of the open backup (also the probe's entry).</summary>
    internal async Task RestoreSelectionAsync()
    {
        if (plan is not { } current || operation is not null || closed) return;
        var ids = restoreChecks.Where(entry => entry.Preview.Problem is null && entry.Check.IsChecked == true)
            .Select(entry => entry.Preview.CategoryId).ToList();
        if (ids.Count == 0) { status.Text = "Cochez au moins une catégorie à restaurer."; return; }
        var policy = replaceMine?.IsChecked == true ? DuplicatePolicy.ReplaceMine
            : keepBoth?.IsChecked == true ? DuplicatePolicy.KeepBoth
            : DuplicatePolicy.KeepMine;
        var (done, result) = await RunAsync("Copie de sécurité, puis restauration…", cancellable: true, token => library.Restore(current, ids, policy, token));
        if (!done || closed) return;
        // What the preview said is no longer true: it closes and the result takes its place.
        ClosePreview();
        ShowRestoreResult(result);
        await MeasureAsync();
    }

    private void ShowRestoreResult(RestoreResult result)
    {
        restoreResult.Children.Clear();
        restoreResult.Visibility = Visibility.Visible;
        if (result.Categories.Count > 0)
        {
            var title = Text(result.Succeeded ? "Restauration terminée" : "Restauration interrompue", 14, "Pley.Text", FontWeights.SemiBold);
            title.HorizontalAlignment = HorizontalAlignment.Left;
            title.Margin = new Thickness(0, 0, 0, 4);
            restoreResult.Children.Add(title);
            foreach (var category in result.Categories)
            {
                var line = Text($"{category.Title} : {category.Summary}", 13, "Pley.Text");
                line.TextWrapping = TextWrapping.Wrap;
                line.HorizontalAlignment = HorizontalAlignment.Left;
                line.Margin = new Thickness(0, 4, 0, 0);
                restoreResult.Children.Add(line);
                foreach (var problem in category.Problems.Take(50))
                {
                    var bullet = Bullet(problem);
                    bullet.SetResourceReference(TextBlock.ForegroundProperty, WarnBrush);
                    restoreResult.Children.Add(bullet);
                }
            }
        }
        if (result.Problem is { } failure) restoreResult.Children.Add(Warning(failure));
        if (result.SafetyBackupPath is { } safetyPath)
        {
            var note = Caption($"Vos données d’avant la restauration sont gardées dans une copie de sécurité : {Path.GetFileName(safetyPath)}.");
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 10, 0, 0);
            restoreResult.Children.Add(note);
            var reveal = QuietButton(IconLabel("", "Afficher la copie de sécurité"), "Afficher la copie de sécurité dans l’Explorateur de fichiers");
            reveal.HorizontalAlignment = HorizontalAlignment.Left;
            reveal.Margin = new Thickness(0, 8, 0, 0);
            reveal.Click += async (_, _) => await RevealAsync(safetyPath);
            restoreResult.Children.Add(reveal);
        }
        status.Text = result.Problem ?? "Restauration terminée. La copie de sécurité de vos données d’avant est gardée.";
    }

    private void ClosePreview()
    {
        restorePreview.Children.Clear();
        restorePreview.Visibility = Visibility.Collapsed;
        restoreChecks.Clear();
        restoreButton = null;
        keepBoth = null;
        replaceMine = null;
        DisposePlan();
    }

    private void DisposePlan()
    {
        var opened = plan;
        plan = null;
        opened?.Dispose();
    }

    // MARK: Operations

    /// <summary>Runs one blocking DataLibrary call in a task while the action buttons wait, then gives its result back on
    /// the interface thread. Completed is false when it was cancelled or failed (the status says so); nothing is thrown.</summary>
    private async Task<(bool Completed, T Result)> RunAsync<T>(string progressMessage, bool cancellable, Func<CancellationToken, T> work)
    {
        if (operation is not null || closed) return (false, default!);
        var cancellation = new CancellationTokenSource();
        operation = cancellation;
        var focused = Keyboard.FocusedElement as UIElement;
        SetBusy(true, progressMessage, cancellable);
        try
        {
            var result = await Task.Run(() => work(cancellation.Token));
            return (true, result);
        }
        catch (OperationCanceledException)
        {
            if (!closed) status.Text = "Opération annulée.";
            return (false, default!);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"data window: an operation failed ({error.GetType().Name})");
            if (!closed) status.Text = "L’opération n’a pas abouti à cause d’une erreur inattendue. Réessayez ; si le problème continue, fermez puis rouvrez cette fenêtre.";
            return (false, default!);
        }
        finally
        {
            operation = null;
            cancellation.Dispose();
            if (closed) DisposePlan();
            else
            {
                SetBusy(false, "", false);
                if (focused is { IsEnabled: true, IsVisible: true }) focused.Focus();
            }
        }
    }

    private void SetBusy(bool busy, string message, bool cancellable)
    {
        foreach (var scope in new FrameworkElement[] { categoriesPanel, backupCard, restoreCard }) scope.IsEnabled = !busy;
        refreshButton.IsEnabled = !busy && measuring is null;
        progressRow.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        progressText.Text = message;
        cancelButton.Visibility = busy && cancellable ? Visibility.Visible : Visibility.Collapsed;
        cancelButton.IsEnabled = true;
        UpdateProgressMotion();
        if (busy && cancellable) cancelButton.Focus();
    }

    /// <summary>The bar moves only while busy and when animations are allowed; otherwise the text alone says it.</summary>
    private void UpdateProgressMotion()
    {
        var moving = operation is not null && PleyAppearance.GetMotionEnabled(this);
        progress.IsIndeterminate = moving;
        progress.Visibility = moving ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RevealAsync(string path)
    {
        bool shown;
        // Explorer can take a moment (ExplorerReveal waits up to 5 s for the shell): off the interface thread.
        try { shown = await Task.Run(() => Platform.ExplorerReveal.Select(path)); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"data window: a file couldn't be shown ({error.GetType().Name})");
            shown = false;
        }
        if (!shown && !closed) status.Text = "Le fichier est introuvable ou l’Explorateur de fichiers n’a pas pu s’ouvrir.";
    }

    private void OpenDataFolder()
    {
        var folder = OpenClickyPaths.AppDataDirectory;
        try
        {
            Directory.CreateDirectory(folder);
            // explorer.exe with the folder as a separate argument: no shell, nothing interpreted.
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            start.ArgumentList.Add(folder);
            Process.Start(start)?.Dispose();
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"data window: the data folder couldn't be opened ({error.GetType().Name})");
            status.Text = "Le dossier des données n’a pas pu s’ouvrir.";
        }
    }

    private void ScrollTo(FrameworkElement element)
    {
        UpdateLayout();
        if (scroller.Content is not UIElement content) return;
        var top = element.TranslatePoint(new Point(0, 0), content).Y;
        scroller.ScrollToVerticalOffset(Math.Max(0, top - 8));
    }

    // MARK: Keys and appearance

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            var confirming = rows.Values.FirstOrDefault(row => row.Confirm is { Visibility: Visibility.Visible });
            if (confirming is not null)
            {
                HideConfirm(confirming, focusClear: true);
                status.Text = "Effacement annulé.";
            }
            else if (operation is not null)
            {
                // A long operation is stopped by Annuler, never by closing the window by accident.
                status.Text = "Une opération est en cours : utilisez « Annuler » pour l’arrêter.";
            }
            else Close();
            e.Handled = true;
        }
        else if (e.Key == Key.F5 && operation is null)
        {
            _ = MeasureAsync();
            e.Handled = true;
        }
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance()
    {
        if (closed) return;
        PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));
        // The warning colour isn't among PleyAppearance's keys: the system text colour in high contrast.
        if (SystemParameters.HighContrast) Resources[WarnBrush] = SystemColors.WindowTextBrush;
        else Resources.Remove(WarnBrush);
        UpdateProgressMotion();
    }

    // MARK: Labels

    private static string Number(int value) => value.ToString("N0", French);

    private static string Items(int count) => count switch
    {
        <= 0 => "Aucun élément",
        1 => "1 élément",
        _ => $"{Number(count)} éléments",
    };

    // MARK: Building blocks (as in the quicklinks and drawings windows)

    private static TextBlock Text(string text, double size, string brush, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private TextBlock Caption(string text) => new() { Text = text, Style = (Style)FindResource("Pley.Caption") };

    private static TextBlock Wrapped(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private TextBlock Bullet(string text)
    {
        var block = Caption("•  " + text);
        block.TextWrapping = TextWrapping.Wrap;
        block.Margin = new Thickness(4, 3, 0, 0);
        return block;
    }

    private TextBlock Warning(string text)
    {
        var block = Text(text, 13, WarnBrush);
        block.TextWrapping = TextWrapping.Wrap;
        block.HorizontalAlignment = HorizontalAlignment.Left;
        block.Margin = new Thickness(0, 6, 0, 0);
        return block;
    }

    private static TextBlock SectionTitle(string text)
    {
        var block = Text(text, 13, "Pley.Text.Secondary", FontWeights.SemiBold);
        block.HorizontalAlignment = HorizontalAlignment.Left;
        block.Margin = new Thickness(2, 20, 0, 8);
        AutomationProperties.SetHeadingLevel(block, AutomationHeadingLevel.Level2);
        return block;
    }

    private Border Card(UIElement child, Thickness padding)
    {
        var card = new Border
        {
            Child = child,
            Padding = padding,
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Control"),
            BorderThickness = (Thickness)FindResource("Pley.Border.Hairline"),
        };
        card.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        card.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        return card;
    }

    private TextBlock Glyph(string glyph, double size)
    {
        var block = new TextBlock { Text = glyph, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        return block;
    }

    private StackPanel IconLabel(string glyph, string text)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Glyph(glyph, 13);
        icon.Margin = new Thickness(0, 0, 7, 0);
        content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return content;
    }

    private Button QuietButton(object content, string automationName)
    {
        var button = new Button { Content = content, Style = quietStyle };
        if (automationName.Length > 0)
        {
            AutomationProperties.SetName(button, automationName);
            button.ToolTip = automationName;
        }
        return button;
    }

    /// <summary>A filled button (the accent for the main action, the warning colour to confirm an erase).</summary>
    private Button FilledButton(string glyph, string label, string backgroundKey)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Glyph(glyph, 13);
        icon.Margin = new Thickness(0, 0, 8, 0);
        content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var template = new ControlTemplate(typeof(Button));
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        chrome.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        chrome.AppendChild(presenter);
        template.VisualTree = chrome;
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88, "Chrome"));
        template.Triggers.Add(hover);
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "Chrome"));
        template.Triggers.Add(disabled);
        var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Focus"), "Chrome"));
        focused.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "Chrome"));
        template.Triggers.Add(focused);
        var button = new Button
        {
            Content = content, Template = template, Cursor = Cursors.Hand, Padding = new Thickness(14, 8, 16, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        button.SetResourceReference(BackgroundProperty, backgroundKey);
        button.SetResourceReference(BorderBrushProperty, backgroundKey);
        button.SetResourceReference(ForegroundProperty, "Pley.Surface");
        AutomationProperties.SetName(button, label);
        return button;
    }

    /// <summary>A Pley check box: a rounded square, violet with a check mark when ticked, ringed on focus; the content
    /// wraps beside it.</summary>
    private CheckBox CheckBoxFor(object content, bool isChecked, string automationName)
    {
        var check = new CheckBox
        {
            Template = ToggleTemplate(typeof(CheckBox), round: false),
            Content = content,
            IsChecked = isChecked,
            Cursor = Cursors.Hand,
            FocusVisualStyle = null,
        };
        check.SetResourceReference(ForegroundProperty, "Pley.Text");
        AutomationProperties.SetName(check, automationName);
        return check;
    }

    private RadioButton RadioFor(string label, string group, bool isChecked)
    {
        var radio = new RadioButton
        {
            Template = ToggleTemplate(typeof(RadioButton), round: true),
            Content = label,
            GroupName = group,
            IsChecked = isChecked,
            Cursor = Cursors.Hand,
            FocusVisualStyle = null,
        };
        radio.SetResourceReference(ForegroundProperty, "Pley.Text");
        AutomationProperties.SetName(radio, label);
        return radio;
    }

    private static ControlTemplate ToggleTemplate(Type type, bool round)
    {
        var template = new ControlTemplate(type);
        var root = new FrameworkElementFactory(typeof(DockPanel), "Root");
        root.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
        var box = new FrameworkElementFactory(typeof(Border), "Box");
        box.SetValue(DockPanel.DockProperty, Dock.Left);
        box.SetValue(WidthProperty, 18.0);
        box.SetValue(HeightProperty, 18.0);
        box.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);
        box.SetValue(MarginProperty, new Thickness(0, 1, 0, 0));
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(round ? 9 : 4));
        box.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        box.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        box.SetResourceReference(Border.BorderBrushProperty, "Pley.Border.Selected");
        FrameworkElementFactory mark;
        if (round)
        {
            mark = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse), "Mark");
            mark.SetValue(WidthProperty, 8.0);
            mark.SetValue(HeightProperty, 8.0);
            mark.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Pley.Accent");
        }
        else
        {
            mark = new FrameworkElementFactory(typeof(TextBlock), "Mark");
            mark.SetValue(TextBlock.TextProperty, "");
            mark.SetValue(TextBlock.FontSizeProperty, 12.0);
            mark.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
            mark.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Surface");
        }
        mark.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        mark.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        mark.SetValue(VisibilityProperty, Visibility.Hidden);
        box.AppendChild(mark);
        root.AppendChild(box);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(MarginProperty, new Thickness(9, 0, 0, 0));
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        root.AppendChild(presenter);
        template.VisualTree = root;

        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Accent"), "Box"));
        template.Triggers.Add(hover);
        var ticked = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        ticked.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible, "Mark"));
        ticked.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Accent"), "Box"));
        if (!round) ticked.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Pley.Accent"), "Box"));
        template.Triggers.Add(ticked);
        var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Focus"), "Box"));
        focused.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2.5), "Box"));
        template.Triggers.Add(focused);
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "Root"));
        template.Triggers.Add(disabled);
        return template;
    }
}
