// The quicklinks manager (« Liens rapides »): the list on the left, the selected link's form on the right.
// Built in code on the Pley.* resources (Theme/PleyPremium.xaml), graphite and violet like the launcher,
// with system colours in high contrast and no motion when animations are reduced. No modal dialog:
// deleting asks for a second click on the same button.

using System.ComponentModel;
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
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Quicklinks;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Quicklinks;

internal sealed class QuicklinksWindow : Window
{
    private const string ExampleSearch = "https://www.google.com/search?q={query}";

    private readonly QuicklinkStore store;
    private readonly IDesktopActionExecutor desktop;
    private readonly Preferences preferences;
    private readonly IDisposable appearanceObservation;

    private readonly TextBox filter;
    private readonly ListBox list;
    private readonly TextBlock listEmpty;
    private readonly TextBlock formTitle;
    private readonly TextBox nameBox;
    private readonly TextBox urlBox;
    private readonly TextBox keywordsBox;
    private readonly TextBlock nameError;
    private readonly TextBlock urlError;
    private readonly TextBlock keywordsError;
    private readonly TextBlock urlPreview;
    private readonly WrapPanel iconPanel;
    private readonly Button favoriteButton;
    private readonly Button saveButton;
    private readonly Button deleteButton;
    private readonly TextBlock status;
    private readonly DispatcherTimer deleteConfirmation;

    /// <summary>The link being edited; null for a new one.</summary>
    private string? editingId;
    private string selectedIcon = QuicklinkIcons.Default;
    private bool iconChosenByHand;
    private bool favorite;
    private bool confirmingDelete;
    private bool refreshingList;

