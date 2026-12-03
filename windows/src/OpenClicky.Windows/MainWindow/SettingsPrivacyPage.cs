// Ports Dictation/UI/SettingsPrivacyPage.swift and SettingsAboutPage.swift. Privacy & Security:
// the microphone permission (the one Windows has: Settings › Privacy & security › Microphone,
// polled like the island's cards), reading nearby text, what is kept on this PC and for how long,
// where each file lives, and what leaves the PC. About: the version, the source and reporting a bug.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.FileSearch;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Settings;
using OpenClicky.Core.ScreenUnderstanding;
using WpfUi = Wpf.Ui.Controls;

namespace OpenClicky.Windows.AppWindow;

internal sealed partial class SettingsRowFactory
{
    private UIElement? PrivacyRow(SettingsItem item, string query)
    {
        switch (item.Id)
        {
            case "privacy.microphone":
                return new LiveContent(() => Ui.Card(MicrophonePermissionRow(item, query)), Changes.Every(TimeSpan.FromSeconds(1.5)));
            case ScreenPrivacySettings.PausedKey:
                return PreferenceToggleRow(item, query, ScreenPrivacySettings.PausedKey, false);
            case ScreenPrivacySettings.HidePrivateBrowsingKey:
                return PreferenceToggleRow(item, query, ScreenPrivacySettings.HidePrivateBrowsingKey, true);
            case ScreenPrivacySettings.MaskPasswordFieldsKey:
                return PreferenceToggleRow(item, query, ScreenPrivacySettings.MaskPasswordFieldsKey, true);
            case ScreenPrivacySettings.ExcludedAppsKey:
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, ExcludedAppsBox()));
            case FileSearchSettings.Enabled:
                return PreferenceToggleRow(item, query, FileSearchSettings.Enabled, true);
            case FileSearchSettings.Excluded:
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, ExcludedFoldersBox()));
            case "privacy.readNearbyText":
                return SettingsToggleRow(item.Title, item.Detail, query, () => Settings.ReadNearbyText, isOn => Settings.ReadNearbyText = isOn, nameof(DictationSettings.ReadNearbyText));
            case "privacy.pauseBeforeSendingScreen":
                return SettingsToggleRow(item.Title, item.Detail, query, () => Settings.PauseBeforeSendingScreen, isOn => Settings.PauseBeforeSendingScreen = isOn, nameof(DictationSettings.PauseBeforeSendingScreen));
            case "privacy.memoryOnThisMac":
                return SettingsToggleRow(item.Title, item.Detail, query, () => Settings.KeepMemoryOnThisPC, isOn => Settings.KeepMemoryOnThisPC = isOn, nameof(DictationSettings.KeepMemoryOnThisPC));
            case "privacy.incognito":
                return SettingsToggleRow(item.Title, item.Detail, query, () => Settings.Incognito, isOn => Settings.Incognito = isOn, nameof(DictationSettings.Incognito));
            case "privacy.clipboardHistory":
                return SettingsToggleRow(item.Title, item.Detail, query, () => Settings.ClipboardHistoryEnabled, isOn => Settings.ClipboardHistoryEnabled = isOn, nameof(DictationSettings.ClipboardHistoryEnabled));
            case "privacy.retryFailedTakes":
                return SettingsToggleRow(item.Title, item.Detail, query, () => Settings.RetainFailedTakeAudio, isOn =>
                {
                    Settings.RetainFailedTakeAudio = isOn;
                    if (!isOn) services.AudioStore.DiscardAll();
                }, nameof(DictationSettings.RetainFailedTakeAudio));
            case "privacy.myData":
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.Button("Ouvrir…", () => DataLibrary.DataLibraryModule.Current?.Show())));
            case "privacy.sync":
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.Button("Ouvrir…", () => Sync.SyncModule.Current?.Show())));
            case "privacy.deleteTakes":
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.Button("Supprimer l’historique…", DeleteHistory, WpfUi.ControlAppearance.Danger)));
            case "privacy.whereHistory":
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.Button("Afficher dans l’Explorateur", () => Ui.RevealInExplorer(OpenClickyPaths.DictationDatabaseFile))));
            case "privacy.whereSpace":
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.Button("Afficher dans l’Explorateur", () =>
                {
                    Directory.CreateDirectory(OpenClickyPaths.DictationDirectory);
                    Ui.RevealInExplorer(OpenClickyPaths.DictationDirectory);
                })));
            case "privacy.whereKeys":
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.Button("Afficher dans l’Explorateur", () => Ui.RevealInExplorer(OpenClickyPaths.ShellSettingsFile))));
            default:
                return null;
        }
    }

    /// <summary>A switch bound to one boolean preference, redrawn when it changes elsewhere (the tray's « Ne pas regarder l’écran »).</summary>
    private LiveContent PreferenceToggleRow(SettingsItem item, string query, string key, bool defaultValue)
    {
        var preferences = services.Preferences;
        return new LiveContent(
            () => Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.Toggle(preferences.GetBool(key, defaultValue), isOn => preferences.Set(key, isOn)))),
            changed =>
            {
                void OnChanged(string changedKey) { if (changedKey == key) changed(); }
                preferences.Changed += OnChanged;
                return new PreferenceSubscription(() => preferences.Changed -= OnChanged);
            });
    }

    private sealed class PreferenceSubscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    /// <summary>The programs never looked at, comma separated; saved when the box loses focus or on Enter. Empty keeps none.</summary>
    private TextBox ExcludedAppsBox()
    {
        var preferences = services.Preferences;
        string Read() => string.Join(", ", ScreenPrivacySettings.Load(preferences).ExcludedApps);
        var box = new TextBox { Text = Read(), MinWidth = 260, MaxWidth = 360, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Center };
        Ui.AutomationProperties(box, "Applications jamais regardées");
        void Commit()
        {
            var apps = box.Text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            preferences.Set(ScreenPrivacySettings.ExcludedAppsKey, apps);
            box.Text = Read();
        }
        box.LostKeyboardFocus += (_, _) => Commit();
        box.KeyDown += (_, arguments) => { if (arguments.Key == System.Windows.Input.Key.Enter) Commit(); };
        return box;
    }

    /// <summary>The folders the file search never shows, one per line; saved when the box loses focus. Empty excludes none.</summary>
    private TextBox ExcludedFoldersBox()
    {
        var preferences = services.Preferences;
        string Read() => FileExclusions.FromPreferences(preferences.GetStringArray(FileSearchSettings.Excluded)).ToText();
        var box = new TextBox
        {
            Text = Read(), MinWidth = 260, MaxWidth = 360, MinHeight = 76, MaxHeight = 160, AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top,
        };
        Ui.AutomationProperties(box, "Dossiers exclus de la recherche de fichiers");
        void Commit()
        {
            var entries = FileExclusions.FromText(box.Text).Entries.ToArray();
            preferences.Set(FileSearchSettings.Excluded, entries);
            box.Text = Read();
        }
        box.LostKeyboardFocus += (_, _) => Commit();
        return box;
    }

    /// <summary>The microphone's live state: "Allowed", or what Windows has switched off and the way to Settings.</summary>
    private Grid MicrophonePermissionRow(SettingsItem item, string query)
    {
        MicrophoneConsent consent;
        try { consent = services.MicrophonePermission.ReadConsent(); }
        catch (Exception error)
        {
            AppLog.Write($"privacy: couldn't read the microphone consent: {error.Message}");
            consent = MicrophoneConsent.Allowed;
        }
        if (consent == MicrophoneConsent.Allowed)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8 };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, SettingsLook.Success);
            return Ui.Row(item.Title, item.Detail, query, Ui.HStack(6, dot, Ui.Text("Autorisé", SettingsLook.RowTitleSize, SettingsLook.TextSecondary, wrap: false)));
        }
        var whatIsOff = consent switch
        {
            MicrophoneConsent.DeniedForDevice => " L’accès au microphone est désactivé pour ce PC.",
            MicrophoneConsent.DeniedForAllApps => " « Autoriser les applications à accéder à votre microphone » est désactivé.",
            MicrophoneConsent.DeniedForDesktopApps => " « Autoriser les applications de bureau à accéder à votre microphone » est désactivé.",
            _ => "",
        };
        return Ui.Row(item.Title, item.Detail + whatIsOff, query,
            Ui.Button("Autoriser…", services.MicrophonePermission.OpenPrivacySettings, WpfUi.ControlAppearance.Primary));
    }

    private void DeleteHistory()
    {
        if (!SheetWindow.Confirm(actions.OwnerWindow, Settings, "Supprimer toutes les dictées de ce PC ?", "Cette action est irréversible.", "Tout supprimer")) return;
        try { services.TakeStore?.DeleteAll(); }
        catch (TakeStoreException error) { AppLog.Write($"history delete all failed: {error.Message}"); }
        services.AudioStore.DiscardAll();
        services.History.HistoryDidChange();
    }

    private static StackPanel PrivacySummaryNote(string query)
    {
        var note = Ui.Highlighted(SettingsCatalog.PrivacySummaryText, query, SettingsLook.CaptionSize, SettingsLook.TextSecondary);
        var link = Ui.HStack(3,
            Ui.Text("La politique de confidentialité complète se trouve dans le", SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false),
            Ui.LinkButton("README", () => Ui.OpenExternal(AppVersion.ReadmeUrl)),
            Ui.Text(".", SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false));
        link.Margin = new Thickness(0, 4, 0, 0);
        var stack = new StackPanel { Margin = new Thickness(4, 4, 4, 6) };
        stack.Children.Add(note);
        stack.Children.Add(link);
        return stack;
    }

    // MARK: - About

    private UIElement? AboutRow(SettingsItem item, string query)
    {
        switch (item.Id)
        {
            case "about.app":
                // The icon follows the colour picked above it; updates have their own panel since 0.12.8.
                return new LiveContent(() => Ui.Card(AboutAppRow(item), new Thickness(16, 14, 16, 14)),
                    Changes.Of(Settings, nameof(DictationSettings.AppIconColor)));
            case "about.source":
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.HStack(8,
                    Ui.Button("GitHub ↗", () => Ui.OpenExternal(AppVersion.SourceUrl)),
                    Ui.Button("OpenClicky ↗", () => Ui.OpenExternal(AppVersion.UpstreamUrl)))));
            case "about.reportBug":
                return Ui.Card(Ui.Row(item.Title, item.Detail, query, Ui.HStack(8,
                    Ui.Button("Afficher le journal", () => Ui.RevealInExplorer(AppLog.FilePath)),
                    Ui.Button("Signaler un problème ↗", () => Ui.OpenExternal(AppVersion.IssuesUrl)))));
            default:
                return null;
        }
    }

    /// <summary>The app's icon, name and version.</summary>
    private DockPanel AboutAppRow(SettingsItem item)
    {
        var icon = new Image { Source = OpenClickyMarkDrawing.AppIconImage(Settings.AppIconColor), Width = 44, Height = 44 };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(item.Title, 15, SettingsLook.TextPrimary, FontWeights.SemiBold));
        var version = new TextBox
        {
            Text = item.Detail,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            // A TextBox insets its text 2 px on its own; pulled back so it lines up under the name.
            Margin = new Thickness(-2, 0, 0, 0),
            FontSize = SettingsLook.CaptionSize,
            Style = null,
            Template = PlainTextBoxTemplate(),
        };
        version.SetResourceReference(Control.ForegroundProperty, SettingsLook.TextSecondary);
        text.Children.Add(version);
        // Keeps the MIT licence's credit to OpenClicky in the app (0.12.9).
        text.Children.Add(Ui.Text(AppVersion.Credits, SettingsLook.CaptionSize, SettingsLook.TextSecondary));
        text.Children.Add(Ui.Text(AppVersion.ThirdPartyCredits, SettingsLook.CaptionSize, SettingsLook.TextSecondary));
        var row = new DockPanel { LastChildFill = true };
        // HStack sets each later child's left margin to its spacing: the gap is given here.
        row.Children.Add(Ui.HStack(14, icon, text));
        return row;
    }

    /// <summary>A text box drawn as plain text, so the version can be selected and copied (textSelection).</summary>
    private static ControlTemplate PlainTextBoxTemplate()
    {
        var host = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        return new ControlTemplate(typeof(TextBox)) { VisualTree = host };
    }
}
