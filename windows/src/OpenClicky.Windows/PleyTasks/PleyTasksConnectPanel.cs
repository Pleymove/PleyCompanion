// « Connecter une base » in the Pley Tasks manager (lot 2): the Obsidian bases (.base) of the vault chosen in Pley
// Memory, each with what PleyCompanion can't interpret in it, then the view to show and the correspondence between the
// base's properties and the task fields (guessed by the engine, changeable here), and « Créer ma base automatiquement »
// for the ready-made Pley Tasks base. The engine does the reading and writing (FindBasesAsync, ConnectBaseAsync,
// CreateDefaultBaseAsync), off the interface thread.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.PleyTasks.PleyTasksUi;

namespace OpenClicky.Windows.PleyTasks;

internal sealed class PleyTasksConnectPanel : Border
{
    private readonly IPleyTaskService service;
    private readonly StackPanel bases;
    private readonly StackPanel chosen;
    private readonly StackPanel messages;
    private readonly Button createButton;
    private readonly Dictionary<string, TextBox> mapping = new(StringComparer.Ordinal);
    private PleyTaskBaseInfo? selected;
    private PleyPicker<string?>? viewPicker;
    private bool busy;

    public PleyTasksConnectPanel(IPleyTaskService service)
    {
        this.service = service;
        AutomationProperties.SetName(this, "Connecter une base");
        var back = Button("Pley.Button.Ghost", "", "Retour aux tâches");
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Click += (_, _) => Closed?.Invoke();
        var heading = Text("Connecter une base Obsidian", "Pley.Heading.Title");
        heading.Margin = new Thickness(0, 12, 0, 4);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        var intro = Text("Pley Tasks lit et écrit vos tâches dans les notes de votre coffre Obsidian, même quand Obsidian est fermé. Choisissez une base (.base) existante, ou laissez PleyCompanion créer la base Pley Tasks, prête à l’emploi. Aucun plugin n’est nécessaire.", "Pley.Body.Secondary");

        createButton = Button("Pley.Button.Primary", "", "Créer ma base automatiquement",
            "Crée « Pley Tasks/Pley Tasks.base » et son dossier « Tâches » dans votre coffre, sans rien remplacer.");
        createButton.HorizontalAlignment = HorizontalAlignment.Left;
        createButton.Margin = new Thickness(0, 14, 0, 0);
        createButton.Click += async (_, _) => await CreateAsync();

        messages = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        AutomationProperties.SetLiveSetting(messages, AutomationLiveSetting.Polite);
        bases = new StackPanel();
        chosen = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };

