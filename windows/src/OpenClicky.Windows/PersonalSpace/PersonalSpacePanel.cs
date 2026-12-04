// The « Espace personnel » page (Paramètres, 0.14): Obsidian and the vault's state, my notes, my tasks, my memory, my
// knowledge, the kept exchanges, and where everything is stored and synchronised, as cards for people who are not
// technical (texts: Core/PersonalSpace/PersonalSpaceOverview.cs). Each card says what is there and offers the one
// thing to do next. Facts that need the disk are read off the interface thread; the page follows the notes' bridge,
// Pley Tasks and the preferences while it is shown, and lets go of them when it is unloaded.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.PersonalSpace;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.Sync;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.PersonalSpace.PersonalSpaceUi;

namespace OpenClicky.Windows.PersonalSpace;

internal sealed class PersonalSpacePanel : StackPanel
{
    private static readonly string[] WatchedKeys =
    [
        MemorySettings.VaultKey, MemorySettings.EnabledKey, MemorySettings.ReadVaultKey, MemorySettings.WriteVaultKey, MemorySettings.UseInAnswersKey,
        NoteVaultSettings.EnabledKey, PleyTasksSettings.EnabledKey, ExchangeArchive.EnabledKey, SyncSettings.EnabledKey,
    ];

    private readonly PersonalSpaceServices services;
    private readonly StackPanel cards = new();
    private readonly StackPanel detail = new();
    private readonly List<IDisposable> observations = [];
    private PersonalSpaceSection? opened;
    private int version;
    private bool attached;

    public PersonalSpacePanel(PersonalSpaceServices services)
    {
        this.services = services;
        Children.Add(cards);
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        Fill(Facts(null, null, 0));
    }

    /// <summary>The page, or a short explanation when the app runs without it (probe without services).</summary>
    public static FrameworkElement Create(PersonalSpaceServices? services) =>
        services is null ? Caption("L’Espace personnel n’est pas disponible.") : new PersonalSpacePanel(services);

    private void Attach()
    {
        if (attached) return;
        attached = true;
        services.Notes.StatusChanged += Refresh;
        if (services.Tasks is { } tasks) tasks.Changed += OnTasksChanged;
        foreach (var key in WatchedKeys) observations.Add(services.Preferences.Observe(key, () => Dispatcher.InvokeAsync(Refresh)));
        Refresh();
    }

    private void Detach()
    {
        if (!attached) return;
        attached = false;
        services.Notes.StatusChanged -= Refresh;
        if (services.Tasks is { } tasks) tasks.Changed -= OnTasksChanged;
        foreach (var observation in observations) observation.Dispose();
        observations.Clear();
        version++;
    }

    private void OnTasksChanged(object? sender, PleyTasksChangedEventArgs eventArgs) => Dispatcher.InvokeAsync(Refresh);

    /// <summary>Reads the facts that need the disk off the interface thread, then redraws.</summary>
    internal void Refresh() => _ = RefreshAsync();

    private async Task RefreshAsync()
    {
        var current = ++version;
        var vault = services.VaultPath;
        var environment = services.Environment;
        (bool? Reachable, bool Installed, int Kept) disk;
        try
        {
            disk = await Task.Run(() =>
            {
                bool? reachable = vault is null ? null : ObsidianVault.Check(vault).IsUsable;
                var env = environment();
                var installed = env.ProtocolRegistered || ObsidianSetup.ExecutableCandidates(env).Any(SafeExists);
                var kept = reachable == true ? ExchangeArchive.List(vault).Count : 0;
                return (reachable, installed, kept);
            });
        }
        catch (Exception error)
        {
            AppLog.Write($"personal space: facts not read ({error.GetType().Name})");
            return;
        }
        if (current != version) return;
        Fill(Facts(disk.Reachable, disk.Installed, disk.Kept));
    }

    private static bool SafeExists(string path)
    {
        try { return File.Exists(path); }
        catch (Exception) { return false; }
    }

