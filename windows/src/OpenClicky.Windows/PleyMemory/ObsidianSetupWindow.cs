// The Obsidian setup assistant (Pley Memory, 0.14): finds the vaults on this PC (those Obsidian knows, then the usual
// folders), lets the person use one or create one in a click, and offers Obsidian itself as an option: the official
// download page, or the official winget package in a console they see. PleyCompanion never needs Obsidian to write the
// memory as Markdown, and nothing here is sent anywhere. Detection and vault work run off the interface thread.

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.PleyMemory;

internal sealed class ObsidianSetupWindow : Window
{
    private readonly PleyMemoryService memory;
    private readonly Preferences preferences;
    private readonly Action<string> done;
    private readonly TextBlock obsidianStatus;
    private readonly Button downloadButton;
    private readonly Button wingetButton;
    private readonly ListBox vaults;
    private readonly Button useButton;
    private readonly TextBox vaultName;
    private readonly TextBlock location;
    private readonly CheckBox writeBox;
    private readonly CheckBox readBox;
    private readonly TextBlock status;
    private readonly CancellationTokenSource closing = new();
    private readonly IDisposable appearanceObservation;
    private string parentFolder;
    private bool busy;

    public static Window ShowFor(Window owner, PleyMemoryService memory, Preferences preferences, Action<string> done)
    {
        var window = new ObsidianSetupWindow(memory, preferences, done) { Owner = owner };
        window.Show();
        return window;
    }

