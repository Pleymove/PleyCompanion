// The detail panel of the Pley Tasks manager (lot 2): one task, every field editable (title, status, due day and hour,
// priority, project, tags, repeat rule, reminder, description), its sub-tasks, « Ouvrir dans Obsidian » and
// « Supprimer » (a second click confirms). It never writes by itself: « Enregistrer » (Ctrl + S) or leaving the task
// hands the window a changed PleyTask built on the version it showed, and the engine merges it with what changed in
// Obsidian since. A conflict is shown here with the fields concerned and « Réappliquer mes changements ».

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskManager;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.PleyTasks.PleyTasksUi;

namespace OpenClicky.Windows.PleyTasks;

internal sealed class PleyTaskDetailsPanel : Border
{
    private readonly Func<DateTime> clock;
    private readonly TextBox title;
    private readonly PleyPicker<PleyTaskStatus> status;
    private readonly TextBox dueDay;
    private readonly TextBox dueTime;
    private readonly PleyPicker<PleyTaskPriority> priority;
    private readonly TextBox project;
    private readonly TextBox tags;
    private readonly TextBox recurrence;
    private readonly TextBlock recurrenceHint;
    private readonly PleyPicker<TaskManagerText.ReminderChoice> reminder;
    private readonly TextBlock reminderHint;
    private readonly TextBox description;
    private readonly StackPanel subtasks;
    private readonly TextBox newSubtask;
    private readonly StackPanel messages;
    private readonly TextBlock source;
    private readonly Button save;
    private readonly Button delete;
    private readonly DispatcherTimer deleteTimer;
    private readonly List<FrameworkElement> editors = [];
    private bool loading;
    private bool confirmingDelete;
    private DateTimeOffset? customReminder;

    public PleyTaskDetailsPanel(Func<DateTime> clock)
    {
        this.clock = clock;
        SetResourceReference(BackgroundProperty, "Pley.Surface.Raised");
        SetResourceReference(BorderBrushProperty, "Pley.Divider");
        BorderThickness = new Thickness(1, 0, 0, 0);
        AutomationProperties.SetName(this, "Détails de la tâche");

        var close = IconButton("", "Fermer les détails", "Fermer les détails (Échap)");
        close.Click += (_, _) => CloseRequested?.Invoke();
        var heading = Section("Tâche");
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(close, Dock.Right);
        top.Children.Add(close);
        top.Children.Add(heading);

        title = Field("Titre de la tâche", "Titre", maxLength: 300);
        title.FontSize = 16;
        title.FontWeight = FontWeights.SemiBold;
        title.TextWrapping = TextWrapping.Wrap;
        status = new PleyPicker<PleyTaskStatus>("Statut", Statuses.Select(s => (s, PleyTaskWords.Status(s))).ToList(), PleyTaskStatus.Todo);
        priority = new PleyPicker<PleyTaskPriority>("Priorité", Priorities.Select(p => (p, PleyTaskWords.Priority(p))).ToList(), PleyTaskPriority.Normal);
        dueDay = Field("jj/mm/aaaa, demain, lundi…", "Échéance", maxLength: 40);
        dueTime = Field("14:30", "Heure", maxLength: 10);
        dueTime.Width = 92;
        project = Field("Aucun projet", "Projet", maxLength: 120);
        tags = Field("perso, travail", "Étiquettes", maxLength: 300);
        recurrence = Field("chaque lundi, tous les 2 jours…", "Récurrence", maxLength: 120);
        recurrenceHint = Caption("");
        recurrence.TextChanged += (_, _) => PaintRecurrenceHint();
        reminder = new PleyPicker<TaskManagerText.ReminderChoice>("Rappel", TaskManagerText.ReminderChoices, TaskManagerText.ReminderChoice.None);
        reminderHint = Caption("Les rappels s’affichent tant que Windows et PleyCompanion sont ouverts. Un rappel manqué s’affiche au démarrage suivant.", "Pley.Text.Tertiary");
        description = Field("Notes, liens, détails… (Markdown)", "Description", maxLength: 20_000);
        description.AcceptsReturn = true;
        description.TextWrapping = TextWrapping.Wrap;
        description.MinHeight = 96;
        description.VerticalContentAlignment = VerticalAlignment.Top;
        editors.AddRange([title, status, dueDay, dueTime, priority, project, tags, recurrence, reminder, description]);
        foreach (var box in new[] { title, dueDay, dueTime, project, tags, recurrence, description }) box.TextChanged += (_, _) => MarkDirty();
        status.Chosen += _ => MarkDirty();
        priority.Chosen += _ => MarkDirty();
        reminder.Chosen += _ => { customReminder = null; MarkDirty(); };

        var quickDays = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var (label, offset) in new (string, int?)[] { ("Aujourd’hui", 0), ("Demain", 1), ("Dans une semaine", 7), ("Aucune", null) })
        {
            var chip = new Button { Content = label };
            chip.SetResourceReference(StyleProperty, "Pley.Chip");
            chip.Click += (_, _) =>
            {
                var today = DateOnly.FromDateTime(clock());
                dueDay.Text = TaskManagerText.DateField(offset is { } days ? today.AddDays(days) : null);
                if (offset is null) dueTime.Text = "";
            };
            editors.Add(chip);
            quickDays.Children.Add(chip);
        }

