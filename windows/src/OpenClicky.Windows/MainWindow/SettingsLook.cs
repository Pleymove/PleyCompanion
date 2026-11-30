// Ports SettingsLook (Dictation/UI/SettingsPages.swift) and NSWindow.followAppearanceSetting
// (DictationWindow.swift): the window's colours and type, and the Fluent theme each of its windows
// installs. Since 0.12.7 the window wears PleyCompanion's graphite and violet identity (the Pley.*
// resources the launcher introduced in 0.12.6): solid graphite surfaces in dark, soft lilac greys in
// light, and the violet accent in place of the system's. High contrast keeps the system's colours.
//
// The theme dictionaries are loaded into each window's own Resources, so these windows look right
// without App.xaml. Integration: merge <ui:ThemesDictionary/> and <ui:ControlsDictionary/> into
// App.xaml's resources as well, so context menus and popups outside a window's tree are styled too.

using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Settings;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace OpenClicky.Windows.AppWindow;

public static class SettingsLook
{
    /// <summary>Pley violet on light surfaces (white text on it reads at 5.9:1).</summary>
    public static readonly Color AccentLight = Color.FromRgb(0x6B, 0x4F, 0xD8);
    /// <summary>Pley.Accent, on graphite.</summary>
    public static readonly Color AccentDark = Color.FromRgb(0xC5, 0xAC, 0xFF);
    public static readonly Color Highlighter = Color.FromArgb(0x5A, 0xFF, 0xD6, 0x0A);

    public const double RowTitleSize = 14;
    public const double CaptionSize = 12;
    public const double MicroSize = 11;
    public const double PageTitleSize = 28;
    public const double SectionTitleSize = 14;

    // WPF-UI's Windows 11 resource keys, looked up dynamically so a theme change repaints.
    public const string TextPrimary = "TextFillColorPrimaryBrush";
    public const string TextSecondary = "TextFillColorSecondaryBrush";
    public const string TextTertiary = "TextFillColorTertiaryBrush";
    public const string CardBackground = "CardBackgroundFillColorDefaultBrush";
    public const string CardStroke = "CardStrokeColorDefaultBrush";
    public const string Divider = "DividerStrokeColorDefaultBrush";
    public const string ControlFill = "ControlFillColorDefaultBrush";
    public const string ControlStroke = "ControlStrokeColorDefaultBrush";
    public const string SubtleFill = "SubtleFillColorSecondaryBrush";
    public const string Danger = "SystemFillColorCriticalBrush";
    public const string Success = "SystemFillColorSuccessBrush";
    public const string Caution = "SystemFillColorCautionBrush";
    /// <summary>Our own key: the orange accent for the current theme.</summary>
    public const string Accent = "OpenClickyAccentBrush";
    /// <summary>Our own key: the accent at 12 % (a selected take).</summary>
    public const string Selection = "OpenClickySelectionBrush";
    /// <summary>Our own keys: the rounded container a page's section sits in, Handy-style (its rows inside, divided by hairlines).</summary>
    public const string GroupBackground = "PleySettingsGroupBrush";
    public const string GroupStroke = "PleySettingsGroupStrokeBrush";
    /// <summary>Our own keys: a voice model's card, and its border while the model is the one in use.</summary>
    public const string ModelCard = "PleySettingsModelCardBrush";
    public const string ModelCardActiveStroke = "PleySettingsModelActiveStrokeBrush";
    /// <summary>Our own keys: the violet badge ("Recommandé") and an empty step of a score bar.</summary>
    public const string AccentTint = "PleySettingsAccentTintBrush";
    public const string ScoreTrack = "PleySettingsScoreTrackBrush";
}

/// <summary>The graphite and violet surfaces of the settings window, per theme (Pley.* in PleyPremium.xaml for dark).</summary>
internal sealed record PleySettingsPalette(Color Window, Color Content, Color ContentStroke, Color Card, Color CardStroke, Color Divider,
    Color Text, Color TextSecondary, Color TextTertiary, Color NavigationSelected, Color NavigationHover, Color ScoreTrack)
{
    public static readonly PleySettingsPalette Dark = new(
        Window: Color.FromRgb(0x14, 0x13, 0x19), Content: Color.FromRgb(0x17, 0x16, 0x1E), ContentStroke: Color.FromRgb(0x2A, 0x27, 0x34),
        Card: Color.FromRgb(0x21, 0x1F, 0x2B), CardStroke: Color.FromRgb(0x30, 0x2C, 0x3C), Divider: Color.FromRgb(0x30, 0x2C, 0x3C),
        Text: Color.FromRgb(0xF5, 0xF2, 0xFC), TextSecondary: Color.FromRgb(0xBB, 0xB4, 0xCD), TextTertiary: Color.FromRgb(0x8E, 0x87, 0xA0),
        NavigationSelected: Color.FromRgb(0x39, 0x30, 0x4F), NavigationHover: Color.FromRgb(0x29, 0x26, 0x35), ScoreTrack: Color.FromRgb(0x3A, 0x35, 0x48));

    public static readonly PleySettingsPalette Light = new(
        Window: Color.FromRgb(0xF4, 0xF2, 0xF8), Content: Color.FromRgb(0xFA, 0xF9, 0xFC), ContentStroke: Color.FromRgb(0xE4, 0xE0, 0xEC),
        Card: Color.FromRgb(0xFF, 0xFF, 0xFF), CardStroke: Color.FromRgb(0xE6, 0xE2, 0xEE), Divider: Color.FromRgb(0xEC, 0xE9, 0xF2),
        Text: Color.FromRgb(0x1C, 0x1A, 0x24), TextSecondary: Color.FromRgb(0x5E, 0x58, 0x6E), TextTertiary: Color.FromRgb(0x85, 0x7F, 0x94),
        NavigationSelected: Color.FromRgb(0xEA, 0xE4, 0xFB), NavigationHover: Color.FromRgb(0xEF, 0xEC, 0xF5), ScoreTrack: Color.FromRgb(0xE2, 0xDD, 0xEC));
}

