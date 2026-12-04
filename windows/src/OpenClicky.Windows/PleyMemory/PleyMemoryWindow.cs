// The Pley Memory window (0.14): the switches at the top (Pley Memory, use in answers), a box to add a memory, the
// memories on the left with a ranked search and filters by kind, the chosen one on the right to edit or forget (with
// « Annuler » for a few seconds), and the Obsidian vault at the
// bottom (choose the folder or run the setup assistant, read it for answers, write the memory into it, take back what
// was changed there, open it in Obsidian). Built
// in code on the Pley.* resources like the conversation history. Files are read and written off the interface thread;
// erasing asks for a second click on the same button.

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.PleyMemory;

internal sealed class PleyMemoryWindow : Window
{
    private readonly PleyMemoryService memory;
    private readonly Preferences preferences;
    private readonly Action<string> copy;
    private readonly IDisposable appearanceObservation;
    private readonly CheckBox enabledSwitch;
    private readonly CheckBox answersSwitch;
    private readonly TextBox newText;
    private readonly Button addButton;
    private readonly TextBox search;
    private readonly ListBox list;
    private readonly TextBlock empty;
    private readonly ComboBox kindPicker;
    private readonly TextBox editor;
    private readonly TextBlock detailFacts;
    private readonly Button saveButton;
    private readonly Button copyButton;
    private readonly Button deleteButton;
    private readonly Button clearAllButton;
    private readonly TextBlock vaultPath;
    private readonly CheckBox readVaultSwitch;
    private readonly CheckBox writeVaultSwitch;
    private readonly TextBox vaultFolder;
    private readonly Button exportButton;
    private readonly Button importButton;
    private readonly Button forgetVaultButton;
    private readonly TextBlock vaultStatus;
    private readonly TextBlock status;
    private readonly WrapPanel kindFilters;
    private readonly Button undoButton;
    private readonly Button openVaultButton;
    private readonly DispatcherTimer undoTimer;
    private MemoryKind? kindFilter;
    private MemoryFact? lastForgotten;
    private readonly DispatcherTimer confirmTimer;
    private string? selectedId;
    private bool confirmingDelete;
    private bool confirmingClearAll;
    private bool refreshing;

