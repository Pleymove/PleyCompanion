// The Obsidian mini-tour (welcome, step 6 « Donnez une mémoire à votre assistant »): nine real pages, with their own
// progress, Précédent and Suivant, inside the welcome's window. Pages and texts: Core/PersonalSpace/ObsidianTour.cs.
//
// Nothing is pretended: Obsidian is looked for on the disk, the vault is a folder really chosen or created, the folders
// and the task base are really created, the notes really moved (backup, preview, confirmation, verification), the
// check really writes, reads and deletes a file, and each exercise of the last page really does what it says. Nothing
// is installed, read or sent without the person's choice; every page can be left (« Revenir à l'accueil »).
// File and disk work runs off the interface thread; a result that arrives after the page changed is dropped.

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.Notes;
using OpenClicky.Core.PersonalSpace;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskWidget;
using static OpenClicky.Windows.PersonalSpace.PersonalSpaceUi;

namespace OpenClicky.Windows.PersonalSpace;

/// <summary>What the tour's host (the welcome's step page) gives it.</summary>
internal sealed record ObsidianTourHost(
    Window Owner,
    bool ReduceMotion,
    Action<string> Celebrate,
    Action<string> Verified,
    Action<string> Say,
    Action Leave);

internal sealed class ObsidianTourView : DockPanel
{
    private readonly PersonalSpaceServices services;
    private readonly ObsidianTourHost host;
    private readonly ObsidianTour tour;
    private readonly TextBlock progress = Text("", "Pley.Heading.Section");
    private readonly StackPanel dots = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock title = Text("", "Pley.Heading.Title", 6);
    private readonly TextBlock lead = Text("", "Pley.Body.Secondary", 4);
    private readonly StackPanel body = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button back;
    private readonly Button next;
    private CancellationTokenSource pageCancellation = new();
    private int renderVersion;
    private bool busy;

    public ObsidianTourView(PersonalSpaceServices services, ObsidianTourHost host, bool restart)
    {
        this.services = services;
        this.host = host;
        tour = new ObsidianTour(services.Preferences, restart);
        if (tour.Completed) tour.GoTo(ObsidianTourStep.Principle);
        AutomationProperties.SetName(this, "Configurer mon espace Obsidian");

        var header = new StackPanel();
        header.Children.Add(progress);
        header.Children.Add(dots);
        header.Children.Add(title);
        header.Children.Add(lead);
        SetDock(header, Dock.Top);
        Children.Add(header);

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        var leave = Button("Pley.Button.Ghost", "Revenir à l’accueil", Leave, "Quitter la configuration d’Obsidian. Elle reprendra à cette page.");
        SetDock(leave, Dock.Left);
        footer.Children.Add(leave);
        next = Button("Pley.Button.Primary", "Suivant", () => Go(forward: true));
        back = Button("Pley.Button.Secondary", "Précédent", () => Go(forward: false));
        SetDock(next, Dock.Right);
        SetDock(back, Dock.Right);
        footer.Children.Add(next);
        footer.Children.Add(back);
        SetDock(footer, Dock.Bottom);
        Children.Add(footer);

        Children.Add(body);
        Unloaded += (_, _) => pageCancellation.Cancel();
        Render();
    }

    /// <summary>The page shown (for the probe).</summary>
    internal ObsidianTourStep Current => tour.Current;

    internal void GoTo(ObsidianTourStep step)
    {
        tour.GoTo(step);
        Render();
    }

    private void Leave()
    {
        pageCancellation.Cancel();
        host.Leave();
    }

    private void Go(bool forward)
    {
        if (busy) return;
        if (forward)
        {
            if (tour.IsLast)
            {
                tour.Next();
                host.Celebrate("Votre espace Obsidian est prêt.");
                Leave();
                return;
            }
            tour.Next();
        }
        else tour.Back();
        Render();
    }

    private bool HasVault => services.VaultPath is { } vault && ObsidianVault.Check(vault).IsUsable;