/// <summary>Installs and follows the Fluent theme for one window (light, dark, or Windows' own).</summary>
public sealed class MainWindowTheme : IDisposable
{
    private readonly Window window;
    private readonly IDisposable appearanceSubscription;
    /// <summary>
    /// Where the theme is loaded: the window, and any part of it that does not inherit the window's
    /// resources (NavigationView shows its page in a Frame, whose content is a tree of its own).
    /// </summary>
    private readonly List<(ResourceDictionary Resources, ThemesDictionary Themes)> scopes = [];
    private ApplicationTheme installedTheme = ApplicationTheme.Light;
    private DictationAppearance appearance;

    public bool IsDark { get; private set; }

    /// <summary>Raised after the theme switched (the keyboard sketch and orb previews redraw).</summary>
    public event Action? Changed;

    private MainWindowTheme(Window window, DictationSettings settings)
    {
        this.window = window;
        AddScope(window.Resources);
        appearanceSubscription = WindowAppearance.Follow(settings, newAppearance =>
        {
            appearance = newAppearance;
            if (window.Dispatcher.CheckAccess()) Apply();
            else window.Dispatcher.BeginInvoke(Apply);
        });
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        window.SourceInitialized += (_, _) => Apply();
        window.Closed += (_, _) => Dispose();
    }

    /// <summary>Loads the theme into <paramref name="window"/> and keeps it following the Appearance setting.</summary>
    public static MainWindowTheme Install(Window window, DictationSettings settings) => new(window, settings);

    /// <summary>Loads the theme into another element's resources too (content hosted in a Frame).</summary>
    public void AddScope(FrameworkElement element) => AddScope(element.Resources);

    private void AddScope(ResourceDictionary resources)
    {
        var themes = new ThemesDictionary { Theme = installedTheme };
        resources.MergedDictionaries.Add(themes);
        resources.MergedDictionaries.Add(new ControlsDictionary());
        scopes.Add((resources, themes));
        ApplyAccent(resources, IsDark);
        ApplyPalette(resources, IsDark);
    }

