// The library of saved drawings (« Dessins »): a card per drawing (its thumbnail, title, date and what it was saved as),
// and what can be done with the selected one: put it back on the screen (drawn again with its voice, then a follow-up
// question adds to it), play its animation or video, export it again, rename it, show it in its folder or send it to the
// recycle bin. « Ouvrir un fichier » opens a .pleydessin from anywhere, read as untrusted data.
//
// Built in code on the Pley.* resources (Theme/PleyPremium.xaml), graphite and violet like the launcher. The folder is
// listed and the thumbnails are decoded off the UI thread; nothing here runs a drawing's program.

using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Plugins.DrawStage;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Plugins.DrawStage;

internal sealed class DrawingLibraryWindow : Window
{
    private const double CardWidth = 232, ThumbnailHeight = 140;
    private static readonly System.Globalization.CultureInfo French = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    private readonly IDrawingLibraryHost module;
    private readonly DrawingLibraryIndex index;
    private readonly Preferences preferences;
    private readonly TextBox filter;
    private readonly ListBox list;
    private readonly TextBlock empty;
    private readonly TextBlock status;
    private readonly Button openButton;
    private readonly Button playButton;
    private readonly Button exportButton;
    private readonly Button renameButton;
    private readonly Button revealButton;
    private readonly Button deleteButton;
    private readonly StackPanel actions;
    private readonly DockPanel renameRow;
    private readonly TextBox renameBox;
    private readonly DispatcherTimer deleteConfirmation;
    private readonly IDisposable appearanceObservation;

    private IReadOnlyList<DrawingLibraryEntry> entries = [];
    private string? selectAfterLoad;
    private bool renameAfterLoad;
    private bool confirmingDelete;
    private int loads;

    public DrawingLibraryWindow(IDrawingLibraryHost module, DrawingLibraryIndex index, Preferences preferences)
    {
        this.module = module;
        this.index = index;
        this.preferences = preferences;

        Title = "Dessins · PleyCompanion";
        Width = 900;
        Height = 620;
        MinWidth = 600;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(DrawingLibraryWindow).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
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

        // Header: title, explanation, close.
        var header = new Grid { Margin = new Thickness(22, 14, 12, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Text("pley", 14, "Pley.Accent", FontWeights.Bold));
        brand.Children.Add(Text(" / ", 14, "Pley.Border"));
        brand.Children.Add(Text("dessins", 14, "Pley.Text", FontWeights.SemiBold));
        titles.Children.Add(brand);
        titles.Children.Add(Caption("Vos dessins enregistrés dans Vidéos\\PleyCompanion. Ouvrez-en un à l’écran pour le revoir et lui poser d’autres questions."));
        header.Children.Add(titles);
        var close = QuietButton(Glyph("", 12), "Fermer");
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Click += (_, _) => Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);

        // Toolbar: search, open a file, the folder.
        filter = Input("Rechercher un dessin");
        var filterHint = Hint("Rechercher un dessin…", filter);
        filter.TextChanged += (_, _) => Fill();
        var filterBox = new Grid { MinWidth = 240 };
        filterBox.Children.Add(filter);
        filterBox.Children.Add(filterHint);
        var importButton = QuietButton(Label("", "Ouvrir un fichier…"), "Ouvrir un fichier de dessin (.pleydessin)");
        importButton.Margin = new Thickness(8, 0, 0, 0);
        importButton.Click += (_, _) => Import();
        var folderButton = QuietButton(Label("", "Dossier"), "Ouvrir le dossier des dessins");
        folderButton.Margin = new Thickness(8, 0, 0, 0);
        folderButton.Click += (_, _) => OpenFolder();
        var toolbar = new DockPanel { Margin = new Thickness(22, 14, 22, 0), LastChildFill = true };
        DockPanel.SetDock(folderButton, Dock.Right);
        DockPanel.SetDock(importButton, Dock.Right);
        toolbar.Children.Add(folderButton);
        toolbar.Children.Add(importButton);
        toolbar.Children.Add(filterBox);

        // The cards.
        var panel = new FrameworkElementFactory(typeof(WrapPanel));
        list = new ListBox
        {
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            ItemContainerStyle = CardStyle(),
            ItemsPanel = new ItemsPanelTemplate(panel),
            Margin = new Thickness(16, 12, 16, 0),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list, "Dessins enregistrés");
        list.SelectionChanged += (_, _) => { confirmingDelete = false; HideRename(); PaintActions(); };
        list.MouseDoubleClick += (_, e) => { if (Selected is not null && e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(list, source) is not null) OpenOnScreen(); };
        empty = Caption("");
        empty.Margin = new Thickness(24, 24, 24, 0);
        empty.TextWrapping = TextWrapping.Wrap;

        // The selected drawing's actions.
        openButton = AccentButton("", "Ouvrir à l’écran");
        openButton.ToolTip = "Revoir le dessin avec sa voix, puis lui poser d’autres questions (Entrée)";
        openButton.Click += (_, _) => OpenOnScreen();
        playButton = QuietButton(Label("", "Lire"), "Lire l’animation ou la vidéo");
        playButton.Click += (_, _) => Play();
        exportButton = QuietButton(Label("", "Exporter"), "Exporter de nouveau en vidéo, en animation ou en image");
        exportButton.Click += (_, _) => ShowExportMenu();
        renameButton = QuietButton(Label("", "Renommer"), "Renommer le dessin (F2)");
        renameButton.Click += (_, _) => ShowRename();
        revealButton = QuietButton(Label("", "Afficher"), "Afficher le dessin dans son dossier");
        revealButton.Click += (_, _) => { if (Selected is { } entry) module.Reveal(DrawingsLauncherProvider.Main(entry)); };
        deleteButton = QuietButton(Label("", "Supprimer"), "Mettre le dessin à la corbeille (Suppr)");
        deleteButton.Click += (_, _) => AskDelete();
        actions = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { openButton, playButton, exportButton, renameButton, revealButton })
        {
            button.Margin = new Thickness(0, 0, 8, 0);
            actions.Children.Add(button);
        }
        var actionBar = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(deleteButton, Dock.Right);
        actionBar.Children.Add(deleteButton);
        actionBar.Children.Add(actions);

