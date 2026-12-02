//
//  SnippetManagerWindow.xaml.cs
//  PleyCompanion (Extraits de texte)
//
//  The snippets' management window: search and filter on the left, the editor on the right,
//  import/export in the title bar, the expansion switch (off by default) in the footer. Changes are
//  saved with Enregistrer (Ctrl + S), and also when another snippet is chosen or the window closes,
//  if they are valid. A deletion can be undone from the footer. Nothing here animates, so the
//  reduce-motion setting has nothing to stop; high contrast comes from PleyAppearance.
//

using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Snippets;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Snippets;

public partial class SnippetManagerWindow : Window
{
    /// <summary>One row of the list (bound by name in the XAML).</summary>
    public sealed record Row(Guid Id, string Title, string Detail, string Glyph);

    private const string AllFilter = "";
    private const string FavoritesFilter = "\u0001favoris";

    private readonly SnippetStore store;
    private readonly SnippetsModule module;
    private Guid? editingId;
    private bool editingNew;
    private bool dirty;
    private bool loading;
    private bool selecting;
    private bool closeAnyway;
    private string filter = AllFilter;
    private Snippet? lastDeleted;

    internal SnippetManagerWindow(SnippetStore store, SnippetsModule module)
    {
        InitializeComponent();
        this.store = store;
        this.module = module;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 46, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"), UseAeroCaptionButtons = false,
        });
        PleyAppearance.Apply(this);
        SystemParameters.StaticPropertyChanged += AppearanceChanged;

        PlaceholderHint.Text = "Variables : " + string.Join("  ·  ", SnippetText.Placeholders.Select(p => $"{p.Placeholder} {p.Meaning}"));
        Search.TextChanged += (_, _) => { SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden; RefreshList(); };
        SnippetList.SelectionChanged += (_, _) => OnSelectionChanged();
        foreach (var box in new[] { TitleBox, CategoryBox, AbbreviationBox, KeywordsBox, ContentBox })
            box.TextChanged += (_, _) => MarkDirty();
        FavoriteToggle.Click += (_, _) => MarkDirty();
        NewButton.Click += (_, _) => StartNew();
        SaveButton.Click += (_, _) => Save();
        CopyButton.Click += (_, _) => CopyCurrent();
        DeleteButton.Click += (_, _) => DeleteCurrent();
        UndoButton.Click += (_, _) => UndoDelete();
        ImportButton.Click += (_, _) => Import();
        ExportButton.Click += (_, _) => Export();
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        CloseButton.Click += (_, _) => Close();
        ExpansionToggle.IsChecked = module.ExpansionEnabled;
        ExpansionToggle.Click += (_, _) => ToggleExpansion();
        PreviewKeyDown += OnKey;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            store.Changed -= OnStoreChanged;
            SystemParameters.StaticPropertyChanged -= AppearanceChanged;
        };
        store.Changed += OnStoreChanged;

        RefreshFilters();
        RefreshList();
        if (SnippetList.Items.Count > 0) SnippetList.SelectedIndex = 0;
        else ShowEditor(null);
        if (store.ProblemMessage is { } problem) Status.Text = problem;
        if (store.IsReadOnly) SetReadOnly();
        Loaded += (_, _) => (SnippetList.Items.Count > 0 ? (UIElement)Search : TitleBox).Focus();
    }

    // MARK: the list

    private void OnStoreChanged() => Dispatcher.BeginInvoke(() =>
    {
        RefreshFilters();
        RefreshList();
    });

    private void RefreshList()
    {
        var query = Search.Text.Trim();
        var category = filter is AllFilter or FavoritesFilter ? null : filter;
        var favoritesOnly = filter == FavoritesFilter;
        IEnumerable<Snippet> shown = query.Length == 0
            ? store.All
                .Where(s => (!favoritesOnly || s.IsFavorite) && (category is null || string.Equals(s.Category, category, StringComparison.CurrentCultureIgnoreCase)))
                .OrderByDescending(s => s.IsFavorite)
                .ThenBy(s => s.Title, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("fr-FR"), ignoreCase: true))
            : SnippetSearch.Search(store.All, query, category, favoritesOnly).Select(match => match.Snippet);
        var rows = shown.Select(ToRow).ToList();

        selecting = true;
        try
        {
            SnippetList.ItemsSource = rows;
            if (editingId is { } id && rows.FindIndex(row => row.Id == id) is var index and >= 0) SnippetList.SelectedIndex = index;
        }
        finally { selecting = false; }

        ListEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ListEmpty.Text = store.Count == 0
            ? "Aucun extrait pour l’instant.\nCréez-en un ou importez un fichier."
            : "Aucun extrait ne correspond.\nEssayez un autre mot ou un autre filtre.";
    }

    private static Row ToRow(Snippet snippet)
    {
        var details = new List<string>();
        if (snippet.Abbreviation is { } abbreviation) details.Add(abbreviation);
        if (snippet.Category is { } category) details.Add(category);
        details.Add(snippet.Preview(60));
        return new Row(snippet.Id, snippet.Title, string.Join(" · ", details),
            snippet.IsFavorite ? SnippetLauncherProvider.FavoriteGlyph : SnippetLauncherProvider.SnippetGlyph);
    }

    private void RefreshFilters()
    {
        Filters.Children.Clear();
        AddChip("Tous", AllFilter);
        if (store.All.Any(snippet => snippet.IsFavorite)) AddChip("Favoris", FavoritesFilter);
        foreach (var category in store.Categories) AddChip(category, category);
        if (filter != AllFilter && filter != FavoritesFilter && !store.Categories.Contains(filter, StringComparer.CurrentCultureIgnoreCase))
            filter = AllFilter;

        void AddChip(string label, string value)
        {
            var chip = new Button { Content = label, Style = (Style)FindResource("Snippets.Chip") };
            System.Windows.Automation.AutomationProperties.SetName(chip, value == AllFilter ? "Afficher tous les extraits" : $"Filtrer : {label}");
            if (string.Equals(filter, value, StringComparison.CurrentCultureIgnoreCase))
            {
                chip.SetResourceReference(BackgroundProperty, "Pley.Selection");
                chip.SetResourceReference(ForegroundProperty, "Pley.SelectedText");
            }
            chip.Click += (_, _) =>
            {
                filter = value;
                RefreshFilters();
                RefreshList();
            };
            Filters.Children.Add(chip);
        }
    }

    private void OnSelectionChanged()
    {
        if (selecting || SnippetList.SelectedItem is not Row row || row.Id == editingId) return;
        var chosen = row.Id;
        if (dirty && !SaveQuietly())
        {
            // Keep the edit on screen: the errors say what to fix.
            SelectRow(editingId);
            return;
        }
        ShowEditor(store.Get(chosen));
        SelectRow(chosen);
    }

    /// <summary>Highlights a row without reacting to it (null clears the highlight).</summary>
    private void SelectRow(Guid? id)
    {
        selecting = true;
        try
        {
            var rows = SnippetList.ItemsSource as List<Row>;
            SnippetList.SelectedIndex = id is { } wanted && rows is not null ? rows.FindIndex(r => r.Id == wanted) : -1;
        }
        finally { selecting = false; }
    }

    /// <summary>Shows a snippet (from the launcher's "Gérer les extraits" on a result).</summary>
    internal void Select(Guid id)
    {
        if (store.Get(id) is null) return;
        Search.Text = "";
        filter = AllFilter;
        RefreshFilters();
        RefreshList();
        if ((SnippetList.ItemsSource as List<Row>)?.FindIndex(row => row.Id == id) is int index and >= 0) SnippetList.SelectedIndex = index;
    }

    // MARK: the editor

    /// <summary>A new, empty snippet in the editor (Ctrl + N, the button, or "Nouvel extrait" in the launcher).</summary>
    internal void StartNew()
    {
        if (store.IsReadOnly) return;
        if (dirty && !SaveQuietly()) return;
        SelectRow(null);
        ShowEditor(null, isNew: true);
        TitleBox.Focus();
    }

    private void ShowEditor(Snippet? snippet, bool isNew = false)
    {
        loading = true;
        try
        {
            editingId = snippet?.Id;
            editingNew = isNew;
            var visible = snippet is not null || isNew;
            EditorScroller.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            EditorActions.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            EditorEmpty.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
            TitleBox.Text = snippet?.Title ?? "";
            CategoryBox.Text = snippet?.Category ?? (filter is AllFilter or FavoritesFilter ? "" : filter);
            AbbreviationBox.Text = snippet?.Abbreviation ?? "";
            KeywordsBox.Text = snippet is null ? "" : SnippetRules.FormatKeywords(snippet.Keywords);
            ContentBox.Text = snippet?.Content ?? "";
            FavoriteToggle.IsChecked = snippet?.IsFavorite ?? filter == FavoritesFilter;
            CopyButton.IsEnabled = snippet is not null;
            DeleteButton.IsEnabled = snippet is not null && !store.IsReadOnly;
            SaveButton.Content = isNew ? "Créer" : "Enregistrer";
            ShowErrors([]);
            dirty = false;
        }
        finally { loading = false; }
    }

    private void MarkDirty()
    {
        if (loading) return;
        dirty = true;
        Errors.Visibility = Visibility.Collapsed;
    }

    private SnippetDraft Draft() => new(
        TitleBox.Text, ContentBox.Text, SnippetRules.ParseKeywords(KeywordsBox.Text),
        AbbreviationBox.Text, CategoryBox.Text, FavoriteToggle.IsChecked == true);

    private void Save()
    {
        if (!dirty && !editingNew)
        {
            Status.Text = "Aucune modification à enregistrer.";
            return;
        }
        if (SaveQuietly()) Status.Text = store.LastSaveError ?? "Extrait enregistré sur cet ordinateur.";
    }

    /// <summary>Saves the editor if it changed; false (with the errors shown) when it could not.</summary>
    private bool SaveQuietly()
    {
        if (!dirty) return true;
        if (editingNew && string.IsNullOrWhiteSpace(ContentBox.Text) && string.IsNullOrWhiteSpace(TitleBox.Text))
        {
            // An untouched new snippet is simply dropped.
            dirty = false;
            return true;
        }
        var change = editingNew || editingId is null ? store.Add(Draft()) : store.Update(editingId.Value, Draft());
        if (!change.Succeeded)
        {
            ShowErrors(change.Errors);
            return false;
        }
        editingId = change.Snippet!.Id;
        editingNew = false;
        dirty = false;
        SaveButton.Content = "Enregistrer";
        CopyButton.IsEnabled = DeleteButton.IsEnabled = true;
        RefreshList();
        return true;
    }

    private void ShowErrors(IReadOnlyList<string> errors)
    {
        Errors.Text = string.Join("\n", errors.Select(error => "• " + error));
        Errors.Visibility = errors.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void CopyCurrent()
    {
        if (editingId is not { } id || store.Get(id) is not { } snippet) return;
        try
        {
            Clipboard.SetText(SnippetText.Prepare(snippet.Content, DateTimeOffset.Now, module.ReadClipboardText));
            store.RecordUse(id);
            Status.Text = $"« {snippet.Title} » est copié dans le presse-papiers.";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Status.Text = "Le presse-papiers est occupé par une autre application. Réessayez.";
        }
    }

    private void DeleteCurrent()
    {
        if (editingId is not { } id) return;
        lastDeleted = store.Delete(id);
        if (lastDeleted is null) return;
        dirty = false;
        editingId = null;
        Status.Text = $"« {lastDeleted.Title} » est supprimé.";
        UndoButton.Visibility = Visibility.Visible;
        RefreshList();
        if (SnippetList.Items.Count > 0) SnippetList.SelectedIndex = 0;
        else ShowEditor(null);
    }

    private void UndoDelete()
    {
        UndoButton.Visibility = Visibility.Collapsed;
        if (lastDeleted is not { } restored || !store.Restore(restored)) return;
        lastDeleted = null;
        Status.Text = $"« {restored.Title} » est restauré.";
        Select(restored.Id);
    }

    private void SetReadOnly()
    {
        foreach (var box in new[] { TitleBox, CategoryBox, AbbreviationBox, KeywordsBox, ContentBox }) box.IsReadOnly = true;
        FavoriteToggle.IsEnabled = SaveButton.IsEnabled = DeleteButton.IsEnabled = NewButton.IsEnabled = ImportButton.IsEnabled = false;
    }

    // MARK: import, export, expansion

    private void Import()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Importer des extraits (PleyCompanion ou « Export Snippets » de Raycast)",
            Filter = "Extraits JSON (*.json)|*.json|Tous les fichiers (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > SnippetExchange.MaxImportBytes)
            {
                Status.Text = "Le fichier est trop volumineux (plus de 10 Mo).";
                return;
            }
            var file = SnippetExchange.Parse(File.ReadAllBytes(dialog.FileName));
            if (file.Error is { } error)
            {
                Status.Text = error;
                Status.ToolTip = error;
                return;
            }
            var report = store.Import(file.Drafts);
            // What was skipped, then what a Raycast import could not keep exactly ({cursor}, date formats…).
            var details = report.Rejected.Concat(file.Notes).ToList();
            Status.Text = details.Count > 0 ? report.Summary + " Survolez ce message pour le détail." : report.Summary;
            Status.ToolTip = details.Count == 0 ? null : string.Join("\n", details);
            AppLog.Write($"snippets: import added {report.Added}, {report.Duplicates} duplicates, {report.Rejected.Count} rejected");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status.Text = "Le fichier n’a pas pu être lu.";
        }
    }

    private void Export()
    {
        if (dirty && !SaveQuietly()) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exporter les extraits",
            Filter = "Extraits JSON (*.json)|*.json",
            FileName = SnippetExchange.SuggestedFileName(DateTimeOffset.Now),
            AddExtension = true,
            DefaultExt = ".json",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var snippets = store.All;
            AtomicFile.WriteAllBytes(dialog.FileName, SnippetExchange.Export(snippets));
            Status.Text = snippets.Count == 1 ? "1 extrait exporté." : $"{snippets.Count} extraits exportés.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status.Text = "Le fichier n’a pas pu être écrit à cet emplacement.";
        }
    }

    private void ToggleExpansion()
    {
        var on = ExpansionToggle.IsChecked == true;
        module.ExpansionEnabled = on;
        Status.Text = on
            ? "Expansion activée : tapez une abréviation dans une zone de texte pour la remplacer. Jamais dans un champ de mot de passe."
            : "Expansion désactivée.";
    }

    // MARK: keys and closing

    private void OnKey(object sender, KeyEventArgs e)
    {
        var control = Keyboard.Modifiers == ModifierKeys.Control;
        if (control && e.Key == Key.S) { Save(); e.Handled = true; }
        else if (control && e.Key == Key.N) { StartNew(); e.Handled = true; }
        else if (control && e.Key == Key.F) { Search.Focus(); Search.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.Escape)
        {
            if (Search.IsKeyboardFocused && Search.Text.Length > 0) Search.Clear();
            else Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && Search.IsKeyboardFocused && SnippetList.Items.Count > 0)
        {
            SnippetList.SelectedIndex = Math.Max(0, SnippetList.SelectedIndex);
            (SnippetList.ItemContainerGenerator.ContainerFromIndex(SnippetList.SelectedIndex) as UIElement)?.Focus();
            e.Handled = true;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (closeAnyway || !dirty || SaveQuietly()) return;
        // One chance to fix the errors shown; closing again leaves without saving.
        e.Cancel = true;
        closeAnyway = true;
        Status.Text = "Cet extrait n’est pas enregistré. Corrigez-le, ou fermez de nouveau pour abandonner la modification.";
    }

    private void AppearanceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast))
            Dispatcher.InvokeAsync(() => PleyAppearance.Apply(this));
    }
}
