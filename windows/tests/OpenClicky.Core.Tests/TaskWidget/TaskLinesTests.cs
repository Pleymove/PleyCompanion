using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.Plugins.Tasks;
using OpenClicky.Core.TaskWidget;

namespace OpenClicky.Core.Tests.TaskWidget;

/// <summary>What the notch's Tasks module and the widget show for a Pley Tasks view (lot 3).</summary>
public sealed class TaskLinesTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 10, 0, 0);
    private static DateOnly Today => DateOnly.FromDateTime(Now);

    private static InMemoryPleyTaskService Service(params PleyTaskDraft[] drafts) =>
        new(drafts, () => new DateTimeOffset(Now));

    [Fact]
    public void DueDaysReadAsPlainFrench()
    {
        PleyTask Due(int days, TimeOnly? time = null) => new()
        {
            Id = "t", Title = "x", Due = Today.AddDays(days), DueTime = time,
            Source = new PleyTaskSource(PleyTaskKind.Note, "a.md"), Version = "v",
        };
        Assert.Equal("Aujourd’hui", TaskLines.DueLabel(Due(0), Now));
        Assert.Equal("Aujourd’hui, 14 h 30", TaskLines.DueLabel(Due(0, new TimeOnly(14, 30)), Now));
        Assert.Equal("Demain, 9 h", TaskLines.DueLabel(Due(1, new TimeOnly(9, 0)), Now));
        Assert.Equal("Hier", TaskLines.DueLabel(Due(-1), Now));
        Assert.Equal("Il y a 3 jours", TaskLines.DueLabel(Due(-3), Now));
        // 4 December 2026 is a Friday: three days later is a Monday.
        Assert.Equal("Lundi", TaskLines.DueLabel(Due(3), Now));
        Assert.Equal("4 janv. 2027", TaskLines.DueLabel(Due(31), Now));
        Assert.Null(TaskLines.DueLabel(Due(0) with { Due = null }, Now));
        Assert.Equal("9 h 05", TaskLines.TimeLabel(new TimeOnly(9, 5)));
    }

    [Fact]
    public void TheBoardShowsTheFirstLinesTheRemainingCountAndHowManyMoreThereAre()
    {
        var service = Service(
            new PleyTaskDraft { Title = "En retard", Due = Today.AddDays(-2), Priority = PleyTaskPriority.High },
            new PleyTaskDraft { Title = "Ce matin", Due = Today, DueTime = new TimeOnly(9, 0) },
            new PleyTaskDraft { Title = "Ce soir", Due = Today, DueTime = new TimeOnly(18, 0), Project = "Maison", Tags = ["perso"] },
            new PleyTaskDraft { Title = "Demain", Due = Today.AddDays(1) },
            new PleyTaskDraft { Title = "Fini", Due = Today, Status = PleyTaskStatus.Done });
        var board = TaskLines.Board(service.Snapshot, PleyTaskViews.Today, 2, Now);
        Assert.Equal("Aujourd’hui", board.ViewName);
        Assert.Equal(3, board.Remaining);
        Assert.Equal("3", board.CountLabel);
        Assert.Equal(["En retard", "Ce matin"], board.Lines.Select(line => line.Title));
        Assert.Equal(1, board.Hidden);
        Assert.True(board.Lines[0].IsOverdue);
        Assert.Equal("!!", board.Lines[0].PriorityMark);
        Assert.Null(board.Notice);
        Assert.True(board.IsConnected);
        Assert.Contains("en retard", board.Lines[0].SpokenName);
    }

    [Fact]
    public void SubtasksAreCountedOnTheirParentAndNotListed()
    {
        var service = Service(new PleyTaskDraft { Title = "Parent", Due = Today });
        var parent = service.Snapshot.Tasks.Single();
        service.CreateAsync(new PleyTaskDraft { Title = "Enfant 1", ParentId = parent.Id, Due = Today }).GetAwaiter().GetResult();
        service.CreateAsync(new PleyTaskDraft { Title = "Enfant 2", ParentId = parent.Id, Status = PleyTaskStatus.Done }).GetAwaiter().GetResult();
        var board = TaskLines.Board(service.Snapshot, PleyTaskViews.Today, 5, Now);
        var line = Assert.Single(board.Lines);
        Assert.Equal(2, line.SubtaskCount);
        Assert.Equal(1, line.SubtasksDone);
    }

    [Fact]
    public void WithoutABaseTheBoardOffersToConnectOrCreateOne()
    {
        var service = new InMemoryPleyTaskService(connected: false);
        var board = TaskLines.Board(service.Snapshot, PleyTaskViews.Today, 5, Now);
        Assert.Empty(board.Lines);
        Assert.NotNull(board.Notice);
        Assert.True(board.Notice!.OffersConnect);
        Assert.True(board.Notice.OffersCreate);
        Assert.Equal("", board.CountLabel);
        Assert.False(board.IsConnected);
        Assert.Equal("", TasksIslandSettings.HandleLabel(true, true, board));
    }

    [Fact]
    public void AnEmptyViewSaysSoAndAnUnknownViewFallsBackToToday()
    {
        var service = Service(new PleyTaskDraft { Title = "Plus tard", Due = Today.AddDays(10) });
        var today = TaskLines.Board(service.Snapshot, PleyTaskViews.Today, 5, Now);
        Assert.Equal("Rien pour aujourd’hui", today.Notice!.Title);
        Assert.False(today.Notice.OffersConnect);
        var unknown = TaskLines.Board(service.Snapshot, "base:disparue.base#Vue", 5, Now);
        Assert.Equal(PleyTaskViews.Today, unknown.ViewId);
    }

    [Fact]
    public void ABaseViewThatCannotBeInterpretedSaysWhyInsteadOfListingNothing()
    {
        var view = new PleyTaskView("base:x.base#Formules", "Formules", PleyTaskViewKind.Base, IsInterpretable: false,
            Problem: "Cette vue utilise une formule que PleyCompanion ne sait pas évaluer.");
        var snapshot = Service().Snapshot with { Views = [.. PleyTaskViews.BuiltIn, view] };
        var board = TaskLines.Board(snapshot, view.Id, 5, Now);
        Assert.True(board.Notice!.IsProblem);
        Assert.Contains("formule", board.Notice.Detail);
    }

    [Fact]
    public void TheCounterIsCappedAndTheIslandSettingsHaveDefaults()
    {
        Assert.Equal("99+", TaskLines.CountLabel(140));
        Assert.Equal("", TaskLines.CountLabel(0));
        var settings = new TasksIslandSettings(Preferences.InMemory());
        Assert.Equal(PleyTaskViews.Today, settings.ViewId);
        Assert.Equal(5, settings.MaxVisible);
        Assert.True(settings.ShowsCount);
        Assert.Equal(TaskWidgetFields.Due | TaskWidgetFields.Priority, settings.Fields);
        settings.MaxVisible = 400;
        Assert.Equal(30, settings.MaxVisible);
    }
}
