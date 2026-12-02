// « Routines » : create and edit personal routines. The list on the left (with « Nouvelle routine » and the ready-made
// models), the routine on the right: name, alias, description, then its steps, each an action of the common registry
// with its typed fields, moved up or down, removed, or allowed to fail. « Aperçu » shows what will happen,
// « Enregistrer » checks everything first (RoutineValidator), « Lancer » saves then runs in the run window.
// Deleting asks for a second click. No shell command can be typed anywhere: only registry actions are offered.

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Extensions;
using OpenClicky.Core.Routines;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Routines;

internal sealed class RoutinesWindow : Window
{
    private sealed class StepDraft
    {
        public string ActionId = "";
        public Dictionary<string, string> Arguments = new(StringComparer.Ordinal);
        public bool ContinueOnError;
    }

    private readonly RoutineStore store;
    private readonly ActionRegistry registry;
    private readonly Preferences preferences;
    private readonly Action<Routine> run;
    private readonly ListBox list;
    private readonly TextBox nameBox;
    private readonly TextBox aliasBox;
    private readonly TextBox descriptionBox;
    private readonly StackPanel stepsPanel;
    private readonly TextBlock problems;
    private readonly TextBlock preview;
    private readonly TextBlock status;
    private readonly Button deleteButton;
    private readonly DispatcherTimer deleteTimer;
    private readonly List<StepDraft> steps = [];

    private string? editingId;
    private DateTimeOffset createdAt;
    private bool refreshing;
    private bool confirmingDelete;

    public RoutinesWindow(RoutineStore store, ActionRegistry registry, Preferences preferences, Action<Routine> run)
    {
        this.store = store;
        this.registry = registry;
        this.preferences = preferences;
        this.run = run;
        RoutineUi.Prepare(this, "Routines · PleyCompanion", 900, 640);
        MinWidth = 720;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;

        var header = RoutineUi.Header(this, "routines",
            "Enchaîne plusieurs actions en une commande, lancée depuis Alt + Espace par son nom ou son alias. Seules les actions des extensions activées sont proposées.");

        list = new ListBox { BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, ItemContainerStyle = RoutineUi.RowStyle(), Margin = new Thickness(0, 0, 0, 10) };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list, "Routines enregistrées");
        list.SelectionChanged += (_, _) => { if (!refreshing && list.SelectedItem is ListBoxItem { Tag: string id }) Load(id); };
        var newButton = RoutineUi.AccentButton("", "Nouvelle routine");
        newButton.Click += (_, _) => ShowNew("");
        var models = new ComboBox { Margin = new Thickness(0, 8, 0, 0), ItemsSource = RoutineTemplates.All, DisplayMemberPath = nameof(RoutineTemplate.Name), ToolTip = "Partir d’un modèle" };
        AutomationProperties.SetName(models, "Partir d’un modèle");
        models.SelectionChanged += (_, _) =>
        {
            if (models.SelectedItem is not RoutineTemplate template) return;
            ShowRoutine(template.CreateRoutine() with { Id = "" });
            status.Text = $"Modèle « {template.Name} » : complète les champs vides, puis enregistre.";
            models.SelectedItem = null;
        };
        var modelsLabel = RoutineUi.Caption(this, "Partir d’un modèle :");
        modelsLabel.Margin = new Thickness(0, 10, 0, 0);
        var leftBottom = new StackPanel();
        leftBottom.Children.Add(newButton);
        leftBottom.Children.Add(modelsLabel);
        leftBottom.Children.Add(models);
        var left = new DockPanel { Margin = new Thickness(22, 16, 12, 0) };
        DockPanel.SetDock(leftBottom, Dock.Bottom);
        left.Children.Add(leftBottom);
        left.Children.Add(list);

