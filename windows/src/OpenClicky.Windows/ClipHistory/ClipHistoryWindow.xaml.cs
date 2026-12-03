//
//  ClipHistoryWindow.xaml.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  The history window: search and list on the left, a preview on the right (the whole text, the image,
//  the file paths), the settings instead of the preview when « Réglages » is on. Entrée copies,
//  Ctrl + P pins, Suppr removes, Ctrl + F searches, Échap closes. « Tout effacer… » asks once more
//  in the button itself before it empties the history. Images are decrypted off the UI thread.
//  Nothing animates; high contrast comes from PleyAppearance.
//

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
using OpenClicky.Core.ClipHistory;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.ClipHistory;

public partial class ClipHistoryWindow : Window
{
    /// <summary>One row of the list (bound by name in the XAML).</summary>
    public sealed record Row(Guid Id, string Title, string Detail, string Glyph);

    private static readonly TimeSpan ClearConfirmWindow = TimeSpan.FromSeconds(5);

    private readonly ClipHistoryModule module;
    private readonly ClipHistoryStore store;
    private readonly DispatcherTimer clearTimer;
    private IReadOnlyList<ClipSearch.Entry>? index;
    private CancellationTokenSource? imageLoad;
    private bool clearArmed;
    private int retention;
    private int maxItems;

