using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskManager;

namespace OpenClicky.Core.Tests.TaskManager;

public sealed class TaskManagerTextTests
{
    // Friday 4 December 2026, 10:00.
    private static readonly DateTime Now = new(2026, 12, 4, 10, 0, 0);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private static PleyTask Task(DateOnly? due = null, TimeOnly? time = null, PleyTaskStatus status = PleyTaskStatus.Todo) => new()
    {
        Id = "t1",
        Title = "Appeler Marc",
        Due = due,
        DueTime = time,
        Status = status,
        Source = new PleyTaskSource(PleyTaskKind.Note, "Pley Tasks/Tâches/Appeler Marc.md"),
        Version = "v1",
    };

    [Fact]
    public void Due_reads_like_a_person_would_say_it()
    {
        Assert.Null(TaskManagerText.Due(Task(), Now));
        Assert.Equal("Aujourd’hui", TaskManagerText.Due(Task(Today), Now));
        Assert.Equal("Aujourd’hui 14:00", TaskManagerText.Due(Task(Today, new TimeOnly(14, 0)), Now));
        Assert.Equal("Demain", TaskManagerText.Due(Task(Today.AddDays(1)), Now));
        Assert.Equal("Lundi", TaskManagerText.Due(Task(new DateOnly(2026, 12, 7)), Now));
        Assert.Equal("En retard · Hier", TaskManagerText.Due(Task(Today.AddDays(-1)), Now));
        Assert.Equal("En retard · 1 déc.", TaskManagerText.Due(Task(new DateOnly(2026, 12, 1)), Now));
        Assert.Equal("15 janv. 2027", TaskManagerText.Due(Task(new DateOnly(2027, 1, 15)), Now));
    }