        renameBox = Input("Nouveau nom du dessin");
        renameBox.MaxLength = 120;
        renameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Rename(); e.Handled = true; }
            else if (e.Key == Key.Escape) { HideRename(); e.Handled = true; }
        };
        var renameSave = AccentButton("", "Renommer");
        renameSave.Margin = new Thickness(8, 0, 0, 0);
        renameSave.Click += (_, _) => Rename();
        var renameCancel = QuietButton(new TextBlock { Text = "Annuler" }, "Annuler le changement de nom");
        renameCancel.Margin = new Thickness(8, 0, 0, 0);
        renameCancel.Click += (_, _) => HideRename();
        renameRow = new DockPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(renameCancel, Dock.Right);
        DockPanel.SetDock(renameSave, Dock.Right);
        renameRow.Children.Add(renameCancel);
        renameRow.Children.Add(renameSave);
        renameRow.Children.Add(renameBox);

        status = Caption("");
        status.Margin = new Thickness(0, 10, 0, 0);
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        var footer = new StackPanel { Margin = new Thickness(22, 12, 22, 14) };
        footer.Children.Add(actionBar);
        footer.Children.Add(renameRow);
        footer.Children.Add(status);
        var footerCard = new Border { Child = footer, BorderThickness = new Thickness(0, 1, 0, 0) };
        footerCard.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");

        var body = new Grid();
        body.Children.Add(list);
        body.Children.Add(empty);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(footerCard, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(toolbar);
        root.Children.Add(footerCard);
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

        deleteConfirmation = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        deleteConfirmation.Tick += (_, _) => { deleteConfirmation.Stop(); confirmingDelete = false; PaintActions(); };

        PreviewKeyDown += OnKey;
        index.Changed += OnLibraryChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        Closed += (_, _) =>
        {
            index.Changed -= OnLibraryChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearanceObservation.Dispose();
            deleteConfirmation.Stop();
        };
        ApplyAppearance();
        PaintActions();
    }

    // MARK: Entry points (DrawingLibraryModule)

    /// <summary>Brings the window forward and lists the folder again; <paramref name="name"/>'s drawing is selected (and
    /// being renamed, with <paramref name="rename"/>) once it is listed.</summary>
    internal void Present(string? name, bool rename)
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        selectAfterLoad = name;
        renameAfterLoad = rename;
        Load();
        Dispatcher.InvokeAsync(() => filter.Focus(), DispatcherPriority.Input);
    }

    internal int ListedCount => list.Items.Count;

    internal string StatusText => status.Text;

    /// <summary>The window's content (the smoke draws it at each display scale).</summary>
    internal FrameworkElement Frame => (FrameworkElement)Content;

    // MARK: Listing

    private DrawingLibraryEntry? Selected => (list.SelectedItem as ListBoxItem)?.Tag as DrawingLibraryEntry;

    private void OnLibraryChanged() => Dispatcher.InvokeAsync(Load);

    /// <summary>Lists the folder and decodes the thumbnails off the UI thread, then shows the cards.</summary>
    private async void Load()
    {
        var load = ++loads;
        if (entries.Count == 0) empty.Text = "Chargement…";
        List<(DrawingLibraryEntry Entry, ImageSource? Thumbnail)> loaded;
        try
        {
            loaded = await Task.Run(() => DrawingLibrary.List(DrawingRecorder.Folder)
                .Select(entry => (entry, Decode(entry.Thumbnail))).ToList());
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"draw: the library couldn't be listed ({error.GetType().Name})");
            loaded = [];
        }
        if (load != loads) return;
        thumbnails.Clear();
        foreach (var (entry, thumbnail) in loaded) thumbnails[entry.Name] = thumbnail;
        entries = [.. loaded.Select(each => each.Entry)];
        var keep = selectAfterLoad ?? Selected?.Name;
        selectAfterLoad = null;
        Fill(keep);
        if (renameAfterLoad && Selected is not null) ShowRename();
        renameAfterLoad = false;
    }

    private readonly Dictionary<string, ImageSource?> thumbnails = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A thumbnail (a data URL from the project, or the picture's file), decoded small and frozen for the UI thread.</summary>
    private static ImageSource? Decode(string? thumbnail)
    {
        if (thumbnail is null) return null;
        try
        {
            using var stream = thumbnail.StartsWith("data:", StringComparison.Ordinal)
                ? new MemoryStream(Convert.FromBase64String(thumbnail[(thumbnail.IndexOf(',') + 1)..]))
                : (Stream)new FileStream(thumbnail, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = (int)ThumbnailHeight * 2;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or NotSupportedException
            or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The cards matching the search, <paramref name="select"/>'s (or the first) selected.</summary>
    private void Fill(string? select = null)
    {
        select ??= Selected?.Name;
        var term = filter.Text.Trim();
        var shown = entries.Where(entry => term.Length == 0 || entry.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToList();
        list.Items.Clear();
        foreach (var entry in shown) list.Items.Add(Card(entry));
        list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(item => item.Tag is DrawingLibraryEntry entry
            && string.Equals(entry.Name, select, StringComparison.OrdinalIgnoreCase)) ?? list.Items.OfType<ListBoxItem>().FirstOrDefault();
        if (list.SelectedItem is ListBoxItem selected) list.ScrollIntoView(selected);
        empty.Text = entries.Count == 0
            ? "Aucun dessin enregistré pour l’instant. Sur un dessin terminé, cliquez sur Image, Vidéo ou Animation : il apparaîtra ici."
            : shown.Count == 0 ? "Aucun dessin ne correspond à cette recherche." : "";
        empty.Visibility = empty.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PaintActions();
    }

    private ListBoxItem Card(DrawingLibraryEntry entry)
    {
        var picture = new Border { Height = ThumbnailHeight, CornerRadius = new CornerRadius(8), ClipToBounds = true };
        picture.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        if (thumbnails.GetValueOrDefault(entry.Name) is { } thumbnail)
        {
            picture.Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xEF, 0xE6));
            picture.Child = new Image { Source = thumbnail, Stretch = Stretch.Uniform, Margin = new Thickness(4) };
        }
        else
        {
            var glyph = Glyph(entry.CanOpen ? "" : "", 30);
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
            picture.Child = glyph;
        }
        var title = Text(entry.Title, 14, "Pley.Text", FontWeights.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Margin = new Thickness(2, 8, 2, 0);
        var date = Caption($"{entry.Saved.ToString("d MMMM yyyy, HH:mm", French)} · {entry.Kinds}");
        date.TextTrimming = TextTrimming.CharacterEllipsis;
        date.Margin = new Thickness(2, 2, 2, 0);
        var card = new StackPanel { Width = CardWidth };
        card.Children.Add(picture);
        card.Children.Add(title);
        card.Children.Add(date);
        var item = new ListBoxItem { Content = card, Tag = entry, ToolTip = entry.Title };
        AutomationProperties.SetName(item, $"{entry.Title}, {entry.Saved.ToString("d MMMM yyyy", French)}, {entry.Kinds}");
        return item;
    }

    // MARK: Actions

    private void PaintActions()
    {
        var entry = Selected;
        actions.IsEnabled = entry is not null;
        openButton.IsEnabled = entry?.CanOpen == true;
        openButton.ToolTip = entry is { CanOpen: false }
            ? "Ce dessin a été enregistré sans son projet : il ne peut pas être remis à l’écran."
            : "Revoir le dessin avec sa voix, puis lui poser d’autres questions (Entrée)";
        playButton.IsEnabled = entry is { AnimationPath: not null } or { VideoPath: not null };
        exportButton.IsEnabled = entry?.CanOpen == true;
        deleteButton.IsEnabled = entry is not null;
        ((TextBlock)((StackPanel)deleteButton.Content).Children[1]).Text = confirmingDelete ? "Confirmer la suppression" : "Supprimer";
        deleteButton.SetResourceReference(ForegroundProperty, confirmingDelete ? "Pley.Accent" : "Pley.Text.Secondary");
    }

    private void OpenOnScreen()
    {
        if (Selected is not { ProjectPath: { } project } entry) return;
        module.Open(project);
        AppLog.Write("draw: a drawing was opened from the library");
        status.Text = $"« {entry.Title} » s’ouvre à l’écran.";
        // The drawing is drawn over the screen the pointer is on: the window steps aside.
        WindowState = WindowState.Minimized;
    }

    private void Play()
    {
        if (Selected is not { } entry) return;
        var file = entry.AnimationPath ?? entry.VideoPath;
        if (file is null) return;
        status.Text = module.OpenFile(file) ? $"« {entry.Title} » s’ouvre." : "Ce fichier n’a pas pu s’ouvrir.";
    }

    private void ShowExportMenu()
    {
        if (Selected is not { ProjectPath: { } project } entry) return;
        var menu = new ContextMenu { PlacementTarget = exportButton, Placement = PlacementMode.Top };
        foreach (var (label, kind) in new[]
        {
            ($"Vidéo (MP4 · {DrawingVideoQuality.Summary(preferences)})", DrawingSaveKind.Video),
            ("Animation (page HTML lisible hors ligne)", DrawingSaveKind.Animation),
            ("Image (PNG)", DrawingSaveKind.Picture),
        })
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) =>
            {
                module.Open(project, kind);
                status.Text = $"« {entry.Title} » est redessiné à l’écran puis enregistré. La progression s’affiche à côté du dessin.";
                WindowState = WindowState.Minimized;
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(QualityMenu());
        menu.IsOpen = true;
    }

    /// <summary>« Qualité des vidéos », the same choices as Paramètres › Dessins, at hand when exporting: images per second,
    /// resolution, and the voice in the video and in the animation. A choice applies to the next export.</summary>
    private MenuItem QualityMenu()
    {
        var quality = new MenuItem { Header = "Qualité des vidéos" };
        var rate = DrawingVideoRate.Read(preferences);
        foreach (var (value, title) in DrawingVideoRate.Choices)
            quality.Items.Add(Choice(title, rate == value, () => preferences.Set(DrawingVideoRate.PreferenceKey, value)));
        quality.Items.Add(new Separator());
        var resolution = DrawingVideoQuality.Resolution(preferences);
        foreach (var (value, title) in DrawingVideoQuality.Resolutions)
            quality.Items.Add(Choice(title, resolution == value, () => preferences.Set(DrawingVideoQuality.ResolutionKey, value)));
        quality.Items.Add(new Separator());
        var videoVoice = DrawingVideoQuality.VideoVoice(preferences);
        quality.Items.Add(Choice("Voix dans la vidéo", videoVoice, () => preferences.Set(DrawingVideoQuality.VideoVoiceKey, !videoVoice)));
        var animationVoice = DrawingVideoQuality.AnimationVoice(preferences);
        quality.Items.Add(Choice("Voix dans l’animation", animationVoice, () => preferences.Set(DrawingVideoQuality.AnimationVoiceKey, !animationVoice)));
        return quality;

        MenuItem Choice(string title, bool chosen, Action choose)
        {
            var item = new MenuItem { Header = title, IsCheckable = true, IsChecked = chosen };
            item.Click += (_, _) =>
            {
                choose();
                status.Text = $"Prochaines vidéos : {DrawingVideoQuality.Summary(preferences)}.";
            };
            return item;
        }
    }

    private void ShowRename()
    {
        if (Selected is not { } entry) return;
        renameBox.Text = entry.Title;
        renameRow.Visibility = Visibility.Visible;
        Dispatcher.InvokeAsync(() => { renameBox.Focus(); renameBox.SelectAll(); }, DispatcherPriority.Input);
    }

    private void HideRename() => renameRow.Visibility = Visibility.Collapsed;

    private bool renaming;

    /// <summary>Renames the selected drawing off the UI thread (its files are moved and its project, up to 96 MB, written
    /// again); the list and its actions wait meanwhile.</summary>
    private async void Rename()
    {
        if (renaming || Selected is not { } entry) return;
        var title = renameBox.Text;
        renaming = true;
        list.IsEnabled = false;
        renameRow.IsEnabled = false;
        actions.IsEnabled = false;
        status.Text = "Renommage…";
        DrawingLibraryEntry? renamed;
        string? problem;
        try
        {
            (renamed, problem) = await Task.Run(() => (DrawingLibrary.Rename(entry, title, out var why), why));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"draw: a saved drawing couldn't be renamed ({error.GetType().Name})");
            (renamed, problem) = (null, "une erreur inattendue s’est produite");
        }
        finally
        {
            renaming = false;
            list.IsEnabled = true;
            renameRow.IsEnabled = true;
            PaintActions();
        }
        if (renamed is null)
        {
            status.Text = $"Le dessin n’a pas été renommé : {problem}.";
            renameBox.Focus();
            return;
        }
        HideRename();
        thumbnails[renamed.Name] = thumbnails.GetValueOrDefault(entry.Name);
        entries = [.. entries.Select(each => ReferenceEquals(each, entry) ? renamed : each)];
        Fill(renamed.Name);
        status.Text = $"Renommé en « {renamed.Title} ».";
        _ = index.RefreshAsync();
    }

    private void AskDelete()
    {
        if (Selected is not { } entry) return;
        if (!confirmingDelete)
        {
            confirmingDelete = true;
            deleteConfirmation.Stop();
            deleteConfirmation.Start();
            PaintActions();
            var count = entry.Files.Count;
            status.Text = $"Cliquez de nouveau pour mettre « {entry.Title} » à la corbeille ({count} fichier{(count > 1 ? "s" : "")}). Vous pourrez l’y récupérer.";
            return;
        }
        deleteConfirmation.Stop();
        confirmingDelete = false;
        var done = module.Recycle(entry.Files);
        index.Forget(entry.Name);
        status.Text = done ? $"« {entry.Title} » est dans la corbeille." : "Certains fichiers n’ont pas pu aller dans la corbeille.";
        Load();
    }

    private void Import()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Ouvrir un dessin",
            Filter = "Dessins PleyCompanion (*.pleydessin)|*.pleydessin",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true) return;
        module.Open(dialog.FileName);
        AppLog.Write("draw: a drawing file was opened from elsewhere");
        status.Text = "Le dessin s’ouvre à l’écran s’il est valide.";
        WindowState = WindowState.Minimized;
    }

    private void OpenFolder()
    {
        Directory.CreateDirectory(DrawingRecorder.Folder);
        if (!Platform.ExplorerReveal.Select(DrawingRecorder.Folder)) status.Text = "Le dossier n’a pas pu s’ouvrir.";
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (renameBox.IsKeyboardFocusWithin) return;
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.Escape) { if (renameRow.IsVisible) HideRename(); else Close(); e.Handled = true; }
        else if (ctrl && e.Key == Key.F) { filter.Focus(); filter.SelectAll(); e.Handled = true; }
        else if (ctrl && e.Key == Key.O) { Import(); e.Handled = true; }
        else if (e.Key == Key.F2) { ShowRename(); e.Handled = true; }
        else if (e.Key == Key.Enter && !filter.IsKeyboardFocusWithin) { OpenOnScreen(); e.Handled = true; }
        else if (e.Key == Key.Enter && filter.IsKeyboardFocusWithin && Selected is not null) { OpenOnScreen(); e.Handled = true; }
        else if (e.Key == Key.Delete && !filter.IsKeyboardFocusWithin) { AskDelete(); e.Handled = true; }
        else if (e.Key == Key.Down && filter.IsKeyboardFocusWithin && list.Items.Count > 0)
        {
            (list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem ?? list.Items[0]) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance() => PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));

    // MARK: Building blocks (as in the quicklinks window)

    private static TextBlock Text(string text, double size, string brush, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private TextBlock Caption(string text) => new() { Text = text, Style = (Style)FindResource("Pley.Caption") };

    private TextBlock Glyph(string glyph, double size)
    {
        var block = new TextBlock { Text = glyph, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        return block;
    }

    private StackPanel Label(string glyph, string text)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Glyph(glyph, 13);
        icon.Margin = new Thickness(0, 0, 7, 0);
        content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return content;
    }

    private TextBox Input(string automationName)
    {
        var template = new ControlTemplate(typeof(TextBox));
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        chrome.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        chrome.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(FocusableProperty, false);
        chrome.AppendChild(host);
        template.VisualTree = chrome;
        var focused = new Trigger { Property = IsKeyboardFocusWithinProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Focus"), "Chrome"));
        template.Triggers.Add(focused);
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Border.Selected"), "Chrome"));
        template.Triggers.Add(hover);

        var box = new TextBox { Template = template, Padding = new Thickness(9, 7, 9, 7), Background = Brushes.Transparent, FontSize = 14 };
        box.SetResourceReference(ForegroundProperty, "Pley.Text");
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, "Pley.Accent");
        box.SetResourceReference(TextBoxBase.SelectionBrushProperty, "Pley.Selection");
        AutomationProperties.SetName(box, automationName);
        return box;
    }

    /// <summary>Grey text over an empty box, gone as soon as something is typed.</summary>
    private TextBlock Hint(string text, TextBox box)
    {
        var hint = Caption(text);
        hint.FontSize = 14;
        hint.Margin = new Thickness(11, 0, 0, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.IsHitTestVisible = false;
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        return hint;
    }

    private Button QuietButton(object content, string automationName)
    {
        var button = new Button { Content = content, Style = (Style)FindResource("Pley.QuietButton") };
        AutomationProperties.SetName(button, automationName);
        button.ToolTip = automationName;
        return button;
    }

    private Button AccentButton(string glyph, string label)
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
        template.Triggers.Add(focused);
        var button = new Button { Content = content, Template = template, Cursor = Cursors.Hand, Padding = new Thickness(14, 8, 16, 8) };
        button.SetResourceReference(BackgroundProperty, "Pley.Accent");
        button.SetResourceReference(BorderBrushProperty, "Pley.Accent");
        button.SetResourceReference(ForegroundProperty, "Pley.Surface");
        AutomationProperties.SetName(button, label);
        return button;
    }

    /// <summary>The cards: rounded, violet ring when selected, lighter under the pointer (launcher look).</summary>
    private static Style CardStyle()
    {
        var template = new ControlTemplate(typeof(ListBoxItem));
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        chrome.SetValue(Border.PaddingProperty, new Thickness(8, 8, 8, 10));
        chrome.SetValue(Border.MarginProperty, new Thickness(6));
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        chrome.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        chrome.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        chrome.AppendChild(presenter);
        template.VisualTree = chrome;
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Pley.Surface.Hover"), "Chrome"));
        template.Triggers.Add(hover);
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Border.Selected"), "Chrome"));
        selected.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Pley.Surface.Raised"), "Chrome"));
        template.Triggers.Add(selected);
        var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Focus"), "Chrome"));
        template.Triggers.Add(focused);
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(FocusVisualStyleProperty, null));
        return style;
    }
}
