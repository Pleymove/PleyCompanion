// Ports the window half of Dictation/UI/DictationWindow.swift: OpenClicky's one window. A Fluent
// NavigationView lists the pages — Dictée, Assistant, the two voice model pages, Island, Fournisseurs IA,
// Confidentialité, Général — in PleyCompanion's graphite and violet look (0.12.7, after Handy's settings), with
// a search over every setting at the top and incognito and the account at the foot. Rows on a page
// open the pages under it (Your words, How it writes and The orb under Dictation; Calendars under
// Island); the back button above the page returns, and the button opposite it picks the appearance. A page
// shown one section at a time (Clicky) opens into its sections in the sidebar while it is the one picked,
// and its page shows just that section, with a Next button to the one after. Every way in
// (Ctrl+, the tray, the island, the orb's menu) goes through Open(section, settingsPage), which
// lands on the page it asks for. The window is reopened rather than recreated, and remembers where
// it was. Closing it stops the Settings tour.

using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Settings;
using WpfUi = Wpf.Ui.Controls;

namespace OpenClicky.Windows.AppWindow;

public sealed class DictationWindow : WpfUi.FluentWindow, IMainWindowActions
{
    /// <summary>Where the window was, in DIPs ("left,top,width,height"), the Mac's frame autosave name.</summary>
    public const string FramePreferenceKey = "openclicky.window.frame";

    public static readonly Size MinimumSize = new(860, 560);