    private PersonalSpaceFacts Facts(bool? reachable, bool? installed, int keptExchanges)
    {
        var memory = services.MemorySettings;
        var notes = NoteVaultSettings.Load(services.Preferences);
        var tasks = services.Tasks?.Snapshot;
        return new PersonalSpaceFacts
        {
            VaultPath = memory.VaultPath,
            VaultReachable = reachable,
            ObsidianInstalled = installed ?? true,
            Notes = services.Notes.Store.Notes.Count(note => note.IsKept),
            NotesVault = services.Notes.Status,
            NotesInVault = notes.IsActive,
            NotesFolder = notes.Folder,
            TasksEnabled = services.Preferences.GetBool(PleyTasksSettings.EnabledKey),
            TasksConnected = tasks?.Connection.IsConnected == true,
            OpenTasks = tasks?.Tasks.Count(task => !task.IsFinished) ?? 0,
            TasksProblem = tasks?.Connection.Problem,
            MemoryEnabled = memory.Enabled,
            Memories = services.Memory?.Store.Count ?? 0,
            MemoryWritesVault = memory.WritesVault,
            MemoryUsedInAnswers = memory.SendsMemories,
            ReadsVault = memory.ReadVault && memory.HasVault,
            IndexedNotes = services.Memory?.VaultIndex?.Notes.Count ?? 0,
            KeepExchanges = ExchangeArchive.IsEnabled(services.Preferences),
            KeptExchanges = keptExchanges,
            HistoryOn = ConversationHistoryChoice.CurrentIsOn(),
            SyncOn = services.Preferences.GetBool(SyncSettings.EnabledKey),
        };
    }

    private void Fill(PersonalSpaceFacts facts)
    {
        cards.Children.Clear();
        var intro = Caption(PersonalSpaceOverview.Subtitle, 0);
        cards.Children.Add(intro);
        cards.Children.Add(Actions(Button("Pley.Button.Ghost", "Relancer la visite Obsidian", services.ShowObsidianTour,
            "La configuration guidée d’Obsidian : coffre, dossiers, notes, autorisations et vérification.")));
        foreach (var card in PersonalSpaceOverview.Build(facts))
        {
            cards.Children.Add(Draw(card, facts));
            if (opened == card.Section)
            {
                detail.Margin = new Thickness(0, 4, 0, 0);
                cards.Children.Add(detail);
            }
        }
    }