    internal ClipHistoryWindow(ClipHistoryModule module)
    {
        InitializeComponent();
        this.module = module;
        store = module.Store;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 46, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"), UseAeroCaptionButtons = false,
        });
        PleyAppearance.Apply(this);
        SystemParameters.StaticPropertyChanged += AppearanceChanged;

        clearTimer = new DispatcherTimer { Interval = ClearConfirmWindow };
        clearTimer.Tick += (_, _) => DisarmClear();

        Search.TextChanged += (_, _) => { SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden; RefreshList(); };
        ClipList.SelectionChanged += (_, _) => ShowPreview();
        ClipList.MouseDoubleClick += (_, _) => CopyCurrent();
        CopyButton.Click += (_, _) => CopyCurrent();
        PinButton.Click += (_, _) => TogglePin();
        DeleteButton.Click += (_, _) => DeleteCurrent();
        ClearButton.Click += (_, _) => ClearAll();
        SettingsToggle.Click += (_, _) => ShowSettings(SettingsToggle.IsChecked == true);
        SaveSettingsButton.Click += (_, _) => SaveSettings();
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        CloseButton.Click += (_, _) => Close();
        PreviewKeyDown += OnKey;
        store.Changed += OnStoreChanged;
        module.Loaded += OnModuleLoaded;
        Closed += (_, _) =>
        {
            store.Changed -= OnStoreChanged;
            module.Loaded -= OnModuleLoaded;
            SystemParameters.StaticPropertyChanged -= AppearanceChanged;
            clearTimer.Stop();
            imageLoad?.Cancel();
            imageLoad?.Dispose();
        };

        RefreshList();
        if (ClipList.Items.Count > 0) ClipList.SelectedIndex = 0;
        else ShowPreview();
        Loaded += (_, _) => Search.Focus();
    }

    /// <summary>Selects a copy (from the launcher's « Aperçu complet »).</summary>
    public void Select(Guid id)
    {
        if (SettingsToggle.IsChecked == true)
        {
            SettingsToggle.IsChecked = false;
            ShowSettings(false);
        }
        if (Search.Text.Length > 0) Search.Text = "";
        var row = ClipList.Items.OfType<Row>().FirstOrDefault(candidate => candidate.Id == id);
        if (row is null) return;
        ClipList.SelectedItem = row;
        ClipList.ScrollIntoView(row);
    }

    internal int RowCount => ClipList.Items.Count;

    // MARK: the list

    private void OnModuleLoaded() => Dispatcher.BeginInvoke(RefreshList);

    private void OnStoreChanged() => Dispatcher.BeginInvoke(() =>
    {
        index = null;
        RefreshList();
    });

    private void RefreshList()
    {
        var selected = (ClipList.SelectedItem as Row)?.Id;
        index ??= ClipSearch.Index(store.Items);
        var now = DateTimeOffset.Now;
        var rows = ClipSearch.Search(index, Search.Text)
            .Select(match => ToRow(match.Item, now))
            .ToList();
        ClipList.ItemsSource = rows;
        var keep = rows.FirstOrDefault(row => row.Id == selected);
        if (keep is not null) ClipList.SelectedItem = keep;
        else if (rows.Count > 0) ClipList.SelectedIndex = 0;
        ListEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ListEmpty.Text = !module.IsLoaded ? "Chargement de l’historique…"
            : store.Count == 0 ? "Aucune copie pour l’instant." : "Aucune copie ne correspond.";
        UpdateStatus();
        ShowPreview();
    }

    private static Row ToRow(ClipItem item, DateTimeOffset now)
    {
        var parts = new List<string> { item.KindLabel };
        if (item.SourceName is { Length: > 0 } source) parts.Add(source);
        parts.Add(ClipLauncherProvider.When(item.CopiedAt, now));
        return new Row(item.Id, item.Title, string.Join(" · ", parts), item.Glyph);
    }

    private void UpdateStatus()
    {
        var settings = module.Settings;
        var pinned = store.Items.Count(item => item.Pinned);
        var count = store.Count;
        var summary = count == 0 ? "Historique vide" : count == 1 ? "1 copie" : $"{count} copies";
        if (pinned > 0) summary += pinned == 1 ? ", dont 1 épinglée" : $", dont {pinned} épinglées";
        var state = !settings.Enabled ? "Enregistrement en pause."
            : $"Conservation : {ClipHistorySettings.RetentionLabel(settings.RetentionDays).ToLowerInvariant()}, {settings.MaxItems} copies au plus.";
        if (store.IsReadOnly) state = "Historique en lecture seule (fichier d’une version plus récente ou illisible) : rien n’y est enregistré.";
        Status.Text = $"{summary}. {state} Dans Alt + Espace : « pp » puis un mot.";
    }

    // MARK: the preview

    private ClipItem? Current => ClipList.SelectedItem is Row row ? store.Get(row.Id) : null;

    private void ShowPreview()
    {
        imageLoad?.Cancel();
        imageLoad?.Dispose();
        imageLoad = null;
        var item = Current;
        var hasItem = item is not null;
        PreviewEmpty.Visibility = hasItem ? Visibility.Collapsed : Visibility.Visible;
        PreviewTitle.Visibility = PreviewFacts.Visibility = PreviewActions.Visibility = hasItem ? Visibility.Visible : Visibility.Collapsed;
        PreviewText.Visibility = hasItem && item!.Kind != ClipKind.Image ? Visibility.Visible : Visibility.Collapsed;
        PreviewImageFrame.Visibility = hasItem && item!.Kind == ClipKind.Image ? Visibility.Visible : Visibility.Collapsed;
        PreviewImage.Source = null;
        if (item is null)
        {
            PreviewText.Text = "";
            return;
        }
        PreviewTitle.Text = item.Title;
        var facts = new List<string> { item.KindLabel };
        if (item.SourceName is { Length: > 0 } source) facts.Add($"depuis {source}");
        facts.Add($"copié {ClipLauncherProvider.When(item.CopiedAt, DateTimeOffset.Now)}");
        if (item.CopyCount > 1) facts.Add($"{item.CopyCount} fois");
        if (item.Pinned) facts.Add("épinglé");
        PreviewFacts.Text = string.Join(" · ", facts);
        PinButton.Content = item.Pinned ? "Désépingler" : "Épingler";
        PinButton.IsEnabled = DeleteButton.IsEnabled = !store.IsReadOnly;
        if (item.Kind == ClipKind.Image) LoadImage(item.Id);
        else PreviewText.Text = item.PreviewText(50_000);
    }

    private void LoadImage(Guid id)
    {
        var cancellation = new CancellationTokenSource();
        imageLoad = cancellation;
        var token = cancellation.Token;
        _ = Task.Run(() =>
        {
            var png = store.ReadImage(id);
            if (png is null || token.IsCancellationRequested) return null;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 1400;
            image.StreamSource = new MemoryStream(png);
            image.EndInit();
            image.Freeze();
            return image;
        }, token).ContinueWith(task =>
        {
            if (token.IsCancellationRequested) return;
            if (task.IsCompletedSuccessfully && task.Result is { } image) PreviewImage.Source = image;
            else Status.Text = "L’image n’a pas pu être lue.";
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // MARK: actions

    private void CopyCurrent()
    {
        if (Current is not { } item) return;
        var copied = module.Copy(item);
        Status.Text = copied ? "Copié dans le presse-papiers." : "Le presse-papiers est occupé par une autre application : rien n’a été copié.";
    }

    private void TogglePin()
    {
        if (Current is not { } item || store.IsReadOnly) return;
        store.SetPinned(item.Id, !item.Pinned);
        Status.Text = item.Pinned ? "Copie désépinglée." : "Copie épinglée : elle restera dans l’historique.";
    }

    private void DeleteCurrent()
    {
        if (Current is not { } item || store.IsReadOnly) return;
        var position = ClipList.SelectedIndex;
        store.Delete(item.Id);
        Dispatcher.InvokeAsync(() =>
        {
            if (ClipList.Items.Count > 0) ClipList.SelectedIndex = Math.Min(position, ClipList.Items.Count - 1);
            Status.Text = "Copie supprimée de l’historique.";
        }, DispatcherPriority.Background);
    }

    private void ClearAll()
    {
        if (store.IsReadOnly) return;
        if (!clearArmed)
        {
            clearArmed = true;
            ClearButton.Content = "Confirmer : tout effacer, épinglées comprises";
            ClearButton.Foreground = (Brush)FindResource("Pley.Accent");
            clearTimer.Start();
            return;
        }
        DisarmClear();
        var removed = store.Clear();
        Status.Text = removed == 0 ? "L’historique était déjà vide." : $"Historique effacé ({removed} copie{(removed > 1 ? "s" : "")}).";
    }

    private void DisarmClear()
    {
        clearTimer.Stop();
        clearArmed = false;
        ClearButton.Content = "Tout effacer…";
        ClearButton.ClearValue(ForegroundProperty);
    }

    // MARK: settings

    private void ShowSettings(bool show)
    {
        SettingsPane.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        PreviewPane.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        if (show) LoadSettings();
    }

    private void LoadSettings()
    {
        var settings = module.Settings;
        EnabledToggle.IsChecked = settings.Enabled;
        ImagesToggle.IsChecked = settings.KeepImages;
        SecretsToggle.IsChecked = settings.SkipSecrets;
        PrivateToggle.IsChecked = settings.SkipPrivateBrowsing;
        retention = settings.RetentionDays;
        maxItems = settings.MaxItems;
        FillChoices(RetentionChoices, WithCurrent(ClipHistorySettings.RetentionChoices, retention),
            value => ClipHistorySettings.RetentionLabel(value), () => retention, value => retention = value);
        FillChoices(MaxItemsChoices, WithCurrent(ClipHistorySettings.MaxItemsChoices, maxItems),
            value => value.ToString(), () => maxItems, value => maxItems = value);
        ExcludedBox.Text = string.Join(Environment.NewLine, settings.ExcludedApps);
        RecentApps.Children.Clear();
        foreach (var app in store.Items.Select(item => item.SourceApp).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
                     .Where(app => !ClipCapturePolicy.IsExcluded(app, settings, module.ScreenExcluded)).Take(8))
        {
            var button = new Button { Content = "+ " + app, Style = (Style)FindResource("Clips.Chip"), Tag = app };
            AutomationProperties.SetName(button, $"Ignorer {app}");
            button.Click += (_, _) =>
            {
                ExcludedBox.Text = (ExcludedBox.Text.TrimEnd() + Environment.NewLine + app).Trim();
                RecentApps.Children.Remove(button);
            };
            RecentApps.Children.Add(button);
        }
        AlwaysIgnored.Text = "Toujours ignorés : les copies que Windows marque comme privées (gestionnaires de mots de passe), "
            + "les gestionnaires de mots de passe connus (" + string.Join(", ", ClipHistorySettings.AlwaysExcludedApps.Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase).Take(8)) + "…) "
            + "et les applications que l’écran ne regarde jamais (Confidentialité).";
    }

    /// <summary>The offered choices, plus the current value when it is not one of them (set by hand in preferences.json).</summary>
    private static IReadOnlyList<int> WithCurrent(IReadOnlyList<int> choices, int current) =>
        choices.Contains(current) ? choices : choices.Append(current).ToList();

    private void FillChoices(WrapPanel panel, IReadOnlyList<int> values, Func<int, string> label, Func<int> current, Action<int> choose)
    {
        panel.Children.Clear();
        foreach (var value in values)
        {
            var button = new ToggleButton
            {
                Content = label(value), Tag = value, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(12, 5, 12, 5),
                IsChecked = value == current(), Cursor = Cursors.Hand,
                Style = (Style)FindResource("Clips.ChoiceChip"),
            };
            button.Click += (_, _) =>
            {
                choose(value);
                foreach (var other in panel.Children.OfType<ToggleButton>()) other.IsChecked = (int)other.Tag == value;
            };
            panel.Children.Add(button);
        }
    }

    private void SaveSettings()
    {
        var apps = ExcludedBox.Text.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var changed = new ClipHistorySettings(
            EnabledToggle.IsChecked == true, retention, maxItems, ImagesToggle.IsChecked == true,
            SecretsToggle.IsChecked == true, PrivateToggle.IsChecked == true, ClipHistorySettings.CleanApps(apps));
        module.SaveSettings(changed);
        ExcludedBox.Text = string.Join(Environment.NewLine, changed.ExcludedApps);
        Status.Text = changed.Enabled ? "Réglages enregistrés." : "Réglages enregistrés : l’enregistrement des copies est en pause.";
    }

    // MARK: keys

    private void OnKey(object sender, KeyEventArgs e)
    {
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var inPreviewText = PreviewText.IsKeyboardFocusWithin || ExcludedBox.IsKeyboardFocusWithin;
        switch (e.Key)
        {
            case Key.Escape:
                if (clearArmed) DisarmClear();
                else Close();
                e.Handled = true;
                break;
            case Key.F when control:
                Search.Focus();
                Search.SelectAll();
                e.Handled = true;
                break;
            case Key.P when control:
                TogglePin();
                e.Handled = true;
                break;
            case Key.Enter when !inPreviewText && SettingsPane.Visibility != Visibility.Visible:
                CopyCurrent();
                e.Handled = true;
                break;
            case Key.Delete when ClipList.IsKeyboardFocusWithin:
                DeleteCurrent();
                e.Handled = true;
                break;
            case Key.Down or Key.Up when Search.IsKeyboardFocused && ClipList.Items.Count > 0:
                ClipList.SelectedIndex = Math.Clamp(ClipList.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, ClipList.Items.Count - 1);
                ClipList.ScrollIntoView(ClipList.SelectedItem);
                e.Handled = true;
                break;
        }
    }

    private void AppearanceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast))
            Dispatcher.InvokeAsync(() => PleyAppearance.Apply(this));
    }
}