        nameBox = RoutineUi.Input("Nom de la routine", maxLength: Routine.MaxNameLength);
        aliasBox = RoutineUi.Input("Alias", maxLength: Routine.MaxAliasLength);
        descriptionBox = RoutineUi.Input("Description", maxLength: Routine.MaxDescriptionLength);
        stepsPanel = new StackPanel();
        var addStep = RoutineUi.AccentButton("", "Ajouter une étape", accent: false);
        addStep.Margin = new Thickness(0, 6, 0, 0);
        addStep.Click += (_, _) =>
        {
            if (steps.Count >= Routine.MaxSteps) { status.Text = $"Au plus {Routine.MaxSteps} étapes."; return; }
            steps.Add(new StepDraft { ActionId = registry.Available.FirstOrDefault()?.Id ?? "" });
            PaintSteps();
        };
        problems = RoutineUi.Caption(this, "");
        problems.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent");
        problems.Margin = new Thickness(0, 10, 0, 0);
        AutomationProperties.SetLiveSetting(problems, AutomationLiveSetting.Assertive);
        preview = RoutineUi.Caption(this, "");
        preview.Margin = new Thickness(0, 10, 0, 0);

        var save = RoutineUi.AccentButton("", "Enregistrer");
        save.ToolTip = "Ctrl + S";
        save.Click += (_, _) => Save();
        var previewButton = RoutineUi.AccentButton("", "Aperçu", accent: false);
        previewButton.Margin = new Thickness(8, 0, 0, 0);
        previewButton.Click += (_, _) => ShowPreview();
        var runButton = RoutineUi.AccentButton("", "Lancer", accent: false);
        runButton.Margin = new Thickness(8, 0, 0, 0);
        runButton.Click += (_, _) => { if (Save() is { } saved) run(saved); };
        var duplicate = RoutineUi.AccentButton("", "Dupliquer", accent: false);
        duplicate.Margin = new Thickness(8, 0, 0, 0);
        duplicate.Click += (_, _) =>
        {
            if (editingId is null) return;
            var copy = store.Duplicate(editingId);
            status.Text = !copy.Succeeded ? copy.SaveError ?? string.Join(" ", copy.Errors)
                : copy.SaveError is { } notWritten ? $"Routine dupliquée : « {copy.Routine!.Name} », mais pas enregistrée sur le disque. {notWritten}"
                : $"Routine dupliquée : « {copy.Routine!.Name} ».";
            if (copy.Routine is { } created) { RefreshList(created.Id); Load(created.Id); }
        };
        deleteButton = RoutineUi.AccentButton("", "Supprimer", accent: false);
        deleteButton.Click += (_, _) => AskDelete();
        var actions = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
        DockPanel.SetDock(deleteButton, Dock.Right);
        actions.Children.Add(save);
        actions.Children.Add(previewButton);
        actions.Children.Add(runButton);
        actions.Children.Add(duplicate);
        actions.Children.Add(deleteButton);

