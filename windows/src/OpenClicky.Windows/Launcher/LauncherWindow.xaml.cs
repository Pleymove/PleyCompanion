using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Windows.Platform;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Launcher;

public partial class LauncherWindow : Window
{
    /// <summary>One result. <paramref name="Menu"/> is its Ctrl + K menu (LauncherActions): the first line runs on Enter.</summary>
    private sealed record Row(string Name, string Detail, string Glyph, IReadOnlyList<LauncherMenuEntry> Menu, BitmapSource? Icon = null, string Category = "Applications", string Heading = "")
    {
        /// <summary>A provider's item id: the row stays selected after an action that keeps the launcher open.</summary>
        public string? Id { get; init; }

        /// <summary>The provider's preview, shown beside the row while it is selected.</summary>
        public LauncherPreview? Preview { get; init; }

        /// <summary>A preview read only once the row is selected (LauncherItem.LoadPreview).</summary>
        public Func<CancellationToken, Task<LauncherPreview?>>? LoadPreview { get; init; }

        /// <summary>The provider's local picture (LauncherItem.IconPath), loaded after the row is shown.</summary>
        public string? IconPath { get; init; }

        public bool HasPreview => Preview != null || LoadPreview != null;

        /// <summary>The heading it shows under when it is not its own category (« Favoris », « Fréquents », « Alias »).</summary>
        public string? Group { get; init; }

        /// <summary>Never remembered (LauncherItem.IsPrivate): no frequents, favourites, aliases or shortcuts.</summary>
        public bool IsPrivate { get; init; }

        public string Section => Group ?? Category;
    }
    private readonly LauncherApplications apps;
    private readonly LauncherFiles files;
    private readonly LocalToolRegistry tools;
    private readonly LauncherProviderRegistry providers;
    private readonly IScreens screens;
    private readonly Preferences preferences;
    private readonly Dictionary<string, BitmapSource?> icons = new();
    private readonly nint handle;
    private readonly ContextMenu shortcutMenu;
    private readonly IDisposable appearanceObservation;
    private CancellationTokenSource? pending;
    private bool filesOnly;
    // Tab / Maj + Tab: the kind of result shown (LauncherFilters). « Fichiers » is the files mode above.
    private LauncherFilter filter = LauncherFilters.All;
    private Border? animatedSelection;
    private bool? appliedContrast;
    private bool? appliedMotion;
    private bool catalogLoading = true;
    private bool searchingFiles;
    private string? searchError;
    private int registeredId;
    private int selectedShortcut;
    internal int ShortcutError { get; private set; }
    internal int HotkeyMessages { get; private set; }
    // Populated only by the diagnostic probe; normal openings allocate no profiling data.
    internal Action<string>? OpenPhase { get; set; }
    private bool closing;
    private nint previous;
    // Ctrl + K: the row whose menu is open, the question being asked, and the status sentence after an action.
    private Row? menuRow;
    private (Row Row, LauncherMenuEntry Entry)? confirmation;
    private long confirmationShownAt;
    private string? notice;
    private string? reselectId;
    private int reselectIndex;
    private string shortcutLabel = "";
    private CancellationTokenSource? previewLoad;
    private const double PreviewWidth = 272;
    // Gestion du launcher: favourites, frequents, ranking by use, aliases and personal global shortcuts.
    private readonly LauncherPersonalization memory;
    private readonly Dictionary<string, int> hotkeyIds = new(StringComparer.Ordinal);
    private readonly HashSet<LauncherAction> inlineActions = new(ReferenceEqualityComparer.Instance);
    private int nextHotkeyId = 0x100;
    private (Row Row, PromptKind Kind)? prompt;
    private LauncherHotkey? capturedHotkey;
    private IReadOnlyList<LauncherMenuEntry> menuEntries = [];
    private const int HomeFrequentCount = 5;
    private const int HomeFavoriteCount = 20;
    private const int PersonalKeywordCount = 5;

    private enum PromptKind { Alias, Keywords, Hotkey }
    private static readonly (string Name, uint Mod, uint Key)[] Bindings =
        [("Alt + Espace", 1, 32), ("Ctrl + Espace", 2, 32), ("Ctrl + Maj + P", 6, 0x50)];