    public QuicklinksWindow(QuicklinkStore store, IDesktopActionExecutor desktop, Preferences preferences)
    {
        this.store = store;
        this.desktop = desktop;
        this.preferences = preferences;

        Title = "Liens rapides · PleyCompanion";
        Width = 820;
        Height = 560;
        MinWidth = 660;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = OpenClicky.Windows.Theme.PleyTheme.ComponentsUri, // Mission 8: the shared components (they merge PleyPremium.xaml)
        });
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 52, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"), UseAeroCaptionButtons = false,
        });
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(ForegroundProperty, "Pley.Text");
        SetResourceReference(FontFamilyProperty, "Pley.Font.Ui");
        FontSize = (double)FindResource("Pley.Type.Body");

        // Header: title, explanation, close.
        var header = new Grid { Margin = new Thickness(22, 14, 12, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Text("pley", 14, "Pley.Accent", FontWeights.Bold));
        brand.Children.Add(Text(" / ", 14, "Pley.Border"));
        brand.Children.Add(Text("liens rapides", 14, "Pley.Text", FontWeights.SemiBold));
        titles.Children.Add(brand);
        titles.Children.Add(Caption("Vos sites et vos recherches, ouverts depuis Alt + Espace dans le navigateur par défaut."));
        header.Children.Add(titles);
        var close = QuietButton(Glyph("", 12), "Fermer");
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Click += (_, _) => Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);

        // Left: filter, list, new.
        filter = Input("Rechercher un lien");
        var filterHint = Hint("Rechercher…", filter);
        filter.TextChanged += (_, _) => RefreshList();
        list = new ListBox
        {
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            ItemContainerStyle = RowStyle(),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 10, 0, 10),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list, "Liens rapides enregistrés");
        list.SelectionChanged += (_, _) => { if (!refreshingList && list.SelectedItem is ListBoxItem { Tag: string id }) LoadLink(id); };
        list.KeyDown += (_, e) => { if (e.Key == Key.Delete && editingId is not null) { AskDelete(); e.Handled = true; } };
        listEmpty = Caption("Aucun lien. Créez-en un avec « Nouveau lien ».");
        listEmpty.Margin = new Thickness(4, 14, 4, 0);
        listEmpty.TextWrapping = TextWrapping.Wrap;
        var newButton = AccentButton("", "Nouveau lien");
        newButton.ToolTip = "Ctrl + N";
        newButton.Click += (_, _) => ShowNew(null, null);
        // Raycast's « Export Quicklinks » file, or a PleyCompanion quicklinks.json.
        var importButton = QuietButton(new TextBlock { Text = "Importer…" }, "Importer des liens rapides (Raycast ou PleyCompanion)");
        importButton.ToolTip = "Importer le fichier JSON de la commande « Export Quicklinks » de Raycast";
        importButton.Margin = new Thickness(8, 0, 0, 0);
        importButton.VerticalAlignment = VerticalAlignment.Center;
        importButton.Click += (_, _) => PickAndImport(importButton);
        var bottomRow = new StackPanel { Orientation = Orientation.Horizontal };
        bottomRow.Children.Add(newButton);
        bottomRow.Children.Add(importButton);
        var left = new DockPanel { Margin = new Thickness(22, 16, 12, 0) };
        var filterBox = new Grid();
        filterBox.Children.Add(filter);
        filterBox.Children.Add(filterHint);
        DockPanel.SetDock(filterBox, Dock.Top);
        DockPanel.SetDock(bottomRow, Dock.Bottom);
        DockPanel.SetDock(listEmpty, Dock.Top);
        left.Children.Add(filterBox);
        left.Children.Add(bottomRow);
        left.Children.Add(listEmpty);
        left.Children.Add(list);

        // Right: the form.
        formTitle = Text("Nouveau lien", 18, "Pley.Text", FontWeights.SemiBold);
        nameBox = Input("Nom du lien");
        nameBox.MaxLength = QuicklinkDraft.MaxNameLength;
        urlBox = Input("Adresse du site");
        urlBox.MaxLength = QuicklinkUrl.MaxLength;
        urlBox.TextChanged += (_, _) => UrlChanged();
        keywordsBox = Input("Mots-clés");
        nameError = ErrorText();
        urlError = ErrorText();
        keywordsError = ErrorText();
        urlPreview = Caption("");
        urlPreview.TextWrapping = TextWrapping.Wrap;
        var insertQuery = QuietButton(new TextBlock { Text = "Insérer {query}" }, "Insérer l’emplacement du texte recherché");
        insertQuery.Margin = new Thickness(8, 0, 0, 0);
        insertQuery.Click += (_, _) => InsertPlaceholder();
        var urlRow = new DockPanel();
        DockPanel.SetDock(insertQuery, Dock.Right);
        urlRow.Children.Add(insertQuery);
        urlRow.Children.Add(urlBox);
        iconPanel = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        AutomationProperties.SetName(iconPanel, "Icône");
        foreach (var (key, label, glyph) in QuicklinkIcons.All)
        {
            var chip = Chip(Glyph(glyph, 15), label);
            chip.Tag = key;
            chip.Width = 36;
            chip.Height = 32;
            chip.Margin = new Thickness(0, 0, 6, 6);
            chip.Click += (_, _) => { selectedIcon = key; iconChosenByHand = true; PaintIcons(); };
            iconPanel.Children.Add(chip);
        }
        favoriteButton = Chip(new StackPanel(), "Favori");
        favoriteButton.Padding = new Thickness(10, 6, 12, 6);
        favoriteButton.HorizontalAlignment = HorizontalAlignment.Left;
        favoriteButton.Click += (_, _) => { favorite = !favorite; PaintFavorite(); };

        var form = new StackPanel();
        form.Children.Add(formTitle);
        form.Children.Add(Field("Nom", nameBox, nameError, null));
        form.Children.Add(Field("Adresse", urlRow, urlError,
            $"Pour une recherche, placez {QuicklinkUrl.Placeholder} à l’endroit du texte. Exemple : {ExampleSearch}"));
        form.Children.Add(urlPreview);
        form.Children.Add(Field("Mots-clés", keywordsBox, keywordsError,
            "Séparés par des virgules. Dans Alt + Espace, « yt chats » ouvre la recherche « chats » du lien qui a le mot-clé « yt »."));
        form.Children.Add(Field("Icône", iconPanel, null, null));
        var favoriteRow = Field("Favori", favoriteButton, null, "Les favoris s’affichent dès l’ouverture d’Alt + Espace.");
        form.Children.Add(favoriteRow);

        saveButton = AccentButton("", "Enregistrer");
        saveButton.IsDefault = true;
        saveButton.ToolTip = "Ctrl + S";
        saveButton.Click += (_, _) => Save();
        var testButton = QuietButton(new TextBlock { Text = "Tester" }, "Ouvrir l’adresse dans le navigateur");
        testButton.Margin = new Thickness(8, 0, 0, 0);
        testButton.Click += (_, _) => TestAddress();
        deleteButton = QuietButton(new TextBlock { Text = "Supprimer" }, "Supprimer ce lien");
        deleteButton.Click += (_, _) => AskDelete();
        var actions = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = false };
        DockPanel.SetDock(deleteButton, Dock.Right);
        actions.Children.Add(saveButton);
        actions.Children.Add(testButton);
        actions.Children.Add(deleteButton);
        form.Children.Add(actions);

        var formScroller = new ScrollViewer
        {
            Content = form,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(22, 16, 22, 16),
            Focusable = false,
        };
        var formCard = new Border
        {
            Child = formScroller,
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Control"),
            BorderThickness = (Thickness)FindResource("Pley.Border.Hairline"),
            Margin = new Thickness(0, 16, 22, 0),
        };
        formCard.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        formCard.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(left);
        Grid.SetColumn(formCard, 1);
        body.Children.Add(formCard);

        status = Caption("");
        status.Margin = new Thickness(22, 10, 22, 14);
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(status);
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
        deleteConfirmation.Tick += (_, _) => { deleteConfirmation.Stop(); confirmingDelete = false; PaintDelete(); };

        PreviewKeyDown += OnKey;
        store.Changed += OnStoreChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        Closed += (_, _) =>
        {
            store.Changed -= OnStoreChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearanceObservation.Dispose();
            deleteConfirmation.Stop();
        };

        ApplyAppearance();
        RefreshList();
        ShowNew(null, null);
        if (store.LoadProblem is { } problem) status.Text = problem;
    }

    // MARK: Entry points (QuicklinksModule)

    internal void Present()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void ShowList()
    {
        if (editingId is null && list.Items.Count > 0) list.SelectedIndex = 0;
        Dispatcher.InvokeAsync(() => filter.Focus(), DispatcherPriority.Input);
    }

    internal void ShowNew(string? url, string? name)
    {
        editingId = null;
        refreshingList = true;
        list.SelectedItem = null;
        refreshingList = false;
        formTitle.Text = "Nouveau lien";
        nameBox.Text = name ?? "";
        urlBox.Text = url ?? "";
        keywordsBox.Text = "";
        favorite = false;
        iconChosenByHand = false;
        selectedIcon = string.IsNullOrWhiteSpace(url) ? QuicklinkIcons.Default : QuicklinkIcons.Suggest(QuicklinkUrl.Check(url).Template ?? "");
        ClearErrors();
        PaintAll();
        Dispatcher.InvokeAsync(() => { nameBox.Focus(); nameBox.SelectAll(); }, DispatcherPriority.Input);
    }

    internal void ShowEdit(string id)
    {
        filter.Text = "";
        LoadLink(id);
        SelectInList(id);
        Dispatcher.InvokeAsync(() => nameBox.Focus(), DispatcherPriority.Input);
    }

    /// <summary>Fills the form as if typed (the smoke test).</summary>
    internal void Fill(string name, string url, string keywords)
    {
        nameBox.Text = name;
        urlBox.Text = url;
        keywordsBox.Text = keywords;
    }

    internal int ListedCount => list.Items.Count;

    internal string StatusText => status.Text;

    internal bool UrlErrorShown => urlError.Visibility == Visibility.Visible && urlError.Text.Length > 0;

    internal FrameworkElement Frame => (FrameworkElement)Content;

    // MARK: Form

    private void LoadLink(string id)
    {
        if (store.Find(id) is not { } link) { ShowNew(null, null); return; }
        editingId = link.Id;
        formTitle.Text = link.Name;
        nameBox.Text = link.Name;
        urlBox.Text = link.Url;
        keywordsBox.Text = string.Join(", ", link.Keywords);
        favorite = link.Favorite;
        selectedIcon = link.Icon;
        iconChosenByHand = true;
        ClearErrors();
        PaintAll();
    }

    internal void Save()
    {
        var draft = new QuicklinkDraft(nameBox.Text, urlBox.Text, keywordsBox.Text, selectedIcon, favorite);
        var result = editingId is null ? store.Add(draft) : store.Update(editingId, draft);
        ClearErrors();
        if (!result.Succeeded)
        {
            ShowError(nameError, result.Errors.GetValueOrDefault(QuicklinkField.Name));
            ShowError(urlError, result.Errors.GetValueOrDefault(QuicklinkField.Url));
            ShowError(keywordsError, result.Errors.GetValueOrDefault(QuicklinkField.Keywords));
            (result.Errors.ContainsKey(QuicklinkField.Name) ? nameBox : result.Errors.ContainsKey(QuicklinkField.Url) ? urlBox : keywordsBox).Focus();
            status.Text = "Le lien n’a pas été enregistré : corrigez les champs signalés.";
            return;
        }
        var link = result.Link!;
        var wasNew = editingId is null;
        editingId = link.Id;
        formTitle.Text = link.Name;
        urlBox.Text = link.Url;
        keywordsBox.Text = string.Join(", ", link.Keywords);
        RefreshList();
        SelectInList(link.Id);
        status.Text = result.SaveError ?? (wasNew ? $"« {link.Name} » est créé. Tapez son nom ou un mot-clé dans Alt + Espace." : $"« {link.Name} » est enregistré.");
        PaintDelete();
    }

    private void TestAddress()
    {
        var check = QuicklinkUrl.Check(urlBox.Text);
        if (!check.IsValid) { ShowError(urlError, check.Error); urlBox.Focus(); return; }
        var uri = QuicklinkUrl.Resolve(check.Template, check.Template!.Contains(QuicklinkUrl.Placeholder) ? "PleyCompanion" : null);
        status.Text = uri is not null && desktop.OpenUrl(uri)
            ? $"Ouvert dans le navigateur : {uri.Host}"
            : "Le navigateur par défaut n’a pas pu s’ouvrir.";
    }

    internal void AskDelete()
    {
        if (editingId is null) { ShowNew(null, null); return; }
        if (!confirmingDelete)
        {
            confirmingDelete = true;
            PaintDelete();
            deleteConfirmation.Stop();
            deleteConfirmation.Start();
            status.Text = "Cliquez de nouveau sur « Confirmer » pour supprimer ce lien. Cette action est définitive.";
            return;
        }
        deleteConfirmation.Stop();
        confirmingDelete = false;
        var name = store.Find(editingId)?.Name ?? "Le lien";
        store.Remove(editingId);
        ShowNew(null, null);
        status.Text = $"« {name} » est supprimé.";
    }

    private void UrlChanged()
    {
        var check = QuicklinkUrl.Check(urlBox.Text);
        if (!iconChosenByHand && check.IsValid)
        {
            selectedIcon = QuicklinkIcons.Suggest(check.Template!);
            PaintIcons();
        }
        if (urlBox.Text.Trim().Length == 0) urlPreview.Text = "";
        else if (!check.IsValid) urlPreview.Text = "";
        else if (QuicklinkUrl.HasPlaceholder(check.Template))
        {
            var keyword = QuicklinkDraft.ParseKeywords(keywordsBox.Text).FirstOrDefault() ?? "mot-clé";
            urlPreview.Text = $"Recherche sur {QuicklinkUrl.DisplayHost(check.Template)} : tapez « {keyword} » puis votre texte.";
        }
        else urlPreview.Text = $"Ouvre {QuicklinkUrl.DisplayHost(check.Template)}";
        urlPreview.Visibility = urlPreview.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        urlError.Visibility = Visibility.Collapsed;
    }

    private void InsertPlaceholder()
    {
        var caret = urlBox.CaretIndex;
        if (urlBox.Text.Contains(QuicklinkUrl.Placeholder, StringComparison.OrdinalIgnoreCase)) { urlBox.Focus(); return; }
        urlBox.Text = urlBox.Text.Insert(caret, QuicklinkUrl.Placeholder);
        urlBox.CaretIndex = caret + QuicklinkUrl.Placeholder.Length;
        urlBox.Focus();
    }

    // MARK: Import

    private async void PickAndImport(Button importButton)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importer des liens rapides",
            Filter = "Liens rapides JSON (*.json)|*.json|Tous les fichiers (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        importButton.IsEnabled = false;
        try { await ImportFileAsync(dialog.FileName); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"quicklinks: import failed ({error.GetType().Name})");
            status.Text = "L’import n’a pas pu se terminer.";
        }
        finally { importButton.IsEnabled = true; }
    }

    /// <summary>
    /// Reads, parses and imports one file off the UI thread (a slow network share must not freeze the window),
    /// then says what happened in the status line, details in its tooltip. Call on the UI thread.
    /// </summary>
    internal async Task ImportFileAsync(string path)
    {
        status.ToolTip = null;
        status.Text = "Import en cours…";
        var outcome = await Task.Run(() => ImportOffTheUiThread(path));
        status.Text = outcome.Text;
        status.ToolTip = outcome.Details;
    }

    /// <summary>Runs on a pool thread: file, JSON and store only, no WPF object.</summary>
    private (string Text, string? Details) ImportOffTheUiThread(string path)
    {
        try
        {
            if (new FileInfo(path).Length > QuicklinkExchange.MaxImportBytes) return ("Le fichier est trop volumineux (plus de 5 Mo).", null);
            var file = QuicklinkExchange.Parse(File.ReadAllBytes(path));
            if (file.Error is { } error) return (error, error);
            var report = store.Import(file.Drafts);
            var summary = report.Summary;
            if (file.Skipped.Count > 0)
                summary += file.Skipped.Count == 1 ? " 1 lien non web ignoré." : $" {file.Skipped.Count} liens non web ignorés.";
            var details = file.Skipped.Concat(report.Rejected).Concat(file.Notes).ToList();
            AppLog.Write($"quicklinks: import added {report.Added}, {report.Duplicates} duplicates, {file.Skipped.Count + report.Rejected.Count} skipped");
            return details.Count > 0
                ? (summary + " Survolez ce message pour le détail.", string.Join("\n", details))
                : (summary, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ("Le fichier n’a pas pu être lu.", null);
        }
    }

    // MARK: List

    private void RefreshList()
    {
        var links = store.Links;
        var text = filter.Text.Trim();
        var shown = text.Length == 0
            ? links.OrderByDescending(link => link.Favorite).ThenBy(link => link.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
            : QuicklinkSearch.Find(links, text, int.MaxValue).Select(match => match.Link).Distinct().ToList();
        refreshingList = true;
        list.Items.Clear();
        foreach (var link in shown) list.Items.Add(RowFor(link));
        refreshingList = false;
        listEmpty.Text = links.Count == 0 ? "Aucun lien. Créez-en un avec « Nouveau lien »." : "Aucun lien ne correspond à cette recherche.";
        listEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (editingId is not null) SelectInList(editingId);
        if (status.Text.Length == 0 || status.Text.StartsWith("Liens enregistrés", StringComparison.Ordinal))
            status.Text = $"Liens enregistrés sur cet ordinateur : {links.Count}";
    }

    private ListBoxItem RowFor(Quicklink link)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Glyph(QuicklinkIcons.Glyph(link.Icon), 16);
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
        icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = Text(link.Name, 14, "Pley.Text");
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        texts.Children.Add(name);
        var detail = Caption(link.Keywords.Count > 0 ? $"{link.Host} · {string.Join(", ", link.Keywords)}" : link.Host);
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        texts.Children.Add(detail);
        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        if (link.Favorite)
        {
            var star = Glyph("", 12);
            star.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
            star.VerticalAlignment = VerticalAlignment.Center;
            star.Margin = new Thickness(6, 0, 2, 0);
            Grid.SetColumn(star, 2);
            row.Children.Add(star);
        }
        var item = new ListBoxItem { Content = row, Tag = link.Id, ContextMenu = RowMenu(link) };
        AutomationProperties.SetName(item, link.Favorite ? $"{link.Name}, favori, {link.Host}" : $"{link.Name}, {link.Host}");
        return item;
    }

    private ContextMenu RowMenu(Quicklink link)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("Pley.Menu"), ItemContainerStyle = (Style)FindResource("Pley.MenuItem") };
        var open = new MenuItem { Header = "Ouvrir dans le navigateur" };
        open.Click += (_, _) =>
        {
            var uri = QuicklinkUrl.Resolve(link.Url, null);
            if (uri is not null && desktop.OpenUrl(uri)) store.RecordOpened(link.Id);
            else status.Text = "Cette adresse n’a pas pu être ouverte.";
        };
        var star = new MenuItem { Header = link.Favorite ? "Retirer des favoris" : "Ajouter aux favoris" };
        star.Click += (_, _) => store.SetFavorite(link.Id, !link.Favorite);
        var delete = new MenuItem { Header = "Supprimer…" };
        delete.Click += (_, _) => { LoadLink(link.Id); SelectInList(link.Id); AskDelete(); };
        menu.Items.Add(open);
        menu.Items.Add(star);
        menu.Items.Add(new Separator { Margin = new Thickness(6, 3, 6, 3) });
        menu.Items.Add(delete);
        return menu;
    }

    private void SelectInList(string id)
    {
        refreshingList = true;
        list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(item => (string)item.Tag == id);
        if (list.SelectedItem is not null) list.ScrollIntoView(list.SelectedItem);
        refreshingList = false;
    }

    private void OnStoreChanged() => Dispatcher.InvokeAsync(() =>
    {
        RefreshList();
        // Starred from the menu while being edited: follow it, without touching the other fields.
        if (editingId is not null && store.Find(editingId) is { } link && link.Favorite != favorite && !IsFormDirty(link))
        {
            favorite = link.Favorite;
            PaintFavorite();
        }
    });

    private bool IsFormDirty(Quicklink link) =>
        nameBox.Text.Trim() != link.Name || urlBox.Text.Trim() != link.Url ||
        !QuicklinkDraft.ParseKeywords(keywordsBox.Text).SequenceEqual(link.Keywords) || selectedIcon != link.Icon;

    // MARK: Keys and appearance

    private void OnKey(object sender, KeyEventArgs e)
    {
        var control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (control && e.Key == Key.N) { ShowNew(null, null); e.Handled = true; }
        else if (control && e.Key == Key.S) { Save(); e.Handled = true; }
        else if (control && e.Key == Key.F) { filter.Focus(); filter.SelectAll(); e.Handled = true; }
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance()
    {
        PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));
        PaintAll();
    }

    private void PaintAll()
    {
        PaintIcons();
        PaintFavorite();
        PaintDelete();
        UrlChanged();
    }

    private void PaintIcons()
    {
        foreach (var chip in iconPanel.Children.OfType<Button>())
            Select(chip, (string)chip.Tag == selectedIcon);
    }

    private void PaintFavorite()
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var star = Glyph(favorite ? "" : "", 13);
        star.Margin = new Thickness(0, 0, 8, 0);
        star.VerticalAlignment = VerticalAlignment.Center;
        star.SetResourceReference(TextBlock.ForegroundProperty, favorite ? "Pley.Accent" : "Pley.Text.Secondary");
        content.Children.Add(star);
        content.Children.Add(new TextBlock { Text = favorite ? "Favori" : "Ajouter aux favoris", VerticalAlignment = VerticalAlignment.Center });
        favoriteButton.Content = content;
        Select(favoriteButton, favorite);
        AutomationProperties.SetName(favoriteButton, favorite ? "Favori, activé" : "Favori, désactivé");
    }

    private void PaintDelete()
    {
        deleteButton.Visibility = editingId is null ? Visibility.Collapsed : Visibility.Visible;
        ((TextBlock)deleteButton.Content).Text = confirmingDelete ? "Confirmer la suppression" : "Supprimer";
        if (confirmingDelete) deleteButton.SetResourceReference(ForegroundProperty, "Pley.Accent");
        else deleteButton.SetResourceReference(ForegroundProperty, "Pley.Text.Secondary");
    }

    private void ClearErrors()
    {
        foreach (var error in new[] { nameError, urlError, keywordsError }) error.Visibility = Visibility.Collapsed;
        confirmingDelete = false;
        deleteConfirmation.Stop();
    }

    private static void ShowError(TextBlock error, string? message)
    {
        error.Text = message ?? "";
        error.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void Select(Button chip, bool selected)
    {
        chip.SetResourceReference(BackgroundProperty, selected ? "Pley.Selection" : "Pley.Surface");
        chip.SetResourceReference(BorderBrushProperty, selected ? "Pley.Border.Selected" : "Pley.Border");
        chip.SetResourceReference(ForegroundProperty, selected ? "Pley.SelectedText" : "Pley.Text.Secondary");
        if (chip.Tag is string) AutomationProperties.SetItemStatus(chip, selected ? "sélectionnée" : "");
    }

    // MARK: Building blocks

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

    private TextBlock ErrorText()
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed, FontSize = 12 };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
        AutomationProperties.SetLiveSetting(block, AutomationLiveSetting.Assertive);
        return block;
    }

    private StackPanel Field(string label, FrameworkElement input, TextBlock? error, string? help)
    {
        var field = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        var title = Text(label, 13, "Pley.Text", FontWeights.SemiBold);
        title.Margin = new Thickness(0, 0, 0, 6);
        field.Children.Add(title);
        field.Children.Add(input);
        if (input is TextBox box) AutomationProperties.SetLabeledBy(box, title);
        if (error is not null) field.Children.Add(error);
        if (help is not null)
        {
            var helpText = Caption(help);
            helpText.TextWrapping = TextWrapping.Wrap;
            helpText.Margin = new Thickness(0, 5, 0, 0);
            field.Children.Add(helpText);
        }
        return field;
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
        hint.IsHitTestVisible = false;
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        return hint;
    }

    private Button QuietButton(object content, string automationName)
    {
        var button = new Button { Content = content, Style = (Style)FindResource("Pley.Button.Secondary") };
        AutomationProperties.SetName(button, automationName);
        return button;
    }

    private Button AccentButton(string glyph, string label)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Glyph(glyph, 13);
        icon.Margin = new Thickness(0, 0, 8, 0);
        content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var button = Chip(content, label);
        button.Padding = new Thickness(14, 8, 16, 8);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.SetResourceReference(BackgroundProperty, "Pley.Accent");
        button.SetResourceReference(BorderBrushProperty, "Pley.Accent");
        button.SetResourceReference(ForegroundProperty, "Pley.Surface");
        return button;
    }

    /// <summary>A button whose colours are set by the caller: rounded, hairline border, lighter on hover, ringed on focus.</summary>
    private static Button Chip(object content, string automationName)
    {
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
        var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Focus"), "Chrome"));
        template.Triggers.Add(focused);
        var button = new Button { Content = content, Template = template, Cursor = Cursors.Hand, Padding = new Thickness(0) };
        AutomationProperties.SetName(button, automationName);
        button.ToolTip = automationName;
        return button;
    }

    /// <summary>The list's rows: rounded, violet when selected, lighter under the pointer (launcher look).</summary>
    private static Style RowStyle()
    {
        var template = new ControlTemplate(typeof(ListBoxItem));
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        chrome.SetValue(Border.PaddingProperty, new Thickness(10, 8, 10, 8));
        chrome.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        chrome.SetValue(Border.MarginProperty, new Thickness(0, 0, 0, 2));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        chrome.AppendChild(presenter);
        template.VisualTree = chrome;
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Pley.Surface.Hover"), "Chrome"));
        template.Triggers.Add(hover);
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Pley.Selection"), "Chrome"));
        template.Triggers.Add(selected);
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        return style;
    }
}