    private ObsidianSetupWindow(PleyMemoryService memory, Preferences preferences, Action<string> done)
    {
        this.memory = memory;
        this.preferences = preferences;
        this.done = done;
        parentFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        Title = "Assistant Obsidian · Pley Memory";
        Width = 620;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 760;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(ObsidianSetupWindow).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
        });
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(ForegroundProperty, "Pley.Text");
        SetResourceReference(FontFamilyProperty, "Pley.Font");
        FontSize = (double)FindResource("Pley.Type.Body");

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(Text("Configurer Obsidian", 16, "Pley.Text", FontWeights.SemiBold));
        root.Children.Add(Caption("Un coffre Obsidian est un simple dossier de notes Markdown sur ce PC. PleyCompanion peut y écrire sa mémoire et, si vous le voulez, lire vos notes pour répondre."));

        // 1. Obsidian itself, optional.
        root.Children.Add(Heading("1. Obsidian (facultatif)"));
        obsidianStatus = Caption("Recherche d’Obsidian et de vos coffres…");
        root.Children.Add(obsidianStatus);
        downloadButton = Quiet("", "Télécharger sur obsidian.md");
        downloadButton.Click += (_, _) => status.Text = ObsidianLauncher.OpenDownloadPage()
            ? "La page officielle de téléchargement s’ouvre dans votre navigateur. Revenez ici une fois Obsidian installé, puis « Rechercher à nouveau »."
            : "Le navigateur n’a pas pu s’ouvrir. Allez sur obsidian.md/download.";
        wingetButton = Quiet("", "Installer avec winget");
        wingetButton.ToolTip = "Installe le paquet officiel « Obsidian.Obsidian » dans une fenêtre de commande visible, sans droits administrateur.";
        wingetButton.Click += async (_, _) => await InstallWithWingetAsync();
        var obsidianActions = Row(downloadButton, wingetButton);
        root.Children.Add(obsidianActions);

        // 2. A vault found on this PC.
        root.Children.Add(Heading("2. Choisir un coffre"));
        vaults = new ListBox
        {
            MinHeight = 60,
            MaxHeight = 180,
            BorderThickness = new Thickness(1),
            Background = Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 6, 0, 0),
        };
        vaults.SetResourceReference(BorderBrushProperty, "Pley.Border");
        AutomationProperties.SetName(vaults, "Coffres trouvés");
        vaults.SelectionChanged += (_, _) => useButton!.IsEnabled = !busy && vaults.SelectedItem is ListBoxItem { Tag: string };
        vaults.MouseDoubleClick += async (_, _) => { if (vaults.SelectedItem is ListBoxItem { Tag: string path }) await UseVaultAsync(path, created: false); };
        root.Children.Add(vaults);
        useButton = Quiet("", "Utiliser ce coffre");
        useButton.IsEnabled = false;
        useButton.Click += async (_, _) => { if (vaults.SelectedItem is ListBoxItem { Tag: string path }) await UseVaultAsync(path, created: false); };
        var again = Quiet("", "Rechercher à nouveau");
        again.Click += async (_, _) => await DetectAsync();
        var otherFolder = Quiet("", "Autre dossier…");
        otherFolder.Click += async (_, _) => await ChooseOtherFolderAsync();
        root.Children.Add(Row(useButton, again, otherFolder));

        // 3. Or a new vault.
        root.Children.Add(Heading("3. Ou créer un coffre"));
        vaultName = new TextBox { Text = ObsidianSetup.DefaultVaultName, Width = 220, Padding = new Thickness(9, 6, 9, 6), BorderThickness = new Thickness(1), MaxLength = 60 };
        vaultName.SetResourceReference(BackgroundProperty, "Pley.Surface.Raised");
        vaultName.SetResourceReference(ForegroundProperty, "Pley.Text");
        vaultName.SetResourceReference(BorderBrushProperty, "Pley.Border");
        AutomationProperties.SetName(vaultName, "Nom du nouveau coffre");
        vaultName.TextChanged += (_, _) => { if (location is not null) ShowLocation(); };
        location = Caption("");
        location.Margin = new Thickness(0, 6, 0, 0);
        var changeLocation = Quiet("", "Changer l’emplacement…");
        changeLocation.Click += (_, _) => ChooseLocation();
        var create = Quiet("", "Créer le coffre");
        create.Click += async (_, _) => await CreateVaultAsync();
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        nameRow.Children.Add(vaultName);
        root.Children.Add(nameRow);
        root.Children.Add(location);
        root.Children.Add(Row(create, changeLocation));

        // Options applied to the chosen or created vault.
        root.Children.Add(Heading("Avec ce coffre"));
        writeBox = Check("Écrire ma mémoire dans le coffre (dossier « PleyCompanion »)", true,
            "Les souvenirs sont écrits dans « Pley Memory.md ». Les lignes que vous y ajoutez reviennent dans Pley Memory.");
        readBox = Check("Lire mes notes pour répondre", memory.Settings.ReadVault,
            "De courts extraits des notes liées à une question l’accompagnent vers le fournisseur de réponses choisi. Les notes marquées #prive ne sont jamais lues.");
        root.Children.Add(writeBox);
        root.Children.Add(readBox);

        status = Caption("");
        status.Margin = new Thickness(0, 12, 0, 0);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        root.Children.Add(status);
        var close = Quiet("", "Fermer");
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 10, 0, 0);
        close.Click += (_, _) => Close();
        root.Children.Add(close);

        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        // High contrast, the Windows animation setting and "Réduire les animations", like every Pley window (Revue Codex).
        ApplyAppearance();
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        Closed += (_, _) =>
        {
            closing.Cancel();
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearanceObservation.Dispose();
        };
        ShowLocation();
        Loaded += async (_, _) => await DetectAsync();
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance() => PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));

    private async Task DetectAsync()
    {
        obsidianStatus.Text = "Recherche d’Obsidian et de vos coffres…";
        vaults.Items.Clear();
        ObsidianDetection detection;
        try
        {
            var token = closing.Token;
            detection = await Task.Run(() => ObsidianSetup.Detect(ObsidianLauncher.CurrentEnvironment(), token), token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error)
        {
            AppLog.Write($"memory: obsidian detection failed ({error.GetType().Name})");
            obsidianStatus.Text = "La recherche n’a pas abouti. Choisissez un dossier ou créez un coffre.";
            return;
        }
        obsidianStatus.Text = detection.Sentence + (detection.IsInstalled ? "" : " Obsidian n’est pas nécessaire pour que PleyCompanion écrive votre mémoire.");
        downloadButton.Visibility = detection.IsInstalled ? Visibility.Collapsed : Visibility.Visible;
        wingetButton.Visibility = !detection.IsInstalled && ObsidianLauncher.HasWinget() ? Visibility.Visible : Visibility.Collapsed;
        var current = memory.Settings.VaultPath;
        foreach (var vault in detection.Vaults)
        {
            var stack = new StackPanel();
            var isCurrent = current is not null && string.Equals(System.IO.Path.TrimEndingDirectorySeparator(current), System.IO.Path.TrimEndingDirectorySeparator(vault.Path), StringComparison.OrdinalIgnoreCase);
            stack.Children.Add(Text(vault.Name + (isCurrent ? " · utilisé" : ""), 13, "Pley.Text", isCurrent ? FontWeights.SemiBold : FontWeights.Normal));
            var detail = Caption((vault.KnownToObsidian ? (vault.IsOpen ? "Ouvert dans Obsidian · " : "Connu d’Obsidian · ") : "Trouvé dans vos dossiers · ") + vault.Path);
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            detail.TextWrapping = TextWrapping.NoWrap;
            stack.Children.Add(detail);
            var item = new ListBoxItem { Content = stack, Tag = vault.Path, Padding = new Thickness(8, 5, 8, 5), ToolTip = vault.Path };
            AutomationProperties.SetName(item, vault.Name);
            vaults.Items.Add(item);
        }
        if (vaults.Items.Count > 0) vaults.SelectedIndex = 0;
        if (vaults.Items.Count == 0) vaults.Items.Add(new ListBoxItem { Content = Caption("Aucun coffre trouvé. Créez-en un ci-dessous : c’est un simple dossier."), IsEnabled = false });
    }

    private async Task InstallWithWingetAsync()
    {
        if (busy) return;
        SetBusy(true, "Installation d’Obsidian dans la fenêtre de commande ouverte. Acceptez ses conditions là-bas si elles s’affichent.");
        bool installed;
        try { installed = await ObsidianLauncher.InstallWithWingetAsync(closing.Token); }
        catch (OperationCanceledException) { return; }
        SetBusy(false, installed ? "Obsidian est installé." : "L’installation n’a pas abouti. Vous pouvez utiliser la page officielle de téléchargement.");
        await DetectAsync();
    }

    private async Task ChooseOtherFolderAsync()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choisir le dossier du coffre Obsidian", Multiselect = false };
        if (dialog.ShowDialog(this) != true) return;
        await UseVaultAsync(dialog.FolderName, created: false);
    }

    private void ChooseLocation()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Où créer le coffre ?", Multiselect = false };
        if (System.IO.Directory.Exists(parentFolder)) dialog.InitialDirectory = parentFolder;
        if (dialog.ShowDialog(this) != true) return;
        parentFolder = dialog.FolderName;
        ShowLocation();
    }

    private void ShowLocation()
    {
        var name = ObsidianSetup.CleanVaultName(vaultName.Text) ?? ObsidianSetup.DefaultVaultName;
        location.Text = $"Emplacement : {System.IO.Path.Combine(parentFolder, name)}";
    }

    private async Task CreateVaultAsync()
    {
        if (busy) return;
        ShowLocation();
        var parent = parentFolder;
        var name = vaultName.Text;
        SetBusy(true, "Création du coffre…");
        VaultCreation creation;
        try { creation = await Task.Run(() => ObsidianSetup.CreateVault(parent, name)); }
        catch (Exception error)
        {
            AppLog.Write($"memory: vault creation failed ({error.GetType().Name})");
            creation = new VaultCreation(null, "Le coffre n’a pas pu être créé.");
        }
        SetBusy(false, creation.Problem ?? "");
        if (creation.Path is { } path) await UseVaultAsync(path, created: !creation.AlreadyExisted);
    }

    /// <summary>Chooses the vault with the options ticked, switches Pley Memory on, writes the memory there and reads the notes.</summary>
    private async Task UseVaultAsync(string path, bool created)
    {
        if (busy) return;
        var check = ObsidianVault.Check(path);
        if (!check.IsUsable)
        {
            status.Text = check.Sentence;
            return;
        }
        preferences.Set(MemorySettings.VaultKey, path);
        preferences.Set(MemorySettings.EnabledKey, true);
        preferences.Set(MemorySettings.WriteVaultKey, writeBox.IsChecked == true);
        preferences.Set(MemorySettings.ReadVaultKey, readBox.IsChecked == true);
        SetBusy(true, "Préparation du coffre…");
        var write = writeBox.IsChecked == true;
        var read = readBox.IsChecked == true;
        string sentence;
        try
        {
            sentence = await Task.Run(() =>
            {
                var parts = new List<string> { created ? "Coffre créé et choisi." : "Coffre choisi." };
                if (write) parts.Add(memory.ExportToVaultNow() is { } problem ? problem : $"Mémoire écrite dans « {memory.Settings.VaultFolder}/{ObsidianVault.MemoryFileName} ».");
                if (read && memory.RebuildVaultIndexNow() is { } index) parts.Add($"{index.Notes.Count} note{(index.Notes.Count > 1 ? "s" : "")} lue{(index.Notes.Count > 1 ? "s" : "")}.");
                return string.Join(" ", parts);
            });
        }
        catch (Exception error)
        {
            AppLog.Write($"memory: vault setup failed ({error.GetType().Name})");
            sentence = "Le coffre est choisi, mais il n’a pas pu être lu ou écrit.";
        }
        SetBusy(false, sentence);
        done(sentence);
        if (ObsidianLauncher.IsProtocolRegistered()) status.Text = sentence + " " + ObsidianLauncher.OpenVault(path);
        else status.Text = sentence + " Dans Obsidian, ouvrez ce dossier avec « Ouvrir un dossier comme coffre ».";
        await DetectAsync();
    }

    private void SetBusy(bool isBusy, string sentence)
    {
        busy = isBusy;
        Cursor = isBusy ? Cursors.Wait : null;
        useButton.IsEnabled = !isBusy && vaults.SelectedItem is ListBoxItem { Tag: string };
        if (sentence.Length > 0) status.Text = sentence;
    }

    // MARK: Building blocks

    private TextBlock Heading(string text)
    {
        var heading = Text(text, 13, "Pley.Text", FontWeights.SemiBold);
        heading.Margin = new Thickness(0, 16, 0, 0);
        return heading;
    }

    private static TextBlock Text(string text, double size, string brush, FontWeight weight)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private TextBlock Caption(string text) => new() { Text = text, Style = (Style)FindResource("Pley.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };

    private CheckBox Check(string label, bool on, string tip)
    {
        var box = new CheckBox { Content = label, IsChecked = on, Margin = new Thickness(0, 6, 0, 0), ToolTip = tip };
        box.SetResourceReference(ForegroundProperty, "Pley.Text");
        AutomationProperties.SetName(box, label);
        AutomationProperties.SetHelpText(box, tip);
        return box;
    }

    private static WrapPanel Row(params Button[] buttons)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var button in buttons)
        {
            button.Margin = new Thickness(0, 0, 8, 4);
            row.Children.Add(button);
        }
        return row;
    }

    private Button Quiet(string glyph, string label)
    {
        var icon = new TextBlock { Text = glyph, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(icon);
        panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = panel, Style = (Style)FindResource("Pley.QuietButton"), ToolTip = label, Cursor = Cursors.Hand };
        AutomationProperties.SetName(button, label);
        return button;
    }
}
