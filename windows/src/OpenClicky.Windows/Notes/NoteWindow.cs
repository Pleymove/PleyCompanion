// One Pley note as a floating window: moved by its header, resized from its edges, pinned above other applications
// (new notes are, by default), opaque, semi-transparent or transparent, with or without its outline, with its own font,
// text size and text colour. Without a background the text gets a contrasting halo to stay readable on any wallpaper.
// The menus preview a choice while it is hovered or selected with the keyboard. The text is a normal text box: select,
// edit and copy as anywhere else. Every change is saved a moment later (PleyNotesStore); closing keeps the note,
// deleting asks first and sends it to the bin for 30 days.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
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
    private readonly Grid contentGrid;
    private readonly ResourceDictionary theme;
    private readonly bool reduceMotion;
    private NoteWindowState state;
    /// <summary>True while the window writes the store's text into its boxes, so that is not taken for typing.</summary>
    private bool applying;
    private bool closingFromButton;
    private string? appliedFont;
    private readonly Preferences preferences;
    /// <summary>The automatic text is dark because the backdrop around the note is light (no background only).</summary>
    private bool autoDarkText;
    private System.Windows.Threading.DispatcherTimer? backdropTimer;

    public string NoteId { get; }

    /// <summary>The menu opened last by a header button (the Windows probe clicks its items).</summary>
    internal ContextMenu? LastMenu { get; private set; }

    /// <summary>The header's buttons by role, for the Windows probe's real clicks.</summary>
    internal IReadOnlyDictionary<string, Button> HeaderButtons { get; private set; } = new Dictionary<string, Button>();

    /// <summary>« Annuler » in the delete confirmation, and whether that confirmation shows (Windows probe).</summary>
    internal Button? CancelDeleteButton { get; private set; }
    internal bool IsConfirmingDelete => confirmBar.Visibility == Visibility.Visible;

    /// <summary>The outline's thickness on screen (Windows probe).</summary>
    internal double BorderShown => frame.BorderThickness.Left;

    /// <summary>The look on screen: the saved one, or the one a menu previews.</summary>
    internal NoteLook ShownLook { get; private set; } = NoteLook.Default;

    /// <summary>The text's halo (null when the note has a background).</summary>
    internal DropShadowEffect? TextHalo => contentBox.Effect as DropShadowEffect;

    /// <summary>Whether the automatic text is dark over a light backdrop (Windows probe).</summary>
    internal bool AutoTextIsDark => autoDarkText;

    /// <summary>Reads the backdrop now instead of at the next tick (Windows probe).</summary>
    internal void SampleBackdropNow() => SampleBackdrop();

    public NoteWindow(PleyNotesStore store, NoteWindowManager manager, PleyNote note, Preferences preferences)
    {
        this.store = store;
        this.manager = manager;
        this.preferences = preferences;
        NoteId = note.Id;
        state = note.Window;

        var assembly = typeof(NoteWindow).Assembly.GetName().Name;
        theme = new ResourceDictionary { Source = new Uri($"pack://application:,,,/{assembly};component/Theme/PleyPremium.xaml") };
        Resources.MergedDictionaries.Add(theme);
        reduceMotion = preferences.GetBool(DictationSettings.Keys.ReduceAnimation);
        PleyAppearance.Apply(this, reduceMotion);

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
        HeaderButtons = new Dictionary<string, Button>
        {
            ["keep"] = keepButton, ["pin"] = pinButton, ["background"] = backgroundButton,
            ["font"] = fontButton, ["more"] = moreButton, ["close"] = closeButton,
        };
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
        contentGrid = new Grid();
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
        CancelDeleteButton = cancelDelete;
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
        LocationChanged += (_, _) => { SaveBounds(); BackdropSoon(); };
        SizeChanged += (_, _) => { SaveBounds(); BackdropSoon(); };
        MouseEnter += (_, _) => UpdateChrome();
        MouseLeave += (_, _) => UpdateChrome();
        PreviewKeyDown += OnKey;
        Closing += (_, _) => { backdropTimer?.Stop(); manager.WindowClosing(this, closingFromButton); };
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
        UpdatePlaceholders();
        ShowLook(state.Look);
    }

    /// <summary>Puts a look on screen: the saved one, or the one a menu previews (not saved).</summary>
    private void ShowLook(NoteLook look)
    {
        ShownLook = look;
        Topmost = look.IsPinned;
        var font = NoteFonts.Find(look.Font);
        if (appliedFont != font.Id)
        {
            appliedFont = font.Id;
            contentBox.FontFamily = new FontFamily(font.Families);
            contentPlaceholder.FontFamily = contentBox.FontFamily;
        }
        contentBox.FontSize = look.FontSize;
        contentPlaceholder.FontSize = look.FontSize;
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

    private void ToggleBorder() => SaveState(state with { ShowBorder = !state.ShowBorder });

    private void UseLookForNewNotes()
    {
        store.SetNewNoteLook(state.Look);
        ShowNotice("Les prochaines notes auront cette apparence.", TimeSpan.FromSeconds(4));
    }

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
            (NoteBackground.Transparent, "Sans fond (texte détouré)"),
        })
        {
            var choice = mode;
            menu.Items.Add(LookItem(menu, label, state.Background == mode, look => look with { Background = choice }));
        }
        menu.Items.Add(Divider());
        menu.Items.Add(LookItem(menu, "Afficher le contour", state.ShowBorder, look => look with { ShowBorder = !state.ShowBorder }));
        Open(menu, anchor);
    }

    private void ShowFontMenu(Button anchor)
    {
        var menu = Menu();
        menu.Items.Add(Heading("Police"));
        foreach (var font in NoteFonts.Choices)
        {
            var choice = font;
            var item = LookItem(menu, font.Label, state.Font == font.Id, look => look with { Font = choice.Id });
            item.FontFamily = new FontFamily(font.Families);
            menu.Items.Add(item);
        }
        menu.Items.Add(Divider());
        menu.Items.Add(Heading("Couleur du texte"));
        foreach (var color in NoteColors.Choices)
        {
            var choice = color;
            menu.Items.Add(LookItem(menu, color.Label, state.TextColor == color.Id, look => look with { TextColor = choice.Id }, Swatch(color)));
        }
        menu.Items.Add(Divider());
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
        menu.Items.Add(Divider());
        menu.Items.Add(MenuItem("Toujours au premier plan", TogglePin, "Ctrl + P", isChecked: state.IsPinned));
        menu.Items.Add(MenuItem("Afficher le contour", ToggleBorder, isChecked: state.ShowBorder));
        menu.Items.Add(MenuItem("Utiliser cette apparence pour les nouvelles notes", UseLookForNewNotes));
        menu.Items.Add(Divider());
        menu.Items.Add(MenuItem("Supprimer la note…", () => confirmBar.Visibility = Visibility.Visible));
        Open(menu, anchor);
    }

    /// <summary>A checkable look choice: previewed while hovered or selected with the keyboard, saved when chosen.</summary>
    private MenuItem LookItem(ContextMenu menu, string label, bool isCurrent, Func<NoteLook, NoteLook> change, UIElement? icon = null)
    {
        var item = new MenuItem { Header = ItemHeader(label, isCurrent, icon, null), IsCheckable = true, IsChecked = isCurrent };
        AutomationProperties.SetName(item, label);
        item.Click += (_, _) => SaveState(state.WithLook(change(state.Look)));
        void Preview() { if (menu.IsOpen) ShowLook(change(state.Look)); }
        item.MouseEnter += (_, _) => Preview();
        item.GotKeyboardFocus += (_, _) => Preview();
        return item;
    }

    private static UIElement Swatch(NoteColors.Choice color)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Pley.Border");
        if (color.Hex is { } hex) dot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        else dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Pley.Text");
        return dot;
    }

    private static MenuItem Heading(string text)
    {
        var item = new MenuItem { Header = text, IsEnabled = false, FontSize = 11, Padding = new Thickness(12, 6, 12, 2) };
        item.SetResourceReference(ForegroundProperty, "Pley.Text.Secondary");
        return item;
    }

    /// <summary>
    /// A line between groups. It carries a style of its own: WPF would otherwise give it the menu's ItemContainerStyle
    /// (Pley.MenuItem), meant for MenuItem, and throw when the menu opens. That exception is what kept the Texte and «
    /// … » menus of 0.13.0-beta.3 from opening.
    /// </summary>
    private static Separator Divider()
    {
        var style = new Style(typeof(Separator));
        style.Setters.Add(new Setter(MarginProperty, new Thickness(6, 3, 6, 3)));
        style.Setters.Add(new Setter(Separator.BackgroundProperty, new DynamicResourceExtension("Pley.Border")));
        return new Separator { Style = style };
    }

    private System.Windows.Threading.DispatcherTimer? noticeTimer;

    private void ShowNotice(string text, TimeSpan duration)
    {
        ShowNotice(text);
        noticeTimer?.Stop();
        noticeTimer = new System.Windows.Threading.DispatcherTimer { Interval = duration };
        noticeTimer.Tick += (_, _) => { noticeTimer?.Stop(); notice.Visibility = Visibility.Collapsed; };
        noticeTimer.Start();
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
        var look = ShownLook;
        var note = store.Find(NoteId);
        keepButton.Visibility = note is { IsKept: false } ? Visibility.Visible : Visibility.Collapsed;
        pinGlyph.Text = look.IsPinned ? "\uE77A" : "\uE718";
        pinGlyph.SetResourceReference(TextBlock.ForegroundProperty, look.IsPinned ? "Pley.Accent" : "Pley.Text.Secondary");
        var pinLabel = look.IsPinned ? "Ne plus garder au premier plan" : "Toujours au premier plan";
        ToolTipService.SetToolTip(pinButton, pinLabel);
        AutomationProperties.SetName(pinButton, pinLabel);

        var highContrast = SystemParameters.HighContrast;
        // High contrast always gets an opaque system background and system text, whatever the note's choice.
        var surface = highContrast ? SystemColors.WindowColor
            : (FindResource("Pley.Surface") as SolidColorBrush)?.Color ?? Color.FromRgb(0x17, 0x16, 0x1E);
        var transparent = look.Background == NoteBackground.Transparent && !highContrast;
        // A header menu counts as hovering: the header stays visible while its menu is open.
        var hovered = IsMouseOver || LastMenu is { IsOpen: true };
        var opacity = highContrast ? 1.0 : look.Background switch
        {
            NoteBackground.Translucent => 0.78,
            // Not quite 0: a fully transparent pixel would let clicks through to the window below.
            NoteBackground.Transparent => hovered ? 0.35 : 0.01,
            _ => 1.0,
        };
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(opacity * 255), surface.R, surface.G, surface.B));
        brush.Freeze();
        frame.Background = brush;
        frame.BorderThickness = new Thickness(look.ShowBorder || highContrast ? 1 : 0);
        header.Opacity = transparent && !hovered ? 0.0 : 1.0;

        // The text colour, and without a background a halo of the opposite lightness around every letter. Without a
        // background the automatic colour follows the backdrop: dark text over a light page, light text over a dark one.
        var color = NoteColors.Find(look.TextColor);
        var followsBackdrop = transparent && color.Hex is null;
        WatchBackdrop(followsBackdrop);
        if (followsBackdrop && autoDarkText) color = new NoteColors.Choice(NoteColors.DefaultId, "", NoteBackdrop.DarkText);
        Color textColor;
        if (highContrast || color.Hex is null)
        {
            contentBox.SetResourceReference(ForegroundProperty, "Pley.Text");
            titleBox.SetResourceReference(ForegroundProperty, "Pley.Text");
            textColor = (FindResource("Pley.Text") as SolidColorBrush)?.Color ?? Colors.White;
        }
        else
        {
            textColor = (Color)ColorConverter.ConvertFromString(color.Hex);
            var textBrush = new SolidColorBrush(textColor);
            textBrush.Freeze();
            contentBox.Foreground = textBrush;
            titleBox.Foreground = textBrush;
        }
        if (transparent)
        {
            var hex = $"#{textColor.R:X2}{textColor.G:X2}{textColor.B:X2}";
            var halo = NoteColors.Luminance(hex) > 0.35 ? Color.FromRgb(0x0B, 0x0A, 0x10) : Colors.White;
            // Two halos: a tight one that outlines each letter, and a wider one that calms a busy background.
            if (contentBox.Effect is not DropShadowEffect inner || inner.Color != halo)
            {
                contentBox.Effect = Halo(halo, 2.5, 1.0);
                titleBox.Effect = Halo(halo, 2.5, 1.0);
                contentGrid.Effect = Halo(halo, 9, 0.85);
                titleBox.Parent.SetValue(EffectProperty, Halo(halo, 9, 0.85));
            }
        }
        else if (contentBox.Effect is not null)
        {
            contentBox.Effect = null;
            titleBox.Effect = null;
            contentGrid.Effect = null;
            titleBox.Parent.SetValue(EffectProperty, null);
        }
    }

    // MARK: - Backdrop of a note without a background

    private const double BackdropSeconds = 1.5;

    private void WatchBackdrop(bool watch)
    {
        if (!watch)
        {
            backdropTimer?.Stop();
            autoDarkText = false;
            return;
        }
        if (backdropTimer is null)
        {
            backdropTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(BackdropSeconds),
            };
            backdropTimer.Tick += (_, _) =>
            {
                backdropTimer.Interval = TimeSpan.FromSeconds(BackdropSeconds);
                SampleBackdrop();
            };
        }
        if (!backdropTimer.IsEnabled)
        {
            backdropTimer.Start();
            Dispatcher.BeginInvoke(new Action(SampleBackdrop), System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    /// <summary>The note moved or changed size: read the new backdrop shortly, once the move pauses.</summary>
    private void BackdropSoon()
    {
        if (backdropTimer is not { IsEnabled: true }) return;
        backdropTimer.Stop();
        backdropTimer.Interval = TimeSpan.FromMilliseconds(250);
        backdropTimer.Start();
    }

    private void SampleBackdrop()
    {
        if (backdropTimer is not { IsEnabled: true }) return;
        // « Ne pas regarder l’écran » also stops this local reading: the text keeps its colour.
        if (preferences.GetBool(OpenClicky.Core.ScreenUnderstanding.ScreenPrivacySettings.PausedKey)) return;
        if (NoteBackdropSampler.Luminance(this) is not { } luminance) return;
        var dark = NoteBackdrop.WantsDarkText(luminance, autoDarkText);
        if (dark == autoDarkText) return;
        autoDarkText = dark;
        UpdateChrome();
    }

    private static DropShadowEffect Halo(Color color, double blur, double opacity)
    {
        var effect = new DropShadowEffect { Color = color, BlurRadius = blur, ShadowDepth = 0, Opacity = opacity, RenderingBias = RenderingBias.Quality };
        effect.Freeze();
        return effect;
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

    /// <summary>
    /// A header menu. A menu opened by code has no parent to find the window's Pley.* resources through: without the
    /// theme of its own, its background and text stayed unresolved, so it showed nothing and let clicks through
    /// (0.13.0-beta.3, « les boutons en haut à droite ne répondent pas »).
    /// </summary>
    private ContextMenu Menu()
    {
        var menu = new ContextMenu();
        menu.Resources.MergedDictionaries.Add(theme);
        PleyAppearance.Apply(menu, reduceMotion);
        menu.Style = (Style)FindResource("Pley.Menu");
        menu.ItemContainerStyle = (Style)FindResource("Pley.MenuItem");
        // A previewed look goes back to the saved one when the menu closes without a choice.
        menu.Closed += (_, _) => ShowLook(state.Look);
        LastMenu = menu;
        return menu;
    }

    private static MenuItem MenuItem(string header, Action run, string? gesture = null, bool? isChecked = null)
    {
        var item = new MenuItem { Header = ItemHeader(header, isChecked, null, gesture), InputGestureText = gesture ?? "" };
        AutomationProperties.SetName(item, header);
        if (isChecked is { } on) { item.IsCheckable = true; item.IsChecked = on; }
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>
    /// A menu line: a check mark column (Pley.MenuItem draws only the header), an optional icon, the label and the
    /// keyboard shortcut on the right.
    /// </summary>
    private static Grid ItemHeader(string label, bool? isChecked, UIElement? icon, string? gesture)
    {
        var grid = new Grid { MinWidth = 180 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (isChecked == true)
        {
            var check = new TextBlock { Text = "\uE73E", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            check.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
            check.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
            grid.Children.Add(check);
        }
        if (icon is not null)
        {
            icon.SetValue(MarginProperty, new Thickness(0, 0, 8, 0));
            Grid.SetColumn(icon, 1);
            grid.Children.Add(icon);
        }
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);
        if (!string.IsNullOrEmpty(gesture))
        {
            var keys = new TextBlock { Text = gesture, FontSize = 11, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            keys.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
            Grid.SetColumn(keys, 3);
            grid.Children.Add(keys);
        }
        return grid;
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