    [Fact]
    public void A_finished_task_is_never_called_late()
    {
        Assert.Equal("Hier", TaskManagerText.Due(Task(Today.AddDays(-1), status: PleyTaskStatus.Done), Now));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("aujourd’hui", "2026-12-04")]
    [InlineData("Demain", "2026-12-05")]
    [InlineData("après-demain", "2026-12-06")]
    [InlineData("lundi", "2026-12-07")]
    [InlineData("jeudi", "2026-12-10")]
    [InlineData("vendredi", "2026-12-11")]
    [InlineData("05/12/2026", "2026-12-05")]
    [InlineData("5/12", "2026-12-05")]
    [InlineData("5-1", "2027-01-05")]
    [InlineData("10/11", "2026-11-10")]
    [InlineData("20/10", "2027-10-20")]
    [InlineData("20/11", "2026-11-20")]
    [InlineData("5.12.27", "2027-12-05")]
    [InlineData("2026-12-24", "2026-12-24")]
    [InlineData("29/02/2028", "2028-02-29")]
    public void Dates_typed_in_the_panel_are_read(string text, string? expected)
    {
        Assert.True(TaskManagerText.TryParseDate(text, Today, out var day));
        Assert.Equal(expected is null ? null : DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), day);
    }

    [Theory]
    [InlineData("31/02/2026")]
    [InlineData("13/13")]
    [InlineData("bientôt")]
    [InlineData("5/12/2026/1")]
    [InlineData("29/02/2027")]
    public void Unreadable_dates_are_refused(string text)
    {
        Assert.False(TaskManagerText.TryParseDate(text, Today, out var day));
        Assert.Null(day);
    }

    [Theory]
    [InlineData("", null, null)]
    [InlineData("14:30", 14, 30)]
    [InlineData("14h30", 14, 30)]
    [InlineData("14h", 14, 0)]
    [InlineData("9 h 05", 9, 5)]
    [InlineData("9", 9, 0)]
    [InlineData("0:00", 0, 0)]
    [InlineData("23.59", 23, 59)]
    public void Times_are_read(string text, int? hours, int? minutes)
    {
        Assert.True(TaskManagerText.TryParseTime(text, out var time));
        Assert.Equal(hours is null ? null : new TimeOnly(hours.Value, minutes!.Value), time);
    }

    [Theory]
    [InlineData("24:00")]
    [InlineData("12:60")]
    [InlineData("1430")]
    [InlineData("14:5")]
    [InlineData("midi")]
    [InlineData("1:2:3")]
    public void Unreadable_times_are_refused(string text) => Assert.False(TaskManagerText.TryParseTime(text, out _));

    [Fact]
    public void Tags_lose_their_hash_and_duplicates()
    {
        Assert.Equal(["perso", "travail", "maison/courses"], TaskManagerText.ParseTags("perso, #travail  maison/courses;#Perso"));
        Assert.Empty(TaskManagerText.ParseTags("  ,# ,"));
        Assert.Equal("perso, travail", TaskManagerText.TagsField(["perso", "travail"]));
    }

    [Fact]
    public void Reminder_presets_follow_the_due_moment()
    {
        var zone = TimeZoneInfo.Utc;
        var due = new DateOnly(2026, 12, 5);
        Assert.Null(TaskManagerText.Reminder(TaskManagerText.ReminderChoice.AtDue, null, null, zone));
        Assert.Null(TaskManagerText.Reminder(TaskManagerText.ReminderChoice.None, due, null, zone));
        Assert.Equal(new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.Zero), TaskManagerText.Reminder(TaskManagerText.ReminderChoice.AtDue, due, new TimeOnly(14, 0), zone));
        Assert.Equal(new DateTimeOffset(2026, 12, 5, 13, 45, 0, TimeSpan.Zero), TaskManagerText.Reminder(TaskManagerText.ReminderChoice.FifteenMinutesBefore, due, new TimeOnly(14, 0), zone));
        Assert.Equal(new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.Zero), TaskManagerText.Reminder(TaskManagerText.ReminderChoice.OneHourBefore, due, null, zone));
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero), TaskManagerText.Reminder(TaskManagerText.ReminderChoice.DayBeforeEvening, due, new TimeOnly(14, 0), zone));
    }

    [Fact]
    public void A_reminder_is_recognised_as_a_preset_or_kept_as_custom()
    {
        var zone = TimeZoneInfo.Utc;
        var due = new DateOnly(2026, 12, 5);
        var time = new TimeOnly(14, 0);
        Assert.Equal(TaskManagerText.ReminderChoice.None, TaskManagerText.ChoiceOf(null, due, time, zone));
        Assert.Equal(TaskManagerText.ReminderChoice.FifteenMinutesBefore,
            TaskManagerText.ChoiceOf(new DateTimeOffset(2026, 12, 5, 13, 45, 0, TimeSpan.Zero), due, time, zone));
        Assert.Equal(TaskManagerText.ReminderChoice.Custom,
            TaskManagerText.ChoiceOf(new DateTimeOffset(2026, 12, 5, 7, 12, 0, TimeSpan.Zero), due, time, zone));
        Assert.Equal(TaskManagerText.ReminderChoice.Custom,
            TaskManagerText.ChoiceOf(new DateTimeOffset(2026, 12, 5, 7, 12, 0, TimeSpan.Zero), null, null, zone));
    }

    [Fact]
    public void Counts_are_french()
    {
        Assert.Equal("Aucune tâche", TaskManagerText.Count(0));
        Assert.Equal("1 tâche", TaskManagerText.Count(1));
        Assert.Equal("12 tâches", TaskManagerText.Count(12));
    }
}

public sealed class TaskManagerModelTests
{
    private static PleyTask Task(string id, PleyTaskStatus status = PleyTaskStatus.Todo, string? parent = null) => new()
    {
        Id = id,
        Title = id,
        Status = status,
        ParentId = parent,
        Source = new PleyTaskSource(PleyTaskKind.Checkbox, "Notes/Maison.md", 3),
        Version = "v",
    };

    [Fact]
    public void Undo_history_is_newest_first_and_bounded()
    {
        var history = new TaskUndoHistory();
        Assert.Null(history.Pop());
        Assert.Null(history.NextLabel);
        history.Push(null, "ignorée");
        Assert.Equal(0, history.Count);
        for (var i = 0; i < TaskUndoHistory.Capacity + 5; i++) history.Push(new PleyTaskUndo($"u{i}"), $"Changement {i}");
        Assert.Equal(TaskUndoHistory.Capacity, history.Count);
        Assert.Equal($"Changement {TaskUndoHistory.Capacity + 4}", history.NextLabel);
        var popped = history.Pop();
        Assert.Equal($"u{TaskUndoHistory.Capacity + 4}", popped!.Value.Undo.Description);
        Assert.Equal($"Changement {TaskUndoHistory.Capacity + 3}", history.NextLabel);
        history.Clear();
        Assert.Equal(0, history.Count);
    }