        var form = new StackPanel();
        form.Children.Add(Field("Nom", nameBox, null));
        form.Children.Add(Field("Alias", aliasBox, "Un mot sans espace qui la lance directement dans Alt + Espace (« travail »). Un raccourci global se choisit dans Alt + Espace avec Ctrl + K."));
        form.Children.Add(Field("Description", descriptionBox, null));
        var stepsTitle = RoutineUi.Text("Étapes", 13, "Pley.Text", FontWeights.SemiBold);
        stepsTitle.Margin = new Thickness(0, 16, 0, 6);
        form.Children.Add(stepsTitle);
        form.Children.Add(stepsPanel);
        form.Children.Add(addStep);
        form.Children.Add(problems);
        form.Children.Add(preview);
        form.Children.Add(actions);
        var scroller = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(22, 16, 22, 16), Focusable = false };
        var card = new Border { Child = scroller, CornerRadius = (CornerRadius)FindResource("Pley.Radius.Control"), BorderThickness = (Thickness)FindResource("Pley.Border.Hairline"), Margin = new Thickness(0, 16, 22, 0) };
        card.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
        card.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.Children.Add(left);
        Grid.SetColumn(card, 1);
        body.Children.Add(card);
        status = RoutineUi.Caption(this, "");
        status.Margin = new Thickness(22, 10, 22, 14);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(status);
        root.Children.Add(body);
        Content = RoutineUi.Frame(this, root);

        deleteTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        deleteTimer.Tick += (_, _) => { deleteTimer.Stop(); confirmingDelete = false; PaintDelete(); };
        PreviewKeyDown += OnKey;
        store.Changed += OnStoreChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        var appearance = preferences.Observe(DictationSettings.Keys.ReduceAnimation, () => Dispatcher.InvokeAsync(ApplyAppearance));
        Closed += (_, _) =>
        {
            store.Changed -= OnStoreChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            appearance.Dispose();
            deleteTimer.Stop();
        };
        ApplyAppearance();
        RefreshList(null);
        ShowNew("");
        if (store.LoadProblem is { } problem) status.Text = problem;
    }

    internal void Present()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void ShowNew(string name)
    {
        ShowRoutine(new Routine { Name = name });
        Dispatcher.InvokeAsync(() => nameBox.Focus(), DispatcherPriority.Input);
    }

    internal void ShowEdit(string id)
    {
        RefreshList(id);
        Load(id);
    }

    // MARK: For the probe (RoutinesSmoke)

    internal FrameworkElement Frame => (FrameworkElement)Content;
    internal int ListedCount => list.Items.Count;
    internal string Problems => problems.Text;
    internal string PreviewText => preview.Text;

    internal void Fill(string name, string alias, params (string ActionId, Dictionary<string, string> Arguments)[] drafts)
    {
        nameBox.Text = name;
        aliasBox.Text = alias;
        steps.Clear();
        steps.AddRange(drafts.Select(d => new StepDraft { ActionId = d.ActionId, Arguments = new(d.Arguments, StringComparer.Ordinal) }));
        PaintSteps();
    }

    internal Routine? Save()
    {
        var routine = Draft();
        var errors = RoutineValidator.Validate(routine, registry, store.All.Where(r => r.Id != routine.Id).ToList());
        if (errors.Count > 0)
        {
            problems.Text = string.Join("\n", errors);
            status.Text = "La routine n’est pas enregistrée : corrige les points en couleur.";
            return null;
        }
        var result = store.Save(routine);
        if (!result.Succeeded)
        {
            problems.Text = result.SaveError ?? string.Join("\n", result.Errors);
            return null;
        }
        editingId = result.Routine!.Id;
        createdAt = result.Routine.CreatedAt;
        RefreshList(editingId);
        if (result.SaveError is { } notWritten)
        {
            // Kept for this session only: say so plainly, it would be lost at the next start.
            problems.Text = notWritten;
            status.Text = $"Routine « {result.Routine.Name} » gardée jusqu’à la fermeture, mais pas enregistrée sur le disque.";
        }
        else
        {
            problems.Text = "";
            status.Text = $"Routine « {result.Routine.Name} » enregistrée.";
        }
        PaintDelete();
        return result.Routine;
    }

    internal void ShowPreview()
    {
        var plan = RoutinePlan.Build(Draft(), registry);
        preview.Text = plan.Lines.Count == 0 ? "Aucune étape." : "Aperçu :\n" + plan.ToText();
    }

    // MARK: - State

    private Routine Draft() => new()
    {
        Id = editingId ?? "",
        Name = nameBox.Text.Trim(),
        Alias = Routine.CleanAlias(aliasBox.Text),
        Description = descriptionBox.Text.Trim(),
        Steps = steps.Select(s => new RoutineStep(s.ActionId, s.Arguments, s.ContinueOnError)).ToList(),
        CreatedAt = createdAt,
    };

    private void Load(string id)
    {
        if (store.Find(id) is not { } routine) return;
        ShowRoutine(routine);
    }

    private void ShowRoutine(Routine routine)
    {
        editingId = routine.Id.Length > 0 ? routine.Id : null;
        createdAt = routine.CreatedAt;
        nameBox.Text = routine.Name;
        aliasBox.Text = routine.Alias ?? "";
        descriptionBox.Text = routine.Description;
        steps.Clear();
        steps.AddRange(routine.Steps.Select(s => new StepDraft { ActionId = s.ActionId, Arguments = new(s.Arguments, StringComparer.Ordinal), ContinueOnError = s.ContinueOnError }));
        problems.Text = "";
        preview.Text = "";
        confirmingDelete = false;
        PaintSteps();
        PaintDelete();
        if (editingId is null && list.SelectedItem is not null) { refreshing = true; list.SelectedItem = null; refreshing = false; }
    }

    private void RefreshList(string? select)
    {
        refreshing = true;
        try
        {
            list.Items.Clear();
            foreach (var routine in store.All.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var row = new DockPanel();
                var glyph = RoutineUi.Glyph(routine.Glyph, 15);
                glyph.Width = 26;
                glyph.Margin = new Thickness(0, 0, 8, 0);
                DockPanel.SetDock(glyph, Dock.Left);
                row.Children.Add(glyph);
                var texts = new StackPanel();
                texts.Children.Add(RoutineUi.Text(routine.Name, 14, "Pley.Text", FontWeights.SemiBold));
                var detail = $"{routine.Steps.Count} étape{(routine.Steps.Count > 1 ? "s" : "")}" + (routine.Alias is { } alias ? $" · alias « {alias} »" : "");
                texts.Children.Add(RoutineUi.Caption(this, detail));
                row.Children.Add(texts);
                var item = new ListBoxItem { Content = row, Tag = routine.Id };
                AutomationProperties.SetName(item, routine.Name);
                list.Items.Add(item);
            }
            list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == select);
        }
        finally { refreshing = false; }
    }

    private void PaintSteps()
    {
        stepsPanel.Children.Clear();
        if (steps.Count == 0) stepsPanel.Children.Add(RoutineUi.Caption(this, "Aucune étape. Ajoutez-en une, ou partez d’un modèle."));
        var available = registry.Available;
        for (var index = 0; index < steps.Count; index++) stepsPanel.Children.Add(StepCard(index, steps[index], available));
    }

    private FrameworkElement StepCard(int index, StepDraft step, IReadOnlyList<ActionDefinition> available)
    {
        var card = new Border { CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8) };
        card.SetResourceReference(Border.BorderBrushProperty, "Pley.Border");
        card.SetResourceReference(Border.BackgroundProperty, "Pley.Surface");
        var content = new StackPanel();
        var top = new DockPanel();
        var number = RoutineUi.Text($"{index + 1}.", 13, "Pley.Text.Secondary", FontWeights.SemiBold);
        number.Width = 24;
        DockPanel.SetDock(number, Dock.Left);
        top.Children.Add(number);
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(tools, Dock.Right);
        tools.Children.Add(Tool("", $"Monter l’étape {index + 1}", index > 0, () => Move(index, -1)));
        tools.Children.Add(Tool("", $"Descendre l’étape {index + 1}", index < steps.Count - 1, () => Move(index, 1)));
        tools.Children.Add(Tool("", $"Retirer l’étape {index + 1}", true, () => { steps.RemoveAt(index); PaintSteps(); }));
        top.Children.Add(tools);
        var choices = available.ToList();
        var current = registry.Find(step.ActionId);
        if (current is not null && !choices.Contains(current)) choices.Insert(0, current);
        var picker = new ComboBox { ItemsSource = choices, DisplayMemberPath = nameof(ActionDefinition.Title), SelectedItem = current, MinWidth = 260, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(picker, $"Action de l’étape {index + 1}");
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is not ActionDefinition chosen || chosen.Id == step.ActionId) return;
            step.ActionId = chosen.Id;
            step.Arguments.Clear();
            Dispatcher.InvokeAsync(PaintSteps);
        };
        top.Children.Add(picker);
        content.Children.Add(top);
        if (current is null && step.ActionId.Length > 0) content.Children.Add(RoutineUi.Caption(this, $"Action inconnue : « {step.ActionId} »."));
        if (current is { } action)
        {
            var help = RoutineUi.Caption(this, action.Description + (action.IsSensitive ? " Demande une confirmation à chaque lancement." : "") + (registry.IsAvailable(action) ? "" : " Son extension est désactivée."));
            help.Margin = new Thickness(24, 4, 0, 0);
            content.Children.Add(help);
            foreach (var parameter in action.Parameters)
            {
                var label = RoutineUi.Caption(this, parameter.Label + (parameter.Required ? "" : " (facultatif)"));
                label.Margin = new Thickness(24, 8, 0, 2);
                content.Children.Add(label);
                var box = RoutineUi.Input($"{parameter.Label}, étape {index + 1}", step.Arguments.GetValueOrDefault(parameter.Key, ""), parameter.MaxLength);
                box.Margin = new Thickness(24, 0, 0, 0);
                if (parameter.Kind == ActionParameterKind.Text && parameter.MaxLength > 300) { box.AcceptsReturn = true; box.MinHeight = 54; box.TextWrapping = TextWrapping.Wrap; }
                if (parameter.Placeholder is { } placeholder) box.ToolTip = $"Exemple : {placeholder}";
                var key = parameter.Key;
                box.TextChanged += (_, _) => step.Arguments[key] = box.Text;
                content.Children.Add(box);
            }
            var tolerate = new CheckBox { Content = "Continuer la routine si cette étape échoue", IsChecked = step.ContinueOnError, Margin = new Thickness(24, 8, 0, 0) };
            tolerate.SetResourceReference(ForegroundProperty, "Pley.Text.Secondary");
            tolerate.Click += (_, _) => step.ContinueOnError = tolerate.IsChecked == true;
            content.Children.Add(tolerate);
        }
        card.Child = content;
        return card;
    }

    private Button Tool(string glyph, string name, bool enabled, Action click)
    {
        var button = RoutineUi.QuietButton(this, RoutineUi.Glyph(glyph, 12), name);
        button.IsEnabled = enabled;
        button.Click += (_, _) => click();
        return button;
    }

    private void Move(int index, int delta)
    {
        var target = index + delta;
        if (target < 0 || target >= steps.Count) return;
        (steps[index], steps[target]) = (steps[target], steps[index]);
        PaintSteps();
    }

    private void AskDelete()
    {
        if (editingId is null) return;
        if (!confirmingDelete)
        {
            confirmingDelete = true;
            deleteTimer.Start();
            PaintDelete();
            return;
        }
        deleteTimer.Stop();
        confirmingDelete = false;
        var name = nameBox.Text;
        status.Text = store.Delete(editingId) ? $"Routine « {name} » supprimée." : "La routine n’a pas pu être supprimée.";
        RefreshList(null);
        ShowNew("");
    }

    private void PaintDelete()
    {
        deleteButton.Visibility = editingId is null ? Visibility.Collapsed : Visibility.Visible;
        var label = confirmingDelete ? "Confirmer la suppression" : "Supprimer";
        if (((StackPanel)deleteButton.Content).Children.OfType<TextBlock>().LastOrDefault() is { } text) text.Text = label;
        AutomationProperties.SetName(deleteButton, label);
        deleteButton.SetResourceReference(ForegroundProperty, confirmingDelete ? "Pley.Accent" : "Pley.Text");
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { Save(); e.Handled = true; }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { ShowNew(""); e.Handled = true; }
        else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
    }

    private void OnStoreChanged() => Dispatcher.InvokeAsync(() => RefreshList(editingId));

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(ApplyAppearance);
    }

    private void ApplyAppearance() => PleyAppearance.Apply(this, preferences.GetBool(DictationSettings.Keys.ReduceAnimation));

    private StackPanel Field(string label, FrameworkElement input, string? help)
    {
        var field = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var title = RoutineUi.Text(label, 13, "Pley.Text", FontWeights.SemiBold);
        title.Margin = new Thickness(0, 0, 0, 4);
        field.Children.Add(title);
        field.Children.Add(input);
        if (help is not null)
        {
            var text = RoutineUi.Caption(this, help);
            text.Margin = new Thickness(0, 4, 0, 0);
            field.Children.Add(text);
        }
        return field;
    }
}
