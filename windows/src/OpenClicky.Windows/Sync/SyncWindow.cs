//
//  SyncWindow.cs
//  PleyCompanion (Pley Sync)
//
//  The Pley Sync window. Off: how it works in three lines, then the folder to use (OneDrive, Dropbox, a NAS…), the
//  passphrase (twice when the folder is new) and this PC's name, and « Activer la synchronisation ». On: the state and
//  « Synchroniser maintenant », removals waiting for the person's go, what is synchronised, the PCs of the folder, and
//  « Arrêter sur ce PC » with its confirmation in place (no modal dialog).
//
//  Built in code on the shared Pley components (Theme/PleyComponents.xaml, PleyTheme), with system colours in high
//  contrast. Everything slow (deriving the key from the passphrase, a synchronisation) runs in a task: the interface
//  thread never waits for it.
//

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Sync;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Sync;

internal sealed class SyncWindow : Window
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    private readonly SyncModule module;
    private readonly Preferences preferences;
    private readonly StackPanel page;
    private readonly TextBlock status;
    private readonly IDisposable appearanceObservation;
    private bool closed;
    private bool busy;

    // The form while off.
    private TextBox? folderBox;
    private TextBlock? folderHint;
    private PasswordBox? passphraseBox;
    private PasswordBox? confirmBox;
    private FrameworkElement? confirmRow;
    private TextBox? nameBox;
    private Button? connectButton;

    public SyncWindow(SyncModule module, Preferences preferences)
    {
        this.module = module;
        this.preferences = preferences;
        Title = "Pley Sync · PleyCompanion";
        Width = 640;
        Height = 720;
        MinWidth = 500;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        PleyTheme.Install(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 52, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"), UseAeroCaptionButtons = false,
        });
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(ForegroundProperty, "Pley.Text");
        SetResourceReference(FontFamilyProperty, "Pley.Font");

        var header = new Grid { Margin = new Thickness(22, 14, 12, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Text("pley", 14, "Pley.Accent", FontWeights.Bold));
        brand.Children.Add(Text(" / ", 14, "Pley.Border"));
        brand.Children.Add(Text("sync", 14, "Pley.Text", FontWeights.SemiBold));
        titles.Children.Add(brand);
        var title = Text("Pley Sync", 22, "Pley.Text", FontWeights.SemiBold);
        title.Margin = new Thickness(0, 8, 0, 0);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        titles.Children.Add(title);
        titles.Children.Add(Secondary("Vos notes, extraits, liens rapides, mots de dictée et routines sur tous vos PC, sans compte ni serveur.", new Thickness(0, 4, 0, 0)));
        header.Children.Add(titles);
        var close = PleyTheme.MakeButton("Pley.Button.TitleBar", "", "Fermer");
        close.SetResourceReference(FontFamilyProperty, "Pley.Icons");
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Click += (_, _) => Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);

        page = new StackPanel { Margin = new Thickness(22, 8, 22, 22) };
        var scroller = new ScrollViewer
        {
            Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
        };
        scroller.Resources.Add(typeof(ScrollBar), new Style(typeof(ScrollBar), (Style)FindResource("Pley.Scrollbar")));

        status = Secondary("", new Thickness(22, 10, 22, 12));
        status.MaxHeight = 60;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var footer = new Border { Child = status, BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(footer);
        root.Children.Add(scroller);
        var frame = new Border
        {
            Child = root,
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"),
            BorderThickness = (Thickness)FindResource("Pley.Border.Hairline"),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        frame.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        Content = frame;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        };
        module.StateChanged += OnStateChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        Closed += (_, _) =>
        {
            closed = true;
            module.StateChanged -= OnStateChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearanceObservation.Dispose();
        };
        Build();
    }

    public void Present()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Build();
    }

    private void OnStateChanged() => Dispatcher.InvokeAsync(() =>
    {
        if (!closed && !busy) Build();
    });

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance()
    {
        if (!closed) PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));
    }

    // MARK: - Pages

    private void Build()
    {
        page.Children.Clear();
        if (module.Engine.IsConfigured) BuildOn();
        else BuildOff();
    }

    private void BuildOff()
    {
        page.Children.Add(Section("Comment ça marche"));
        var how = new StackPanel();
        how.Children.Add(Bullet("Choisissez un dossier que vous synchronisez déjà entre vos PC : OneDrive, Dropbox, Google Drive, un partage réseau, Syncthing ou une clé USB."));
        how.Children.Add(Bullet("Tout est chiffré sur ce PC avant d’y être écrit : le service de stockage ne voit que des fichiers illisibles."));
        how.Children.Add(Bullet("Sur votre autre PC, choisissez le même dossier et tapez la même phrase secrète."));
        how.Children.Add(Bullet("Jamais synchronisés : clés API, jetons, mots de passe, historiques, dessins et modèles vocaux."));
        page.Children.Add(Card(how));

        page.Children.Add(Section("Activer sur ce PC"));
        var form = new StackPanel();
        form.Children.Add(Label("Dossier partagé"));
        var folderRow = new DockPanel();
        var choose = PleyTheme.MakeButton("Pley.Button.Secondary", "Choisir…", "Choisir le dossier partagé");
        choose.Margin = new Thickness(8, 0, 0, 0);
        choose.Click += (_, _) => ChooseFolder();
        DockPanel.SetDock(choose, Dock.Right);
        folderRow.Children.Add(choose);
        folderBox = Field(SuggestedFolder(), "Dossier partagé");
        folderBox.TextChanged += (_, _) => UpdateFolderHint();
        folderRow.Children.Add(folderBox);
        form.Children.Add(folderRow);
        folderHint = Secondary("", new Thickness(0, 6, 0, 0));
        form.Children.Add(folderHint);

        form.Children.Add(Label("Phrase secrète", top: 16));
        passphraseBox = Password("Phrase secrète");
        form.Children.Add(passphraseBox);
        var confirm = new StackPanel();
        confirm.Children.Add(Label("Confirmer la phrase secrète", top: 10));
        confirmBox = Password("Confirmer la phrase secrète");
        confirm.Children.Add(confirmBox);
        confirmRow = confirm;
        form.Children.Add(confirm);
        form.Children.Add(Secondary("Au moins 8 caractères. Elle chiffre vos données et se tape une fois sur chaque PC. PleyCompanion ne la garde pas : si vous l’oubliez, il faudra recréer la synchronisation (vos données restent sur vos PC).", new Thickness(0, 6, 0, 0)));

        form.Children.Add(Label("Nom de ce PC", top: 16));
        nameBox = Field(SyncSettings.DeviceName(preferences), "Nom de ce PC");
        form.Children.Add(nameBox);

        connectButton = PleyTheme.MakeButton("Pley.Button.Primary", "Activer la synchronisation");
        connectButton.HorizontalAlignment = HorizontalAlignment.Left;
        connectButton.Margin = new Thickness(0, 18, 0, 0);
        connectButton.Click += async (_, _) => await ConnectAsync();
        form.Children.Add(connectButton);
        page.Children.Add(Card(form));
        UpdateFolderHint();
        status.Text = "La synchronisation est désactivée : rien ne quitte ce PC.";
    }

    private void BuildOn()
    {
        var engine = module.Engine;
        var report = engine.LastReport;

        page.Children.Add(Section("État"));
        var state = new StackPanel();
        var line = module.IsRunning ? "Synchronisation en cours…"
            : report is null ? (engine.LastSync is { } last ? $"Dernière synchronisation {When(last)}." : "Première synchronisation dans quelques secondes.")
            : report.Problem is null ? $"{report.Summary} ({When(report.At)})" : report.Problem;
        var headline = Text(line, 15, report?.Problem is null ? "Pley.Text" : "Pley.Warning", FontWeights.SemiBold);
        headline.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(headline, AutomationLiveSetting.Polite);
        state.Children.Add(headline);
        state.Children.Add(Secondary($"Dossier : {engine.FolderPath}", new Thickness(0, 6, 0, 0)));
        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var now = PleyTheme.MakeButton("Pley.Button.Primary", "Synchroniser maintenant");
        now.IsEnabled = !module.IsRunning;
        now.Margin = new Thickness(0, 0, 8, 0);
        now.Click += async (_, _) => await SyncNowAsync();
        buttons.Children.Add(now);
        var open = PleyTheme.MakeButton("Pley.Button.Secondary", "Ouvrir le dossier");
        open.Click += (_, _) => OpenFolder(engine.FolderPath);
        buttons.Children.Add(open);
        state.Children.Add(buttons);
        page.Children.Add(Card(state));

        foreach (var held in report?.Held ?? [])
        {
            var keep = PleyTheme.MakeButton("Pley.Button.Secondary", "Récupérer depuis les autres PC");
            keep.Margin = new Thickness(0, 0, 8, 0);
            keep.Click += async (_, _) => { engine.RecoverRemovals(held.CategoryId); await SyncNowAsync(); };
            var send = PleyTheme.MakeButton("Pley.Button.Danger", "Supprimer aussi sur les autres PC");
            send.Click += async (_, _) => { engine.ConfirmRemovals(held.CategoryId); await SyncNowAsync(); };
            var actions = new WrapPanel();
            actions.Children.Add(keep);
            actions.Children.Add(send);
            var message = PleyTheme.Message(PleyMessageKind.Warning, $"{held.Title} : {held.Count} éléments ont disparu d’un coup sur ce PC",
                "Leur suppression n’a pas été envoyée aux autres PC. Si c’est voulu, envoyez-la. Sinon, récupérez-les.", actions);
            message.Margin = new Thickness(0, 12, 0, 0);
            page.Children.Add(message);
        }

        page.Children.Add(Section("Ce qui est synchronisé"));
        var choices = new StackPanel();
        var chosen = SyncSettings.Categories(preferences).ToHashSet(StringComparer.Ordinal);
        var titles = DataLibrary.DataLibraryModule.Current?.Library.Categories.ToDictionary(category => category.Id, category => category.Title)
            ?? new Dictionary<string, string>();
        foreach (var id in SyncSettings.OfferedCategories)
        {
            var label = titles.GetValueOrDefault(id, id);
            if (id == "settings") label += " (sans clé API ni adresse de serveur)";
            var check = Check(label, chosen.Contains(id));
            check.Checked += (_, _) => SetCategory(id, true);
            check.Unchecked += (_, _) => SetCategory(id, false);
            choices.Children.Add(check);
        }
        var secrets = Check("Inclure les notes et extraits qui ressemblent à une clé ou un mot de passe", preferences.GetBool(SyncSettings.IncludeSecretLookingKey));
        secrets.Margin = new Thickness(0, 10, 0, 0);
        secrets.Checked += (_, _) => { preferences.Set(SyncSettings.IncludeSecretLookingKey, true); _ = module.SyncSoon(); };
        secrets.Unchecked += (_, _) => preferences.Set(SyncSettings.IncludeSecretLookingKey, false);
        choices.Children.Add(secrets);
        choices.Children.Add(Secondary("Un élément changé sur deux PC à la fois est gardé deux fois : la version la plus récente, et l’autre marquée « (copie en conflit) ». Une note supprimée sur un autre PC va dans la corbeille de Pley Notes.", new Thickness(0, 10, 0, 0)));
        page.Children.Add(Card(choices));

        page.Children.Add(Section("Appareils"));
        var devices = new StackPanel();
        foreach (var device in engine.Devices())
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var name = Text(device.IsThisPc ? $"{device.Name} (ce PC)" : device.Name, 14, "Pley.Text", FontWeights.SemiBold);
            name.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(name);
            var detail = device.WrittenAt is { } written ? $"Dernier envoi {When(written)}" : "Rien envoyé pour le moment";
            if (device.AppVersion is { Length: > 0 } version) detail += $" · PleyCompanion {version}";
            row.Children.Add(Secondary(detail, new Thickness(0, 2, 0, 0)));
            if (device.Problem is { } problem) row.Children.Add(Secondary(problem, new Thickness(0, 2, 0, 0), "Pley.Warning"));
            devices.Children.Add(row);
        }
        page.Children.Add(Card(devices));

        if (report?.Problems is { Count: > 0 } problems)
        {
            page.Children.Add(Section("À vérifier"));
            var list = new StackPanel();
            foreach (var problem in problems.Take(12)) list.Children.Add(Bullet(problem));
            if (problems.Count > 12) list.Children.Add(Bullet($"… et {problems.Count - 12} autres."));
            page.Children.Add(Card(list));
        }

        page.Children.Add(Section("Arrêter"));
        var stop = new StackPanel();
        stop.Children.Add(Secondary("Ce PC ne reçoit plus les changements et son fichier est retiré du dossier. Vos données restent sur ce PC et sur les autres.", new Thickness(0)));
        var stopButton = PleyTheme.MakeButton("Pley.Button.Secondary", "Arrêter sur ce PC…");
        stopButton.HorizontalAlignment = HorizontalAlignment.Left;
        stopButton.Margin = new Thickness(0, 12, 0, 0);
        var confirmStop = PleyTheme.MakeButton("Pley.Button.Danger", "Oui, arrêter la synchronisation");
        confirmStop.HorizontalAlignment = HorizontalAlignment.Left;
        confirmStop.Margin = new Thickness(0, 12, 0, 0);
        confirmStop.Visibility = Visibility.Collapsed;
        stopButton.Click += (_, _) =>
        {
            stopButton.Visibility = Visibility.Collapsed;
            confirmStop.Visibility = Visibility.Visible;
            confirmStop.Focus();
        };
        confirmStop.Click += async (_, _) => await StopAsync();
        stop.Children.Add(stopButton);
        stop.Children.Add(confirmStop);
        page.Children.Add(Card(stop));

        status.Text = module.IsRunning ? "Synchronisation en cours…" : $"Synchronisation automatique toutes les {SyncSettings.Interval.TotalMinutes:0} minutes tant que PleyCompanion est ouvert.";
    }

    // MARK: - Actions

    private void ChooseFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choisir le dossier partagé entre vos PC",
            InitialDirectory = Directory.Exists(folderBox?.Text) ? folderBox!.Text : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        if (dialog.ShowDialog(this) == true && folderBox is not null) folderBox.Text = dialog.FolderName;
    }

    private void UpdateFolderHint()
    {
        if (folderBox is null || folderHint is null || confirmRow is null) return;
        var folder = folderBox.Text.Trim();
        var exists = folder.Length > 0 && Path.IsPathFullyQualified(folder) && Directory.Exists(folder);
        var joining = exists && SafeHasSyncFolder(folder);
        folderHint.Text = !exists ? "Choisissez un dossier qui existe sur ce PC."
            : joining ? "Ce dossier contient déjà Pley Sync : ce PC va rejoindre vos autres PC. Tapez la phrase secrète choisie sur le premier."
            : $"Un dossier « {SyncEngine.FolderName} » sera créé ici.";
        confirmRow.Visibility = joining ? Visibility.Collapsed : Visibility.Visible;
    }

    private static bool SafeHasSyncFolder(string folder)
    {
        try { return SyncEngine.HasSyncFolder(folder); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    private async Task ConnectAsync()
    {
        if (busy || folderBox is null || passphraseBox is null || confirmBox is null || nameBox is null || connectButton is null) return;
        var folder = folderBox.Text.Trim();
        var passphrase = passphraseBox.Password;
        if (SyncCrypto.CheckPassphrase(passphrase) is { } weak) { status.Text = weak; passphraseBox.Focus(); return; }
        if (confirmRow?.Visibility == Visibility.Visible && confirmBox.Password != passphrase)
        {
            status.Text = "Les deux phrases secrètes ne sont pas identiques.";
            confirmBox.Focus();
            return;
        }
        var name = nameBox.Text.Trim();
        if (name.Length > 0) preferences.Set(SyncSettings.DeviceNameKey, name.Length <= 60 ? name : name[..60]);
        busy = true;
        connectButton.IsEnabled = false;
        status.Text = "Préparation du chiffrement…";
        SyncSetupResult result;
        try
        {
            result = await Task.Run(() => module.Engine.Connect(folder, passphrase));
        }
        catch (Exception error)
        {
            AppLog.Write($"sync: connect failed: {error.GetType().Name}");
            result = new SyncSetupResult(false, "La synchronisation n’a pas pu être activée.");
        }
        finally
        {
            busy = false;
        }
        if (closed) return;
        if (!result.Succeeded)
        {
            connectButton.IsEnabled = true;
            status.Text = result.Problem;
            return;
        }
        passphraseBox.Clear();
        confirmBox.Clear();
        module.Reconnected();
        Build();
        status.Text = result.Joined ? "Ce PC a rejoint vos autres PC : première synchronisation en cours." : "Synchronisation activée. Faites de même sur votre autre PC, avec le même dossier et la même phrase secrète.";
    }

    private async Task SyncNowAsync()
    {
        if (busy) return;
        status.Text = "Synchronisation en cours…";
        await module.SyncSoon(force: true);
        if (!closed) Build();
    }

    private async Task StopAsync()
    {
        if (busy) return;
        busy = true;
        try
        {
            await Task.Run(() => module.Engine.Stop());
        }
        catch (Exception error)
        {
            AppLog.Write($"sync: stop failed: {error.GetType().Name}");
        }
        finally
        {
            busy = false;
        }
        if (closed) return;
        module.Reconnected();
        Build();
        status.Text = "Synchronisation arrêtée sur ce PC. Vos données sont toujours là.";
    }

    private void SetCategory(string id, bool on)
    {
        var chosen = SyncSettings.Categories(preferences).ToList();
        if (on && !chosen.Contains(id)) chosen.Add(id);
        if (!on) chosen.Remove(id);
        preferences.Set(SyncSettings.CategoriesKey, chosen);
    }

    private void OpenFolder(string? folder)
    {
        if (folder is null || !Directory.Exists(folder)) { status.Text = "Le dossier est introuvable pour le moment."; return; }
        try
        {
            // explorer.exe with the folder as one argument: no shell, nothing interpreted.
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            start.ArgumentList.Add(folder);
            Process.Start(start)?.Dispose();
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException)
        {
            status.Text = "Le dossier n’a pas pu être ouvert.";
        }
    }

    /// <summary>OneDrive's folder when this PC has one (the most common shared folder), else nothing.</summary>
    private static string SuggestedFolder()
    {
        foreach (var variable in new[] { "OneDriveConsumer", "OneDrive", "OneDriveCommercial" })
        {
            var path = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path)) return path;
        }
        return "";
    }

    private static string When(DateTimeOffset at)
    {
        var local = at.ToLocalTime();
        var ago = DateTimeOffset.Now - local;
        if (ago < TimeSpan.FromMinutes(1)) return "à l’instant";
        if (ago < TimeSpan.FromHours(1)) return $"il y a {(int)ago.TotalMinutes} min";
        if (local.Date == DateTime.Today) return $"aujourd’hui à {local.ToString("HH:mm", French)}";
        return $"le {local.ToString("d MMMM à HH:mm", French)}";
    }

    // MARK: - Building blocks

    private static TextBlock Text(string text, double size, string brush, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private static TextBlock Secondary(string text, Thickness margin, string brush = "Pley.Text.Secondary")
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin, FontSize = 12.5 };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private static TextBlock Label(string text, double top = 0)
    {
        var block = Text(text, 13, "Pley.Text", FontWeights.SemiBold);
        block.HorizontalAlignment = HorizontalAlignment.Left;
        block.Margin = new Thickness(0, top, 0, 6);
        return block;
    }

    private static TextBlock Bullet(string text) => Secondary("•  " + text, new Thickness(0, 3, 0, 3));

    private TextBlock Section(string text)
    {
        var block = new TextBlock { Text = text, Margin = new Thickness(2, 20, 0, 8) };
        block.SetResourceReference(StyleProperty, "Pley.Heading.Section");
        AutomationProperties.SetHeadingLevel(block, AutomationHeadingLevel.Level2);
        return block;
    }

    private Border Card(UIElement child)
    {
        var card = new Border { Child = child, Padding = new Thickness(16, 14, 16, 16) };
        card.SetResourceReference(StyleProperty, "Pley.Card");
        return card;
    }

    private static TextBox Field(string text, string spokenName)
    {
        var box = new TextBox { Text = text, MaxLength = 400 };
        box.SetResourceReference(StyleProperty, "Pley.Field");
        AutomationProperties.SetName(box, spokenName);
        return box;
    }

    private static PasswordBox Password(string spokenName)
    {
        var box = new PasswordBox { Padding = new Thickness(10, 7, 10, 7), BorderThickness = new Thickness(1), MaxLength = SyncCrypto.MaxPassphraseLength };
        box.SetResourceReference(BackgroundProperty, "Pley.Surface.Raised");
        box.SetResourceReference(ForegroundProperty, "Pley.Text");
        box.SetResourceReference(BorderBrushProperty, "Pley.Border");
        box.SetResourceReference(PasswordBox.CaretBrushProperty, "Pley.Accent");
        AutomationProperties.SetName(box, spokenName);
        return box;
    }

    private static CheckBox Check(string label, bool isChecked)
    {
        var check = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, IsChecked = isChecked, Margin = new Thickness(0, 4, 0, 4) };
        check.SetResourceReference(StyleProperty, "Pley.CheckBox");
        AutomationProperties.SetName(check, label);
        return check;
    }
}