    private readonly MainWindowServices services;
    private readonly SettingsCatalog catalog;
    private readonly SettingsRowFactory rowFactory;
    private readonly AppIconCache icons;
    private readonly MainWindowTheme theme;
    private readonly WpfUi.NavigationView navigation;
    private readonly WpfUi.TextBox searchBox;
    private readonly Dictionary<DictationDestination, WpfUi.NavigationViewItem> sidebarItems = [];
    /// <summary>The sections of pages shown one section at a time, under their page in the sidebar while it is picked.</summary>
    private readonly Dictionary<DictationDestination, WpfUi.NavigationViewItem> sectionItems = [];
    private readonly ContentControl footerAccount = new() { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ContentControl contentHost = new() { Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    /// <summary>The page with its toolbar above it: back on the left, appearance on the right.</summary>
    private readonly Grid pageArea = new();
    private readonly WpfUi.Button backButton;
    private readonly WpfUi.Button appearanceButton;
    private readonly WpfUi.ImageIcon titleBarIcon = new() { Width = 16, Height = 16 };
    private IReadOnlyList<string> shownItemIds = [];
    private string shownKey = "";

    public DictationWindowModel Model { get; } = new();

    public SettingsTourController Tour { get; }

    /// <summary>True: the close button hides the window (it is reopened later). The demo closes it for real.</summary>
    public bool HidesOnClose { get; set; } = true;

    public DictationWindow(MainWindowServices services)
    {
        this.services = services;
        catalog = new SettingsCatalog(services.Settings);
        icons = new AppIconCache(services.FrontmostApp);
        rowFactory = new SettingsRowFactory(services, this);
        Tour = new SettingsTourController(services.Preferences, services.TourPointer, services.TourNarrator);

        Title = AppIdentity.Name;
        ExtendsContentIntoTitleBar = true;
        WindowBackdropType = SystemParameters.HighContrast ? WpfUi.WindowBackdropType.Mica : WpfUi.WindowBackdropType.None;
        WindowCornerPreference = WpfUi.WindowCornerPreference.Round;
        MinWidth = MinimumSize.Width;
        MinHeight = MinimumSize.Height;
        theme = MainWindowTheme.Install(this, services.Settings);
        // The page sits in NavigationView's Frame, which does not inherit the window's resources.
        theme.AddScope(pageArea);
        RestoreFrame();

        var titleBar = new WpfUi.TitleBar
        {
            Title = AppIdentity.Name,
            Icon = titleBarIcon,
        };
        // The icon follows the colour picked in General (the taskbar shows the window's icon).
        void ShowAppIcon()
        {
            Icon = OpenClickyMarkDrawing.AppIconBitmap(64, services.Settings.AppIconColor);
            titleBarIcon.Source = OpenClickyMarkDrawing.AppIconImage(services.Settings.AppIconColor);
        }
        ShowAppIcon();
        services.Settings.PropertyChanged += (_, arguments) =>
        {
            if (arguments.PropertyName == nameof(DictationSettings.AppIconColor)) Dispatcher.BeginInvoke(ShowAppIcon);
        };
        searchBox = new WpfUi.TextBox
        {
            PlaceholderText = "Rechercher un paramètre",
            Icon = new WpfUi.SymbolIcon { Symbol = WpfUi.SymbolRegular.Search24 },
            IconPlacement = WpfUi.ElementPlacement.Left,
            ClearButtonEnabled = true,
            Margin = new Thickness(8, 4, 8, 8),
        };
        Ui.AutomationProperties(searchBox, "Rechercher un paramètre");
        searchBox.TextChanged += (_, _) => Model.SearchText = searchBox.Text;

        navigation = new WpfUi.NavigationView
        {
            PaneDisplayMode = WpfUi.NavigationViewPaneDisplayMode.Left,
            IsBackButtonVisible = WpfUi.NavigationViewBackButtonVisible.Collapsed,
            IsPaneToggleVisible = false,
            OpenPaneLength = 272,
            PaneHeader = searchBox,
            PaneFooter = SidebarFooter(),
            FrameMargin = new Thickness(0),
            TransitionDuration = 0,
        };
        foreach (var destination in DictationDestination.SidebarOrder)
        {
            var item = SidebarItem(destination);
            sidebarItems[destination] = item;
            navigation.MenuItems.Add(item);
            foreach (var section in SettingsLayout.SectionsOf(destination.SidebarPage))
            {
                var sectionDestination = DictationDestination.Of(destination.SidebarPage, section.Title!);
                var sectionItem = SectionItem(sectionDestination);
                sectionItems[sectionDestination] = sectionItem;
                navigation.MenuItems.Add(sectionItem);
            }
        }

        backButton = ToolbarButton("", "Retour", () => Model.GoBack());
        backButton.HorizontalAlignment = HorizontalAlignment.Left;
        appearanceButton = ToolbarButton(AppearanceGlyph(services.Settings.Appearance), "Apparence", ShowAppearanceMenu);
        appearanceButton.HorizontalAlignment = HorizontalAlignment.Right;
        var toolbar = new Grid { Margin = new Thickness(28, 2, 28, 0) };
        toolbar.Children.Add(backButton);
        toolbar.Children.Add(appearanceButton);
        pageArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pageArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        pageArea.Children.Add(toolbar);
        Grid.SetRow(contentHost, 1);
        pageArea.Children.Add(contentHost);
        UpdateToolbar();
        services.Settings.PropertyChanged += (_, arguments) =>
        {
            if (arguments.PropertyName == nameof(DictationSettings.Appearance)) Dispatcher.BeginInvoke(UpdateToolbar);
        };

        navigation.Loaded += (_, _) =>
        {
            navigation.ReplaceContent(pageArea, null);
            UpdateSidebarSelection();
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(titleBar);
        Grid.SetRow(navigation, 1);
        root.Children.Add(navigation);
        Content = root;

        Model.PropertyChanged += OnModelChanged;
        // Coalesced, below input (0.12.9): a burst of changes redraws once, and clicks keep going through meanwhile.
        services.Settings.PropertyChanged += (_, _) => QueueRefresh(footer: false);
        void OnShellChanged() => QueueRefresh(footer: true);
        OpenClickyConfiguration.SettingsChanged += OnShellChanged;
        ShellSettingsRevision.Changed += OnShellChanged;
        services.Auth.PropertyChanged += (_, _) => Dispatcher.BeginInvoke(RenderFooterAccount);
        Closed += (_, _) =>
        {
            OpenClickyConfiguration.SettingsChanged -= OnShellChanged;
            ShellSettingsRevision.Changed -= OnShellChanged;
        };

        PreviewKeyDown += OnPreviewKeyDown;
        Closing += OnClosing;
        RenderFooterAccount();
        Render();
    }

    // MARK: - entry points

    /// <summary>Every way in: lands on the page asked for (a settings page wins), brings the window forward, and plays the tour the first time General opens.</summary>
    public void Open(DictationSection? section = null, DictationSettingsPage? settingsPage = null)
    {
        Model.Open(section, settingsPage);
        if (!IsVisible) base.Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        // No field starts with the keyboard: a key field taking it would scroll a settings page.
        Keyboard.ClearFocus();
        if (Tour.ShouldStartOnItsOwn(Model, services.Companion.IsWelcomeTourDone)) StartSettingsTour();
    }

    public void ShowSettings(DictationSettingsPage page) => Open(settingsPage: page);

    public void ShowSection(DictationSection section) => Open(section: section);

    public void Navigate(DictationDestination destination) => Model.Push(destination);

    public void StartSettingsTour()
    {
        if (Tour.IsRunning) return;
        if (!IsVisible) base.Show();
        _ = Tour.Start(Model);
    }

    public Window OwnerWindow => this;

    // MARK: - drawing

    private void OnModelChanged(object? sender, PropertyChangedEventArgs arguments)
    {
        if (arguments.PropertyName is nameof(DictationWindowModel.Destination) or nameof(DictationWindowModel.SearchText))
        {
            if (arguments.PropertyName == nameof(DictationWindowModel.Destination) || searchBox.Text != Model.SearchText)
            {
                if (searchBox.Text != Model.SearchText) searchBox.Text = Model.SearchText;
            }
            Render();
        }
        if (arguments.PropertyName is nameof(DictationWindowModel.CanGoBack) or nameof(DictationWindowModel.SearchText)) UpdateToolbar();
    }

    // MARK: - toolbar

    private static WpfUi.Button ToolbarButton(string glyph, string label, Action onClick)
    {
        var button = new WpfUi.Button
        {
            Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14 },
            Appearance = WpfUi.ControlAppearance.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(9, 6, 9, 6),
            Cursor = Cursors.Hand,
            ToolTip = label,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Ui.AutomationProperties(button, label);
        button.Click += (_, _) => onClick();
        return button;
    }

    private static string AppearanceGlyph(DictationAppearance appearance) => appearance switch
    {
        DictationAppearance.Light => "",
        DictationAppearance.Dark => "",
        _ => "",
    };

    /// <summary>Back shows only when a row opened this page; the appearance button shows the current choice.</summary>
    private void UpdateToolbar()
    {
        var canGoBack = Model.CanGoBack && !Model.IsSearching;
        backButton.Visibility = canGoBack ? Visibility.Visible : Visibility.Hidden;
        ((TextBlock)appearanceButton.Content).Text = AppearanceGlyph(services.Settings.Appearance);
        appearanceButton.ToolTip = $"Apparence : {AppearanceTitle(services.Settings.Appearance)}";
    }

    private static string AppearanceTitle(DictationAppearance appearance) => appearance switch
    {
        DictationAppearance.Light => "Clair",
        DictationAppearance.Dark => "Sombre",
        _ => "Automatique",
    };

    /// <summary>Light, dark or auto (the Mac's AppearanceToolbarMenu): this window, the orb and its transcript box follow it; the island stays black.</summary>
    private void ShowAppearanceMenu()
    {
        var menu = new ContextMenu { PlacementTarget = appearanceButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var appearance in new[] { DictationAppearance.Light, DictationAppearance.Dark, DictationAppearance.System })
        {
            var item = new MenuItem
            {
                Header = AppearanceTitle(appearance),
                IsCheckable = true,
                IsChecked = services.Settings.Appearance == appearance,
                Icon = new TextBlock { Text = AppearanceGlyph(appearance), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") },
            };
            var chosen = appearance;
            item.Click += (_, _) => services.Settings.Appearance = chosen;
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>The ids of the rows the current view would show, to tell whether a settings change added or removed one.</summary>
    private IReadOnlyList<string> CurrentItemIds()
    {
        if (Model.IsSearching) return catalog.SearchMatches(Model.TrimmedSearchText).Select(item => item.Id).ToList();
        return Model.Destination.Page is { } page ? ShownItems(page, Model.Destination.PageSection).Select(item => item.Id).ToList() : [];
    }

    /// <summary>A page's rows, or one section's.</summary>
    private IReadOnlyList<SettingsItem> ShownItems(DictationSettingsPage page, string? pageSection) =>
        pageSection is null ? catalog.PageItems(page) : [.. catalog.PageItems(page).Where(item => item.Section == pageSection)];

    /// <summary>The section after <paramref name="destination"/>'s on its page, for its Next button; null after the last.</summary>
    private static DictationDestination? NextSection(DictationDestination destination)
    {
        if (destination.Page is not { } page || destination.PageSection is not { } pageSection) return null;
        var sections = SettingsLayout.SectionsOf(page);
        var index = sections.ToList().FindIndex(section => section.Title == pageSection);
        return index >= 0 && index + 1 < sections.Count ? DictationDestination.Of(page, sections[index + 1].Title!) : null;
    }

    private int refreshQueued;
    private volatile bool footerRefreshWanted;

    /// <summary>
    /// Asks for <see cref="RefreshIfRowsChanged"/> once, at background priority, whatever the number of changes before it
    /// runs and the thread they come from. Each change used to queue its own full check at normal priority, ahead of input.
    /// </summary>
    private void QueueRefresh(bool footer)
    {
        if (footer) footerRefreshWanted = true;
        if (Interlocked.Exchange(ref refreshQueued, 1) == 1) return;
        Dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref refreshQueued, 0);
            RefreshIfRowsChanged();
            if (footerRefreshWanted)
            {
                footerRefreshWanted = false;
                RenderFooterAccount();
            }
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>A setting changed which rows apply (the region, the engine, a key): redraw, keeping the scroll position.</summary>
    private void RefreshIfRowsChanged()
    {
        if (Model.Destination.Section is not null && !Model.IsSearching) return;
        if (CurrentItemIds().SequenceEqual(shownItemIds)) return;
        var offset = (contentHost.Content as ScrollViewer)?.VerticalOffset ?? 0;
        Render(force: true);
        if (contentHost.Content is ScrollViewer scroller)
        {
            scroller.Dispatcher.BeginInvoke(() => scroller.ScrollToVerticalOffset(offset), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void Render(bool force = false)
    {
        var key = Model.IsSearching ? "search:" + Model.TrimmedSearchText : Model.Destination.ToString();
        if (!force && key == shownKey && contentHost.Content is not null) return;
        // Remembered as shown only once it is (0.12.9): a swap that threw used to leave the old page on screen under the
        // new page's key, and clicking that page again did nothing.
        shownKey = "";
        try
        {
            Show(BuildPage());
            shownKey = key;
            shownItemIds = CurrentItemIds();
        }
        finally
        {
            UpdateSidebarSelection();
        }
    }

    private void Show(UIElement page) => PageSwap.Replace(contentHost, page, pageArea);

    /// <summary>The view for the current destination or search.</summary>
    private UIElement BuildPage()
    {
        if (Model.IsSearching)
        {
            var query = Model.TrimmedSearchText;
            var matches = catalog.SearchMatches(query);
            return new SettingsFormView("Résultats de la recherche", SettingsSectionGroup.SearchResultGroups(matches, query),
                item => rowFactory.Build(item, query), $"Aucun paramètre ne correspond à « {query} ».");
        }
        else if (Model.Destination.Page is { } sectionedPage && Model.Destination.PageSection is { } pageSection)
        {
            // One section: its rows under the page's header, its title and its line, then the way on to the next.
            var sections = SettingsLayout.SectionsOf(sectionedPage);
            var section = sections.First(group => group.Title == pageSection);
            var next = NextSection(Model.Destination);
            return new SettingsFormView(pageSection, SettingsSectionGroup.Groups(ShownItems(sectionedPage, pageSection), _ => ""),
                item => rowFactory.Build(item, ""), page: sectionedPage,
                section: new SettingsFormView.SectionLook(pageSection, section.Intro ?? "",
                    $"Section {sections.ToList().FindIndex(each => each.Title == pageSection) + 1} sur {sections.Count}",
                    next?.PageSection, next is null ? null : () => Model.Select(next)));
        }
        else if (Model.Destination.Page is { } page)
        {
            return new SettingsFormView(page.Title(), SettingsSectionGroup.Groups(catalog.PageItems(page), foldsAdvanced: true),
                item => rowFactory.Build(item, ""), page: page);
        }
        else if (Model.Destination.Section == DictationSection.Words)
        {
            return new WordsPageView(services, Model, this, icons);
        }
        else
        {
            return new WritingPageView(services, this, icons);
        }
    }

    private void UpdateSidebarSelection()
    {
        var matches = Model.IsSearching ? catalog.SearchMatches(Model.TrimmedSearchText) : [];
        foreach (var (destination, item) in sidebarItems)
        {
            // A page opened from a row keeps its parent selected (The orb keeps Dictation); a page shown in sections leaves
            // the mark to its section.
            var isCurrent = !Model.IsSearching && destination.SidebarPage == Model.Destination.SidebarPage && Model.Destination.PageSection is null;
            if (isCurrent) item.Activate(navigation);
            else item.Deactivate(navigation);
            // While searching, the pages with no match on them or the pages under them fade back.
            var hasMatch = matches.Any(match => match.Page.SidebarPage() == destination.SidebarPage);
            item.Opacity = Model.IsSearching && !hasMatch ? 0.35 : 1;
            item.FontWeight = destination.SidebarPage == Model.Destination.SidebarPage && !Model.IsSearching ? FontWeights.SemiBold : FontWeights.Normal;
        }
        foreach (var (destination, item) in sectionItems)
        {
            // A page's sections show under it while it is the page picked (or a search finds rows in them).
            var hasMatch = matches.Any(match => match.Page == destination.Page && match.Section == destination.PageSection);
            item.Visibility = Model.IsSearching ? (hasMatch ? Visibility.Visible : Visibility.Collapsed)
                : destination.SidebarPage == Model.Destination.SidebarPage ? Visibility.Visible : Visibility.Collapsed;
            if (!Model.IsSearching && destination == Model.Destination) item.Activate(navigation);
            else item.Deactivate(navigation);
        }
    }

    // MARK: - sidebar

    private WpfUi.NavigationViewItem SidebarItem(DictationDestination destination)
    {
        var page = destination.SidebarPage;
        var item = new WpfUi.NavigationViewItem
        {
            Content = SettingsSectionTitles.Display(destination.Title),
            // Handy's sidebar: a plain line icon in the item's own colour; the violet marks the page picked.
            Icon = new WpfUi.FontIcon { Glyph = page.Glyph(), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16 },
            Cursor = Cursors.Hand,
        };
        Ui.AutomationProperties(item, SettingsSectionTitles.Display(destination.Title));
        item.Click += (_, _) => Model.Select(destination);
        TourTarget.Attach(item, SettingsTourTargets.SidebarTargetId(destination));
        return item;
    }

    /// <summary>A section of a page shown one at a time: under its page, indented, with a small line icon of its own.</summary>
    private WpfUi.NavigationViewItem SectionItem(DictationDestination destination)
    {
        var item = new WpfUi.NavigationViewItem
        {
            Content = SettingsSectionTitles.Display(destination.Title),
            Icon = new WpfUi.SymbolIcon { Symbol = SectionSymbol(destination.PageSection), FontSize = 15 },
            Cursor = Cursors.Hand,
            Margin = new Thickness(30, 0, 0, 0),
            FontSize = 13,
            Visibility = Visibility.Collapsed,
        };
        Ui.AutomationProperties(item, $"{destination.SidebarPage.Title()}: {SettingsSectionTitles.Display(destination.Title)}");
        item.Click += (_, _) => Model.Select(destination);
        TourTarget.Attach(item, SettingsTourTargets.SidebarTargetId(destination));
        return item;
    }

    /// <summary>A section's icon in the sidebar (the Fluent icons WPF-UI ships).</summary>
    private static WpfUi.SymbolRegular SectionSymbol(string? pageSection) => pageSection switch
    {
        "Talking" => WpfUi.SymbolRegular.Mic24,
        "Hands-free" => WpfUi.SymbolRegular.Headphones24,
        "Pointer" => WpfUi.SymbolRegular.CursorClick24,
        "Dessins" => WpfUi.SymbolRegular.PaintBrush24,
        "Your models" => WpfUi.SymbolRegular.Server24,
        "More" => WpfUi.SymbolRegular.MoreHorizontal24,
        _ => WpfUi.SymbolRegular.Circle24,
    };

    /// <summary>
    /// A page's icon in its header: its glyph in violet on a soft violet tile (the orb's own capsule for L'orbe),
    /// drawn from the theme's keys so it follows light, dark and high contrast.
    /// </summary>
    public static FrameworkElement PageIcon(DictationSettingsPage page, double size = 40)
    {
        var tile = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.28),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        tile.SetResourceReference(Border.BackgroundProperty, SettingsLook.AccentTint);
        tile.SetResourceReference(Border.BorderBrushProperty, SettingsLook.ModelCardActiveStroke);
        var glyph = page.Glyph();
        if (glyph.Length == 0)
        {
            var capsule = new Border
            {
                Width = size * 0.55,
                Height = size * 0.3,
                CornerRadius = new CornerRadius(size * 0.15),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            capsule.SetResourceReference(Border.BackgroundProperty, SettingsLook.Accent);
            tile.Child = capsule;
        }
        else
        {
            var symbol = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = size * 0.48,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            symbol.SetResourceReference(TextBlock.ForegroundProperty, SettingsLook.Accent);
            tile.Child = symbol;
        }
        return tile;
    }

    /// <summary>The sidebar's foot: incognito (and, where accounts exist, who is signed in).</summary>
    private StackPanel SidebarFooter()
    {
        var footer = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
        var divider = new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4) };
        divider.SetResourceReference(Border.BackgroundProperty, SettingsLook.Divider);
        footer.Children.Add(divider);
        var incognitoRow = new LiveContent(() =>
        {
            var row = new DockPanel { Margin = new Thickness(12, 4, 8, 4) };
            var toggle = Ui.Toggle(services.Settings.Incognito, isOn => services.Settings.Incognito = isOn);
            DockPanel.SetDock(toggle, Dock.Right);
            row.Children.Add(toggle);
            var label = Ui.Text("Mode incognito", 14, SettingsLook.TextPrimary, wrap: false);
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            row.ToolTip = services.Settings.Incognito
                ? "Mode incognito activé : les dictées sont collées mais pas enregistrées."
                : "Mode incognito désactivé : les dictées sont enregistrées dans l’historique de ce PC.";
            return row;
        }, Changes.Of(services.Settings, nameof(DictationSettings.Incognito)));
        footer.Children.Add(incognitoRow);
        // No account in PleyCompanion (0.12.9): the foot ends with incognito.
        if (!OpenClickyConfiguration.HostedAccountsEnabled) return footer;
        var secondDivider = new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4) };
        secondDivider.SetResourceReference(Border.BackgroundProperty, SettingsLook.Divider);
        footer.Children.Add(secondDivider);
        footer.Children.Add(footerAccount);
        return footer;
    }

    private void RenderFooterAccount()
    {
        if (!OpenClickyConfiguration.HostedAccountsEnabled) return;
        var auth = services.Auth;
        var name = AccountRows.AccountName(auth.AccountEmail, WindowsUserName.FullName);
        var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(name, 14, SettingsLook.TextPrimary, FontWeights.Medium, wrap: false));
        text.Children.Add(Ui.Text(AccountRows.AccountStanding(auth.AccountEmail is not null, auth.IsGuestWithoutEmail), SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 6, 10, 6) };
        row.Children.Add(AccountProfileRow.Avatar(AccountRows.AccountInitial(name), auth.AccountEmail is not null, 30));
        row.Children.Add(text);
        var button = new WpfUi.Button
        {
            Content = row,
            Appearance = WpfUi.ControlAppearance.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = "Compte",
        };
        button.Click += (_, _) => Model.Select(DictationSettingsPage.Account);
        footerAccount.Content = button;
    }

    // MARK: - keys, closing, frame

    private void OnPreviewKeyDown(object sender, KeyEventArgs arguments)
    {
        // Ctrl+, opens General, wherever the focus is.
        if (arguments.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Model.Select(DictationSettingsPage.General);
            arguments.Handled = true;
        }
        else if (arguments.Key == Key.Escape && Tour.IsRunning)
        {
            Tour.Stop();
            arguments.Handled = true;
        }
        else if (arguments.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            searchBox.Focus();
            arguments.Handled = true;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs arguments)
    {
        Tour.Stop();
        SaveFrame();
        if (HidesOnClose)
        {
            arguments.Cancel = true;
            Hide();
        }
    }

    /// <summary>Tall enough that the whole sidebar shows without scrolling, no wider than a page needs; smaller on a smaller screen.</summary>
    public static Size StartingSize
    {
        get
        {
            var room = SystemParameters.WorkArea;
            return new Size(Math.Min(1040, room.Width - 40), Math.Min(880, room.Height - 40));
        }
    }

    private void RestoreFrame()
    {
        var starting = StartingSize;
        Width = starting.Width;
        Height = starting.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var stored = services.Preferences.GetString(FramePreferenceKey)?.Split(',');
        if (stored is not { Length: 4 }) return;
        var numbers = stored.Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN).ToArray();
        if (numbers.Any(double.IsNaN)) return;
        var frame = new Rect(numbers[0], numbers[1], Math.Max(MinimumSize.Width, numbers[2]), Math.Max(MinimumSize.Height, numbers[3]));
        var desktop = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        // A frame left on a monitor that is gone would open off screen: start centred instead.
        var visiblePart = Rect.Intersect(frame, desktop);
        if (visiblePart.IsEmpty || visiblePart.Width < 200 || visiblePart.Height < 120) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = frame.X;
        Top = frame.Y;
        Width = frame.Width;
        Height = frame.Height;
    }

    private void SaveFrame()
    {
        var frame = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (frame.IsEmpty || double.IsInfinity(frame.Width)) return;
        services.Preferences.Set(FramePreferenceKey, string.Join(",", new[] { frame.X, frame.Y, frame.Width, frame.Height }
            .Select(number => Math.Round(number).ToString(CultureInfo.InvariantCulture))));
    }
}
