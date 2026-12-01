// One Pley note as a floating window: moved by its header, resized from its edges, pinned above other applications,
// opaque, semi-transparent or transparent, with its own font and text size. The text is a normal text box: select,
// edit and copy as anywhere else. Every change is saved a moment later (PleyNotesStore); closing keeps the note,
// deleting asks first and sends it to the bin for 30 days.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Notes;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Notes;

internal sealed class NoteWindow : Window
{
    private readonly PleyNotesStore store;
    private readonly NoteWindowManager manager;
    private readonly Border frame;
    private readonly Border header;
    private readonly TextBox titleBox;
    private readonly TextBlock titlePlaceholder;
    private readonly TextBox contentBox;
    private readonly TextBlock contentPlaceholder;
    private readonly Button keepButton;
    private readonly Button pinButton;
    private readonly TextBlock pinGlyph;
    private readonly Border confirmBar;
    private readonly Border notice;
    private readonly TextBlock noticeText;
    private NoteWindowState state;
    /// <summary>True while the window writes the store's text into its boxes, so that is not taken for typing.</summary>
    private bool applying;
    private bool closingFromButton;
    private string? appliedFont;

    public string NoteId { get; }

    public NoteWindow(PleyNotesStore store, NoteWindowManager manager, PleyNote note, Preferences preferences)
    {
        this.store = store;
        this.manager = manager;
        NoteId = note.Id;
        state = note.Window;

        var assembly = typeof(NoteWindow).Assembly.GetName().Name;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/{assembly};component/Theme/PleyPremium.xaml") });
        PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        MinWidth = NoteWindowState.MinimumWidth;
        MinHeight = NoteWindowState.MinimumHeight;
        FontFamily = (FontFamily)FindResource("Pley.Font");
        UseLayoutRounding = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12), UseAeroCaptionButtons = false,
        });

        // MARK: Header

        titleBox = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            MaxLength = 200,
        };
        titleBox.SetResourceReference(ForegroundProperty, "Pley.Text");
        titleBox.SetResourceReference(TextBoxBase.CaretBrushProperty, "Pley.Accent");
        titleBox.SetResourceReference(TextBoxBase.SelectionBrushProperty, "Pley.Accent");
        AutomationProperties.SetName(titleBox, "Titre de la note");
        titlePlaceholder = Placeholder("Titre", 14);
        titlePlaceholder.FontWeight = FontWeights.SemiBold;
        titlePlaceholder.VerticalAlignment = VerticalAlignment.Center;
        var titleGrid = new Grid { Margin = new Thickness(14, 0, 6, 0) };
        titleGrid.Children.Add(titleBox);
        titleGrid.Children.Add(titlePlaceholder);

        keepButton = IconButton("", "Garder cette réponse dans vos notes", (_, _) => { store.Keep(NoteId); UpdateChrome(); });
        pinGlyph = new TextBlock();
        pinButton = IconButton("", "Épingler au-dessus des autres applications", (_, _) => TogglePin(), pinGlyph);
        var backgroundButton = IconButton("", "Fond de la note", (sender, _) => ShowBackgroundMenu((Button)sender));
        var fontButton = IconButton("", "Police et taille du texte", (sender, _) => ShowFontMenu((Button)sender));
        var moreButton = IconButton("", "Plus d’actions", (sender, _) => ShowMoreMenu((Button)sender));
        var closeButton = IconButton("", "Fermer (la note est gardée)", (_, _) => CloseNote());
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in new[] { keepButton, pinButton, backgroundButton, fontButton, moreButton, closeButton }) buttons.Children.Add(button);
        var headerDock = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right);
        headerDock.Children.Add(buttons);
        headerDock.Children.Add(titleGrid);
        header = new Border { Height = 40, Background = Brushes.Transparent, Child = headerDock };
        header.MouseLeftButtonDown += (_, eventArgs) =>
        {
            if (eventArgs.OriginalSource is DependencyObject source && IsInside<TextBox>(source)) return;
            if (eventArgs.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch (InvalidOperationException) { } }
        };

        // MARK: Text

        contentBox = new TextBox
        {
            AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(12, 4, 12, 12),
        };
        contentBox.SetResourceReference(ForegroundProperty, "Pley.Text");
        contentBox.SetResourceReference(TextBoxBase.CaretBrushProperty, "Pley.Accent");
        contentBox.SetResourceReference(TextBoxBase.SelectionBrushProperty, "Pley.Accent");
        AutomationProperties.SetName(contentBox, "Texte de la note");
        contentPlaceholder = Placeholder("Écrivez ici…", NoteWindowState.DefaultFontSize);
        contentPlaceholder.VerticalAlignment = VerticalAlignment.Top;
        contentPlaceholder.Margin = new Thickness(16, 5, 16, 0);
        var contentGrid = new Grid();
        contentGrid.Children.Add(contentBox);
        contentGrid.Children.Add(contentPlaceholder);

        // MARK: Bars

        noticeText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        noticeText.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        notice = new Border { Padding = new Thickness(14, 8, 14, 8), Child = noticeText, Visibility = Visibility.Collapsed };
        notice.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");

        var confirmText = new TextBlock
        {
            Text = "Supprimer cette note ? Elle reste 30 jours dans la corbeille (tapez « corbeille » dans Alt + Espace).",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        };
        confirmText.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text");
        var cancelDelete = TextButton("Annuler", (_, _) => confirmBar!.Visibility = Visibility.Collapsed);
        var confirmDelete = TextButton("Supprimer", (_, _) => DeleteNote());
        confirmDelete.Margin = new Thickness(6, 0, 0, 0);
        var confirmButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        confirmButtons.Children.Add(cancelDelete);
        confirmButtons.Children.Add(confirmDelete);
        var confirmDock = new DockPanel();
        DockPanel.SetDock(confirmButtons, Dock.Right);
        confirmDock.Children.Add(confirmButtons);
        confirmDock.Children.Add(confirmText);
        confirmBar = new Border { Padding = new Thickness(14, 8, 10, 8), Child = confirmDock, Visibility = Visibility.Collapsed };
        confirmBar.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(header, 0);
        Grid.SetRow(notice, 1);
        Grid.SetRow(contentGrid, 2);
        Grid.SetRow(confirmBar, 3);
        layout.Children.Add(header);
        layout.Children.Add(notice);
        layout.Children.Add(contentGrid);
        layout.Children.Add(confirmBar);
        frame = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = layout, ClipToBounds = true };
        frame.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        Content = frame;

        // MARK: Behaviour

        titleBox.TextChanged += (_, _) => { UpdatePlaceholders(); SaveText(); };
        contentBox.TextChanged += (_, _) => { UpdatePlaceholders(); SaveText(); };
        LocationChanged += (_, _) => SaveBounds();
        SizeChanged += (_, _) => SaveBounds();
        MouseEnter += (_, _) => UpdateChrome();
        MouseLeave += (_, _) => UpdateChrome();
        PreviewKeyDown += OnKey;
        Closing += (_, _) => manager.WindowClosing(this, closingFromButton);
        Deactivated += (_, _) => store.SaveNow();

        Width = state.Width;
        Height = state.Height;
        if (state.Left is { } left && state.Top is { } top) { Left = left; Top = top; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = state.IsPinned;
        Title = note.DisplayTitle;
        ApplyFromStore(note);
        if (store.LoadWarning is { } warning) ShowNotice(warning);
    }

    // MARK: - From the store

    /// <summary>The note changed elsewhere (a spoken « ajoute à la note », a newer answer): show it, keeping the caret if possible.</summary>
    public void ApplyFromStore(PleyNote note)
    {
        applying = true;
        try
        {
            if (titleBox.Text != note.Title) titleBox.Text = note.Title;
            if (contentBox.Text != note.Content)
            {
                var caret = contentBox.CaretIndex;
                var wasAtEnd = caret >= contentBox.Text.Length;
                contentBox.Text = note.Content;
                contentBox.CaretIndex = wasAtEnd ? contentBox.Text.Length : Math.Min(caret, contentBox.Text.Length);
                if (wasAtEnd) contentBox.ScrollToEnd();
            }
        }
        finally { applying = false; }
        Title = note.DisplayTitle;
        state = note.Window;
        Topmost = state.IsPinned;
        var font = NoteFonts.Find(state.Font);
        if (appliedFont != font.Id)
        {
            appliedFont = font.Id;
            contentBox.FontFamily = new FontFamily(font.Families);
            contentPlaceholder.FontFamily = contentBox.FontFamily;
        }
        contentBox.FontSize = state.FontSize;
        contentPlaceholder.FontSize = state.FontSize;
        UpdatePlaceholders();
        UpdateChrome();
    }

    public void FocusText()
    {
        if (titleBox.Text.Length == 0 && contentBox.Text.Length == 0) { contentBox.Focus(); return; }
        contentBox.Focus();
        contentBox.CaretIndex = contentBox.Text.Length;
    }

    // MARK: - Saving

    private void SaveText()
    {
        if (applying) return;
        store.Edit(NoteId, titleBox.Text, contentBox.Text);
        Title = PleyNote.TitleFor(titleBox.Text, contentBox.Text);
    }

    private void SaveBounds()
    {
        if (!IsLoaded || WindowState != WindowState.Normal) return;
        state = state with { Left = Left, Top = Top, Width = ActualWidth, Height = ActualHeight };
        store.SetWindow(NoteId, state);
    }

    private void SaveState(NoteWindowState updated)
    {
        state = updated;
        store.SetWindow(NoteId, updated);
        if (store.Find(NoteId) is { } note) ApplyFromStore(note);
    }

    // MARK: - Actions

    private void TogglePin() => SaveState(state with { IsPinned = !state.IsPinned });

    private void CloseNote()
    {
        closingFromButton = true;
        Close();
    }

    private void DeleteNote()
    {
        closingFromButton = true;
        Close();
        store.MoveToBin(NoteId);
    }

    private void ChangeFontSize(double step) =>
        SaveState(state with { FontSize = step == 0 ? NoteWindowState.DefaultFontSize : Math.Clamp(state.FontSize + step, NoteWindowState.MinimumFontSize, NoteWindowState.MaximumFontSize) });

    private void OnKey(object sender, KeyEventArgs eventArgs)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (eventArgs.Key)
        {
            case Key.W: CloseNote(); break;
            case Key.N: manager.CreateAndOpen(); break;
            case Key.P: TogglePin(); break;
            case Key.OemPlus or Key.Add: ChangeFontSize(1); break;
            case Key.OemMinus or Key.Subtract: ChangeFontSize(-1); break;
            case Key.D0 or Key.NumPad0: ChangeFontSize(0); break;
            default: return;
        }
        eventArgs.Handled = true;
    }

    private void ShowBackgroundMenu(Button anchor)
    {
        var menu = Menu();
        foreach (var (mode, label) in new[]
        {
            (NoteBackground.Opaque, "Fond opaque"),
            (NoteBackground.Translucent, "Fond semi-transparent"),
            (NoteBackground.Transparent, "Fond transparent"),
        })
        {
            var item = MenuItem(label, () => SaveState(state with { Background = mode }));
            item.IsCheckable = true;
            item.IsChecked = state.Background == mode;
            menu.Items.Add(item);
        }
        Open(menu, anchor);
    }

    private void ShowFontMenu(Button anchor)
    {
        var menu = Menu();
        foreach (var font in NoteFonts.Choices)
        {
            var choice = font;
            var item = MenuItem(font.Label, () => SaveState(state with { Font = choice.Id }));
            item.IsCheckable = true;
            item.IsChecked = state.Font == font.Id;
            item.FontFamily = new FontFamily(font.Families);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator { Margin = new Thickness(6, 3, 6, 3) });
        menu.Items.Add(MenuItem("Agrandir le texte", () => ChangeFontSize(1), "Ctrl + +"));
        menu.Items.Add(MenuItem("Réduire le texte", () => ChangeFontSize(-1), "Ctrl + −"));
        menu.Items.Add(MenuItem($"Taille par défaut ({NoteWindowState.DefaultFontSize:0})", () => ChangeFontSize(0), "Ctrl + 0"));
        Open(menu, anchor);
    }

    private void ShowMoreMenu(Button anchor)
    {
        var menu = Menu();
        menu.Items.Add(MenuItem("Nouvelle note", () => manager.CreateAndOpen(), "Ctrl + N"));
        menu.Items.Add(MenuItem("Copier tout le texte", () =>
        {
            try { Clipboard.SetText(contentBox.Text.Length == 0 ? titleBox.Text : contentBox.Text); }
            catch (System.Runtime.InteropServices.ExternalException error) { AppLog.Write($"notes: copy failed: {error.Message}"); }
        }));
        menu.Items.Add(MenuItem(state.IsPinned ? "Ne plus épingler" : "Épingler au premier plan", TogglePin, "Ctrl + P"));
        menu.Items.Add(new Separator { Margin = new Thickness(6, 3, 6, 3) });
        menu.Items.Add(MenuItem("Supprimer la note…", () => confirmBar.Visibility = Visibility.Visible));
        Open(menu, anchor);
    }

    private void ShowNotice(string text)
    {
        noticeText.Text = text;
        notice.Visibility = Visibility.Visible;
    }

    // MARK: - Look

    private void UpdatePlaceholders()
    {
        titlePlaceholder.Visibility = titleBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        contentPlaceholder.Visibility = contentBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateChrome()
    {
        var note = store.Find(NoteId);
        keepButton.Visibility = note is { IsKept: false } ? Visibility.Visible : Visibility.Collapsed;
        pinGlyph.Text = state.IsPinned ? "" : "";
        pinGlyph.SetResourceReference(TextBlock.ForegroundProperty, state.IsPinned ? "Pley.Accent" : "Pley.Text.Secondary");
        ToolTipService.SetToolTip(pinButton, state.IsPinned ? "Ne plus épingler" : "Épingler au-dessus des autres applications");
        AutomationProperties.SetName(pinButton, state.IsPinned ? "Ne plus épingler" : "Épingler");

        // High contrast always gets an opaque system background, whatever the note's choice.
        var surface = SystemParameters.HighContrast ? SystemColors.WindowColor
            : (FindResource("Pley.Surface") as SolidColorBrush)?.Color ?? Color.FromRgb(0x17, 0x16, 0x1E);
        var opacity = SystemParameters.HighContrast ? 1.0 : state.Background switch
        {
            NoteBackground.Translucent => 0.78,
            // Not quite 0: a fully transparent pixel would let clicks through to the window below.
            NoteBackground.Transparent => IsMouseOver ? 0.35 : 0.01,
            _ => 1.0,
        };
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(opacity * 255), surface.R, surface.G, surface.B));
        brush.Freeze();
        frame.Background = brush;
        var transparent = state.Background == NoteBackground.Transparent && !SystemParameters.HighContrast;
        frame.BorderThickness = new Thickness(transparent && !IsMouseOver ? 0 : 1);
        header.Opacity = transparent && !IsMouseOver ? 0.0 : 1.0;
    }

    // MARK: - Pieces

    private TextBlock Placeholder(string text, double size)
    {
        var block = new TextBlock { Text = text, FontSize = size, IsHitTestVisible = false };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        block.Opacity = 0.7;
        return block;
    }

    private Button IconButton(string glyph, string label, RoutedEventHandler click, TextBlock? glyphBlock = null)
    {
        var text = glyphBlock ?? new TextBlock();
        text.Text = glyph;
        text.FontSize = 13;
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        if (glyphBlock is null) text.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        var button = new Button { Content = text, Width = 28, Height = 28, Margin = new Thickness(1, 0, 1, 0), ToolTip = label, Focusable = true };
        button.Template = IconButtonTemplate();
        AutomationProperties.SetName(button, label);
        button.Click += click;
        return button;
    }

    private Button TextButton(string label, RoutedEventHandler click)
    {
        var button = new Button { Content = label, Style = (Style)FindResource("Pley.QuietButton") };
        button.Click += click;
        return button;
    }

    private static ControlTemplate? iconButtonTemplate;

    private static ControlTemplate IconButtonTemplate()
    {
        if (iconButtonTemplate is not null) return iconButtonTemplate;
        var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        chrome.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        chrome.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        chrome.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = chrome };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Pley.Surface.Hover"), "Chrome"));
        var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Pley.Focus"), "Chrome"));
        template.Triggers.Add(hover);
        template.Triggers.Add(focus);
        template.Seal();
        return iconButtonTemplate = template;
    }

    private ContextMenu Menu() => new()
    {
        Style = (Style)FindResource("Pley.Menu"),
        ItemContainerStyle = (Style)FindResource("Pley.MenuItem"),
    };

    private static MenuItem MenuItem(string header, Action run, string? gesture = null)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
        item.Click += (_, _) => run();
        return item;
    }

    private static void Open(ContextMenu menu, UIElement anchor)
    {
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private static bool IsInside<T>(DependencyObject element) where T : DependencyObject
    {
        for (var current = element; current is not null; current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (current is T) return true;
        return false;
    }
}
