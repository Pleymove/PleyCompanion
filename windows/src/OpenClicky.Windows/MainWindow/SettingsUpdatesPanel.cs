// Settings › Général › Mises à jour (0.12.8): the installed and the available version, the release
// notes, the download's progress, and one clear action at a time (Rechercher, Télécharger, Annuler,
// Installer et redémarrer, Réessayer). The card is drawn like a voice model's card (0.12.7) and
// updates in place as the updater's status changes, so the progress bar moves smoothly.
// 0.12.10: « Recevoir les versions bêta » switches the channel (Stable by default, Beta for the test
// versions); it waits while a check, a download or the restart runs.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Updates;
using WpfUi = Wpf.Ui.Controls;

namespace OpenClicky.Windows.AppWindow;

internal sealed partial class SettingsRowFactory
{
    private UIElement UpdatesPanel(SettingsItem item, string query) => new UpdatesPanelView(services.Updater, item, query);

    private UIElement AutoUpdateRow(SettingsItem item, string query) => new LiveContent(() =>
    {
        var updater = services.Updater;
        var detail = updater.IsConfigured ? item.Detail : "Indisponible pour cette copie (elle n’a pas été installée avec l’installateur).";
        return Ui.Card(Ui.Row(item.Title, detail, query,
            Ui.Toggle(updater.AutomaticallyChecks, isOn => updater.AutomaticallyChecks = isOn, isEnabled: updater.IsConfigured)));
    }, Changes.Of(services.Updater, nameof(IAppUpdater.AutomaticallyChecks)));

    private UIElement BetaChannelRow(SettingsItem item, string query) => new LiveContent(() =>
    {
        var updater = services.Updater;
        var detail = updater.IsConfigured ? item.Detail : "Indisponible pour cette copie (elle n’a pas été installée avec l’installateur).";
        var toggle = Ui.Toggle(updater.Channel == UpdateChannel.Beta, isOn => updater.Channel = isOn ? UpdateChannel.Beta : UpdateChannel.Stable,
            isEnabled: updater.IsConfigured && !updater.Status.IsBusy);
        Ui.AutomationProperties(toggle, item.Title);
        return Ui.Card(Ui.Row(item.Title, detail, query, toggle));
    }, Changes.WhenChanged(services.Updater, () => services.Updater.Status.IsBusy));

    /// <summary>"Recommandé"-style tag: violet text on soft violet (shared with the voice model cards).</summary>
    internal static Border UpdateAccentTag(string text) => AccentTag(text);
}

internal sealed class UpdatesPanelView : Border
{
    private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private readonly IAppUpdater updater;
    private readonly string query;
    private readonly Border iconTile = new() { Width = 40, Height = 40, CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock icon = new() { FontFamily = new FontFamily(IconFont), FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl title = new() { Focusable = false };
    private readonly TextBlock detail = Ui.Text("", SettingsLook.CaptionSize, SettingsLook.TextSecondary);
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 0, 0, 0) };
    private readonly WrapPanel versions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
    private readonly ProgressBar progress = new() { Minimum = 0, Maximum = 100, Height = 4, Margin = new Thickness(0, 14, 0, 0) };
    private readonly StackPanel notes = new() { Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock notesText = Ui.Text("", SettingsLook.CaptionSize, SettingsLook.TextSecondary);
    private readonly TextBlock footer = Ui.Text("", SettingsLook.MicroSize, SettingsLook.TextTertiary);
    private UpdateStage? shownStage;
    private string? shownRelease;

    public UpdatesPanelView(IAppUpdater updater, SettingsItem item, string query)
    {
        this.updater = updater;
        this.query = query;
        Padding = new Thickness(18, 16, 18, 16);
        CornerRadius = new CornerRadius(10);
        BorderThickness = new Thickness(1);
        Margin = new Thickness(0, 0, 0, 10);
        SetResourceReference(BackgroundProperty, SettingsLook.ModelCard);
        SetResourceReference(BorderBrushProperty, SettingsLook.CardStroke);

        iconTile.Child = icon;
        iconTile.SetResourceReference(Border.BackgroundProperty, SettingsLook.AccentTint);
        icon.SetResourceReference(TextBlock.ForegroundProperty, SettingsLook.Accent);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        text.Children.Add(title);
        detail.Margin = new Thickness(0, 3, 0, 0);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(detail, System.Windows.Automation.AutomationLiveSetting.Polite);
        text.Children.Add(detail);

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 160 });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(iconTile);
        Grid.SetColumn(text, 1);
        header.Children.Add(text);
        Grid.SetColumn(buttons, 2);
        header.Children.Add(buttons);