    [Fact]
    public void Kanban_moves_use_the_right_call()
    {
        var todo = Task("a");
        var doing = Task("b", PleyTaskStatus.InProgress);
        var done = Task("c", PleyTaskStatus.Done);
        var cancelled = Task("d", PleyTaskStatus.Cancelled);
        Assert.Equal(TaskBoardColumn.Finished, TaskBoard.ColumnOf(cancelled));
        Assert.Equal(TaskMove.None, TaskBoard.Move(todo, TaskBoardColumn.Todo));
        Assert.Equal(TaskMove.SetStatus, TaskBoard.Move(todo, TaskBoardColumn.InProgress));
        Assert.Equal(TaskMove.Complete, TaskBoard.Move(doing, TaskBoardColumn.Finished));
        Assert.Equal(TaskMove.SetStatus, TaskBoard.Move(doing, TaskBoardColumn.Todo));
        Assert.Equal(TaskMove.Reopen, TaskBoard.Move(done, TaskBoardColumn.Todo));
        Assert.Equal(TaskMove.SetStatus, TaskBoard.Move(done, TaskBoardColumn.InProgress));
        Assert.Equal(TaskMove.None, TaskBoard.Move(cancelled, TaskBoardColumn.Finished));
        Assert.Equal(TaskMove.Complete, TaskBoard.Toggle(doing));
        Assert.Equal(TaskMove.Reopen, TaskBoard.Toggle(cancelled));
        Assert.Equal(PleyTaskStatus.InProgress, TaskBoard.StatusOf(TaskBoardColumn.InProgress));
    }

    [Fact]
    public void Progress_counts_finished_subtasks()
    {
        var parent = Task("p");
        var snapshot = new PleyTaskSnapshot(new PleyTaskConnection(PleyTaskConnectionState.Connected),
            [parent, Task("x", PleyTaskStatus.Done, "p"), Task("y", parent: "p"), Task("z", PleyTaskStatus.Cancelled, "p"), Task("solo")],
            PleyTaskViews.BuiltIn, DateTimeOffset.Now);
        Assert.Equal("2/3", TaskProgress.Of(snapshot, parent));
        Assert.Null(TaskProgress.Of(snapshot, snapshot.Find("solo")!));
    }

    [Fact]
    public void Rebase_carries_only_the_fields_the_person_changed()
    {
        var original = Task("t") with { Title = "Payer la facture", Description = "Ancienne note", Tags = ["maison"], Priority = PleyTaskPriority.Medium };
        // The person renamed the task and raised its priority; the description and tags in the form are the old ones.
        var edited = original with { Title = "Payer la facture de décembre", Priority = PleyTaskPriority.High };
        // Meanwhile Obsidian changed the title, the description and the tags.
        var basis = original with { Title = "Payer l’électricité", Description = "Nouvelle note", Tags = ["maison", "urgent"], Version = "v2" };

        var result = TaskEdits.Rebase(original, edited, basis);

        Assert.Equal("Payer la facture de décembre", result.Title);
        Assert.Equal(PleyTaskPriority.High, result.Priority);
        Assert.Equal("Nouvelle note", result.Description);
        Assert.Equal(["maison", "urgent"], result.Tags);
        Assert.Equal("v2", result.Version);
    }

    [Fact]
    public void Rebase_moves_the_completion_date_with_the_status_and_keeps_the_vault_otherwise()
    {
        var original = Task("t");
        var basis = original with { Due = new DateOnly(2026, 12, 10), Version = "v2" };
        var done = TaskEdits.Rebase(original, original with { Status = PleyTaskStatus.Done, Completed = new DateOnly(2026, 12, 4) }, basis);
        Assert.Equal(PleyTaskStatus.Done, done.Status);
        Assert.Equal(new DateOnly(2026, 12, 4), done.Completed);
        Assert.Equal(new DateOnly(2026, 12, 10), done.Due);

        Assert.Equal(basis, TaskEdits.Rebase(original, original with { Tags = [] }, basis));
    }
}