    public static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int usesLight && usesLight == 0;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs arguments)
    {
        if (arguments.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            window.Dispatcher.BeginInvoke(Apply);
    }

    private void Apply()
    {
        var isDark = WindowAppearance.IsDark(appearance, SystemUsesDarkTheme());
        var theme = isDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        for (var index = 0; index < scopes.Count; index++)
        {
            var (resources, themes) = scopes[index];
            if (installedTheme != theme)
            {
                var replacement = new ThemesDictionary { Theme = theme };
                var position = resources.MergedDictionaries.IndexOf(themes);
                if (position >= 0) resources.MergedDictionaries[position] = replacement;
                else resources.MergedDictionaries.Insert(0, replacement);
                scopes[index] = (resources, replacement);
            }
            ApplyAccent(resources, isDark);
            ApplyPalette(resources, isDark);
        }
        installedTheme = theme;
        IsDark = isDark;
        if (window is FluentWindow fluentWindow && new System.Windows.Interop.WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            // Solid graphite rather than Mica, so the window keeps the Pley look whatever the wallpaper;
            // high contrast keeps the system's backdrop and colours.
            var backdrop = SystemParameters.HighContrast ? WindowBackdropType.Mica : WindowBackdropType.None;
            if (fluentWindow.WindowBackdropType != backdrop) fluentWindow.WindowBackdropType = backdrop;
            WindowBackgroundManager.UpdateBackground(window, theme, fluentWindow.WindowBackdropType);
        }
        if (!SystemParameters.HighContrast) window.Background = Frozen((isDark ? PleySettingsPalette.Dark : PleySettingsPalette.Light).Window);
        else window.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
        Changed?.Invoke();
    }

    /// <summary>The Pley violet accent in place of the system's, in this window only.</summary>
    private static void ApplyAccent(ResourceDictionary resources, bool isDark)
    {
        var accent = isDark ? SettingsLook.AccentDark : SettingsLook.AccentLight;
        var lighter = Blend(accent, Colors.White, 0.25);
        var darker = Blend(accent, Colors.Black, 0.2);
        resources["SystemAccentColor"] = accent;
        resources["SystemAccentColorPrimary"] = isDark ? lighter : accent;
        resources["SystemAccentColorSecondary"] = accent;
        resources["SystemAccentColorTertiary"] = isDark ? darker : lighter;
        var accentBrush = Frozen(accent);
        foreach (var key in new[]
                 {
                     "SystemAccentBrush", "SystemAccentColorPrimaryBrush", "SystemAccentColorSecondaryBrush", "SystemAccentColorTertiaryBrush",
                     "AccentFillColorDefaultBrush", "AccentControlElevationBorderBrush",
                 })
        {
            resources[key] = accentBrush;
        }
        resources["AccentFillColorSecondaryBrush"] = Frozen(Color.FromArgb(0xE6, accent.R, accent.G, accent.B));
        resources["AccentFillColorTertiaryBrush"] = Frozen(Color.FromArgb(0xCC, accent.R, accent.G, accent.B));
        resources["AccentTextFillColorPrimaryBrush"] = Frozen(isDark ? lighter : darker);
        resources["AccentTextFillColorSecondaryBrush"] = Frozen(isDark ? lighter : darker);
        resources["AccentTextFillColorTertiaryBrush"] = accentBrush;
        resources["AccentFillColorSelectedTextBackgroundBrush"] = accentBrush;
        resources[SettingsLook.Accent] = accentBrush;
        resources[SettingsLook.Selection] = Frozen(Color.FromArgb(0x1F, accent.R, accent.G, accent.B));
    }

    /// <summary>
    /// The Pley surfaces over WPF-UI's Windows 11 tokens, in this window only. Under high contrast only our
    /// own keys are set, from the system's colours, so every control keeps the contrast theme.
    /// </summary>
    private static void ApplyPalette(ResourceDictionary resources, bool isDark)
    {
        var accent = isDark ? SettingsLook.AccentDark : SettingsLook.AccentLight;
        string[] overridden =
        [
            "ApplicationBackgroundBrush", "NavigationViewContentBackground", "NavigationViewContentGridBorderBrush",
            "CardBackgroundFillColorDefaultBrush", "CardStrokeColorDefaultBrush", "DividerStrokeColorDefaultBrush",
            "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush", "TextFillColorTertiaryBrush",
            "NavigationViewItemBackgroundSelected", "NavigationViewItemBackgroundPointerOver", "NavigationViewItemBackgroundSelectedLeftFluent",
        ];
        if (SystemParameters.HighContrast)
        {
            foreach (var key in overridden) resources.Remove(key);
            resources[SettingsLook.GroupBackground] = SystemColors.WindowBrush;
            resources[SettingsLook.GroupStroke] = SystemColors.WindowTextBrush;
            resources[SettingsLook.ModelCard] = SystemColors.WindowBrush;
            resources[SettingsLook.ModelCardActiveStroke] = SystemColors.HighlightBrush;
            resources[SettingsLook.AccentTint] = SystemColors.HighlightBrush;
            resources[SettingsLook.ScoreTrack] = SystemColors.GrayTextBrush;
            return;
        }
        var palette = isDark ? PleySettingsPalette.Dark : PleySettingsPalette.Light;
        Color[] colors =
        [
            palette.Window, palette.Content, palette.ContentStroke,
            palette.Card, palette.CardStroke, palette.Divider,
            palette.Text, palette.TextSecondary, palette.TextTertiary,
            palette.NavigationSelected, palette.NavigationHover, palette.NavigationSelected,
        ];
        for (var index = 0; index < overridden.Length; index++) resources[overridden[index]] = Frozen(colors[index]);
        resources[SettingsLook.GroupBackground] = Frozen(palette.Card);
        resources[SettingsLook.GroupStroke] = Frozen(palette.CardStroke);
        resources[SettingsLook.ModelCard] = Frozen(palette.Card);
        resources[SettingsLook.ModelCardActiveStroke] = Frozen(Color.FromArgb(isDark ? (byte)0xB0 : (byte)0xC0, accent.R, accent.G, accent.B));
        resources[SettingsLook.AccentTint] = Frozen(Color.FromArgb(isDark ? (byte)0x33 : (byte)0x1F, accent.R, accent.G, accent.B));
        resources[SettingsLook.ScoreTrack] = Frozen(palette.ScoreTrack);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color Blend(Color from, Color to, double amount) => Color.FromRgb(
        (byte)(from.R + (to.R - from.R) * amount), (byte)(from.G + (to.G - from.G) * amount), (byte)(from.B + (to.B - from.B) * amount));

    public void Dispose()
    {
        appearanceSubscription.Dispose();
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}