        var notesTitle = Ui.Text("Nouveautés", SettingsLook.CaptionSize, SettingsLook.TextPrimary, FontWeights.SemiBold);
        var notesBox = new Border
        {
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 6, 0, 0),
            Child = new ScrollViewer { Content = notesText, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false },
        };
        notesBox.SetResourceReference(Border.BackgroundProperty, SettingsLook.SubtleFill);
        notes.Children.Add(notesTitle);
        notes.Children.Add(notesBox);

        progress.SetResourceReference(Control.ForegroundProperty, SettingsLook.Accent);
        var hairline = new Border { Height = 1, Margin = new Thickness(0, 14, 0, 10) };
        hairline.SetResourceReference(Border.BackgroundProperty, SettingsLook.Divider);

        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(progress);
        body.Children.Add(versions);
        body.Children.Add(notes);
        body.Children.Add(hairline);
        body.Children.Add(footer);
        Child = body;
        Ui.AutomationProperties(this, item.Title);

        Refresh();
        Loaded += (_, _) =>
        {
            updater.PropertyChanged += OnUpdaterChanged;
            Refresh();
        };
        Unloaded += (_, _) => updater.PropertyChanged -= OnUpdaterChanged;
    }

    private void OnUpdaterChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (Dispatcher.CheckAccess()) Refresh();
        else Dispatcher.BeginInvoke(Refresh);
    }

    private void Refresh()
    {
        var status = updater.Status;
        var presentation = UpdateText.Present(status, updater.CurrentVersion, channel: updater.Channel);
        title.Content = Ui.Highlighted(presentation.Title, query, 15, SettingsLook.TextPrimary, FontWeights.SemiBold);
        detail.Text = presentation.Detail;
        detail.Visibility = presentation.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        icon.Text = Glyph(status.Stage);
        iconTile.SetResourceReference(Border.BackgroundProperty, status.Stage == UpdateStage.Failed ? SettingsLook.SubtleFill : SettingsLook.AccentTint);
        icon.SetResourceReference(TextBlock.ForegroundProperty, status.Stage == UpdateStage.Failed ? SettingsLook.Caution : SettingsLook.Accent);

        progress.Visibility = status.Stage is UpdateStage.Downloading or UpdateStage.Checking or UpdateStage.Restarting ? Visibility.Visible : Visibility.Collapsed;
        progress.IsIndeterminate = status.Stage is UpdateStage.Checking or UpdateStage.Restarting || (status.Stage == UpdateStage.Downloading && status.Percent == 0);
        progress.Value = status.Percent;

        // The buttons and the facts change only with the stage or the release, so a click is never lost to a redraw.
        var releaseKey = status.Release?.Version + "|" + updater.Channel;
        if (shownStage != status.Stage || shownRelease != releaseKey)
        {
            shownStage = status.Stage;
            shownRelease = releaseKey;
            buttons.Children.Clear();
            if (presentation.Secondary != UpdateAction.None) buttons.Children.Add(ActionButton(presentation.Secondary, presentation.SecondaryLabel, isPrimary: false));
            if (presentation.Primary != UpdateAction.None)
            {
                var primary = ActionButton(presentation.Primary, presentation.PrimaryLabel,
                    isPrimary: presentation.Primary is UpdateAction.Download or UpdateAction.InstallAndRestart or UpdateAction.Retry);
                if (buttons.Children.Count > 0) primary.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(primary);
            }
            BuildVersions(status);
            var notesPlain = status.Stage is UpdateStage.Available or UpdateStage.Downloading or UpdateStage.ReadyToInstall
                || status is { Stage: UpdateStage.Failed, Release: not null }
                ? UpdateText.NotesPlainText(status.Release?.NotesMarkdown) : "";
            notesText.Text = notesPlain;
            notes.Visibility = notesPlain.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        var lastCheck = updater.LastCheckDescription;
        footer.Text = updater.IsConfigured
            ? (lastCheck.Length > 0 ? lastCheck + " · " : "") + "Source : GitHub, dépôt Pleymove/PleyCompanion"
            : "Installez PleyCompanion avec PleyCompanion-Setup.exe pour recevoir les mises à jour.";
    }

    private void BuildVersions(UpdateStatus status)
    {
        versions.Children.Clear();
        versions.Children.Add(VersionFact("", $"Installée : {UpdateText.VersionLabel(updater.CurrentVersion)}"));
        versions.Children.Add(VersionFact("", updater.Channel == UpdateChannel.Beta ? "Canal : bêta" : "Canal : stable"));
        if (status.Release is { } release && status.Stage != UpdateStage.UpToDate)
        {
            var available = SettingsRowFactory.UpdateAccentTag($"Disponible : {release.Version}");
            available.Margin = new Thickness(0, 0, 18, 2);
            versions.Children.Add(available);
            versions.Children.Add(VersionFact("", release.HasDelta
                ? $"{UpdateText.Size(release.DeltaSizeBytes)} · différentielle"
                : $"{UpdateText.Size(release.FullSizeBytes)} · paquet complet"));
        }
        if (status.Stage == UpdateStage.ReadyToInstall)
        {
            versions.Children.Add(VersionFact("", "Paquet vérifié (SHA-256)"));
        }
    }

    private static StackPanel VersionFact(string glyph, string text)
    {
        var iconBlock = new TextBlock { Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = 12, Margin = new Thickness(0, 1, 6, 0) };
        iconBlock.SetResourceReference(TextBlock.ForegroundProperty, SettingsLook.TextTertiary);
        var value = Ui.Text(text, SettingsLook.CaptionSize, SettingsLook.TextSecondary, wrap: false);
        value.VerticalAlignment = VerticalAlignment.Center;
        var fact = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 2) };
        fact.Children.Add(iconBlock);
        fact.Children.Add(value);
        return fact;
    }

    private WpfUi.Button ActionButton(UpdateAction action, string label, bool isPrimary)
    {
        Action onClick = action switch
        {
            UpdateAction.Check => updater.CheckNow,
            UpdateAction.Download => updater.Download,
            UpdateAction.Cancel => updater.CancelDownload,
            UpdateAction.InstallAndRestart => updater.InstallAndRestart,
            UpdateAction.Retry => updater.Retry,
            _ => () => { },
        };
        var button = Ui.Button(label, onClick, isPrimary ? WpfUi.ControlAppearance.Primary : WpfUi.ControlAppearance.Secondary);
        Ui.AutomationProperties(button, label);
        return button;
    }

    private static string Glyph(UpdateStage stage) => stage switch
    {
        UpdateStage.Available => "",
        UpdateStage.Downloading => "",
        UpdateStage.ReadyToInstall => "",
        UpdateStage.Restarting => "",
        UpdateStage.UpToDate => "",
        UpdateStage.Failed => "",
        UpdateStage.Disabled => "",
        _ => "",
    };
}