        var content = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        content.Children.Add(back);
        content.Children.Add(heading);
        content.Children.Add(intro);
        content.Children.Add(createButton);
        content.Children.Add(messages);
        var listTitle = Section("Bases trouvées dans le coffre");
        listTitle.Margin = new Thickness(0, 22, 0, 8);
        content.Children.Add(listTitle);
        content.Children.Add(bases);
        content.Children.Add(chosen);
        Child = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(28, 18, 28, 24),
            Focusable = false,
        };
    }

    /// <summary>Back to the tasks (the connection changed, or the person went back).</summary>
    public event Action? Closed;

    /// <summary>What the panel says now (for the CI probe).</summary>
    public int BaseCount { get; private set; }

    /// <summary>Lists the vault's bases again (off the interface thread).</summary>
    public async Task LoadAsync()
    {
        bases.Children.Clear();
        chosen.Children.Clear();
        messages.Children.Clear();
        selected = null;
        bases.Children.Add(Caption("Recherche des bases…"));
        IReadOnlyList<PleyTaskBaseInfo> found;
        try
        {
            found = await service.FindBasesAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"tasks manager: bases not listed ({error.GetType().Name})");
            bases.Children.Clear();
            bases.Children.Add(PleyTheme.Message(PleyMessageKind.Error, "Les bases n’ont pas pu être listées",
                "Vérifiez que le coffre est accessible, puis réessayez. Rien n’a changé dans vos notes."));
            return;
        }
        bases.Children.Clear();
        BaseCount = found.Count;
        if (found.Count == 0)
        {
            bases.Children.Add(Caption("Aucune base (.base) dans ce coffre. « Créer ma base automatiquement » en crée une."));
            return;
        }
        foreach (var info in found) bases.Children.Add(BaseRow(info));
        if (found.Count == 1) Choose(found[0]);
    }

    private FrameworkElement BaseRow(PleyTaskBaseInfo info)
    {
        var name = Text(info.Name, "Pley.Body", weight: FontWeights.SemiBold);
        var path = Caption(info.RelativePath, "Pley.Text.Tertiary");
        var texts = new StackPanel();
        texts.Children.Add(name);
        texts.Children.Add(path);
        var views = info.Views.Count switch { 0 => "aucune vue", 1 => "1 vue", var n => $"{n} vues" };
        var state = info.IsCompatible
            ? Caption(info.Incompatibilities.Count == 0 ? $"Compatible · {views}" : $"Compatible en partie · {views} · {info.Incompatibilities.Count} élément(s) non interprétable(s)",
                info.Incompatibilities.Count == 0 ? "Pley.Success" : "Pley.Warning")
            : Caption($"Non compatible : {info.Problem ?? "ses filtres ne peuvent pas être lus."}", "Pley.Danger");
        state.Margin = new Thickness(0, 4, 0, 0);
        texts.Children.Add(state);
        var button = new Button { Content = texts, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 6), IsEnabled = info.IsCompatible };
        button.SetResourceReference(StyleProperty, "Pley.Button.Secondary");
        button.Padding = new Thickness(14, 10, 14, 10);
        AutomationProperties.SetName(button, $"Base {info.Name}, {info.RelativePath}");
        button.Click += (_, _) => Choose(info);
        return button;
    }

    private void Choose(PleyTaskBaseInfo info)
    {
        selected = info;
        chosen.Children.Clear();
        mapping.Clear();
        var heading = Section($"Base « {info.Name} »");
        heading.Margin = new Thickness(0, 18, 0, 8);
        chosen.Children.Add(heading);

        if (info.Incompatibilities.Count > 0)
        {
            var list = string.Join("\n", info.Incompatibilities.Take(12).Select(line => "• " + line));
            if (info.Incompatibilities.Count > 12) list += $"\n… et {info.Incompatibilities.Count - 12} autre(s).";
            var warning = PleyTheme.Message(PleyMessageKind.Warning, "Ce que PleyCompanion ne sait pas interpréter",
                list + "\nLe reste de la base fonctionne. Ces éléments restent intacts dans Obsidian.");
            warning.Margin = new Thickness(0, 0, 0, 12);
            chosen.Children.Add(warning);
        }

        var viewChoices = new List<(string? Value, string Label)> { (null, "Première vue de la base") };
        foreach (var view in info.Views)
            viewChoices.Add((view.Id, view.IsInterpretable ? view.Name : $"{view.Name} (non interprétable)"));
        viewPicker = new PleyPicker<string?>("Vue à afficher", viewChoices, null) { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 260 };
        chosen.Children.Add(Text("Vue à afficher", "Pley.Label"));
        viewPicker.Margin = new Thickness(0, 5, 0, 0);
        chosen.Children.Add(viewPicker);

        var mapTitle = Text("Correspondance des propriétés", "Pley.Label");
        mapTitle.Margin = new Thickness(0, 16, 0, 2);
        chosen.Children.Add(mapTitle);
        chosen.Children.Add(Caption("Pour chaque champ de tâche, la propriété de vos notes qui le contient. PleyCompanion l’a devinée ; changez-la si besoin. Laissez vide un champ facultatif que la base n’utilise pas."));
        var guess = PleyTaskFieldMap.Guess(info.Properties);
        var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var row = 0;
        foreach (var (field, property) in guess.Fields())
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = Text(field, "Pley.Body.Secondary");
            label.Margin = new Thickness(0, 0, 10, 6);
            Grid.SetRow(label, row);
            grid.Children.Add(label);
            var known = property is not null && info.Properties.Contains(property, StringComparer.OrdinalIgnoreCase);
            var box = Field(Optional(field) ? "Non utilisé" : "Nom de la propriété", $"Propriété pour {field}", property ?? "", 80);
            box.Margin = new Thickness(0, 0, 0, 6);
            box.ToolTip = known ? "Propriété trouvée dans la base." : "Propriété absente de la base pour l’instant : elle sera créée dans les notes au besoin.";
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            mapping[field] = box;
            row++;
        }
        chosen.Children.Add(grid);
        if (info.Properties.Count > 0)
            chosen.Children.Add(Caption($"Propriétés de la base : {string.Join(", ", info.Properties.Take(30))}", "Pley.Text.Tertiary"));

        var connect = Button("Pley.Button.Primary", "", "Connecter cette base");
        connect.HorizontalAlignment = HorizontalAlignment.Left;
        connect.Margin = new Thickness(0, 16, 0, 0);
        connect.Click += async (_, _) => await ConnectAsync();
        chosen.Children.Add(connect);
    }

    private PleyTaskFieldMap BuildMap(PleyTaskBaseInfo info)
    {
        var map = PleyTaskFieldMap.Guess(info.Properties);
        foreach (var (field, box) in mapping)
        {
            var value = string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim();
            map = Set(map, field, value);
        }
        return map;
    }

    private static bool Optional(string field) => field is "Titre" or "Case « terminée »" or "Heure";

    /// <summary>One field of the mapping by its French name (PleyTaskFieldMap.Fields). An empty required field keeps
    /// the guessed property.</summary>
    private static PleyTaskFieldMap Set(PleyTaskFieldMap map, string field, string? value) => field switch
    {
        "Titre" => map with { Title = value },
        "Case « terminée »" => map with { DoneCheckbox = value },
        "Heure" => map with { DueTime = value },
        _ when value is null => map,
        "Statut" => map with { Status = value },
        "Échéance" => map with { Due = value },
        "Début" => map with { Start = value },
        "Prévue" => map with { Scheduled = value },
        "Priorité" => map with { Priority = value },
        "Projet" => map with { Project = value },
        "Étiquettes" => map with { Tags = value },
        "Tâche parente" => map with { Parent = value },
        "Récurrence" => map with { Recurrence = value },
        "Rappel" => map with { Reminder = value },
        "Créée" => map with { Created = value },
        "Terminée le" => map with { Completed = value },
        _ => map,
    };

    private async Task ConnectAsync()
    {
        if (busy || selected is not { } info) return;
        busy = true;
        try
        {
            var connection = await service.ConnectBaseAsync(info.RelativePath, viewPicker?.Selected, BuildMap(info));
            Report(connection);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"tasks manager: connect failed ({error.GetType().Name})");
            Show(PleyMessageKind.Error, "La base n’a pas pu être connectée", "Vérifiez que le coffre est accessible, puis réessayez. Rien n’a changé dans vos notes.");
        }
        finally { busy = false; }
    }

    /// <summary>« Créer ma base automatiquement » (also called by the window's empty state).</summary>
    public async Task CreateAsync()
    {
        if (busy) return;
        busy = true;
        createButton.IsEnabled = false;
        try
        {
            Report(await service.CreateDefaultBaseAsync());
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"tasks manager: base creation failed ({error.GetType().Name})");
            Show(PleyMessageKind.Error, "La base n’a pas pu être créée", "Vérifiez que le coffre est accessible et modifiable, puis réessayez.");
        }
        finally
        {
            busy = false;
            createButton.IsEnabled = true;
        }
    }

    private void Report(PleyTaskConnection connection)
    {
        if (connection.IsConnected)
        {
            Closed?.Invoke();
            return;
        }
        Show(PleyMessageKind.Error, "La base n’est pas connectée", connection.Problem ?? "Vérifiez le coffre choisi dans Paramètres › Mémoire, puis réessayez.");
    }

    private void Show(PleyMessageKind kind, string heading, string detail)
    {
        messages.Children.Clear();
        messages.Children.Add(PleyTheme.Message(kind, heading, detail));
    }
}