        var when = new Grid();
        when.ColumnDefinitions.Add(new ColumnDefinition());
        when.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        when.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        when.Children.Add(dueDay);
        Grid.SetColumn(dueTime, 2);
        when.Children.Add(dueTime);

        var pickers = new Grid();
        pickers.ColumnDefinitions.Add(new ColumnDefinition());
        pickers.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        pickers.ColumnDefinitions.Add(new ColumnDefinition());
        pickers.Children.Add(Labelled("Statut", status));
        var priorityField = Labelled("Priorité", priority);
        Grid.SetColumn(priorityField, 2);
        pickers.Children.Add(priorityField);

        subtasks = new StackPanel();
        newSubtask = Field("Ajouter une sous-tâche (Entrée)", "Nouvelle sous-tâche", maxLength: 300);
        newSubtask.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || string.IsNullOrWhiteSpace(newSubtask.Text) || Current is null) return;
            var text = newSubtask.Text.Trim();
            newSubtask.Text = "";
            SubtaskAdded?.Invoke(Current, text);
            e.Handled = true;
        };
        editors.Add(newSubtask);

        messages = new StackPanel();
        AutomationProperties.SetLiveSetting(messages, AutomationLiveSetting.Polite);
        source = Caption("", "Pley.Text.Tertiary");
        source.TextTrimming = TextTrimming.CharacterEllipsis;
        source.TextWrapping = TextWrapping.NoWrap;

        save = Button("Pley.Button.Primary", "", "Enregistrer", "Enregistrer dans le fichier Markdown (Ctrl + S)");
        save.Click += (_, _) => SaveRequested?.Invoke();
        var open = Button("Pley.Button.Secondary", "", "Ouvrir dans Obsidian", "Ouvrir la note de cette tâche dans Obsidian");
        open.Margin = new Thickness(8, 0, 0, 0);
        open.Click += (_, _) => { if (Current is { } task) OpenRequested?.Invoke(task); };
        delete = Button("Pley.Button.Ghost", "", "Supprimer");
        delete.Click += (_, _) => AskDelete();
        var actions = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
        actions.Children.Add(save);
        actions.Children.Add(open);
        var deleteRow = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(delete, Dock.Left);
        deleteRow.Children.Add(delete);

        deleteTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        deleteTimer.Tick += (_, _) => { deleteTimer.Stop(); confirmingDelete = false; PaintDelete(); };
        Unloaded += (_, _) => deleteTimer.Stop();

        var form = new StackPanel();
        form.Children.Add(top);
        form.Children.Add(messages);
        form.Children.Add(title);
        form.Children.Add(Spaced(pickers, 12));
        form.Children.Add(Spaced(Labelled("Échéance et heure", when), 12));
        form.Children.Add(quickDays);
        form.Children.Add(Spaced(Labelled("Projet", project), 8));
        form.Children.Add(Spaced(Labelled("Étiquettes", tags), 12));
        form.Children.Add(Spaced(Labelled("Récurrence", recurrence), 12));
        recurrenceHint.Margin = new Thickness(0, 4, 0, 0);
        form.Children.Add(recurrenceHint);
        form.Children.Add(Spaced(Labelled("Rappel", reminder), 12));
        reminderHint.Margin = new Thickness(0, 4, 0, 0);
        form.Children.Add(reminderHint);
        form.Children.Add(Spaced(Labelled("Description", description), 12));
        form.Children.Add(Spaced(Section("Sous-tâches"), 18));
        subtasks.Margin = new Thickness(0, 6, 0, 0);
        form.Children.Add(subtasks);
        form.Children.Add(Spaced(newSubtask, 6));
        form.Children.Add(actions);
        form.Children.Add(deleteRow);
        form.Children.Add(Spaced(source, 14));

        var scroller = new ScrollViewer
        {
            Content = form,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(20, 16, 20, 20),
            Focusable = false,
        };
        Child = scroller;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { SaveRequested?.Invoke(); e.Handled = true; }
        };
    }

    /// <summary>The task shown, as it was read (null when none).</summary>
    public PleyTask? Current { get; private set; }

    /// <summary>The title field (the CI probe types in it).</summary>
    internal TextBox TitleBox => title;

    /// <summary>The fields differ from the task shown.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>Counts the edits typed or chosen in the fields, so a save can tell whether the person kept typing while
    /// it was writing.</summary>
    public int Revision { get; private set; }

    public event Action? SaveRequested;
    public event Action? CloseRequested;
    public event Action<PleyTask>? DeleteRequested;
    public event Action<PleyTask>? OpenRequested;
    public event Action<PleyTask, string>? SubtaskAdded;
    public event Action<PleyTask>? SubtaskToggled;
    public event Action<PleyTask>? SubtaskOpened;

    /// <summary>Shows a task (its fields as read), its sub-tasks, and whether it can be written.</summary>
    public void Show(PleyTask task, PleyTaskSnapshot snapshot)
    {
        loading = true;
        Current = task;
        title.Text = task.Title;
        status.Select(task.Status);
        dueDay.Text = TaskManagerText.DateField(task.Due);
        dueTime.Text = task.DueTime is { } time ? TaskManagerText.Time(time) : "";
        priority.Select(task.Priority);
        project.Text = task.Project ?? "";
        tags.Text = TaskManagerText.TagsField(task.Tags);
        recurrence.Text = task.Recurrence?.Text ?? "";
        var choice = TaskManagerText.ChoiceOf(task.Reminder, task.Due, task.DueTime);
        customReminder = choice == TaskManagerText.ReminderChoice.Custom ? task.Reminder : null;
        var choices = TaskManagerText.ReminderChoices.ToList();
        if (customReminder is { } custom) choices.Add((TaskManagerText.ReminderChoice.Custom, TaskManagerText.CustomReminder(custom, clock())));
        reminder.SetChoices(choices, choice);
        description.Text = task.Description;
        source.Text = task.Source.Kind == PleyTaskKind.Note
            ? $"Note : {task.Source.RelativePath}"
            : $"Case à cocher : {task.Source.RelativePath}{(task.Source.Line is { } line ? $", ligne {line}" : "")}";
        source.ToolTip = source.Text;
        PaintRecurrenceHint();
        ShowSubtasks(snapshot);
        messages.Children.Clear();
        foreach (var editor in editors) editor.IsEnabled = task.IsWritable;
        save.IsEnabled = task.IsWritable;
        delete.IsEnabled = task.IsWritable;
        if (!task.IsWritable)
            AddMessage(PleyMessageKind.Warning, "Cette tâche est en lecture seule", task.ReadOnlyReason ?? "PleyCompanion ne peut pas la réécrire sans risque. Modifiez-la dans Obsidian.");
        confirmingDelete = false;
        PaintDelete();
        IsDirty = false;
        loading = false;
    }

    /// <summary>The sub-tasks only (the task itself kept as edited).</summary>
    public void ShowSubtasks(PleyTaskSnapshot snapshot)
    {
        subtasks.Children.Clear();
        if (Current is null) return;
        var children = snapshot.Children(Current.Id);
        if (children.Count == 0)
        {
            subtasks.Children.Add(Caption("Aucune sous-tâche.", "Pley.Text.Tertiary"));
            return;
        }
        foreach (var child in children)
        {
            var check = IconButton(child.IsFinished ? "" : "", child.IsFinished ? $"Rouvrir « {child.Title} »" : $"Terminer « {child.Title} »");
            check.IsEnabled = child.IsWritable;
            check.Click += (_, _) => SubtaskToggled?.Invoke(child);
            var name = new Button { Content = new TextBlock { Text = child.Title, TextTrimming = TextTrimming.CharacterEllipsis, TextDecorations = child.IsFinished ? TextDecorations.Strikethrough : null } };
            name.SetResourceReference(StyleProperty, "Pley.Button.Ghost");
            name.HorizontalContentAlignment = HorizontalAlignment.Left;
            name.ToolTip = "Ouvrir cette sous-tâche";
            AutomationProperties.SetName(name, $"Ouvrir la sous-tâche « {child.Title} »");
            name.Click += (_, _) => SubtaskOpened?.Invoke(child);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            DockPanel.SetDock(check, Dock.Left);
            row.Children.Add(check);
            row.Children.Add(name);
            subtasks.Children.Add(row);
        }
    }

    /// <summary>The task the fields describe, built on the version shown; null with a message when a field can't be read.</summary>
    public PleyTask? BuildChange() => Current is { } shown ? BuildOn(shown) : null;

    /// <summary>The fields applied on another version of the task (after a conflict: « Réappliquer mes changements »).</summary>
    public PleyTask? BuildOn(PleyTask basis)
    {
        var today = DateOnly.FromDateTime(clock());
        if (string.IsNullOrWhiteSpace(title.Text)) return Invalid(title, "Une tâche a besoin d’un titre.");
        if (!TaskManagerText.TryParseDate(dueDay.Text, today, out var due)) return Invalid(dueDay, "Échéance illisible : écrivez par exemple 05/12/2026, demain ou lundi.");
        if (!TaskManagerText.TryParseTime(dueTime.Text, out var time)) return Invalid(dueTime, "Heure illisible : écrivez par exemple 14:30 ou 9h.");
        if (time is not null && due is null) return Invalid(dueDay, "Une heure a besoin d’une échéance.");
        var rule = string.IsNullOrWhiteSpace(recurrence.Text) ? null
            : string.Equals(recurrence.Text.Trim(), basis.Recurrence?.Text, StringComparison.Ordinal) ? basis.Recurrence
            : PleyTaskRecurrence.Parse(recurrence.Text);
        var reminderAt = reminder.Selected == TaskManagerText.ReminderChoice.Custom ? customReminder
            : TaskManagerText.Reminder(reminder.Selected, due, time);
        if (reminder.Selected is not TaskManagerText.ReminderChoice.None and not TaskManagerText.ReminderChoice.Custom && reminderAt is null)
            return Invalid(dueDay, "Un rappel a besoin d’une échéance.");
        var newStatus = status.Selected;
        return basis with
        {
            Title = title.Text.Trim(),
            Status = newStatus,
            Completed = newStatus is PleyTaskStatus.Done or PleyTaskStatus.Cancelled ? basis.Completed ?? today : null,
            Due = due,
            DueTime = time,
            Priority = priority.Selected,
            Project = string.IsNullOrWhiteSpace(project.Text) ? null : project.Text.Trim(),
            Tags = TaskManagerText.ParseTags(tags.Text),
            Recurrence = rule,
            Reminder = reminderAt,
            Description = description.Text,
        };
    }

    /// <summary>After a conflict: the current task's fields are not loaded (the person's edits stay), the warning names
    /// the fields changed on both sides, and « Réappliquer mes changements » saves the edits over the new version.</summary>
    public void ShowConflict(PleyTask current, IReadOnlyList<string> fields, Action<PleyTask> reapply)
    {
        messages.Children.Clear();
        var again = Button("Pley.Button.Secondary", "", "Réappliquer mes changements");
        again.Click += (_, _) => reapply(current);
        var what = fields.Count > 0 ? $" (modifié des deux côtés : {string.Join(", ", fields).ToLowerInvariant()})" : "";
        AddMessage(PleyMessageKind.Warning, "Cette tâche a aussi changé dans Obsidian",
            $"Elle a été modifiée dans Obsidian pendant que vous l’éditiez{what}. Rien n’a été écrit. Réappliquez vos changements, ou fermez les détails pour garder la version d’Obsidian.", again);
    }

    /// <summary>A message above the fields (an error of the last save, the task changed in Obsidian…).</summary>
    public void AddMessage(PleyMessageKind kind, string heading, string? detail, UIElement? action = null)
    {
        var message = PleyTheme.Message(kind, heading, detail, action);
        message.Margin = new Thickness(0, 0, 0, 12);
        messages.Children.Add(message);
    }

    public void ClearMessages() => messages.Children.Clear();

    public void FocusTitle()
    {
        title.Focus();
        title.CaretIndex = title.Text.Length;
    }

    private PleyTask? Invalid(Control field, string problem)
    {
        messages.Children.Clear();
        AddMessage(PleyMessageKind.Error, "Cette tâche n’a pas été enregistrée", problem);
        field.Focus();
        return null;
    }

    private void MarkDirty()
    {
        if (loading) return;
        IsDirty = true;
        Revision++;
    }

    /// <summary>After a save that ended while the person kept editing: the version written becomes the one the fields
    /// are compared with, and the fields stay as they are now (still to be saved).</summary>
    public void KeepEditsOn(PleyTask saved, PleyTaskSnapshot snapshot)
    {
        Current = saved;
        ShowSubtasks(snapshot);
        IsDirty = true;
    }

    private void PaintRecurrenceHint()
    {
        var rule = PleyTaskRecurrence.Parse(recurrence.Text);
        recurrenceHint.Text = rule is null ? "Aucune répétition."
            : rule.IsUnderstood ? $"{rule.ToFrench()}. Terminer la tâche crée la suivante."
            : "Règle non comprise : elle est gardée telle quelle, sans créer d’occurrence suivante.";
        recurrenceHint.SetResourceReference(TextBlock.ForegroundProperty, rule is { IsUnderstood: false } ? "Pley.Warning" : "Pley.Text.Tertiary");
    }

    private void AskDelete()
    {
        if (Current is not { } task) return;
        if (!confirmingDelete)
        {
            confirmingDelete = true;
            PaintDelete();
            deleteTimer.Stop();
            deleteTimer.Start();
            return;
        }
        deleteTimer.Stop();
        confirmingDelete = false;
        PaintDelete();
        DeleteRequested?.Invoke(task);
    }

    private void PaintDelete()
    {
        var text = confirmingDelete ? "Confirmer la suppression" : "Supprimer";
        delete.Content = IconLabel("", text, "Pley.Danger");
        delete.SetResourceReference(StyleProperty, confirmingDelete ? "Pley.Button.Danger" : "Pley.Button.Ghost");
        delete.ToolTip = confirmingDelete
            ? "Cliquez encore pour supprimer. Une note va dans la corbeille du coffre (.trash), une case à cocher est retirée de sa note. « Annuler » la remet."
            : "Supprimer cette tâche";
        AutomationProperties.SetName(delete, text);
    }

    private static FrameworkElement Labelled(string label, FrameworkElement field)
    {
        var panel = new StackPanel();
        var caption = Text(label, "Pley.Label");
        caption.Margin = new Thickness(0, 0, 0, 5);
        panel.Children.Add(caption);
        panel.Children.Add(field);
        AutomationProperties.SetLabeledBy(field, caption);
        return panel;
    }

    private static FrameworkElement Spaced(FrameworkElement element, double top)
    {
        element.Margin = new Thickness(element.Margin.Left, top, element.Margin.Right, element.Margin.Bottom);
        return element;
    }
}