    private Border Draw(PersonalSpaceCard card, PersonalSpaceFacts facts)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(Glyph(card.Glyph, 20, card.Tone == PersonalSpaceTone.Attention ? "Pley.Warning" : "Pley.Accent"));
        var text = new StackPanel();
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        heading.Children.Add(Text(card.Title, "Pley.Label"));
        var badge = new Border { Margin = new Thickness(8, 0, 0, 0), Child = new TextBlock { Text = card.Status, TextTrimming = TextTrimming.CharacterEllipsis } };
        badge.SetResourceReference(StyleProperty, "Pley.Badge");
        heading.Children.Add(badge);
        text.Children.Add(heading);
        text.Children.Add(Caption(card.Detail, 3));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var buttons = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in ButtonsFor(card, facts)) buttons.Children.Add(button);
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);
        var border = Card(grid, 10);
        System.Windows.Automation.AutomationProperties.SetName(border, $"{card.Title} : {card.Status}");
        return border;
    }

    private IEnumerable<Button> ButtonsFor(PersonalSpaceCard card, PersonalSpaceFacts facts)
    {
        var style = card.Tone == PersonalSpaceTone.Attention ? "Pley.Button.Primary" : "Pley.Button.Secondary";
        switch (card.Section)
        {
            case PersonalSpaceSection.Obsidian:
                if (card.Action == "Ouvrir dans Obsidian" && facts.VaultPath is { } vault)
                    yield return Button(style, "Ouvrir dans Obsidian", () => services.OpenVault(vault));
                else if (card.Action is not null) yield return Button(style, card.Action, services.ShowObsidianTour);
                break;
            case PersonalSpaceSection.Notes:
                if (facts.NotesVault.State == NoteVaultState.Holding)
                    yield return Button("Pley.Button.Primary", "Confirmer la suppression", () => _ = services.Notes.ConfirmRemovalsAsync(),
                        "Les notes disparues du coffre vont dans la corbeille de Pley Notes (récupérables 30 jours).");
                if (!facts.NotesInVault && facts.VaultPath is not null)
                    yield return Button(style, "Ranger mes notes dans le coffre", () => Toggle(PersonalSpaceSection.Notes, () =>
                        new NotesMigrationBlock(services, () => { }, () => { }, _ => { opened = null; Refresh(); })));
                yield return Button("Pley.Button.Secondary", "Nouvelle note", () =>
                {
                    var note = services.Notes.Store.Create("", "");
                    services.OpenNoteWindow(note.Id);
                });
                if (facts.NotesInVault)
                    yield return Button("Pley.Button.Ghost", "Garder mes notes sur ce PC", services.Notes.Leave,
                        "Vos notes restent dans notes.json sur ce PC ; leurs fichiers restent dans le coffre, mais ne sont plus suivis.");
                break;
            case PersonalSpaceSection.Tasks:
                if (card.Action == "Activer Pley Tasks")
                    yield return Button(style, card.Action, () =>
                    {
                        services.Preferences.Set(PleyTasksSettings.EnabledKey, true);
                        services.ShowTasksWindow();
                    });
                else if (card.Action == "Connecter la base") yield return Button(style, card.Action, () => PleyTasksHub.Window?.ShowConnectBase());
                else if (card.Action is not null) yield return Button(style, card.Action, services.ShowTasksWindow);
                break;
            case PersonalSpaceSection.Memory:
                if (!facts.MemoryEnabled) yield return Button(style, "Activer ma mémoire", () => services.Preferences.Set(MemorySettings.EnabledKey, true));
                yield return Button("Pley.Button.Secondary", "Ouvrir ma mémoire", services.ShowMemoryWindow);
                break;
            case PersonalSpaceSection.Knowledge:
                if (card.Action == "Autoriser")
                    yield return Button(style, "Autoriser la lecture", () =>
                    {
                        services.Preferences.Set(MemorySettings.ReadVaultKey, true);
                        services.Memory?.RebuildVaultIndexSoon();
                    }, MemoryStepTexts.Privacy);
                else if (facts.ReadsVault)
                {
                    yield return Button(style, "Chercher", services.OpenLauncher, "Dans Alt + Espace, tapez « mem » puis votre recherche.");
                    yield return Button("Pley.Button.Ghost", "Ne plus lire mes notes", () => services.Preferences.Set(MemorySettings.ReadVaultKey, false));
                }
                break;
            case PersonalSpaceSection.Exchanges:
                if (card.Action == "Activer") yield return Button(style, "Activer", () => services.Preferences.Set(ExchangeArchive.EnabledKey, true));
                else if (card.Action is not null)
                {
                    yield return Button(style, card.Action, () => Toggle(PersonalSpaceSection.Exchanges, ExchangesList));
                    yield return Button("Pley.Button.Ghost", "Historique", services.ShowConversations);
                }
                break;
            case PersonalSpaceSection.Storage:
                yield return Button(style, "Réglages de Pley Sync", services.ShowSyncSettings);
                yield return Button("Pley.Button.Ghost", "Mes données", services.ShowDataLibrary);
                break;
        }
    }

    /// <summary>Opens a section's detail under its card, or closes it.</summary>
    private void Toggle(PersonalSpaceSection section, Func<UIElement> content)
    {
        detail.Children.Clear();
        if (opened == section) opened = null;
        else
        {
            opened = section;
            detail.Children.Add(Card(content(), 0));
        }
        Refresh();
    }

    private UIElement ExchangesList()
    {
        var stack = new StackPanel();
        var conversations = services.Conversations()?.Conversations ?? [];
        if (conversations.Count == 0)
        {
            stack.Children.Add(Caption(ConversationHistoryChoice.CurrentIsOn()
                ? "Votre historique est encore vide."
                : "L’historique des conversations est désactivé (Paramètres › Assistant). Activez-le pour choisir les échanges à garder.", 0));
            return stack;
        }
        stack.Children.Add(Text("Vos derniers échanges", "Pley.Label"));
        var status = Status();
        foreach (var conversation in conversations.OrderByDescending(item => item.UpdatedAt).Take(8))
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var keep = Button("Pley.Button.Secondary", "Garder", () => _ = KeepAsync(conversation, status));
            System.Windows.Automation.AutomationProperties.SetName(keep, $"Garder « {conversation.Title} » dans le coffre");
            DockPanel.SetDock(keep, Dock.Right);
            row.Children.Add(keep);
            var text = new StackPanel();
            text.Children.Add(Text(conversation.Title, "Pley.Body"));
            text.Children.Add(Caption(ConversationExport.When(conversation.UpdatedAt, DateTimeOffset.Now), 0));
            row.Children.Add(text);
            stack.Children.Add(row);
        }
        stack.Children.Add(status);
        return stack;
    }

    private async Task KeepAsync(Conversation conversation, TextBlock status)
    {
        var vault = services.VaultPath;
        ExchangeKeepResult result;
        try { result = await Task.Run(() => ExchangeArchive.Keep(conversation, vault)); }
        catch (Exception error)
        {
            AppLog.Write($"personal space: exchange not kept ({error.GetType().Name})");
            return;
        }
        status.Text = result.Problem ?? $"{result.Sentence} « {result.RelativePath} ».";
    }
}