    private void Render()
    {
        pageCancellation.Cancel();
        pageCancellation = new CancellationTokenSource();
        renderVersion++;
        busy = false;
        var step = tour.Current;
        var page = ObsidianTour.Page(step);
        progress.Text = tour.Progress;
        title.Text = page.Title;
        lead.Text = page.Lead;
        dots.Children.Clear();
        foreach (var each in ObsidianTour.AllSteps)
        {
            var dot = new Border { Width = each == step ? 18 : 7, Height = 7, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 5, 0) };
            dot.SetResourceReference(Border.BackgroundProperty, each <= step ? "Pley.Accent" : "Pley.Border");
            dots.Children.Add(dot);
        }
        AutomationProperties.SetName(dots, tour.Progress);
        back.IsEnabled = !tour.IsFirst;
        next.Content = tour.IsLast ? "Terminer" : "Suivant";
        AutomationProperties.SetName(next, tour.IsLast ? "Terminer" : "Suivant");
        body.Children.Clear();
        UpdateNext();
        host.Say(page.Spoken);
        switch (step)
        {
            case ObsidianTourStep.Principle: BuildPrinciple(); break;
            case ObsidianTourStep.Obsidian: BuildObsidian(); break;
            case ObsidianTourStep.Vault: BuildVault(); break;
            case ObsidianTourStep.Prepare: BuildPrepare(); break;
            case ObsidianTourStep.Notes: BuildNotes(); break;
            case ObsidianTourStep.Permissions: BuildPermissions(); break;
            case ObsidianTourStep.Exchanges: BuildExchanges(); break;
            case ObsidianTourStep.Verify: BuildVerify(); break;
            default: BuildDiscover(); break;
        }
    }

    private void UpdateNext() =>
        next.IsEnabled = !busy && (tour.Current < ObsidianTourStep.Vault || tour.Current > ObsidianTourStep.Vault || HasVault);

    private void SetBusy(bool isBusy)
    {
        busy = isBusy;
        back.IsEnabled = !isBusy && !tour.IsFirst;
        Cursor = isBusy ? Cursors.Wait : null;
        UpdateNext();
    }

    /// <summary>Runs work off the interface thread; the result is dropped if the page changed meanwhile.</summary>
    private async Task<T?> OffThread<T>(Func<CancellationToken, T> work) where T : class
    {
        var version = renderVersion;
        var token = pageCancellation.Token;
        try
        {
            var result = await Task.Run(() => work(token), token);
            return version == renderVersion ? result : null;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception error)
        {
            AppLog.Write($"obsidian tour: {tour.Current} failed ({error.GetType().Name})");
            return null;
        }
    }

    // MARK: 1. Principle

    private void BuildPrinciple()
    {
        body.Children.Add(VaultIllustration());
        body.Children.Add(Features(
        [
            ("", "Des fichiers Markdown", "Un format texte simple et ouvert : vos notes restent lisibles dans vingt ans."),
            ("", "Un dossier de votre PC", "Le coffre est un dossier ordinaire. Vous pouvez le sauvegarder ou le synchroniser comme vous le voulez."),
            ("", "Des notes reliées", "Obsidian relie vos notes entre elles et les retrouve instantanément."),
            ("", "Un assistant mieux informé", "PleyCompanion y range vos notes, vos tâches et vos souvenirs, et peut s’en servir pour répondre."),
        ]));
        body.Children.Add(Caption(MemoryStepTexts.Honesty, 6));
    }

    // MARK: 2. Obsidian on this PC

    private void BuildObsidian()
    {
        var status = Status();
        status.Text = "Recherche d’Obsidian sur ce PC…";
        body.Children.Add(status);
        var actions = Actions();
        body.Children.Add(actions);
        var busyBar = Busy();
        body.Children.Add(busyBar);
        body.Children.Add(Caption("Obsidian est gratuit pour un usage personnel. PleyCompanion n’installe jamais rien sans votre accord, et n’ajoute aucun module à Obsidian.", 12));
        _ = DetectObsidianAsync(status, actions, busyBar, celebrateWhenFound: false);
    }

    private async Task DetectObsidianAsync(TextBlock status, WrapPanel actions, ProgressBar busyBar, bool celebrateWhenFound)
    {
        var environment = services.Environment();
        var detection = await OffThread(token => ObsidianSetup.Detect(environment, token));
        if (detection is null) return;
        actions.Children.Clear();
        if (detection.IsInstalled)
        {
            status.Text = "Obsidian est installé sur ce PC.";
            body.Children.Insert(0, OpenClicky.Windows.Theme.PleyTheme.Message(OpenClicky.Windows.Theme.PleyMessageKind.Success, "Obsidian est installé.",
                detection.Vaults.Count > 0 ? $"{detection.Vaults.Count} coffre{(detection.Vaults.Count > 1 ? "s" : "")} trouvé{(detection.Vaults.Count > 1 ? "s" : "")} sur ce PC." : "Aucun coffre pour l’instant : vous en créerez un à l’étape suivante."));
            tour.MarkDone(ObsidianTourStep.Obsidian);
            if (celebrateWhenFound) host.Celebrate("Obsidian est installé.");
            return;
        }
        status.Text = "Obsidian n’est pas installé. Ce n’est pas obligatoire : PleyCompanion écrit et lit votre coffre sans lui. Pour parcourir vos notes confortablement, vous pouvez l’installer maintenant.";
        if (services.HasWinget())
        {
            actions.Children.Add(Button("Pley.Button.Primary", "Installer Obsidian", () => _ = InstallAsync(status, actions, busyBar),
                "Installe le paquet officiel « Obsidian.Obsidian » avec winget, dans une fenêtre visible, sans droits administrateur."));
        }
        actions.Children.Add(Button("Pley.Button.Secondary", "Page officielle obsidian.md", () =>
            status.Text = services.OpenDownloadPage()
                ? "La page officielle s’ouvre dans votre navigateur. Une fois Obsidian installé, revenez ici et cliquez sur « Rechercher à nouveau »."
                : "Le navigateur n’a pas pu s’ouvrir. Rendez-vous sur obsidian.md/download."));
        actions.Children.Add(Button("Pley.Button.Ghost", "Rechercher à nouveau", () => _ = DetectObsidianAsync(status, actions, busyBar, celebrateWhenFound: true)));
    }

    private async Task InstallAsync(TextBlock status, WrapPanel actions, ProgressBar busyBar)
    {
        SetBusy(true);
        busyBar.Visibility = Visibility.Visible;
        status.Text = "Installation d’Obsidian dans la fenêtre de commande ouverte. Acceptez ses conditions là-bas si elles s’affichent.";
        bool installed;
        try { installed = await services.InstallObsidian(pageCancellation.Token); }
        catch (OperationCanceledException) { return; }
        finally
        {
            busyBar.Visibility = Visibility.Collapsed;
            SetBusy(false);
        }
        status.Text = installed ? "Obsidian est installé." : "L’installation n’a pas abouti. Vous pouvez passer par la page officielle de téléchargement.";
        await DetectObsidianAsync(status, actions, busyBar, celebrateWhenFound: installed);
    }

    // MARK: 3. The vault

    private void BuildVault()
    {
        var current = services.VaultPath;
        if (current is not null && HasVault)
            body.Children.Add(OpenClicky.Windows.Theme.PleyTheme.Message(OpenClicky.Windows.Theme.PleyMessageKind.Success, "Coffre choisi.", current));
        body.Children.Add(Heading("Coffres trouvés sur ce PC", 6));
        var list = new StackPanel();
        list.Children.Add(Caption("Recherche de vos coffres…"));
        body.Children.Add(list);
        var status = Status();

        body.Children.Add(Heading("Ou créer un nouveau coffre"));
        var parent = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var name = Field(ObsidianSetup.DefaultVaultName, "Nom du nouveau coffre", 260);
        var location = Caption("");
        void ShowLocation() => location.Text = $"Emplacement : {Path.Combine(parent, ObsidianSetup.CleanVaultName(name.Text) ?? ObsidianSetup.DefaultVaultName)}";
        name.TextChanged += (_, _) => ShowLocation();
        ShowLocation();
        body.Children.Add(name);
        body.Children.Add(location);
        body.Children.Add(Actions(
            Button("Pley.Button.Primary", "Créer le coffre", () => _ = CreateVaultAsync(parent, name.Text, status)),
            Button("Pley.Button.Ghost", "Changer l’emplacement…", () =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Où créer le coffre ?", Multiselect = false };
                if (Directory.Exists(parent)) dialog.InitialDirectory = parent;
                if (dialog.ShowDialog(host.Owner) == true)
                {
                    parent = dialog.FolderName;
                    ShowLocation();
                }
            }),
            Button("Pley.Button.Ghost", "Choisir un autre dossier…", () =>
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choisir le dossier du coffre Obsidian", Multiselect = false };
                if (dialog.ShowDialog(host.Owner) == true) UseVault(dialog.FolderName, created: false, status);
            })));
        body.Children.Add(status);
        _ = ListVaultsAsync(list, status);
    }

    private async Task ListVaultsAsync(StackPanel list, TextBlock status)
    {
        var environment = services.Environment();
        var detection = await OffThread(token => ObsidianSetup.Detect(environment, token));
        if (detection is null) return;
        list.Children.Clear();
        if (detection.Vaults.Count == 0)
        {
            list.Children.Add(Caption("Aucun coffre trouvé. Créez-en un ci-dessous : c’est un simple dossier."));
            return;
        }
        var current = services.VaultPath;
        foreach (var vault in detection.Vaults.Take(8))
        {
            var isCurrent = current is not null && string.Equals(Path.TrimEndingDirectorySeparator(current), Path.TrimEndingDirectorySeparator(vault.Path), StringComparison.OrdinalIgnoreCase);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
            var use = Button(isCurrent ? "Pley.Button.Secondary" : "Pley.Button.Primary", isCurrent ? "Utilisé" : "Utiliser", () => UseVault(vault.Path, created: false, status));
            use.IsEnabled = !isCurrent;
            AutomationProperties.SetName(use, $"Utiliser le coffre {vault.Name}");
            SetDock(use, Dock.Right);
            row.Children.Add(use);
            var text = new StackPanel();
            text.Children.Add(Text(vault.Name, "Pley.Label"));
            var detail = Caption((vault.KnownToObsidian ? (vault.IsOpen ? "Ouvert dans Obsidian · " : "Connu d’Obsidian · ") : "Trouvé dans vos dossiers · ") + vault.Path, 0);
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            detail.TextWrapping = TextWrapping.NoWrap;
            text.Children.Add(detail);
            row.Children.Add(text);
            list.Children.Add(Card(row, 6));
        }
    }

    private async Task CreateVaultAsync(string parent, string name, TextBlock status)
    {
        if (busy) return;
        SetBusy(true);
        status.Text = "Création du coffre…";
        var creation = await OffThread(_ => ObsidianSetup.CreateVault(parent, name));
        SetBusy(false);
        if (creation is null) return;
        if (creation.Path is null)
        {
            status.Text = creation.Problem ?? "Le coffre n’a pas pu être créé.";
            return;
        }
        UseVault(creation.Path, created: !creation.AlreadyExisted, status);
    }

    private void UseVault(string path, bool created, TextBlock status)
    {
        var check = ObsidianVault.Check(path);
        if (!check.IsUsable)
        {
            status.Text = check.Sentence;
            return;
        }
        var previous = services.VaultPath;
        var changed = previous is null || !string.Equals(Path.TrimEndingDirectorySeparator(previous), Path.TrimEndingDirectorySeparator(path), StringComparison.OrdinalIgnoreCase);
        if (changed && NoteVaultSettings.Load(services.Preferences).IsActive)
        {
            // The notes live in the previous vault: they stay there until the person moves them again.
            status.Text = "Vos notes sont rangées dans votre coffre actuel. Pour changer de coffre, gardez d’abord vos notes sur ce PC depuis l’Espace personnel.";
            return;
        }
        services.Preferences.Set(MemorySettings.VaultKey, path);
        tour.MarkDone(ObsidianTourStep.Vault);
        AppLog.Write($"obsidian tour: vault {(created ? "created" : "chosen")}");
        host.Celebrate(created ? "Votre coffre est créé." : "Votre coffre est choisi.");
        Render();
    }

    // MARK: 4. Prepare

    private void BuildPrepare()
    {
        var vault = services.VaultPath!;
        body.Children.Add(Text("Dans votre coffre, PleyCompanion prépare :", "Pley.Body", 2));
        foreach (var line in new[]
        {
            "PleyCompanion/ — sa mémoire (« Pley Memory.md »)",
            $"{NoteVaultSettings.DefaultFolder}/ — vos notes, si vous les y rangez",
            $"{ExchangeArchive.DefaultFolder}/ — les échanges que vous choisirez de garder",
            $"{PleyTasksSettings.DefaultBaseFolder}/ — vos tâches et leur base Obsidian",
        })
            body.Children.Add(Caption("•  " + line, 2));
        var tasksOn = services.Preferences.GetBool(PleyTasksSettings.EnabledKey) || services.Tasks is not null;
        var tasksSwitch = Permission("Gérer mes tâches avec Pley Tasks", "Une base « Pley Tasks » est créée dans le coffre : tâches, échéances et projets, lisibles et modifiables dans Obsidian.", tasksOn, _ => { });
        body.Children.Add(tasksSwitch);
        var results = new StackPanel();
        var busyBar = Busy();
        body.Children.Add(Actions(Button("Pley.Button.Primary", "Préparer mon espace", () => _ = PrepareAsync(vault, ((System.Windows.Controls.Primitives.ToggleButton)tasksSwitch.Children[0]).IsChecked == true, results, busyBar))));
        body.Children.Add(busyBar);
        body.Children.Add(results);
        if (tour.WasDone(ObsidianTourStep.Prepare)) results.Children.Add(Caption("Votre espace a déjà été préparé. Vous pouvez recommencer sans risque : rien n’est écrasé."));
    }

    private async Task PrepareAsync(string vault, bool withTasks, StackPanel results, ProgressBar busyBar)
    {
        if (busy) return;
        SetBusy(true);
        busyBar.Visibility = Visibility.Visible;
        results.Children.Clear();
        var lines = await OffThread(_ =>
        {
            var made = new List<VaultCheckLine>();
            foreach (var folder in new[] { MemorySettings.DefaultVaultFolder, NoteVaultSettings.DefaultFolder, ExchangeArchive.DefaultFolder })
            {
                try
                {
                    var full = Path.GetFullPath(Path.Combine([vault, .. folder.Split('/')]));
                    if (!ObsidianVault.IsInside(full, Path.GetFullPath(vault))) throw new IOException("outside");
                    var existed = Directory.Exists(full);
                    Directory.CreateDirectory(full);
                    made.Add(new(folder, true, existed ? "Déjà présent." : "Créé."));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    made.Add(new(folder, false, "Impossible de créer ce dossier (accès refusé ?)."));
                }
            }
            return made;
        });
        if (lines is null) { SetBusy(false); busyBar.Visibility = Visibility.Collapsed; return; }
        foreach (var line in lines) results.Children.Add(CheckLine(line.Succeeded, line.Label, line.Detail));

        if (withTasks)
        {
            services.Preferences.Set(PleyTasksSettings.EnabledKey, true);
            if (services.Tasks is { } tasks)
            {
                try
                {
                    var connection = tasks.Connection.IsConnected ? tasks.Connection : await tasks.CreateDefaultBaseAsync(pageCancellation.Token);
                    results.Children.Add(CheckLine(connection.IsConnected, "Base de tâches",
                        connection.IsConnected ? $"« {connection.BaseName ?? "Pley Tasks"} » est prête." : connection.Problem ?? "La base n’a pas pu être créée."));
                }
                catch (OperationCanceledException) { }
            }
            else results.Children.Add(CheckLine(true, "Base de tâches", "Pley Tasks est activé : la base sera créée à son ouverture.", optional: true));
        }
        busyBar.Visibility = Visibility.Collapsed;
        SetBusy(false);
        if (lines.All(line => line.Succeeded))
        {
            tour.MarkDone(ObsidianTourStep.Prepare);
            host.Celebrate("Votre espace est prêt dans le coffre.");
        }
    }

    // MARK: 5. Notes

    private void BuildNotes()
    {
        body.Children.Add(new NotesMigrationBlock(services, () => SetBusy(true), () => SetBusy(false), message =>
        {
            tour.MarkDone(ObsidianTourStep.Notes);
            host.Celebrate(message);
        }));
        if (!NoteVaultSettings.Load(services.Preferences).IsActive)
            body.Children.Add(Caption("Vous préférez attendre ? Cliquez sur « Suivant » : vos notes restent sur ce PC et fonctionnent comme avant. Vous pourrez les ranger plus tard depuis l’Espace personnel.", 12));
    }

    // MARK: 6. Permissions

    private void BuildPermissions()
    {
        var preferences = services.Preferences;
        var memory = services.MemorySettings;
        body.Children.Add(Permission("Activer ma mémoire",
            "L’assistant garde ce que vous lui demandez de retenir (« retiens que… »), sur ce PC.",
            memory.Enabled, on => preferences.Set(MemorySettings.EnabledKey, on)));
        body.Children.Add(Permission("Écrire ma mémoire dans le coffre",
            "Vos souvenirs sont écrits dans « PleyCompanion/Pley Memory.md ». Les lignes que vous y ajoutez dans Obsidian reviennent dans la mémoire.",
            memory.WriteVault, on =>
            {
                preferences.Set(MemorySettings.WriteVaultKey, on);
                if (on) services.Memory?.ExportToVaultSoon();
            }));
        body.Children.Add(Permission("Joindre mes souvenirs à mes questions",
            "Les souvenirs utiles accompagnent votre question vers le fournisseur IA que vous avez choisi.",
            memory.UseInAnswers, on => preferences.Set(MemorySettings.UseInAnswersKey, on)));
        body.Children.Add(Permission("Utiliser mes notes pour répondre",
            "De courts extraits des notes liées à une question l’accompagnent vers votre fournisseur IA. Les notes marquées #prive ne sont jamais lues. Rien d’autre ne quitte votre PC.",
            memory.ReadVault, on =>
            {
                preferences.Set(MemorySettings.ReadVaultKey, on);
                if (on) services.Memory?.RebuildVaultIndexSoon();
            }));
        body.Children.Add(Card(Caption(MemoryStepTexts.Privacy, 0), 14));
        tour.MarkDone(ObsidianTourStep.Permissions);
    }

    // MARK: 7. Exchanges

    private void BuildExchanges()
    {
        var preferences = services.Preferences;
        var list = new StackPanel();
        body.Children.Add(Permission("Proposer de garder mes échanges dans le coffre",
            "Rien n’est gardé tout seul : vous choisissez chaque échange. Il devient une note de « PleyCompanion/Échanges ».",
            ExchangeArchive.IsEnabled(preferences), on =>
            {
                preferences.Set(ExchangeArchive.EnabledKey, on);
                FillExchanges(list);
            }));
        body.Children.Add(list);
        FillExchanges(list);
    }

    private void FillExchanges(StackPanel list)
    {
        list.Children.Clear();
        if (!ExchangeArchive.IsEnabled(services.Preferences)) return;
        var conversations = services.Conversations()?.Conversations ?? [];
        if (conversations.Count == 0)
        {
            list.Children.Add(Caption(ConversationHistoryChoice.CurrentIsOn()
                ? "Votre historique est encore vide. Après vos prochains échanges, vous pourrez les garder ici ou depuis l’Espace personnel."
                : "Votre historique des conversations est désactivé. Activez-le (Paramètres › Assistant) pour choisir les échanges à garder.", 10));
            return;
        }
        list.Children.Add(Heading("Essayez : gardez un échange récent", 12));
        var status = Status();
        foreach (var conversation in conversations.OrderByDescending(item => item.UpdatedAt).Take(4))
        {
            var row = new DockPanel();
            var keep = Button("Pley.Button.Secondary", "Garder", () => _ = KeepAsync(conversation, status));
            AutomationProperties.SetName(keep, $"Garder « {conversation.Title} » dans le coffre");
            SetDock(keep, Dock.Right);
            row.Children.Add(keep);
            row.Children.Add(Text(conversation.Title, "Pley.Body"));
            list.Children.Add(Card(row, 6));
        }
        list.Children.Add(status);
    }

    private async Task KeepAsync(Conversation conversation, TextBlock status)
    {
        var vault = services.VaultPath;
        var result = await OffThread(_ => ExchangeArchive.Keep(conversation, vault));
        if (result is null) return;
        status.Text = result.Problem ?? $"{result.Sentence} « {result.RelativePath} ».";
        if (result.Problem is null)
        {
            tour.MarkDone(ObsidianTourStep.Exchanges);
            host.Celebrate("Échange gardé dans votre coffre.");
        }
    }

    // MARK: 8. Verify

    private void BuildVerify()
    {
        var lines = new StackPanel();
        var summary = Status();
        var busyBar = Busy();
        body.Children.Add(Actions(Button("Pley.Button.Secondary", "Vérifier à nouveau", () => _ = VerifyAsync(lines, summary, busyBar))));
        body.Children.Add(busyBar);
        body.Children.Add(summary);
        body.Children.Add(lines);
        _ = VerifyAsync(lines, summary, busyBar);
    }

    private async Task VerifyAsync(StackPanel lines, TextBlock summary, ProgressBar busyBar)
    {
        if (busy) return;
        SetBusy(true);
        busyBar.Visibility = Visibility.Visible;
        lines.Children.Clear();
        if (services.Tasks is { } tasks && services.Preferences.GetBool(PleyTasksSettings.EnabledKey))
        {
            try { await tasks.RefreshAsync(pageCancellation.Token); }
            catch (OperationCanceledException) { }
        }
        var input = VaultCheckup.FromPreferences(services.Preferences, services.Notes.LinkedCount);
        var result = await OffThread(_ => VaultCheckup.Run(input));
        busyBar.Visibility = Visibility.Collapsed;
        SetBusy(false);
        if (result is null) return;
        foreach (var line in result.Lines) lines.Children.Add(CheckLine(line.Succeeded, line.Label, line.Detail, line.IsOptional));
        summary.Text = result.Sentence;
        if (result.Succeeded)
        {
            tour.MarkDone(ObsidianTourStep.Verify);
            host.Verified("Votre espace Obsidian fonctionne.");
        }
    }

    // MARK: 9. Discover

    private void BuildDiscover()
    {
        BuildNoteExercise();
        BuildMemoryExercise();
        BuildKnowledgeExercise();
        BuildTaskExercise();
        BuildIslandAndWidget();
    }

    private StackPanel Exercise(string glyph, string name, string text)
    {
        var stack = new StackPanel();
        stack.Children.Add(Feature(glyph, name, text));
        body.Children.Add(Card(stack, 10));
        return stack;
    }

    private void BuildNoteExercise()
    {
        var inVault = NoteVaultSettings.Load(services.Preferences).IsActive;
        var stack = Exercise("", "Notes", inVault
            ? "Vos notes sont des fichiers de votre coffre : modifiez-les ici ou dans Obsidian, les deux restent à jour. Les notes flottantes fonctionnent comme avant."
            : "Vos notes restent sur ce PC. Vous pourrez les ranger dans le coffre depuis l’Espace personnel.");
        var status = Status();
        stack.Children.Add(Actions(Button("Pley.Button.Secondary", "Créer une note d’essai", () =>
        {
            var note = services.Notes.Store.Create("Ma note dans le coffre",
                "Cette note est un fichier Markdown de votre coffre Obsidian. Modifiez-la ici ou dans Obsidian : les deux restent à jour.");
            services.OpenNoteWindow(note.Id);
            if (!inVault)
            {
                status.Text = "Note créée sur ce PC.";
                return;
            }
            status.Text = "Note créée. Écriture dans le coffre…";
            _ = WaitForFileAsync(note.Id, status);
        })));
        stack.Children.Add(status);
    }

    private async Task WaitForFileAsync(string noteId, TextBlock status)
    {
        var version = renderVersion;
        await services.Notes.RunAsync();
        for (var attempt = 0; attempt < 10 && version == renderVersion; attempt++)
        {
            if (services.Notes.Store.Find(noteId)?.Vault is { } link && services.VaultPath is { } vault)
            {
                var full = Path.Combine(vault, link.File.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(full))
                {
                    status.Text = $"Écrite dans « {link.File} ».";
                    host.Celebrate("Votre note est dans le coffre.");
                    return;
                }
            }
            await Task.Delay(500);
        }
        if (version == renderVersion) status.Text = "La note n’est pas encore dans le coffre. L’état est visible dans l’Espace personnel.";
    }

    private void BuildMemoryExercise()
    {
        var stack = Exercise("", "Mémoire", "Dites « retiens que… » à l’assistant, ou écrivez un souvenir ici. Vous pourrez le corriger ou l’oublier à tout moment.");
        if (services.Memory is not { } memory)
        {
            stack.Children.Add(Caption("La mémoire n’est pas disponible ici."));
            return;
        }
        if (!services.MemorySettings.Enabled)
        {
            stack.Children.Add(Caption("Votre mémoire est désactivée (page « Ce que PleyCompanion peut faire »)."));
            return;
        }
        var field = Field("Je préfère des réponses courtes et concrètes.", "Souvenir à retenir", 360);
        var status = Status();
        stack.Children.Add(field);
        stack.Children.Add(Actions(Button("Pley.Button.Secondary", "Retenir", () =>
        {
            var result = memory.Remember(field.Text);
            status.Text = PleyMemoryService.Sentence(result);
            if (result.Succeeded) host.Celebrate("Souvenir retenu.");
        })));
        stack.Children.Add(status);
    }

    private void BuildKnowledgeExercise()
    {
        var stack = Exercise("", "Connaissances", "Cherchez dans les notes de votre coffre, sans IA : PleyCompanion trouve les passages utiles.");
        if (services.Memory is not { } memory || !services.MemorySettings.ReadVault)
        {
            stack.Children.Add(Caption("La lecture de vos notes n’est pas autorisée (page « Ce que PleyCompanion peut faire »). Rien n’est lu sans votre accord."));
            return;
        }
        var field = Field("", "Rechercher dans mes notes", 300);
        var results = new StackPanel();
        stack.Children.Add(field);
        stack.Children.Add(Actions(Button("Pley.Button.Secondary", "Chercher", () => _ = SearchAsync(memory, field.Text, results))));
        stack.Children.Add(results);
    }

    private async Task SearchAsync(PleyMemoryService memory, string query, StackPanel results)
    {
        results.Children.Clear();
        if (string.IsNullOrWhiteSpace(query))
        {
            results.Children.Add(Caption("Tapez un mot à chercher."));
            return;
        }
        var found = await OffThread(_ =>
        {
            if (memory.VaultIndex is null) memory.RebuildVaultIndexNow();
            return memory.SearchVault(query, 3).ToList();
        });
        if (found is null) return;
        if (found.Count == 0)
        {
            results.Children.Add(Caption("Aucune note ne correspond. Essayez un autre mot."));
            return;
        }
        foreach (var excerpt in found)
        {
            results.Children.Add(Text(excerpt.Title, "Pley.Label", 6));
            results.Children.Add(Caption(excerpt.Excerpt.Length > 180 ? excerpt.Excerpt[..180] + "…" : excerpt.Excerpt, 0));
        }
        host.Celebrate("Vos connaissances sont consultables.");
    }

    private void BuildTaskExercise()
    {
        var stack = Exercise("", "Tâches", "Ajoutez une tâche : elle devient une note de votre base « Pley Tasks », visible dans Obsidian, l’encoche et le widget.");
        if (services.Tasks is not { } tasks || !tasks.Connection.IsConnected)
        {
            stack.Children.Add(Caption("Pley Tasks n’est pas encore connecté à votre coffre (page « Préparer votre espace »)."));
            return;
        }
        var field = Field("Découvrir Pley Tasks", "Titre de la tâche", 320);
        var status = Status();
        stack.Children.Add(field);
        stack.Children.Add(Actions(Button("Pley.Button.Secondary", "Ajouter la tâche", () => _ = AddTaskAsync(tasks, field.Text, status))));
        stack.Children.Add(status);
    }

    private async Task AddTaskAsync(IPleyTaskService tasks, string text, TextBlock status)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var version = renderVersion;
        PleyTaskResult result;
        try { result = await tasks.CreateAsync(new PleyTaskDraft { Title = text.Trim() }, pageCancellation.Token); }
        catch (OperationCanceledException) { return; }
        if (version != renderVersion) return;
        if (result.Outcome == PleyTaskOutcome.Succeeded)
        {
            status.Text = "Tâche ajoutée dans votre coffre.";
            host.Celebrate("Tâche ajoutée.");
        }
        else status.Text = result.Problem ?? "La tâche n’a pas pu être ajoutée.";
    }

    private void BuildIslandAndWidget()
    {
        var stack = Exercise("", "Encoche, widget et Alt + Espace",
            "L’encoche en haut de l’écran montre vos tâches du jour. Le widget flottant, discret et transparent, les garde sous vos yeux. Dans Alt + Espace, tapez « notes », « taches » ou « mem ».");
        stack.Children.Add(Switch("Afficher le widget flottant des tâches", services.Preferences.GetBool(TaskWidgetSettings.EnabledKey),
            on => services.Preferences.Set(TaskWidgetSettings.EnabledKey, on)));
        stack.Children.Add(Actions(Button("Pley.Button.Ghost", "Ouvrir Alt + Espace", services.OpenLauncher)));
    }
}