    public PleyMemoryWindow(PleyMemoryService memory, Preferences preferences, Action<string> copy)
    {
        this.memory = memory;
        this.preferences = preferences;
        this.copy = copy;

        Title = "Pley Memory · PleyCompanion";
        Width = 940;
        Height = 700;
        MinWidth = 720;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{typeof(PleyMemoryWindow).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute),
        });
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 52, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
            CornerRadius = (CornerRadius)FindResource("Pley.Radius.Window"), UseAeroCaptionButtons = false,
        });
        SetResourceReference(BackgroundProperty, "Pley.Surface");
        SetResourceReference(ForegroundProperty, "Pley.Text");
        SetResourceReference(FontFamilyProperty, "Pley.Font");
        FontSize = (double)FindResource("Pley.Type.Body");

        // Header.
        var header = new Grid { Margin = new Thickness(22, 14, 12, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        var brand = new StackPanel { Orientation = Orientation.Horizontal };
        brand.Children.Add(Text("pley", 14, "Pley.Accent", FontWeights.Bold));
        brand.Children.Add(Text(" / ", 14, "Pley.Border"));
        brand.Children.Add(Text("memory", 14, "Pley.Text", FontWeights.SemiBold));
        titles.Children.Add(brand);
        titles.Children.Add(Caption("Ce que l’assistant retient pour vous, gardé uniquement sur ce PC. Dites « retiens que… » ou ajoutez-le ici."));
        header.Children.Add(titles);
        var close = Quiet("", "Fermer");
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Click += (_, _) => Close();
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);

        // Switches.
        enabledSwitch = Switch("Activer Pley Memory", MemorySettings.EnabledKey, false,
            on => on ? "Pley Memory est activée : dites « retiens que… » pour ajouter un souvenir." : "Pley Memory est désactivée : rien n’est retenu ni envoyé. Les souvenirs gardés restent jusqu’à leur suppression.");
        answersSwitch = Switch("Utiliser dans les réponses", MemorySettings.UseInAnswersKey, true,
            on => on ? "Les souvenirs utiles accompagnent vos questions vers le fournisseur de réponses que vous avez choisi." : "Les souvenirs restent sur ce PC et ne sont plus envoyés avec vos questions.");
        answersSwitch.ToolTip = "Les souvenirs liés à votre question sont envoyés avec elle au fournisseur de réponses (Claude ou celui que vous avez choisi).";
        clearAllButton = Quiet("", "Tout effacer", showLabel: true);
        clearAllButton.Click += (_, _) => AskClearAll();
        var toolbar = new DockPanel { Margin = new Thickness(22, 12, 22, 0), LastChildFill = false };
        toolbar.Children.Add(enabledSwitch);
        answersSwitch.Margin = new Thickness(18, 0, 0, 0);
        toolbar.Children.Add(answersSwitch);
        DockPanel.SetDock(clearAllButton, Dock.Right);
        toolbar.Children.Add(clearAllButton);

        // Add a memory.
        newText = Input("Nouveau souvenir");
        newText.MaxLength = MemoryText.MaximumLength;
        var newHint = Hint("Nouveau souvenir, par exemple « Je préfère des réponses courtes »", newText);
        newText.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddFromBox(); e.Handled = true; } };
        addButton = Quiet("", "Ajouter", showLabel: true);
        addButton.Margin = new Thickness(8, 0, 0, 0);
        addButton.Click += (_, _) => AddFromBox();
        var newBox = new Grid();
        newBox.Children.Add(newText);
        newBox.Children.Add(newHint);
        var addRow = new DockPanel { Margin = new Thickness(22, 12, 22, 0) };
        DockPanel.SetDock(addButton, Dock.Right);
        addRow.Children.Add(addButton);
        addRow.Children.Add(newBox);

        // Left: search and list.
        search = Input("Rechercher dans la mémoire");
        var hint = Hint("Rechercher…", search);
        search.TextChanged += (_, _) => Refresh();
        list = new ListBox
        {
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 10, 0, 10),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list, "Souvenirs");
        list.SelectionChanged += (_, _) => { if (!refreshing && list.SelectedItem is ListBoxItem { Tag: string id }) ShowFact(id); };
        empty = Caption("");
        empty.TextWrapping = TextWrapping.Wrap;
        empty.Margin = new Thickness(4, 14, 4, 0);
        var searchBox = new Grid();
        searchBox.Children.Add(search);
        searchBox.Children.Add(hint);
        // Filters by kind: « Tout », then one per kind with its count.
        kindFilters = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetName(kindFilters, "Filtrer par type");
        list.KeyDown += (_, e) => { if (e.Key == Key.Delete && selectedId is not null) { AskDelete(); e.Handled = true; } };
        var left = new DockPanel { Margin = new Thickness(22, 14, 12, 0) };
        DockPanel.SetDock(searchBox, Dock.Top);
        DockPanel.SetDock(kindFilters, Dock.Top);
        DockPanel.SetDock(empty, Dock.Top);
        left.Children.Add(searchBox);
        left.Children.Add(kindFilters);
        left.Children.Add(empty);
        left.Children.Add(list);

        // Right: the chosen memory.
        kindPicker = new ComboBox { MinWidth = 180, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (id, title) in MemoryKinds.Choices) kindPicker.Items.Add(new ComboBoxItem { Content = title, Tag = id });
        AutomationProperties.SetName(kindPicker, "Type de souvenir");
        detailFacts = Caption("");
        detailFacts.Margin = new Thickness(0, 6, 0, 0);
        editor = new TextBox
        {
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = false,
            MaxLength = MemoryText.MaximumLength,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 10, 0, 10),
            MinHeight = 90,
            Background = Brushes.Transparent,
        };
        editor.SetResourceReference(ForegroundProperty, "Pley.Text");
        editor.SetResourceReference(BorderBrushProperty, "Pley.Border");
        editor.SetResourceReference(TextBoxBase.CaretBrushProperty, "Pley.Accent");
        AutomationProperties.SetName(editor, "Texte du souvenir");
        saveButton = Quiet("", "Enregistrer", showLabel: true);
        saveButton.Click += (_, _) => SaveSelected();
        copyButton = Quiet("", "Copier", showLabel: true);
        copyButton.Click += (_, _) =>
        {
            if (selectedId is { } id && memory.Store.Get(id) is { } fact)
            {
                copy(fact.Text);
                status.Text = "Souvenir copié.";
            }
        };
        deleteButton = Quiet("", "Oublier", showLabel: true);
        deleteButton.Click += (_, _) => AskDelete();
        var actions = new WrapPanel();
        foreach (var button in new[] { saveButton, copyButton, deleteButton })
        {
            button.Margin = new Thickness(0, 0, 8, 6);
            actions.Children.Add(button);
        }
        var right = new StackPanel { Margin = new Thickness(12, 14, 22, 0) };
        right.Children.Add(Text("Souvenir choisi", 13, "Pley.Text", FontWeights.SemiBold));
        right.Children.Add(detailFacts);
        right.Children.Add(editor);
        right.Children.Add(kindPicker);
        actions.Margin = new Thickness(0, 12, 0, 0);
        right.Children.Add(actions);

        // Bottom: the Obsidian vault.
        vaultPath = Caption("");
        vaultPath.TextTrimming = TextTrimming.CharacterEllipsis;
        var chooseVault = Quiet("", "Choisir le coffre…", showLabel: true);
        chooseVault.Click += (_, _) => ChooseVault();
        var setupButton = Quiet("", "Assistant Obsidian…", showLabel: true);
        setupButton.Margin = new Thickness(0, 0, 8, 0);
        setupButton.ToolTip = "Trouver vos coffres, en créer un, ou installer Obsidian (facultatif).";
        setupButton.Click += (_, _) => ShowObsidianSetup();
        openVaultButton = Quiet("", "Ouvrir dans Obsidian", showLabel: true);
        openVaultButton.Click += (_, _) =>
        {
            if (memory.Settings.VaultPath is { } path) status.Text = ObsidianLauncher.OpenVault(path);
        };
        forgetVaultButton = Quiet("", "Ne plus utiliser", showLabel: true);
        forgetVaultButton.Margin = new Thickness(8, 0, 0, 0);
        forgetVaultButton.Click += (_, _) =>
        {
            preferences.Remove(MemorySettings.VaultKey);
            status.Text = "Le coffre n’est plus utilisé. Ses fichiers ne sont pas modifiés.";
            ShowVault();
        };
        readVaultSwitch = Switch("Lire le coffre pour répondre", MemorySettings.ReadVaultKey, false,
            on => on ? "Les extraits des notes liées à une question l’accompagnent vers le fournisseur de réponses. Les notes marquées « private: true » ou #prive ne sont jamais lues." : "Le coffre n’est plus lu pour répondre.");
        readVaultSwitch.ToolTip = "Seuls de courts extraits des notes liées à votre question sont envoyés. Les dossiers cachés et les notes privées sont ignorés.";
        writeVaultSwitch = Switch("Écrire la mémoire dans le coffre", MemorySettings.WriteVaultKey, false,
            on => on ? "La mémoire est écrite dans « Pley Memory.md » du coffre après chaque changement. Les lignes que vous y ajoutez reviennent ici." : "La mémoire n’est plus écrite dans le coffre. Le fichier déjà écrit reste.");
        vaultFolder = Input("Dossier du coffre pour Pley Memory");
        vaultFolder.Width = 180;
        vaultFolder.Text = memory.Settings.VaultFolder;
        vaultFolder.LostKeyboardFocus += (_, _) => CommitFolder();
        vaultFolder.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitFolder(); e.Handled = true; } };
        exportButton = Quiet("", "Écrire maintenant", showLabel: true);
        exportButton.Click += (_, _) => RunVaultWork("Écriture dans le coffre…", () =>
        {
            var problem = memory.ExportToVaultNow();
            return problem ?? $"Mémoire écrite dans « {memory.Settings.VaultFolder}/{ObsidianVault.MemoryFileName} ».";
        });
        importButton = Quiet("", "Reprendre depuis Obsidian", showLabel: true);
        importButton.Click += (_, _) => RunVaultWork("Lecture du coffre…", () => memory.ImportFromVaultNow().Sentence);
        var reindexButton = Quiet("", "Relire les notes", showLabel: true);
        reindexButton.Click += (_, _) => RunVaultWork("Lecture des notes…", () =>
        {
            var index = memory.RebuildVaultIndexNow();
            return index is null ? "Aucun coffre choisi." : IndexSentence(index);
        });
        vaultStatus = Caption("");
        vaultStatus.TextWrapping = TextWrapping.Wrap;

        var vaultRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(chooseVault, Dock.Right);
        DockPanel.SetDock(forgetVaultButton, Dock.Right);
        DockPanel.SetDock(setupButton, Dock.Right);
        vaultRow.Children.Add(forgetVaultButton);
        vaultRow.Children.Add(chooseVault);
        vaultRow.Children.Add(setupButton);
        vaultRow.Children.Add(vaultPath);
        var switches = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        switches.Children.Add(readVaultSwitch);
        writeVaultSwitch.Margin = new Thickness(18, 0, 0, 0);
        switches.Children.Add(writeVaultSwitch);
        var folderLabel = Caption("Dossier :");
        folderLabel.Margin = new Thickness(18, 0, 6, 0);
        switches.Children.Add(folderLabel);
        switches.Children.Add(vaultFolder);
        var vaultActions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var button in new[] { exportButton, importButton, reindexButton, openVaultButton })
        {
            button.Margin = new Thickness(0, 0, 8, 6);
            vaultActions.Children.Add(button);
        }
        var vaultPanel = new StackPanel { Margin = new Thickness(22, 4, 22, 0) };
        var separator = new Border { Height = 1, Margin = new Thickness(0, 4, 0, 10) };
        separator.SetResourceReference(Border.BackgroundProperty, "Pley.Border");
        vaultPanel.Children.Add(separator);
        vaultPanel.Children.Add(Text("Coffre Obsidian", 13, "Pley.Text", FontWeights.SemiBold));
        vaultPanel.Children.Add(Caption("Un dossier de notes Markdown sur ce PC. Aucun plugin ni compte : PleyCompanion lit et écrit des fichiers."));
        vaultPanel.Children.Add(vaultRow);
        vaultPanel.Children.Add(switches);
        vaultPanel.Children.Add(vaultActions);
        vaultPanel.Children.Add(vaultStatus);

        status = Caption("");
        status.TextWrapping = TextWrapping.Wrap;
        status.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        undoButton = Quiet("", "Annuler", showLabel: true);
        undoButton.Margin = new Thickness(10, 0, 0, 0);
        undoButton.Visibility = Visibility.Collapsed;
        undoButton.Click += (_, _) => UndoForget();
        var statusRow = new DockPanel { Margin = new Thickness(22, 4, 22, 14) };
        DockPanel.SetDock(undoButton, Dock.Right);
        statusRow.Children.Add(undoButton);
        statusRow.Children.Add(status);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(left);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);
        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(addRow, Dock.Top);
        DockPanel.SetDock(statusRow, Dock.Bottom);
        DockPanel.SetDock(vaultPanel, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(toolbar);
        root.Children.Add(addRow);
        root.Children.Add(statusRow);
        root.Children.Add(vaultPanel);
        root.Children.Add(body);
        Content = root;

        undoTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(12) };
        undoTimer.Tick += (_, _) =>
        {
            undoTimer.Stop();
            lastForgotten = null;
            undoButton.Visibility = Visibility.Collapsed;
        };
        confirmTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        confirmTimer.Tick += (_, _) =>
        {
            confirmTimer.Stop();
            confirmingDelete = false;
            confirmingClearAll = false;
            PaintConfirmations();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); e.Handled = true; }
            else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { newText.Focus(); e.Handled = true; }
            else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && editor.IsKeyboardFocusWithin) { SaveSelected(); e.Handled = true; }
        };
        memory.Store.Changed += OnMemoryChanged;
        memory.VaultChanged += OnVaultChanged;
        preferences.Changed += OnPreferenceChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        appearanceObservation = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        Closed += (_, _) =>
        {
            CommitFolder();
            memory.Store.Changed -= OnMemoryChanged;
            memory.VaultChanged -= OnVaultChanged;
            preferences.Changed -= OnPreferenceChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearanceObservation.Dispose();
            confirmTimer.Stop();
            undoTimer.Stop();
        };
        ApplyAppearance();
        Refresh();
        ShowVault();
        ShowStoreProblem();
        Loaded += (_, _) => newText.Focus();
    }

    // MARK: Memories

    private void OnMemoryChanged() => Dispatcher.InvokeAsync(Refresh);

    private void OnVaultChanged() => Dispatcher.InvokeAsync(ShowVault);

    private void OnPreferenceChanged(string key)
    {
        if (key.StartsWith("memory.", StringComparison.Ordinal)) Dispatcher.InvokeAsync(() =>
        {
            enabledSwitch.IsChecked = memory.Settings.Enabled;
            answersSwitch.IsChecked = memory.Settings.UseInAnswers;
            readVaultSwitch.IsChecked = memory.Settings.ReadVault;
            writeVaultSwitch.IsChecked = memory.Settings.WriteVault;
            Refresh();
            ShowVault();
        });
    }

    private void ShowStoreProblem()
    {
        var problem = memory.Store.Problem switch
        {
            MemoryStoreProblem.Unreadable => "L’ancienne mémoire était illisible : elle a été mise de côté.",
            MemoryStoreProblem.UnreadableNotSetAside => "La mémoire est illisible et n’est pas modifiée.",
            MemoryStoreProblem.NewerFormat => "La mémoire vient d’une version plus récente : elle est en lecture seule.",
            _ => "",
        };
        if (problem.Length > 0) status.Text = problem;
    }

    private void AddFromBox()
    {
        if (newText.Text.Trim().Length == 0) return;
        if (!memory.Settings.Enabled)
        {
            status.Text = "Activez Pley Memory pour ajouter un souvenir.";
            return;
        }
        var result = memory.Remember(newText.Text, MemorySources.Manual);
        status.Text = PleyMemoryService.Sentence(result);
        if (result.Succeeded)
        {
            newText.Text = "";
            selectedId = result.Fact!.Id;
            search.Text = "";
            Refresh();
        }
    }

    private void Refresh()
    {
        refreshing = true;
        try
        {
            list.Items.Clear();
            var facts = memory.Store.Facts;
            PaintKindFilters(facts);
            var ofKind = kindFilter is { } wanted ? facts.Where(fact => fact.Kind == wanted).ToList() : facts;
            // A search ranks the memories (KnowledgeSearch), and keeps any that holds the typed text as it is.
            var folded = Core.Notes.NoteSearch.Fold(search.Text.Trim());
            var shown = search.Text.Trim().Length == 0 ? ofKind
                : MemoryPrompt.Rank(ofKind, search.Text)
                    .Select(entry => (entry.Fact, Score: entry.Score + (Core.Notes.NoteSearch.Fold(entry.Fact.Text).Contains(folded, StringComparison.Ordinal) ? 100 : 0)))
                    .Where(entry => entry.Score > 0)
                    .OrderByDescending(entry => entry.Score)
                    .Select(entry => entry.Fact)
                    .ToList();
            foreach (var fact in shown) list.Items.Add(Row(fact));
            var settings = memory.Settings;
            empty.Text = shown.Count > 0 ? ""
                : facts.Count > 0 && search.Text.Trim().Length == 0 ? "Aucun souvenir de ce type."
                : facts.Count > 0 ? "Aucun souvenir ne contient ces mots."
                : settings.Enabled ? "Aucun souvenir pour l’instant. Dites « retiens que… » ou écrivez-le ci-dessus."
                : "Pley Memory est désactivée. Cochez « Activer Pley Memory » pour commencer.";
            empty.Visibility = empty.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var keep = selectedId is { } id && shown.Any(fact => fact.Id == id) ? id : shown.FirstOrDefault()?.Id;
            foreach (ListBoxItem item in list.Items)
                if (item.Tag is string tag && tag == keep) list.SelectedItem = item;
            newText.IsEnabled = addButton.IsEnabled = settings.Enabled && memory.Store.CanWrite;
            answersSwitch.IsEnabled = settings.Enabled;
        }
        finally { refreshing = false; }
        ShowFact(list.SelectedItem is ListBoxItem { Tag: string selected } ? selected : null);
    }

    private ListBoxItem Row(MemoryFact fact)
    {
        var stack = new StackPanel();
        var title = Text(fact.Text, 13, "Pley.Text");
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(title);
        var when = Caption($"{MemoryKinds.Title(fact.Kind)} · {fact.UpdatedAt.LocalDateTime:d MMM yyyy}{SourceSuffix(fact.Source)}");
        when.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(when);
        var item = new ListBoxItem { Content = stack, Tag = fact.Id, Padding = new Thickness(8, 6, 8, 6) };
        AutomationProperties.SetName(item, fact.Title);
        return item;
    }

    private static string SourceSuffix(string source) => source switch
    {
        MemorySources.Voice => " · à la voix",
        MemorySources.Obsidian => " · depuis Obsidian",
        MemorySources.Backup => " · restauré",
        MemorySources.Launcher => " · depuis le lanceur",
        _ => "",
    };

    private void ShowFact(string? id)
    {
        selectedId = id;
        confirmingDelete = false;
        var fact = id is null ? null : memory.Store.Get(id);
        editor.Text = fact?.Text ?? "";
        detailFacts.Text = fact is null ? "Choisissez un souvenir à gauche."
            : $"Ajouté le {fact.CreatedAt.LocalDateTime:d MMMM yyyy}{(fact.UpdatedAt > fact.CreatedAt ? $", modifié le {fact.UpdatedAt.LocalDateTime:d MMMM yyyy}" : "")}{SourceSuffix(fact.Source)}";
        var kindId = fact is null ? "fact" : MemoryKinds.Id(fact.Kind);
        foreach (ComboBoxItem item in kindPicker.Items)
            if (item.Tag as string == kindId) kindPicker.SelectedItem = item;
        var writable = memory.Store.CanWrite;
        foreach (var control in new Control[] { editor, kindPicker, saveButton, deleteButton }) control.IsEnabled = fact is not null && writable;
        copyButton.IsEnabled = fact is not null;
        clearAllButton.IsEnabled = memory.Store.Count > 0 && writable;
        PaintConfirmations();
    }

    private void SaveSelected()
    {
        if (selectedId is not { } id) return;
        var kind = MemoryKinds.FromId((kindPicker.SelectedItem as ComboBoxItem)?.Tag as string);
        var result = memory.Store.Update(id, editor.Text, kind);
        status.Text = PleyMemoryService.Sentence(result);
    }

    private void AskDelete()
    {
        if (selectedId is not { } id) return;
        if (!confirmingDelete)
        {
            confirmingDelete = true;
            confirmTimer.Stop();
            confirmTimer.Start();
            PaintConfirmations();
            status.Text = "Cliquez encore sur « Confirmer » pour oublier ce souvenir.";
            return;
        }
        confirmingDelete = false;
        var fact = memory.Store.Get(id);
        if (fact is null || !memory.Store.Delete(id))
        {
            status.Text = "Ce souvenir n’a pas pu être oublié.";
            return;
        }
        status.Text = $"Souvenir oublié : « {fact.Title} ».";
        lastForgotten = fact;
        undoButton.Visibility = Visibility.Visible;
        undoTimer.Stop();
        undoTimer.Start();
    }

    /// <summary>Brings back the memory just forgotten, with its identity, kind and source.</summary>
    private void UndoForget()
    {
        undoTimer.Stop();
        undoButton.Visibility = Visibility.Collapsed;
        if (lastForgotten is not { } fact) return;
        lastForgotten = null;
        var result = memory.Store.Add(fact.Text, fact.Kind, fact.Source, fact.Id);
        if (result.Succeeded) selectedId = result.Fact!.Id;
        status.Text = result.Succeeded ? $"Souvenir rétabli : « {fact.Title} »." : PleyMemoryService.Sentence(result);
        Refresh();
    }

    private void PaintKindFilters(IReadOnlyList<MemoryFact> facts)
    {
        kindFilters.Children.Clear();
        void Add(string label, MemoryKind? kind, int count)
        {
            var chosen = kindFilter == kind;
            var button = new Button
            {
                Content = $"{label} · {count}",
                Style = (Style)FindResource("Pley.QuietButton"),
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 6, 4),
                FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal,
            };
            if (chosen) button.SetResourceReference(ForegroundProperty, "Pley.Accent");
            AutomationProperties.SetName(button, chosen ? $"{label}, filtre choisi" : label);
            button.Click += (_, _) =>
            {
                kindFilter = kind;
                Refresh();
            };
            kindFilters.Children.Add(button);
        }
        Add("Tout", null, facts.Count);
        foreach (var (id, title) in MemoryKinds.Choices)
        {
            var kind = MemoryKinds.FromId(id);
            Add(title, kind, facts.Count(fact => fact.Kind == kind));
        }
    }

    private void AskClearAll()
    {
        if (!confirmingClearAll)
        {
            confirmingClearAll = true;
            confirmTimer.Stop();
            confirmTimer.Start();
            PaintConfirmations();
            status.Text = "Cliquez encore pour effacer tous les souvenirs de ce PC. Le fichier du coffre Obsidian n’est pas supprimé.";
            return;
        }
        confirmingClearAll = false;
        var removed = memory.Store.DeleteAll();
        status.Text = removed == 0 ? "Rien à effacer." : $"{removed} souvenir{(removed > 1 ? "s" : "")} effacé{(removed > 1 ? "s" : "")}.";
    }

    private void PaintConfirmations()
    {
        SetLabel(deleteButton, confirmingDelete ? "Confirmer" : "Oublier");
        SetLabel(clearAllButton, confirmingClearAll ? "Confirmer l’effacement" : "Tout effacer");
    }

    // MARK: Vault

    private void ChooseVault()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choisir le dossier du coffre Obsidian",
            Multiselect = false,
        };
        if (memory.Settings.VaultPath is { } current && System.IO.Directory.Exists(current)) dialog.InitialDirectory = current;
        if (dialog.ShowDialog(this) != true) return;
        var check = ObsidianVault.Check(dialog.FolderName);
        if (!check.IsUsable)
        {
            status.Text = check.Sentence;
            return;
        }
        preferences.Set(MemorySettings.VaultKey, dialog.FolderName);
        status.Text = check.Sentence;
        ShowVault();
        RunVaultWork("Lecture des notes…", () => memory.RebuildVaultIndexNow() is { } index ? IndexSentence(index) : "Aucun coffre choisi.");
    }

    private void CommitFolder()
    {
        var clean = ObsidianVault.CleanFolderName(vaultFolder.Text);
        if (clean is null)
        {
            if (vaultFolder.Text.Trim().Length > 0) status.Text = "Ce nom de dossier n’est pas accepté : le dossier « PleyCompanion » est utilisé.";
            preferences.Remove(MemorySettings.VaultFolderKey);
        }
        else if (clean != memory.Settings.VaultFolder)
        {
            if (clean == MemorySettings.DefaultVaultFolder) preferences.Remove(MemorySettings.VaultFolderKey);
            else preferences.Set(MemorySettings.VaultFolderKey, clean);
        }
        vaultFolder.Text = memory.Settings.VaultFolder;
    }

    private void ShowVault()
    {
        var settings = memory.Settings;
        vaultPath.Text = settings.VaultPath ?? "Aucun coffre choisi.";
        vaultPath.ToolTip = settings.VaultPath;
        forgetVaultButton.IsEnabled = settings.HasVault;
        readVaultSwitch.IsEnabled = writeVaultSwitch.IsEnabled = settings.Enabled && settings.HasVault;
        exportButton.IsEnabled = settings.WritesVault;
        openVaultButton.IsEnabled = settings.HasVault;
        importButton.IsEnabled = settings.Enabled && settings.HasVault;
        var parts = new List<string>();
        if (memory.VaultIndex is { } index && settings.HasVault && string.Equals(index.VaultPath, settings.VaultPath, StringComparison.OrdinalIgnoreCase))
            parts.Add(IndexSentence(index));
        if (memory.LastExportAt is { } at && settings.WritesVault) parts.Add($"Dernière écriture à {at.LocalDateTime:HH:mm}.");
        if (memory.LastVaultProblem is { } problem) parts.Add(problem);
        vaultStatus.Text = string.Join(" ", parts);
    }

    private static string IndexSentence(VaultIndex index) =>
        $"{index.Notes.Count} note{(index.Notes.Count > 1 ? "s" : "")} lue{(index.Notes.Count > 1 ? "s" : "")}" +
        (index.SkippedPrivate > 0 ? $", {index.SkippedPrivate} privée{(index.SkippedPrivate > 1 ? "s" : "")} ignorée{(index.SkippedPrivate > 1 ? "s" : "")}" : "") +
        (index.IsTruncated ? $" (limite de {ObsidianVault.MaximumNotes} notes atteinte)" : "") + ".";

    /// <summary>Runs a vault read or write off the interface thread, then shows its sentence.</summary>
    private void RunVaultWork(string working, Func<string> work)
    {
        CommitFolder();
        status.Text = working;
        _ = Task.Run(() =>
        {
            string sentence;
            try { sentence = work(); }
            catch (Exception error)
            {
                AppLog.Write($"memory: vault work failed ({error.GetType().Name})");
                sentence = "Le coffre n’a pas pu être lu ou écrit.";
            }
            Dispatcher.InvokeAsync(() =>
            {
                status.Text = sentence;
                ShowVault();
            });
        });
    }

    // MARK: Appearance and building blocks

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance() => PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));

    /// <summary>The Obsidian setup assistant, over this window (its button, Paramètres › Mémoire, Alt + Espace).</summary>
    public void ShowObsidianSetup()
    {
        // Espace personnel (mission F) : la visite Obsidian remplace l’assistant, sauf quand l’accueil est déjà ouvert
        // sur une autre visite (il ne peut en montrer qu’une à la fois).
        if (PersonalSpace.PersonalSpaceHub.Services is { } personalSpace
            && !Application.Current.Windows.OfType<Onboarding.OnboardingWindow>().Any())
        {
            personalSpace.ShowObsidianTour();
            return;
        }
        if (obsidianSetup is { IsVisible: true } open)
        {
            open.Activate();
            return;
        }
        obsidianSetup = ObsidianSetupWindow.ShowFor(this, memory, preferences, sentence => { status.Text = sentence; ShowVault(); });
        obsidianSetup.Closed += (_, _) => obsidianSetup = null;
    }

    private Window? obsidianSetup;

    private CheckBox Switch(string label, string key, bool defaultValue, Func<bool, string> sentence)
    {
        var box = new CheckBox { Content = label, IsChecked = preferences.GetBool(key, defaultValue), VerticalAlignment = VerticalAlignment.Center };
        box.SetResourceReference(ForegroundProperty, "Pley.Text");
        AutomationProperties.SetName(box, label);
        box.Click += (_, _) =>
        {
            var on = box.IsChecked == true;
            if (on == defaultValue) preferences.Remove(key);
            else preferences.Set(key, on);
            status.Text = sentence(on);
            Refresh();
            ShowVault();
        };
        return box;
    }

    private static TextBlock Text(string text, double size, string brush, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private TextBlock Caption(string text) => new() { Text = text, Style = (Style)FindResource("Pley.Caption"), TextWrapping = TextWrapping.Wrap };

    private static void SetLabel(Button button, string label)
    {
        if (button.Content is StackPanel { Children.Count: 2 } content && content.Children[1] is TextBlock text) text.Text = label;
        AutomationProperties.SetName(button, label);
    }

    private Button Quiet(string glyph, string label, bool showLabel = false)
    {
        var icon = new TextBlock { Text = glyph, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        object content = icon;
        if (showLabel)
        {
            icon.Margin = new Thickness(0, 0, 7, 0);
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(icon);
            panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            content = panel;
        }
        var button = new Button { Content = content, Style = (Style)FindResource("Pley.QuietButton"), ToolTip = label, Cursor = Cursors.Hand };
        AutomationProperties.SetName(button, label);
        return button;
    }

    private TextBox Input(string automationName)
    {
        var box = new TextBox { Padding = new Thickness(9, 7, 9, 7), FontSize = 14, BorderThickness = new Thickness(1) };
        box.SetResourceReference(BackgroundProperty, "Pley.Surface.Raised");
        box.SetResourceReference(ForegroundProperty, "Pley.Text");
        box.SetResourceReference(BorderBrushProperty, "Pley.Border");
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, "Pley.Accent");
        box.SetResourceReference(TextBoxBase.SelectionBrushProperty, "Pley.Selection");
        AutomationProperties.SetName(box, automationName);
        return box;
    }

    private TextBlock Hint(string text, TextBox box)
    {
        var hint = Caption(text);
        hint.FontSize = 14;
        hint.TextWrapping = TextWrapping.NoWrap;
        hint.TextTrimming = TextTrimming.CharacterEllipsis;
        hint.Margin = new Thickness(11, 0, 0, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.IsHitTestVisible = false;
        box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        return hint;
    }
}