    internal LauncherWindow(IScreens screens, IDesktopActionExecutor desktop, Preferences preferences, LocalToolRegistry registry,
        LauncherProviderRegistry? providers = null, LauncherPersonalization? personalization = null)
    {
        InitializeComponent();
        // Native chrome keeps the rounded, borderless launcher on WPF's normal compositor,
        // avoiding the per-pixel layered window's repeated software composition on opening.
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0),
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"), UseAeroCaptionButtons = false
        });
        this.screens = screens;
        this.preferences = preferences;
        ApplyAppearance();
        SystemParameters.StaticPropertyChanged += AppearanceChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation,
            () => Dispatcher.InvokeAsync(ApplyAppearance));
        tools = registry;
        this.providers = providers ?? new LauncherProviderRegistry();
        apps = new(desktop, preferences);
        files = new(() => new[] { "desktop", "documents", "downloads" }.Select(desktop.KnownFolderPath));
        tools.Register(new("files", "Rechercher des fichiers", () => { filesOnly = true; filter = LauncherFilters.Get("files"); Query.Clear(); Refresh(); Query.Focus(); }));
        memory = personalization ?? new LauncherPersonalization(LauncherPersonalization.DefaultFilePath);
        if (memory.LoadProblem is { } loadProblem) AppLog.Write($"launcher personalization: {loadProblem}");
        // launcher.json is written on a worker thread a moment after each change; anything still pending is written on exit.
        AppDomain.CurrentDomain.ProcessExit += FlushPersonalization;
        tools.Register(new("launcher.ranking", "Classement des résultats : selon l’usage ou ordre fixe", () =>
        {
            memory.SetRankByUsage(!memory.RankByUsage);
            ShowNotice(memory.RankByUsage
                ? "Classement selon l’usage activé : vos résultats les plus utilisés passent en premier."
                : "Classement selon l’usage désactivé : les résultats gardent un ordre fixe.");
        }));
        tools.Register(new("launcher.forget", "Effacer l’historique des fréquents du lanceur", () =>
        {
            memory.ClearUses();
            ShowNotice("Historique des fréquents effacé. Les favoris, alias et raccourcis sont conservés.");
        }));
        handle = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(handle).AddHook(Messages);
        RegisterSavedHotkeys();
        Bind(Math.Clamp(preferences.GetInt("launcher.shortcut"), 0, Bindings.Length - 1), false);
        if (!HasShortcut) StartShortcutRetries();
        // After sleep or a session switch another app may have let go of the shortcut.
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
        var menu = shortcutMenu = new ContextMenu
        {
            Style = (Style)FindResource("Pley.Menu"),
            ItemContainerStyle = (Style)FindResource("Pley.MenuItem")
        };
        for (int i = 0; i < Bindings.Length; i++)
        {
            int choice = i;
            var item = new MenuItem { Header = Bindings[i].Name };
            item.Click += (_, _) => Bind(choice, true);
            menu.Items.Add(item);
        }
        // A local style keeps WPF from applying the menu's ItemContainerStyle (Pley.MenuItem) to the Separator, which throws.
        var separatorStyle = new Style(typeof(Separator));
        separatorStyle.Setters.Add(new Setter(MarginProperty, new Thickness(6, 3, 6, 3)));
        separatorStyle.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("Pley.Border")));
        menu.Items.Add(new Separator { Style = separatorStyle });
        var retry = new MenuItem { Header = "Réessayer le raccourci" };
        retry.Click += (_, _) => RetryShortcut();
        menu.Items.Add(retry);
        Shortcut.Click += (_, _) => { menu.PlacementTarget = Shortcut; menu.IsOpen = true; };
        PreviewKeyDown += OnKey;
        Query.TextChanged += (_, _) => { notice = null; Refresh(); };
        Results.SelectionChanged += (_, _) => SelectionChanged();
        Results.MouseDoubleClick += (_, e) =>
        {
            if (ItemAt(Results, e.OriginalSource) is { DataContext: Row row } && prompt == null) Run(row, row.Menu[0]);
        };
        // The mouse reaches every action too: right click on a row, the footer's « Actions » button, a click in the menu.
        Results.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (ItemAt(Results, e.OriginalSource) is not { DataContext: Row row } || confirmation != null) return;
            e.Handled = true;
            Results.SelectedItem = row;
            CloseActionMenu(focusQuery: false);
            OpenActionMenu();
        };
        Results.PreviewMouseLeftButtonDown += (_, _) => CloseActionMenu();
        ActionsButton.Click += (_, _) => { if (ActionMenuOpen) CloseActionMenu(); else OpenActionMenu(); };
        ActionList.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (menuRow is not { } row || ItemAt(ActionList, e.OriginalSource) is not { DataContext: LauncherMenuEntry entry }) return;
            e.Handled = true;
            Run(row, entry);
        };
        ActionFilter.TextChanged += (_, _) => FilterActions();
        ConfirmCancel.Click += (_, _) => CancelConfirmation();
        ConfirmAccept.Click += (_, _) => AcceptConfirmation();
        Closed += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= AppearanceChanged;
            appearanceObservation.Dispose();
            Cancel();
            UnregisterHotKey(handle, registeredId);
            foreach (var id in hotkeyIds.Values) UnregisterHotKey(handle, id);
            AppDomain.CurrentDomain.ProcessExit -= FlushPersonalization;
            memory.Flush();
        };
    }

    private void FlushPersonalization(object? sender, EventArgs e) => memory.Flush();

    internal async Task Load()
    {
        try { await apps.Load(); }
        catch (Exception e) { AppLog.Write($"launcher catalog: {e.Message}"); }
        finally { catalogLoading = false; if (IsVisible) Refresh(); }
    }

    private System.Windows.Threading.DispatcherTimer? shortcutRetryTimer;
    private readonly OpenClicky.Core.Launcher.ShortcutRetrySchedule shortcutRetries = new();
    private DateTime shortcutMissingSince;

    /// <summary>Raised when the shortcut came back on its own after failing (0.12.9).</summary>
    internal event Action? ShortcutRecovered;

    /// <summary>Keeps trying the chosen shortcut while it is missing: error 1409 at launch is usually the previous
    /// PleyCompanion still holding it during an install or an update restart (ShortcutRetrySchedule).</summary>
    private void StartShortcutRetries()
    {
        if (shortcutRetryTimer is not null || !OpenClicky.Core.Launcher.ShortcutRetrySchedule.IsWorthRetrying(ShortcutError)) return;
        shortcutMissingSince = DateTime.UtcNow;
        shortcutRetries.Reset();
        shortcutRetryTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, Dispatcher);
        shortcutRetryTimer.Tick += (_, _) =>
        {
            shortcutRetryTimer!.Stop();
            if (!HasShortcut)
            {
                registeredId = 0;
                Bind(selectedShortcut, false);
            }
            if (HasShortcut)
            {
                AppLog.Write($"launcher: shortcut {shortcutLabel} recovered after {(DateTime.UtcNow - shortcutMissingSince).TotalSeconds:0.0} s ({shortcutRetries.Attempts} tries)");
                shortcutRetryTimer = null;
                ShortcutRecovered?.Invoke();
                return;
            }
            shortcutRetryTimer.Interval = shortcutRetries.NextDelay();
            shortcutRetryTimer.Start();
        };
        shortcutRetryTimer.Interval = shortcutRetries.NextDelay();
        shortcutRetryTimer.Start();
    }

    private void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs arguments)
    {
        if (arguments.Reason is not (Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.ConsoleConnect)) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (HasShortcut) return;
            RetryShortcut();
            if (!HasShortcut) StartShortcutRetries();
        });
    }

    internal void RetryShortcut()
    {
        if (HasShortcut) UnregisterHotKey(handle, registeredId);
        registeredId = 0;
        Bind(selectedShortcut, false);
    }

    private void Bind(int choice, bool persist)
    {
        selectedShortcut = choice;
        var binding = Bindings[choice];
        if (HasShortcut && shortcutLabel == binding.Name) return;
        int nextId = registeredId == 1 ? 2 : 1;
        if (!RegisterHotKey(handle, nextId, binding.Mod | 0x4000, binding.Key))
        {
            ShortcutError = Marshal.GetLastWin32Error();
            AppLog.Write($"launcher: RegisterHotKey failed hwnd=0x{handle:X} id={nextId} shortcut={binding.Name} error={ShortcutError} ({new System.ComponentModel.Win32Exception(ShortcutError).Message}) saved={preferences.GetInt("launcher.shortcut")}");
            Status.Text = $"{binding.Name} indisponible (erreur Windows {ShortcutError}). " +
                (HasShortcut ? $"{shortcutLabel} reste actif." : "Choisissez un autre raccourci.");
            if (!HasShortcut) shortcutLabel = binding.Name;
            return;
        }
        if (HasShortcut) UnregisterHotKey(handle, registeredId);
        ShortcutError = 0;
        AppLog.Write($"launcher: RegisterHotKey success hwnd=0x{handle:X} id={nextId} shortcut={binding.Name}");
        registeredId = nextId;
        shortcutLabel = binding.Name;
        if (persist) preferences.Set("launcher.shortcut", choice);
        Footer();
    }
    private void Footer()
    {
        Shortcut.Content = shortcutLabel;
        if (!HasShortcut)
            Status.Text = $"{shortcutLabel} indisponible. Choisissez un autre raccourci.";
        else if (searchError != null) Status.Text = searchError;
        else if (notice != null) Status.Text = notice;
        else if (searchingFiles || catalogLoading) Status.Text = "Recherche en cours…";
        else if (filesOnly && Query.Text.Trim().Length < 2) Status.Text = "Saisissez au moins deux caractères pour rechercher des fichiers.";
        else Status.Text = Results.Items.Count == 0 ? "Essayez un autre nom ou une recherche plus courte." : $"{Results.Items.Count} résultat{(Results.Items.Count > 1 ? "s" : "")} · Sur cet ordinateur · Tab pour filtrer";
    }

    private void UpdateActionHint()
    {
        ActionsButton.IsEnabled = Results.SelectedItem is Row;
        if (Results.SelectedItem is not Row row) { ActionHint.Text = ""; return; }
        var primary = row.Menu[0].Title;
        ActionHint.Text = LauncherActions.Find(row.Menu, LauncherShortcut.Secondary) is { } secondary
            ? $"Ctrl + ↵  {secondary.Title}    ↵  {primary}" : $"↵  {primary}";
    }

    private void SelectionChanged()
    {
        animatedSelection?.BeginAnimation(OpacityProperty, null);
        animatedSelection = null;
        UpdateActionHint();
        UpdatePreview();
        // The initial highlight is already in place before Show. Animate navigation on an
        // existing row, without starting a second visual animation on every warm opening.
        if (!IsVisible || closing || !PleyAppearance.GetMotionEnabled(this) || Results.SelectedItem == null) return;
        if (Results.ItemContainerGenerator.ContainerFromItem(Results.SelectedItem) is ListBoxItem item &&
            item.Template.FindName("Selection", item) is Border highlight)
        {
            animatedSelection = highlight;
            highlight.BeginAnimation(OpacityProperty, ((DoubleAnimation)FindResource("Pley.Motion.Select")).Clone());
        }
    }

    private void AppearanceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance()
    {
        bool contrast = SystemParameters.HighContrast;
        bool reduce = preferences.GetBool(DictationSettings.Keys.ReduceAnimation);
        bool motion = !reduce && SystemParameters.ClientAreaAnimation && !contrast;
        // WPF can invalidate system metrics without changing our palette or motion policy.
        // Avoid invalidating every dynamic resource again on those notifications.
        if (!contrast && appliedContrast == contrast && appliedMotion == motion) return;
        appliedContrast = contrast;
        appliedMotion = motion;
        PleyAppearance.Apply(this, reduce);
        // Destructive actions: red in the Pley palette, the system's own colours in high contrast.
        Resources["Launcher.Danger"] = contrast ? SystemColors.HighlightBrush : new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
        Resources["Launcher.Danger.Fill"] = contrast ? SystemColors.HighlightBrush : new SolidColorBrush(Color.FromRgb(0xC9, 0x3A, 0x45));
        Resources["Launcher.Danger.OnFill"] = contrast ? SystemColors.HighlightTextBrush : Brushes.White;
        SearchProgress.IsIndeterminate = PleyAppearance.GetMotionEnabled(this);
        SearchProgress.Value = 100;
        if (!PleyAppearance.GetMotionEnabled(this))
        {
            animatedSelection?.BeginAnimation(OpacityProperty, null);
            animatedSelection = null;
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            if (closing) { Hide(); closing = false; }
        }
    }

    private void UpdateState()
    {
        bool busy = searchingFiles || catalogLoading;
        SearchProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        SearchProgress.IsIndeterminate = PleyAppearance.GetMotionEnabled(this);
        SearchProgress.Value = 100;
        EmptyState.Visibility = Results.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool prompt = filesOnly && Query.Text.Trim().Length < 2;
        EmptyTitle.Text = busy ? "Un instant…" : prompt ? "Vos fichiers, à portée de clavier" : "Aucun résultat";
        EmptyDetail.Text = busy ? "Recherche sur cet ordinateur…" : prompt
            ? "Saisissez au moins deux caractères.\nBureau, Documents, Téléchargements et emplacements indexés."
            : "Essayez un autre nom ou vérifiez l’orthographe.";
        ModeLabel.Text = filesOnly ? "FICHIERS ET DOSSIERS" : filter.IsAll ? "RECHERCHE LOCALE" : $"FILTRE · {filter.Label.ToUpperInvariant()}";
        Footer();
        UpdateActionHint();
        if (!busy) UIElementAutomationPeer.FromElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
    internal bool HasShortcut => registeredId != 0;

    private nint Messages(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 0x312 && registeredId != 0 && wParam == registeredId) { HotkeyMessages++; AppLog.Write($"launcher: WM_HOTKEY hwnd=0x{hwnd:X} id={wParam}"); handled = true; Toggle(); }
        else if (msg == 0x312 && hotkeyIds.FirstOrDefault(pair => pair.Value == (int)wParam) is { Key: { } itemKey })
        {
            handled = true;
            OnItemHotkey(itemKey);
        }
        return 0;
    }

    internal void Toggle()
    {
        if (closing) return;
        if (IsVisible) { Dismiss(); return; }
        OpenPhase?.Invoke("start");
        previous = NativeMethods.GetForegroundWindow();
        var monitor = MonitorFromWindow(previous, 2);
        var screen = screens.All().FirstOrDefault(s => s.MonitorHandle == monitor) ?? screens.CursorScreen();
        if (screen != null)
        {
            var bounds = LauncherLayout.Place(screen.WorkArea, screen.Scale);
            SetWindowPos(handle, 0, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x14);
        }
        OpenPhase?.Invoke("placement");
        filesOnly = false;
        filter = LauncherFilters.All;
        notice = null;
        // Providers start their own off-thread reads (the open windows) before the first search.
        providers.Prepare(AppLog.Write);
        ResetOverlays();
        Query.Clear();
        // Prepare the new query before Show performs its synchronous first layout. Otherwise
        // WPF lays out the previous results, then discards them and lays out the home list again.
        Refresh(opening: true);
        OpenPhase?.Invoke("results");
        Show();
        OpenPhase?.Invoke("show");
        Activate();
        Query.Focus();
        OpenPhase?.Invoke("focus");
        Footer();
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        if (PleyAppearance.GetMotionEnabled(this))
            BeginAnimation(OpacityProperty, ((DoubleAnimation)FindResource("Pley.Motion.Open")).Clone());
        OpenPhase?.Invoke("motion");
    }

    private void Dismiss()
    {
        if (closing) return;
        closing = true;
        Cancel();
        if (!PleyAppearance.GetMotionEnabled(this)) { Hide(); closing = false; return; }
        var fade = ((DoubleAnimation)FindResource("Pley.Motion.Close")).Clone();
        fade.Completed += (_, _) => { Hide(); closing = false; };
        BeginAnimation(OpacityProperty, fade);
    }

    private void Cancel()
    {
        if (pending is { } source) _ = source.CancelAsync();
        pending = null;
    }

    private async void Refresh(bool opening = false)
    {
        Cancel();
        if ((!IsVisible && !opening) || closing) return;
        var query = Query.Text.Trim();
        searchError = null;
        Hint.Text = filesOnly ? "Rechercher un fichier ou un dossier…" : filter.Hint;
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        var rows = new List<Row>();
        var appIcons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var launcherQuery = new LauncherQuery(Query.Text);
        // A filter typed in front (« notes: budget ») or chosen with Tab shows only its sources (LauncherFilters).
        (LauncherFilter? typedFilter, string filteredText) = filesOnly ? (null, query) : LauncherFilters.Parse(Query.Text);
        if (typedFilter is { IsFiles: true })
        {
            // « fichiers: rapport » is the files mode, searching « rapport »; the new text searches again.
            filesOnly = true;
            filter = typedFilter;
            Query.Text = filteredText;
            Query.CaretIndex = Query.Text.Length;
            return;
        }
        var scope = filesOnly ? LauncherFilters.All : typedFilter ?? filter;
        var scopeText = typedFilter != null ? filteredText : query;
        var slowQueries = new Dictionary<IAsyncLauncherProvider, LauncherQuery>();
        LauncherQuery SlowQuery(IAsyncLauncherProvider provider) => slowQueries.TryGetValue(provider, out var own) ? own : launcherQuery;
        // A provider's own keyword (« pp … ») gives it the whole launcher; the files mode belongs to the file search.
        var claimant = filesOnly || !scope.IsAll ? null : providers.Claimant(launcherQuery, AppLog.Write);
        List<IAsyncLauncherProvider> slow;
        if (filesOnly) slow = providers.AsyncProviders.Where(p => p.Id == LauncherProviderIds.Files).ToList();
        else if (!scope.IsAll)
        {
            slow = [];
            foreach (var filterSource in scope.Sources)
            {
                if (providers.AsyncProvider(filterSource.ProviderId) is not { } provider) continue;
                slow.Add(provider);
                slowQueries[provider] = filterSource.QueryFor(scopeText);
            }
        }
        else slow = claimant != null ? [] : providers.AsyncProviders.ToList();
        bool builtInFiles = (filesOnly || scope.IsAll) && claimant == null && !providers.Has(LauncherProviderIds.Files);
        searchingFiles = builtInFiles && query.Length >= 2 || slow.Any(p => SlowQuery(p).Trimmed.Length >= p.MinimumQueryLength);
        void Add(Row row)
        {
            row = WithCachedIcon(row);
            if (row.IconPath is { } iconPath && row.Icon == null && !icons.ContainsKey(iconPath)) appIcons.Add(iconPath);
            rows.Add(row);
        }
        if (claimant != null)
        {
            foreach (var item in LauncherProviderRegistry.SearchScoped(claimant, launcherQuery, AppLog.Write)) Add(ProviderRow(item));
        }
        else if (!filesOnly && !scope.IsAll)
        {
            // Only this kind of result, best first, without favourites or frequents.
            if (scope.IncludesCommands)
                foreach (var tool in tools.Tools.OrderByDescending(t => LauncherSearch.Score(t.Name, scopeText)))
                    if (LauncherSearch.Score(tool.Name, scopeText) > 0) Add(ToolRow(tool));
            foreach (var filterSource in scope.Sources)
                if (providers.Provider(filterSource.ProviderId) is { } provider)
                    foreach (var item in LauncherProviderRegistry.SearchScoped(provider, filterSource.QueryFor(scopeText), AppLog.Write)) Add(ProviderRow(item));
            if (scope.IncludesApplications)
                foreach (var app in apps.Search(scopeText, LauncherProviderRegistry.MaxPerScope)) Add(AppRow(app));
        }
        else if (!filesOnly)
        {
            // A registered "calculator" provider replaces the built-in row (LauncherProviderIds).
            if (query.Length > 0 && !providers.Has(LauncherProviderIds.Calculator) && Calculator.Evaluate(query) is { } value)
                Add(new(value, "Calculatrice · Copier le résultat", "\uE8EF",
                    Actions(value, new LauncherAction("Copier le résultat", invocation => invocation.CopyText(value))), Category: LauncherRanking.CalculatorCategory));
            foreach (var tool in tools.Tools.OrderByDescending(t => LauncherSearch.Score(t.Name, query)))
                if (LauncherSearch.Score(tool.Name, query) > 0) Add(ToolRow(tool));
            var applications = apps.Search(query).ToList();
            var bestApplication = applications.Count == 0 ? 0 : LauncherSearch.Score(applications[0].DisplayName, query);
            var (beforeApplications, afterApplications) = LauncherArrangement.Split(
                providers.Search(launcherQuery, AppLog.Write), launcherQuery, bestApplication);
            foreach (var item in beforeApplications) Add(ProviderRow(item));
            foreach (var app in applications) Add(AppRow(app));
            foreach (var item in afterApplications) Add(ProviderRow(item));
            // The person's own order: ranking by use, then an alias typed exactly, or the favourites and frequents at home.
            var arranged = LauncherRanking.Arrange(rows, row => row.IsPrivate ? null : row.Id, row => row.Section, row => row.Name, query, memory);
            var personal = query.Length == 0 ? HomeRows() : PersonalRows(query);
            if (personal.Count > 0 || !ReferenceEquals(arranged, rows))
            {
                var shown = personal.Select(row => row.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
                var rest = arranged.Where(row => row.Id is null || !shown.Contains(row.Id)).ToList();
                rows.Clear();
                foreach (var row in personal) Add(row);
                rows.AddRange(rest);
            }
        }
        // Slow rows (files, then the slow providers in order) always come last, whatever order they arrive in.
        var slowStart = rows.Count;
        var fileRows = new List<Row>();
        var slowRows = new Dictionary<IAsyncLauncherProvider, List<Row>>();
        void RebuildSlowRows()
        {
            rows.RemoveRange(slowStart, rows.Count - slowStart);
            rows.AddRange(fileRows);
            foreach (var provider in slow)
                if (slowRows.TryGetValue(provider, out var provided)) rows.AddRange(provided.Select(WithCachedIcon));
        }
        ApplyHeadings();
        Results.ItemsSource = rows;
        // After an action that kept the launcher open: the same row again, or the one that took its place.
        var selection = 0;
        if (reselectId is { } keptId)
        {
            var found = rows.FindIndex(row => row.Id == keptId);
            selection = found >= 0 ? found : Math.Min(reselectIndex, rows.Count - 1);
        }
        reselectId = null;
        Results.SelectedIndex = rows.Count > 0 ? Math.Max(0, selection) : -1;
        if (Results.SelectedItem != null) Results.ScrollIntoView(Results.SelectedItem);
        UpdatePreviewColumn();
        UpdateState();
        using var source = new CancellationTokenSource();
        pending = source;
        var token = source.Token;
        try
        {
            await Task.WhenAll(slow.Select(AskSlow).Prepend(FindFiles()).Prepend(LoadIcons()));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!token.IsCancellationRequested) searchError = e.Message; }
        finally
        {
            if (pending == source) { pending = null; searchingFiles = false; UpdateState(); }
        }

        void ApplyHeadings()
        {
            string? category = null;
            for (int i = 0; i < rows.Count; i++)
            {
                var group = rows[i].Section;
                var heading = category != group ? group : "";
                if (rows[i].Heading != heading) rows[i] = rows[i] with { Heading = heading };
                category = group;
            }
        }

        void UpdateResults()
        {
            var selection = Results.SelectedIndex;
            ApplyHeadings();
            Results.Items.Refresh();
            if (rows.Count > 0) Results.SelectedIndex = Math.Clamp(selection, 0, rows.Count - 1);
            UpdatePreviewColumn();
            UpdateState();
        }

        async Task LoadIcons()
        {
            foreach (var path in appIcons)
            {
                var image = await Task.Run(() => ShellIcon.Load(path), token);
                token.ThrowIfCancellationRequested();
                icons[path] = image;
                if (image == null) continue;
                for (int i = 0; i < rows.Count; i++)
                    if (rows[i].Icon == null && string.Equals(rows[i].IconPath, path, StringComparison.OrdinalIgnoreCase))
                        rows[i] = rows[i] with { Icon = image, Glyph = "" };
            }
            if (appIcons.Count > 0) UpdateResults();
        }

        async Task FindFiles()
        {
            if (!builtInFiles || query.Length < 2) return;
            await Task.Delay(140, token);
            var matches = await files.Search(query, token);
            token.ThrowIfCancellationRequested();
            fileRows.AddRange(matches.Select(FileRow));
            RebuildSlowRows();
            UpdateResults();
        }

        async Task AskSlow(IAsyncLauncherProvider provider)
        {
            var limit = filesOnly || !scope.IsAll ? LauncherProviderRegistry.MaxPerScope : LauncherProviderRegistry.MaxPerProvider;
            var items = await AsyncLauncherSearch.RunAsync(provider, SlowQuery(provider), token, limit, AppLog.Write);
            token.ThrowIfCancellationRequested();
            if (items is not { Count: > 0 }) return;
            var provided = items.Select(ProviderRow).ToList();
            slowRows[provider] = provided;
            RebuildSlowRows();
            UpdateResults();
            // Their pictures load afterwards, like the applications' icons.
            var missing = provided.Select(row => row.IconPath).OfType<string>().Where(path => !icons.ContainsKey(path)).Distinct().ToList();
            foreach (var path in missing)
            {
                var image = await Task.Run(() => ShellIcon.Load(path), token);
                token.ThrowIfCancellationRequested();
                icons[path] = image;
            }
            if (missing.Count > 0) { RebuildSlowRows(); UpdateResults(); }
        }
    }

    /// <summary>The row with its provider picture when it is already loaded (a local file, never a URL).</summary>
    private Row WithCachedIcon(Row row) =>
        row.IconPath is { } path && icons.TryGetValue(path, out var cached) && cached != null ? row with { Icon = cached, Glyph = "" } : row;

    // MARK: - Rows

    private Row ToolRow(LocalTool tool) =>
        new(tool.Name, "Commande", "\uE756",
            Actions(tool.Name, new LauncherAction("Exécuter", _ => tools.Execute(tool.Id),
                KeepOpen: tool.Id == "files" || tool.Id.StartsWith("launcher.", StringComparison.Ordinal))), Category: "Commandes")
        { Id = "tools:" + tool.Id };

    private Row AppRow(DesktopAppTarget app)
    {
        var path = app.Kind == DesktopAppTargetKind.PackagedApp ? @"shell:AppsFolder\" + app.Target : app.Target;
        icons.TryGetValue(path, out var icon);
        var open = new LauncherAction("Ouvrir", _ => apps.Launch(app));
        // A shortcut or a program on disk can also be shown in Explorer or have its path copied, like a file.
        var menu = app.Kind == DesktopAppTargetKind.PackagedApp
            ? Actions(app.DisplayName, open)
            : Actions(app.DisplayName, open, null,
                new LauncherAction("Afficher l’emplacement", _ => RevealLater(app.Target)) { Glyph = "\uE838" },
                new LauncherAction("Copier le chemin", invocation => invocation.CopyText(app.Target)) { Shortcut = LauncherShortcut.CopyMore });
        return new(app.DisplayName, "Application", icon == null ? "\uECAA" : "", menu, icon) { Id = "apps:" + path, IconPath = path };
    }

    /// <summary>Shows the item in Explorer off the UI thread: a slow or hung shell (up to 5 s) never holds the launcher.</summary>
    private static void RevealLater(string path) => _ = Task.Run(() =>
    {
        try { if (!ExplorerReveal.Select(path)) AppLog.Write("launcher: Explorer could not show the item"); }
        catch (Exception error) { AppLog.Write($"launcher: Explorer reveal failed: {error.GetType().Name}"); }
    });

    private static Row FileRow(LauncherFile f) =>
        new(f.Name, $"{f.Kind} · {f.Path}", "\uE8A5",
            Actions(f.Name,
                new LauncherAction("Ouvrir", _ => f.Open()),
                new LauncherAction("Afficher l’emplacement", _ => RevealLater(f.Path)) { Glyph = "\uE838" },
                new LauncherAction("Copier le chemin", invocation => invocation.CopyText(f.Path)) { Shortcut = LauncherShortcut.CopyMore }),
            Category: "Fichiers et dossiers")
        { Id = LauncherProviderIds.Files + ":" + f.Path };

    /// <summary>The home view's own rows: the favourites in the order they were added, then the most used rows.</summary>
    private List<Row> HomeRows()
    {
        var home = new List<Row>();
        foreach (var favorite in memory.Favorites.Take(HomeFavoriteCount))
            home.Add((Recall(favorite) ?? Missing(favorite)) with { Group = "Favoris" });
        foreach (var frequent in memory.Frequent(HomeFrequentCount * 2))
        {
            if (home.Count(row => row.Group == "Fréquents") >= HomeFrequentCount) break;
            if (Recall(frequent) is { } row) home.Add(row with { Group = "Fréquents" });
        }
        return home;
    }

    /// <summary>The row whose alias is exactly what was typed, then the rows with a personal keyword for it, shown first.</summary>
    private List<Row> PersonalRows(string query)
    {
        var personal = new List<Row>();
        if (memory.ByAlias(query) is { } named && Recall(named) is { } aliased) personal.Add(aliased with { Group = $"Alias « {named.Alias} »" });
        foreach (var tagged in memory.ByKeyword(query, PersonalKeywordCount))
            if (personal.All(row => row.Id != tagged.Key) && Recall(tagged) is { } row) personal.Add(row with { Group = "Mots-clés" });
        return personal;
    }

    /// <summary>
    /// A remembered row as it is now, found again through its source: the applications, the commands, the files, or the
    /// provider named by its id's prefix, by its stable id (LauncherProviderRegistry.Recall). A slow provider's row is
    /// found when it runs.
    /// </summary>
    private Row? Recall(LauncherMemory remembered)
    {
        var key = remembered.Key;
        var prefix = key.Split(':', 2)[0];
        try
        {
            switch (prefix)
            {
                case "apps":
                    return apps.Search(remembered.Title).Select(AppRow).FirstOrDefault(row => row.Id == key);
                case "tools":
                    return tools.Tools.FirstOrDefault(tool => "tools:" + tool.Id == key) is { } tool ? ToolRow(tool) : null;
                case LauncherProviderIds.Files when !providers.Has(LauncherProviderIds.Files):
                    var path = key[(prefix.Length + 1)..];
                    if (Directory.Exists(path)) return FileRow(new LauncherFile(path, "Dossier"));
                    return File.Exists(path) ? FileRow(new LauncherFile(path, Path.GetExtension(path))) : null;
            }
            if (providers.AsyncProviders.FirstOrDefault(provider => provider.Id == prefix) is { } slow) return LateRow(remembered, slow);
            return providers.Recall(key, remembered.Title, AppLog.Write) is { } item ? ProviderRow(item) : null;
        }
        catch (Exception error) { AppLog.Write($"launcher: recall {prefix} failed: {error.GetType().Name}: {error.Message}"); }
        return null;
    }

    /// <summary>A slow provider's remembered row: shown at once from memory, found again only when it is run.</summary>
    private Row LateRow(LauncherMemory remembered, IAsyncLauncherProvider provider)
    {
        var open = new LauncherAction("Ouvrir", invocation => _ = RunLateAsync(provider, remembered, invocation));
        return new Row(remembered.Title, remembered.Subtitle, remembered.Glyph.Length > 0 ? remembered.Glyph : "\uE8A5",
            Actions(remembered.Title, open), Category: remembered.Category.Length > 0 ? remembered.Category : "Résultats") { Id = remembered.Key };
    }

    private static async Task RunLateAsync(IAsyncLauncherProvider provider, LauncherMemory remembered, LauncherInvocation invocation)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var found = await AsyncLauncherSearch.RecallAsync(provider, remembered.Key, remembered.Title, timeout.Token, AppLog.Write);
            if (found is not null) found.Primary.Run(invocation);
            else AppLog.Write($"launcher: remembered {provider.Id} row no longer found");
        }
        catch (Exception error) { AppLog.Write($"launcher: remembered {provider.Id} row failed: {error.GetType().Name}: {error.Message}"); }
    }

    /// <summary>A favourite whose source cannot find it now (a module still loading, a deleted file): kept, and explained.</summary>
    private static Row Missing(LauncherMemory remembered) =>
        new(remembered.Title, "Introuvable pour le moment · Ctrl + K pour le retirer des favoris", remembered.Glyph.Length > 0 ? remembered.Glyph : "\uE783",
            Actions(remembered.Title, new LauncherAction("Ouvrir", _ => { }, KeepOpen: true)
            {
                Done = $"« {remembered.Title} » est introuvable pour le moment. Ctrl + K pour le retirer des favoris.",
            }), Category: remembered.Category)
        { Id = remembered.Key };

    private static LauncherSeen Seen(Row row) => new(row.Id ?? "", row.Name, row.Detail, row.Glyph, row.Category);

    /// <summary>Counts a real use (an action that closed the launcher), never a deletion or a private row.</summary>
    private void Remember(Row row, LauncherMenuEntry entry)
    {
        if (row.Id is null || row.IsPrivate || entry.IsDestructive) return;
        try { memory.RecordUse(Seen(row)); }
        catch (Exception error) { AppLog.Write($"launcher: use not recorded: {error.GetType().Name}"); }
    }

    // MARK: - The launcher's own actions (favourites, alias, shortcut)

    /// <summary>The row's Ctrl + K menu: the module's actions, then the launcher's own, the destructive ones still last.</summary>
    private IReadOnlyList<LauncherMenuEntry> MenuFor(Row row)
    {
        if (row.Id is not { } id || row.IsPrivate) return row.Menu;
        inlineActions.Clear();
        var remembered = memory.Find(id);
        var seen = Seen(row);
        bool moduleFavorite = row.Menu.Any(entry => entry.Shortcut == LauncherShortcut.Favorite);
        bool favorite = remembered?.IsFavorite == true;
        var favoriteTitle = (favorite ? "Retirer des favoris" : "Ajouter aux favoris") + (moduleFavorite ? " du lanceur" : "");
        var own = new List<LauncherMenuEntry>
        {
            Own(new LauncherAction(favoriteTitle, _ => memory.ToggleFavorite(seen), KeepOpen: true)
                {
                    Done = favorite ? "Retiré des favoris du lanceur." : "Ajouté aux favoris : il s’affiche à l’ouverture du lanceur.",
                }, moduleFavorite ? LauncherShortcut.None : LauncherShortcut.Favorite, favorite ? "\uE735" : "\uE734"),
            Own(Inline(remembered?.Alias is { } alias ? $"Modifier l’alias « {alias} »…" : "Définir un alias…", () => OpenPrompt(row, PromptKind.Alias)),
                LauncherShortcut.None, "\uE8EC"),
            Own(Inline(remembered?.Keywords is { Count: > 0 } words ? $"Modifier les mots-clés ({string.Join(", ", words)})…" : "Ajouter des mots-clés…",
                () => OpenPrompt(row, PromptKind.Keywords)), LauncherShortcut.None, "\uE8EC"),
            Own(Inline(remembered?.Hotkey is { } hotkey
                    ? $"Modifier le raccourci global ({hotkey.Label}{(hotkeyIds.ContainsKey(id) ? "" : ", indisponible")})…"
                    : "Attribuer un raccourci global…", () => OpenPrompt(row, PromptKind.Hotkey)),
                LauncherShortcut.None, "\uE765"),
        };
        if (remembered?.Uses > 0)
            own.Add(Own(new LauncherAction("Retirer des fréquents", _ => memory.ForgetUse(id), KeepOpen: true) { Done = "Retiré des fréquents." },
                LauncherShortcut.None, "\uE81C"));
        var menu = row.Menu.ToList();
        var destructive = menu.FindIndex(entry => entry.IsDestructive);
        menu.InsertRange(destructive < 0 ? menu.Count : destructive, own);
        return menu;

        static LauncherMenuEntry Own(LauncherAction action, LauncherShortcut shortcut, string glyph) => new(action, shortcut, glyph, null, false);
    }

    private LauncherAction Inline(string hint, Action open)
    {
        var action = new LauncherAction(hint, _ => open(), KeepOpen: true);
        inlineActions.Add(action);
        return action;
    }

    internal bool PromptOpen => prompt != null;

    internal LauncherPersonalization Personalization => memory;

    /// <summary>The alias or shortcut dialog, in place of the action menu, for the same row.</summary>
    private void OpenPrompt(Row row, PromptKind kind)
    {
        if (row.Id is not { } id) return;
        var remembered = memory.Find(id);
        menuRow = row;
        prompt = (row, kind);
        ActionList.Visibility = Visibility.Collapsed;
        ActionMessage.Visibility = Visibility.Visible;
        ActionMessage.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        if (kind == PromptKind.Alias)
        {
            ActionTitle.Text = $"Alias de « {row.Name} »";
            ActionFilter.IsReadOnly = false;
            ActionFilterHint.Text = "Un mot court, par exemple « vs »";
            ActionFilter.Text = remembered?.Alias ?? "";
            ActionFilter.SelectAll();
            ActionMessage.Text = "Tapez cet alias dans le lanceur pour trouver ce résultat en premier. Entrée enregistre, un champ vide retire l’alias.";
            System.Windows.Automation.AutomationProperties.SetName(ActionFilter, "Alias");
        }
        else if (kind == PromptKind.Keywords)
        {
            ActionTitle.Text = $"Mots-clés de « {row.Name} »";
            ActionFilter.IsReadOnly = false;
            ActionFilterHint.Text = "Par exemple « impots, banque »";
            ActionFilter.Text = remembered?.Keywords is { } words ? string.Join(", ", words) : "";
            ActionFilter.SelectAll();
            ActionMessage.Text = $"Tapez le début d’un de ces mots dans le lanceur pour retrouver ce résultat. Jusqu’à {LauncherPersonalization.MaxKeywords} mots, "
                + "séparés par des virgules ; plusieurs résultats peuvent partager un mot. Entrée enregistre, un champ vide les retire.";
            System.Windows.Automation.AutomationProperties.SetName(ActionFilter, "Mots-clés");
        }
        else
        {
            ActionTitle.Text = $"Raccourci global de « {row.Name} »";
            ActionFilter.IsReadOnly = true;
            ActionFilterHint.Text = "Appuyez sur la combinaison…";
            capturedHotkey = remembered?.Hotkey;
            ActionFilter.Text = capturedHotkey?.Label ?? "";
            ActionMessage.Text = "Il lance l’action principale depuis n’importe quelle application. Ctrl + Alt + une lettre est conseillé. "
                + "Entrée enregistre, Suppr retire le raccourci.";
            System.Windows.Automation.AutomationProperties.SetName(ActionFilter, "Raccourci global");
        }
        ActionFilterHint.Visibility = ActionFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        ActionPanel.Visibility = Visibility.Visible;
        ActionFilter.Focus();
    }

    private void ClosePrompt()
    {
        if (prompt == null) return;
        prompt = null;
        capturedHotkey = null;
        ActionList.Visibility = Visibility.Visible;
        ActionMessage.Visibility = Visibility.Collapsed;
        ActionFilter.IsReadOnly = false;
        ActionFilterHint.Text = "Rechercher une action…";
        System.Windows.Automation.AutomationProperties.SetName(ActionFilter, "Rechercher une action");
    }

    private void PromptProblem(string text)
    {
        ActionMessage.Text = text;
        ActionMessage.SetResourceReference(TextBlock.ForegroundProperty, "Launcher.Danger");
        UIElementAutomationPeer.FromElement(ActionMessage)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void OnPromptKey(KeyEventArgs e, Key key, Row row, PromptKind kind)
    {
        var modifiers = Keyboard.Modifiers;
        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            // One level back: the action menu of the same row.
            e.Handled = true;
            CloseActionMenu(focusQuery: false);
            OpenActionMenu();
            return;
        }
        if (kind == PromptKind.Alias)
        {
            if (key != Key.Enter || modifiers != ModifierKeys.None) return;
            e.Handled = true;
            var typed = ActionFilter.Text;
            if (memory.SetAlias(Seen(row), typed) is { } problem) { PromptProblem(problem); return; }
            var alias = LauncherPersonalization.NormalizeAlias(typed);
            Saved(alias.Length == 0 ? "Alias retiré." : $"Alias « {alias} » enregistré : tapez-le dans le lanceur.");
            return;
        }
        if (kind == PromptKind.Keywords)
        {
            if (key != Key.Enter || modifiers != ModifierKeys.None) return;
            e.Handled = true;
            var typed = ActionFilter.Text;
            if (memory.SetKeywords(Seen(row), typed) is { } problem) { PromptProblem(problem); return; }
            var words = LauncherPersonalization.ParseKeywords(typed);
            Saved(words.Count == 0 ? "Mots-clés retirés." : $"Mots-clés enregistrés : {string.Join(", ", words)}.");
            return;
        }

        // The shortcut dialog takes every key: it records the combination instead of typing.
        e.Handled = true;
        if (modifiers == ModifierKeys.None && key == Key.Enter) { SaveHotkey(row); return; }
        if (modifiers == ModifierKeys.None && key is Key.Delete or Key.Back)
        {
            capturedHotkey = null;
            ActionFilter.Text = "";
            ActionFilterHint.Visibility = Visibility.Visible;
            ActionMessage.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
            ActionMessage.Text = memory.Find(row.Id!)?.Hotkey is null ? "Aucun raccourci." : "Entrée retire le raccourci.";
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            // Modifiers alone: show what is held so far (« Ctrl + Alt + … »).
            var held = ToHotkeyModifiers(modifiers);
            var label = new LauncherHotkey(held, 0).Label;
            ActionFilter.Text = held == LauncherHotkeyModifiers.None ? "" : label[..label.LastIndexOf(" + ", StringComparison.Ordinal)] + " + …";
            ActionFilterHint.Visibility = ActionFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            return;
        }
        if (key == Key.Tab && modifiers == ModifierKeys.None) return;
        var hotkey = new LauncherHotkey(ToHotkeyModifiers(modifiers), KeyInterop.VirtualKeyFromKey(key));
        ActionFilter.Text = hotkey.Label;
        ActionFilterHint.Visibility = Visibility.Hidden;
        if (LauncherHotkeys.Check(hotkey, memory.HotkeyOwners(row.Id)) is { } refused)
        {
            capturedHotkey = null;
            PromptProblem(refused);
            return;
        }
        capturedHotkey = hotkey;
        ActionMessage.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Text.Secondary");
        ActionMessage.Text = $"{hotkey.Label} est libre ici. Entrée l’enregistre.";
    }

    private void SaveHotkey(Row row)
    {
        var id = row.Id!;
        var current = memory.Find(id)?.Hotkey;
        var wanted = capturedHotkey;
        if (wanted == null && ActionFilter.Text.Length > 0) { PromptProblem("Choisissez une autre combinaison, ou Suppr pour n’en mettre aucune."); return; }
        if (wanted == current && (wanted == null || hotkeyIds.ContainsKey(id))) { Saved(wanted == null ? "Aucun raccourci." : $"Raccourci {wanted.Label} conservé."); return; }
        // Windows has the last word: the combination is registered before it is saved.
        UnregisterItemHotkey(id);
        if (wanted != null && !RegisterItemHotkey(id, wanted))
        {
            if (current != null) RegisterItemHotkey(id, current);
            PromptProblem(LauncherHotkeys.RefusedByWindows(wanted));
            return;
        }
        if (memory.SetHotkey(Seen(row), wanted) is { } problem)
        {
            UnregisterItemHotkey(id);
            if (current != null) RegisterItemHotkey(id, current);
            PromptProblem(problem);
            return;
        }
        Saved(wanted == null ? "Raccourci global retiré." : $"{wanted.Label} lance maintenant « {row.Name} », partout dans Windows.");
    }

    /// <summary>Back to the results, on the same row, with the sentence in the status line.</summary>
    private void Saved(string sentence)
    {
        var row = prompt?.Row;
        CloseActionMenu(focusQuery: true);
        reselectId = row?.Id;
        reselectIndex = Math.Max(0, Results.SelectedIndex);
        notice = sentence;
        Refresh();
    }

    private static LauncherHotkeyModifiers ToHotkeyModifiers(ModifierKeys modifiers) =>
        (modifiers.HasFlag(ModifierKeys.Alt) ? LauncherHotkeyModifiers.Alt : 0)
        | (modifiers.HasFlag(ModifierKeys.Control) ? LauncherHotkeyModifiers.Control : 0)
        | (modifiers.HasFlag(ModifierKeys.Shift) ? LauncherHotkeyModifiers.Shift : 0)
        | (modifiers.HasFlag(ModifierKeys.Windows) ? LauncherHotkeyModifiers.Windows : 0);

    // MARK: - Personal global shortcuts

    private void RegisterSavedHotkeys()
    {
        foreach (var remembered in memory.WithHotkeys)
            if (!RegisterItemHotkey(remembered.Key, remembered.Hotkey!))
                AppLog.Write($"launcher: personal shortcut {remembered.Hotkey!.Label} refused by Windows ({Marshal.GetLastWin32Error()})");
    }

    private bool RegisterItemHotkey(string key, LauncherHotkey hotkey)
    {
        var id = nextHotkeyId++;
        if (!RegisterHotKey(handle, id, (uint)hotkey.Modifiers | 0x4000, (uint)hotkey.VirtualKey)) return false;
        hotkeyIds[key] = id;
        return true;
    }

    private void UnregisterItemHotkey(string key)
    {
        if (!hotkeyIds.Remove(key, out var id)) return;
        UnregisterHotKey(handle, id);
    }

    internal IReadOnlyCollection<string> RegisteredItemHotkeys => hotkeyIds.Keys;

    /// <summary>A personal shortcut pressed anywhere: the row's main action, for the window that is in front.</summary>
    private void OnItemHotkey(string key)
    {
        if (memory.Find(key) is not { } remembered) return;
        // While the shortcut dialog listens, the key says who already has it instead of running.
        if (prompt is { Kind: PromptKind.Hotkey })
        {
            ActionFilter.Text = remembered.Hotkey?.Label ?? "";
            capturedHotkey = null;
            PromptProblem($"{remembered.Hotkey?.Label} est déjà le raccourci de « {remembered.Title} ».");
            return;
        }
        if (Recall(remembered) is not { } row)
        {
            AppLog.Write($"launcher: personal shortcut for a row that is not found now");
            if (!IsVisible) Toggle();
            ShowNotice($"« {remembered.Title} » est introuvable pour le moment.");
            return;
        }
        var entry = row.Menu[0];
        if (entry.Action.KeepOpen || entry.Confirm != null)
        {
            // An action that needs the launcher (a mode, a question) opens it first.
            if (!IsVisible) Toggle();
            Run(row, entry);
            return;
        }
        var target = NativeMethods.GetForegroundWindow();
        Remember(row, entry);
        try { entry.Action.Run(new LauncherInvocation(target, new LauncherQuery("")) { CopyText = CopyToClipboard }); }
        catch (Exception error) { AppLog.Write($"launcher: personal shortcut failed: {error.GetType().Name}: {error.Message}"); }
    }

    // MARK: - Preview

    private const int PreviewTextLimit = 4000;
    private static readonly string[] PreviewImageTypes = [".png", ".jpg", ".jpeg", ".bmp", ".gif"];
    private Row? previewRow;

    internal bool PreviewShown => PreviewPane.Visibility == Visibility.Visible;

    /// <summary>The pane opens while at least one result brings a preview, so the list does not jump as the selection moves.</summary>
    private void UpdatePreviewColumn()
    {
        var wanted = Results.ItemsSource is IEnumerable<Row> all && all.Any(row => row.HasPreview);
        var width = new GridLength(wanted ? PreviewWidth : 0);
        if (PreviewColumn.Width != width) PreviewColumn.Width = width;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        var row = PreviewColumn.Width.Value > 0 ? Results.SelectedItem as Row : null;
        // The same row again (an icon arrived, a refresh kept it): keep what is shown or loading.
        if (row != null && previewRow != null && ReferenceEquals(row.Preview, previewRow.Preview) &&
            ReferenceEquals(row.LoadPreview, previewRow.LoadPreview) && row.Name == previewRow.Name && row.Detail == previewRow.Detail)
        {
            previewRow = row;
            return;
        }
        previewLoad?.Cancel();
        var source = previewLoad = new CancellationTokenSource();
        previewRow = row;
        if (row == null)
        {
            PreviewPane.Visibility = Visibility.Collapsed;
            PreviewImage.Source = null;
            return;
        }
        PreviewPane.Visibility = Visibility.Visible;
        ShowPreview(row, row.Preview, source.Token);
        if (row.Preview == null && row.LoadPreview is { } load) _ = LoadPreviewAsync(row, load, source.Token);
    }

    private async Task LoadPreviewAsync(Row row, Func<CancellationToken, Task<LauncherPreview?>> load, CancellationToken token)
    {
        try
        {
            // Moving quickly through the results reads nothing: only the row the selection stops on.
            await Task.Delay(90, token);
            var preview = await Task.Run(() => load(token), token);
            if (token.IsCancellationRequested || !ReferenceEquals(previewRow?.LoadPreview, row.LoadPreview)) return;
            if (preview != null) ShowPreview(previewRow ?? row, preview, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { AppLog.Write($"launcher preview failed: {error.GetType().Name}: {error.Message}"); }
    }

    /// <summary>Read-only text, facts and a local picture; without a preview yet, the row's own title and detail.</summary>
    private void ShowPreview(Row row, LauncherPreview? preview, CancellationToken token)
    {
        PreviewTitle.Text = preview?.Title ?? row.Name;
        var text = preview == null ? row.Detail : preview.Text ?? "";
        PreviewText.Text = text.Length > PreviewTextLimit ? text[..PreviewTextLimit] + "…" : text;
        PreviewText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviewFacts.ItemsSource = preview?.Facts ?? [];
        PreviewScroll.ScrollToTop();
        PreviewImage.Source = null;
        PreviewImageFrame.Visibility = Visibility.Collapsed;
        if (preview?.ImagePath is { Length: > 0 } path) _ = LoadPreviewImage(path, token);
    }

    private async Task LoadPreviewImage(string path, CancellationToken token)
    {
        try
        {
            var image = await Task.Run(() => DecodePreviewImage(path), token);
            if (token.IsCancellationRequested || image == null) return;
            PreviewImage.Source = image;
            PreviewImageFrame.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { AppLog.Write($"launcher preview picture failed: {error.GetType().Name}: {error.Message}"); }
    }

    /// <summary>A picture on a local disk only, decoded small; a URL, a network share, a huge or missing file shows none.</summary>
    private static BitmapSource? DecodePreviewImage(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        if (!PreviewImageTypes.Contains(Path.GetExtension(path).ToLowerInvariant())) return null;
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > 32L * 1024 * 1024) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.DecodePixelWidth = 560;
        image.UriSource = new Uri(path);
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>A provider's item as a row. Its actions run with the window that was in front before the launcher opened.</summary>
    private static Row ProviderRow(LauncherItem item) =>
        new(item.Title, item.Subtitle, item.Glyph, LauncherActions.Menu(item), Category: item.Category)
        {
            Id = item.Id,
            Preview = item.Preview,
            LoadPreview = item.LoadPreview,
            IsPrivate = item.IsPrivate,
            IconPath = item.IconPath is { Length: > 0 } path && !path.Contains("://", StringComparison.Ordinal) ? path : null,
        };

    /// <summary>The menu of a built-in row (application, file, calculation, command), through the same contract as the modules.</summary>
    private static IReadOnlyList<LauncherMenuEntry> Actions(string title, LauncherAction primary, LauncherAction? secondary = null, params LauncherAction[] more) =>
        LauncherActions.Menu(new LauncherItem("", title, "", "", "", 1, primary, secondary) { Actions = more });

    // MARK: - Keys

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (shortcutMenu.IsOpen) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (confirmation != null) { OnConfirmationKey(e, key); return; }
        if (prompt is { } asking) { OnPromptKey(e, key, asking.Row, asking.Kind); return; }
        var modifiers = Keyboard.Modifiers;
        bool control = modifiers.HasFlag(ModifierKeys.Control), shift = modifiers.HasFlag(ModifierKeys.Shift), alt = modifiers.HasFlag(ModifierKeys.Alt);
        var virtualKey = KeyInterop.VirtualKeyFromKey(key);

        if (ActionMenuOpen && menuRow is { } openRow)
        {
            // Échap goes back to the results; the menu keeps the keys of the row it was opened on.
            if (key == Key.Escape) { CloseActionMenu(); e.Handled = true; return; }
            if (key is Key.Up or Key.Down)
            {
                if (ActionList.Items.Count > 0)
                {
                    ActionList.SelectedIndex = Math.Clamp(ActionList.SelectedIndex + (key == Key.Up ? -1 : 1), 0, ActionList.Items.Count - 1);
                    ActionList.ScrollIntoView(ActionList.SelectedItem);
                }
                e.Handled = true;
                return;
            }
            if (key == Key.Enter && modifiers == ModifierKeys.None)
            {
                if (ActionList.SelectedItem is LauncherMenuEntry chosen) Run(openRow, chosen);
                e.Handled = true;
                return;
            }
            var (menuCommand, menuShortcut) = LauncherActions.Resolve(virtualKey, control, shift, alt, ActionFilter.SelectionLength > 0);
            if (menuCommand == LauncherKeyCommand.ToggleMenu) { CloseActionMenu(); e.Handled = true; return; }
            if (menuCommand == LauncherKeyCommand.Shortcut && LauncherActions.Find(menuEntries, menuShortcut) is { } direct)
            {
                e.Handled = true;
                Run(openRow, direct);
            }
            return;
        }

        if (key == Key.Escape)
        {
            // The files mode and the filters are a level of their own: Échap on an empty field comes back to the full search.
            if (filesOnly && Query.Text.Length == 0) LeaveFilesMode();
            else if (!filter.IsAll && Query.Text.Length == 0) ChooseFilter(LauncherFilters.All);
            else Dismiss();
            e.Handled = true;
            return;
        }
        if (key == Key.Back && filesOnly && Query.Text.Length == 0) { LeaveFilesMode(); e.Handled = true; return; }
        if (key == Key.Back && !filter.IsAll && Query.Text.Length == 0) { ChooseFilter(LauncherFilters.All); e.Handled = true; return; }
        // Tab and Maj + Tab change the kind of result shown, while the search field has the focus.
        if (key == Key.Tab && !control && !alt && Query.IsKeyboardFocusWithin)
        {
            ChooseFilter(LauncherFilters.Next(filter, backwards: shift, IsFilterAvailable));
            e.Handled = true;
            return;
        }
        if (key is Key.Up or Key.Down && Results.Items.Count > 0)
        {
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (key == Key.Up ? -1 : 1), 0, Results.Items.Count - 1);
            Results.ScrollIntoView(Results.SelectedItem);
            e.Handled = true;
            return;
        }
        // Selected text in the search field keeps Ctrl + Maj + Suppr for itself (LauncherActions.Resolve).
        var (command, shortcut) = LauncherActions.Resolve(virtualKey, control, shift, alt, Query.SelectionLength > 0);
        if (command == LauncherKeyCommand.ToggleMenu) { OpenActionMenu(); e.Handled = true; return; }
        if (command != LauncherKeyCommand.Shortcut) return;
        // Enter on the shortcut button opens its own menu.
        if (shortcut is LauncherShortcut.Primary or LauncherShortcut.Secondary && Shortcut.IsKeyboardFocused) return;
        // Ctrl + Y stays the search field's redo on rows without a full preview.
        if (shortcut == LauncherShortcut.Preview && (Results.SelectedItem is not Row previewed || LauncherActions.Find(MenuFor(previewed), shortcut) == null)) return;
        e.Handled = true;
        if (Results.SelectedItem is not Row row || closing) return;
        if (LauncherActions.Find(MenuFor(row), shortcut) is { } entry) Run(row, entry);
        else if (shortcut is not (LauncherShortcut.Primary or LauncherShortcut.Secondary))
            ShowNotice($"Aucune action {LauncherActions.Label(shortcut)} pour « {row.Name} ». Ctrl + K affiche les actions possibles.");
    }

    private void OnConfirmationKey(KeyEventArgs e, Key key)
    {
        if (key == Key.Escape) { CancelConfirmation(); e.Handled = true; return; }
        if (key == Key.Enter)
        {
            e.Handled = true;
            if (ConfirmCancel.IsKeyboardFocused) { CancelConfirmation(); return; }
            // A second press of the key that opened the question, or a held Enter, is not an answer.
            if (LauncherActions.AcceptsConfirmationKey(Stopwatch.GetElapsedTime(confirmationShownAt), e.IsRepeat)) AcceptConfirmation();
            return;
        }
        if (key is Key.Left or Key.Right)
        {
            (ConfirmCancel.IsKeyboardFocused ? (Button)ConfirmAccept : ConfirmCancel).Focus();
            e.Handled = true;
            return;
        }
        // Tab and Space stay with the two buttons; nothing else reaches the results while the question is open.
        if (key is not (Key.Tab or Key.Space)) e.Handled = true;
    }

    private void LeaveFilesMode()
    {
        filesOnly = false;
        filter = LauncherFilters.All;
        Refresh();
        Query.Focus();
    }

    /// <summary>Shows only one kind of result (Tab), or everything again; « Fichiers » is the files mode.</summary>
    private void ChooseFilter(LauncherFilter chosen)
    {
        filter = chosen;
        filesOnly = chosen.IsFiles;
        notice = null;
        Refresh();
        Query.Focus();
    }

    private bool IsFilterAvailable(LauncherFilter candidate) => LauncherFilters.IsAvailable(candidate, providers.Has);

    internal string FilterId => filesOnly ? "files" : filter.Id;

    // MARK: - Actions

    internal bool ActionMenuOpen => ActionPanel.Visibility == Visibility.Visible;

    internal bool Confirming => confirmation != null;

    private void OpenActionMenu()
    {
        if (closing || confirmation != null) return;
        if (Results.SelectedItem is not Row row) { ShowNotice("Sélectionnez d’abord un résultat."); return; }
        menuRow = row;
        menuEntries = MenuFor(row);
        ActionTitle.Text = row.Name;
        ActionFilter.Text = "";
        FilterActions();
        ActionPanel.Visibility = Visibility.Visible;
        ActionFilter.Focus();
    }

    private void FilterActions()
    {
        ActionFilterHint.Visibility = ActionFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        if (menuRow is null || prompt != null) return;
        var entries = LauncherActions.Filter(menuEntries, ActionFilter.Text);
        ActionList.ItemsSource = entries;
        ActionList.SelectedIndex = entries.Count > 0 ? 0 : -1;
    }

    private void CloseActionMenu(bool focusQuery = true)
    {
        if (!ActionMenuOpen) return;
        ActionPanel.Visibility = Visibility.Collapsed;
        menuRow = null;
        menuEntries = [];
        ActionList.ItemsSource = null;
        ClosePrompt();
        if (focusQuery && IsVisible) Query.Focus();
    }

    private void ResetOverlays()
    {
        CloseActionMenu(focusQuery: false);
        confirmation = null;
        ConfirmLayer.Visibility = Visibility.Collapsed;
    }

    /// <summary>Runs an action of a row, after asking first when it is destructive.</summary>
    private void Run(Row row, LauncherMenuEntry entry)
    {
        if (closing) return;
        if (entry.Confirm is { } question) { Ask(row, entry, question); return; }
        // The launcher's own dialogs (alias, shortcut) open in place of the menu.
        if (inlineActions.Contains(entry.Action))
        {
            CloseActionMenu(focusQuery: false);
            entry.Action.Run(Invocation());
            return;
        }
        RunNow(row, entry);
    }

    private void Ask(Row row, LauncherMenuEntry entry, LauncherConfirmation question)
    {
        CloseActionMenu(focusQuery: false);
        confirmation = (row, entry);
        confirmationShownAt = Stopwatch.GetTimestamp();
        ConfirmQuestion.Text = question.Question;
        ConfirmDetail.Text = question.Detail;
        ConfirmDetail.Visibility = question.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConfirmAcceptText.Text = question.Accept;
        System.Windows.Automation.AutomationProperties.SetName(ConfirmAccept, $"{question.Accept} (Entrée)");
        ConfirmLayer.Visibility = Visibility.Visible;
        ConfirmAccept.Focus();
    }

    private void AcceptConfirmation()
    {
        if (confirmation is not { } asked) return;
        confirmation = null;
        ConfirmLayer.Visibility = Visibility.Collapsed;
        Query.Focus();
        RunNow(asked.Row, asked.Entry);
    }

    private void CancelConfirmation()
    {
        if (confirmation is not { } asked) return;
        confirmation = null;
        ConfirmLayer.Visibility = Visibility.Collapsed;
        Query.Focus();
        ShowNotice(asked.Entry.IsDestructive ? "Rien n’a été supprimé." : "Action annulée.");
    }

    private void RunNow(Row row, LauncherMenuEntry entry)
    {
        CloseActionMenu(focusQuery: false);
        var action = entry.Action;
        var invocation = Invocation();
        try
        {
            if (action.KeepOpen)
            {
                notice = null;
                action.Run(invocation);
                var said = notice;
                if (row.Id is { } id)
                {
                    // The item changed (a star, a pin, a deletion): search again, on the same row.
                    reselectId = id;
                    reselectIndex = Math.Max(0, Results.SelectedIndex);
                    notice = action.Done ?? said;
                    Refresh();
                }
                else if ((action.Done ?? said) is { } done) ShowNotice(done);
                if (IsVisible && !closing && !ActionMenuOpen) Query.Focus();
                return;
            }
            Cancel();
            Hide();
            SetForegroundWindow(previous);
            Remember(row, entry);
            action.Run(invocation);
        }
        catch (Exception e) { Show(); Activate(); Status.Text = e.Message; }
    }

    /// <summary>What an action receives: the window that was in front, the query, and the launcher's few services.</summary>
    private LauncherInvocation Invocation() => new(previous, new LauncherQuery(Query.Text))
    {
        CopyText = CopyToClipboard,
        // « Fenêtres de cette application », « Changer de périphérique audio »: the search is rewritten and runs again.
        SetQuery = text =>
        {
            if (!IsVisible || closing) return;
            if (filesOnly) filesOnly = false;
            filter = LauncherFilters.All;
            Query.Text = text;
            Query.CaretIndex = Query.Text.Length;
        },
        // A result only known once the action ran (« Volume : 40 % »); RunNow shows it in the status line.
        Notify = text => notice = text,
    };

    private void ShowNotice(string text)
    {
        notice = text;
        Footer();
        UIElementAutomationPeer.FromElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static void CopyToClipboard(string text)
    {
        // The clipboard can be held for a moment by another application.
        for (var attempt = 1; ; attempt++)
        {
            try { Clipboard.SetText(text); return; }
            catch (ExternalException error)
            {
                if (attempt >= 3) { AppLog.Write($"launcher: copy failed: {error.Message}"); return; }
                Thread.Sleep(40);
            }
        }
    }

    /// <summary>The row of <paramref name="list"/> under a mouse event's source, if any.</summary>
    private static ListBoxItem? ItemAt(ListBox list, object? source)
    {
        var node = source as DependencyObject;
        while (node != null && node is not ListBoxItem)
            node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node is ListBoxItem item && ItemsControl.ItemsControlFromItemContainer(item) == list ? item : null;
    }

    [DllImport("user32", SetLastError = true)] private static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint key);
    [DllImport("user32")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
}
