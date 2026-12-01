using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Interop;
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
    private sealed record Row(string Name, string Detail, string Glyph, Action Run, BitmapSource? Icon = null, Action? Reveal = null, bool KeepOpen = false, string Category = "Applications", string Heading = "")
    {
        /// <summary>Set for a provider's row (LauncherProviders): the hints shown for Enter and Ctrl + Enter.</summary>
        public string? PrimaryHint { get; init; }
        public string? SecondaryHint { get; init; }
        public bool SecondaryKeepsOpen { get; init; }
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
    private string shortcutLabel = "";
    private static readonly (string Name, uint Mod, uint Key)[] Bindings =
        [("Alt + Espace", 1, 32), ("Ctrl + Espace", 2, 32), ("Ctrl + Maj + P", 6, 0x50)];

    internal LauncherWindow(IScreens screens, IDesktopActionExecutor desktop, Preferences preferences, LocalToolRegistry registry,
        LauncherProviderRegistry? providers = null)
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
        tools.Register(new("files", "Rechercher des fichiers", () => { filesOnly = true; Query.Clear(); Refresh(); Query.Focus(); }));
        handle = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(handle).AddHook(Messages);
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
        menu.Items.Add(new Separator { Margin = new Thickness(6, 3, 6, 3) });
        var retry = new MenuItem { Header = "Réessayer le raccourci" };
        retry.Click += (_, _) => RetryShortcut();
        menu.Items.Add(retry);
        Shortcut.Click += (_, _) => { menu.PlacementTarget = Shortcut; menu.IsOpen = true; };
        PreviewKeyDown += OnKey;
        Query.TextChanged += (_, _) => Refresh();
        Results.SelectionChanged += (_, _) => SelectionChanged();
        Results.MouseDoubleClick += (_, _) => Execute(false);
        Closed += (_, _) => { SystemParameters.StaticPropertyChanged -= AppearanceChanged; appearanceObservation.Dispose(); Cancel(); UnregisterHotKey(handle, registeredId); };
    }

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
        else if (searchingFiles || catalogLoading) Status.Text = "Recherche en cours…";
        else if (filesOnly && Query.Text.Trim().Length < 2) Status.Text = "Saisissez au moins deux caractères pour rechercher des fichiers.";
        else Status.Text = Results.Items.Count == 0 ? "Essayez un autre nom ou une recherche plus courte." : $"{Results.Items.Count} résultat{(Results.Items.Count > 1 ? "s" : "")} · Sur cet ordinateur";
    }

    private void UpdateActionHint()
    {
        if (Results.SelectedItem is not Row row) { ActionHint.Text = ""; return; }
        if (row.PrimaryHint is { } primaryHint)
        {
            ActionHint.Text = row.SecondaryHint is { } secondaryHint ? $"Ctrl + ↵  {secondaryHint}    ↵  {primaryHint}" : $"↵  {primaryHint}";
            return;
        }
        ActionHint.Text = row.Reveal != null ? "Ctrl + ↵  Emplacement    ↵  Ouvrir"
            : row.Category == "Calculatrice" ? "↵  Copier le résultat" : row.Category == "Commandes" ? "↵  Exécuter" : "↵  Ouvrir";
    }

    private void SelectionChanged()
    {
        animatedSelection?.BeginAnimation(OpacityProperty, null);
        animatedSelection = null;
        UpdateActionHint();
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
        ModeLabel.Text = filesOnly ? "FICHIERS ET DOSSIERS" : "RECHERCHE LOCALE";
        Footer();
        UpdateActionHint();
        if (!busy) UIElementAutomationPeer.FromElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
    internal bool HasShortcut => registeredId != 0;

    private nint Messages(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 0x312 && registeredId != 0 && wParam == registeredId) { HotkeyMessages++; AppLog.Write($"launcher: WM_HOTKEY hwnd=0x{hwnd:X} id={wParam}"); handled = true; Toggle(); }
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
        searchingFiles = query.Length >= 2;
        Hint.Text = filesOnly ? "Rechercher un fichier ou un dossier…" : "Rechercher une application, une note, un fichier…";
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        var rows = new List<Row>();
        var appIcons = new List<(int Index, string Path)>();
        if (!filesOnly)
        {
            if (query.Length > 0 && Calculator.Evaluate(query) is { } value)
                rows.Add(new(value, "Calculatrice · Copier le résultat", "\uE8EF", () => Clipboard.SetText(value), Category: "Calculatrice"));
            foreach (var tool in tools.Tools.OrderByDescending(t => LauncherSearch.Score(t.Name, query)))
                if (LauncherSearch.Score(tool.Name, query) > 0)
                    rows.Add(new(tool.Name, "Commande", "\uE756", () => tools.Execute(tool.Id), KeepOpen: tool.Id == "files", Category: "Commandes"));
            var launcherQuery = new LauncherQuery(Query.Text);
            var applications = apps.Search(query).ToList();
            var bestApplication = applications.Count == 0 ? 0 : LauncherSearch.Score(applications[0].DisplayName, query);
            var (beforeApplications, afterApplications) = LauncherArrangement.Split(
                providers.Search(launcherQuery, AppLog.Write), launcherQuery, bestApplication);
            void AddProvided(LauncherItem item)
            {
                var row = ProviderRow(item, launcherQuery);
                // A local picture (never a URL) replaces the glyph once loaded, like the applications' icons.
                if (item.IconPath is { Length: > 0 } iconPath && !iconPath.Contains("://", StringComparison.Ordinal))
                {
                    if (icons.TryGetValue(iconPath, out var cached)) { if (cached != null) row = row with { Icon = cached, Glyph = "" }; }
                    else appIcons.Add((rows.Count, iconPath));
                }
                rows.Add(row);
            }
            foreach (var item in beforeApplications) AddProvided(item);
            foreach (var app in applications)
            {
                var path = app.Kind == DesktopAppTargetKind.PackagedApp ? @"shell:AppsFolder\" + app.Target : app.Target;
                if (!icons.TryGetValue(path, out var icon)) appIcons.Add((rows.Count, path));
                rows.Add(new(app.DisplayName, "Application", icon == null ? "\uECAA" : "", () => apps.Launch(app), icon));
            }
            foreach (var item in afterApplications) AddProvided(item);
        }
        ApplyHeadings();
        Results.ItemsSource = rows;
        Results.SelectedIndex = rows.Count > 0 ? 0 : -1;
        UpdateState();
        using var source = new CancellationTokenSource();
        pending = source;
        var token = source.Token;
        try
        {
            await Task.WhenAll(LoadIcons(), FindFiles());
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
                var heading = category != rows[i].Category ? rows[i].Category : "";
                if (rows[i].Heading != heading) rows[i] = rows[i] with { Heading = heading };
                category = rows[i].Category;
            }
        }

        void UpdateResults()
        {
            var selection = Results.SelectedIndex;
            ApplyHeadings();
            Results.Items.Refresh();
            if (rows.Count > 0) Results.SelectedIndex = Math.Clamp(selection, 0, rows.Count - 1);
            UpdateState();
        }

        async Task LoadIcons()
        {
            foreach (var (index, path) in appIcons)
            {
                var image = await Task.Run(() => ShellIcon.Load(path), token);
                token.ThrowIfCancellationRequested();
                icons[path] = image;
                if (image != null) rows[index] = rows[index] with { Icon = image, Glyph = "" };
            }
            if (appIcons.Count > 0) UpdateResults();
        }

        async Task FindFiles()
        {
            if (query.Length < 2) return;
            await Task.Delay(140, token);
            var matches = await files.Search(query, token);
            token.ThrowIfCancellationRequested();
            rows.AddRange(matches.Select(f => new Row(f.Name, $"{f.Kind} · {f.Path}", "\uE8A5", f.Open, Reveal: () => f.Reveal(), Category: "Fichiers et dossiers")));
            searchingFiles = false;
            UpdateResults();
        }
    }

    /// <summary>A provider's item as a row. Its actions run with the window that was in front before the launcher opened.</summary>
    private Row ProviderRow(LauncherItem item, LauncherQuery query)
    {
        var target = previous;
        return new Row(item.Title, item.Subtitle, item.Glyph,
            () => item.Primary.Run(new LauncherInvocation(target, query)),
            Reveal: item.Secondary is { } secondary ? () => secondary.Run(new LauncherInvocation(target, query)) : null,
            KeepOpen: item.Primary.KeepOpen,
            Category: item.Category)
        {
            PrimaryHint = item.Primary.Hint,
            SecondaryHint = item.Secondary?.Hint,
            SecondaryKeepsOpen = item.Secondary?.KeepOpen ?? false,
        };
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (shortcutMenu.IsOpen) return;
        if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; }
        if (e.Key is Key.Up or Key.Down && Results.Items.Count > 0)
        {
            Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Results.Items.Count - 1);
            Results.ScrollIntoView(Results.SelectedItem);
            e.Handled = true;
        }
        if (e.Key == Key.Enter && !Shortcut.IsKeyboardFocused)
        {
            Execute(Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            e.Handled = true;
        }
    }
    private void Execute(bool reveal)
    {
        if (Results.SelectedItem is not Row row || closing) return;
        var action = reveal ? row.Reveal : row.Run;
        if (action == null) return;
        try
        {
            if (reveal ? row.SecondaryKeepsOpen : row.KeepOpen) { action(); return; }
            Cancel();
            Hide();
            SetForegroundWindow(previous);
            action();
        }
        catch (Exception e) { Show(); Activate(); Status.Text = e.Message; }
    }

    [DllImport("user32", SetLastError = true)] private static extern bool RegisterHotKey(nint hwnd, int id, uint mods, uint key);
    [DllImport("user32")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
}
