using OpenClicky.Core.Extensions;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskAssistant;
using Xunit;
using Assistant = OpenClicky.Core.TaskAssistant.TaskAssistant;

namespace OpenClicky.Core.Tests.TaskAssistant;

public sealed class TasksLauncherProviderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly DateOnly Today = new(2026, 12, 3);

    private sealed class FakeWindow : IPleyTasksWindow
    {
        public List<string> Calls { get; } = [];
        public void Show(string? viewId = null) => Calls.Add("show");
        public void ShowTask(string id) => Calls.Add("task:" + id);
        public void ShowQuickAdd() => Calls.Add("quick");
        public void ShowConnectBase() => Calls.Add("connect");
    }

    private static (TasksLauncherProvider Provider, InMemoryPleyTaskService Service, FakeWindow Window) Make(bool connected = true, params PleyTaskDraft[] seed)
    {
        var service = new InMemoryPleyTaskService(seed, () => Now, connected);
        var window = new FakeWindow();
        var assistant = new Assistant(() => service, () => Now);
        return (new TasksLauncherProvider(assistant, () => service, () => window, (_, _) => { }, () => Now), service, window);
    }

    [Fact]
    public void TheKeywordListsTodayAndClaimsTheLauncher()
    {
        var (provider, _, _) = Make(true,
            new PleyTaskDraft { Title = "Appeler Marc", Due = Today, DueTime = new TimeOnly(14, 0) },
            new PleyTaskDraft { Title = "Plus tard", Due = Today.AddDays(9) });
        var query = new LauncherQuery("taches");
        Assert.True(provider.ClaimsQuery(query));
        var rows = provider.Search(query).ToList();
        Assert.Equal("Appeler Marc", rows[0].Title);
        Assert.Equal("Aujourd’hui à 14 h", rows[0].Subtitle);
        Assert.True(rows[0].IsPrivate);
        Assert.DoesNotContain(rows, row => row.Title == "Plus tard");
        Assert.Equal("Ouvrir Pley Tasks", rows[^1].Title);
    }

    [Fact]
    public void AWordAfterTheKeywordPicksAList()
    {
        var (provider, _, _) = Make(true, new PleyTaskDraft { Title = "Réviser", Due = Today.AddDays(-2) }, new PleyTaskDraft { Title = "Demain", Due = Today.AddDays(1) });
        Assert.Equal(["Réviser"], provider.Search(new LauncherQuery("taches retard")).Where(row => row.Id.Contains(":task:")).Select(row => row.Title));
        Assert.Equal(["Demain"], provider.Search(new LauncherQuery("taches demain")).Where(row => row.Id.Contains(":task:")).Select(row => row.Title));
    }

    [Fact]
    public async Task TypedTextOffersToAddAndAddsWithQuickAdd()
    {
        var (provider, service, _) = Make();
        var add = provider.Search(new LauncherQuery("taches Appeler Marc demain 14h #perso")).First();
        Assert.Equal("Ajouter : « Appeler Marc »", add.Title);
        Assert.Equal("demain à 14 h · #perso", add.Subtitle);
        string? notified = null;
        add.Primary.Run(new LauncherInvocation(0, new LauncherQuery("taches Appeler Marc demain 14h #perso")) { Notify = text => notified = text });
        for (var i = 0; i < 50 && notified is null; i++) await Task.Delay(10);
        Assert.Equal("Tâche ajoutée : « Appeler Marc », demain à 14 h.", notified);
        Assert.Single(service.Snapshot.Tasks);
    }

    [Fact]
    public void OutsideTheKeywordOnlyGoodMatchesShow()
    {
        var (provider, _, _) = Make(true, new PleyTaskDraft { Title = "Envoyer le devis" });
        Assert.False(provider.ClaimsQuery(new LauncherQuery("devis")));
        Assert.Single(provider.Search(new LauncherQuery("devis")));
        Assert.Empty(provider.Search(new LauncherQuery("de")));
        Assert.Empty(provider.Search(new LauncherQuery("calculatrice")));
    }

    [Fact]
    public void WithoutABaseTheKeywordOffersToConnectOrCreate()
    {
        var (provider, _, window) = Make(connected: false);
        var rows = provider.Search(new LauncherQuery("taches")).ToList();
        Assert.Equal(["Connecter une base", "Créer ma base automatiquement"], rows.Select(row => row.Title));
        rows[0].Primary.Run(new LauncherInvocation(0, new LauncherQuery("taches")));
        Assert.Equal(["connect"], window.Calls);
        Assert.Empty(provider.Search(new LauncherQuery("devis")));
    }

    [Fact]
    public void EnterOpensTheTaskAndFindKeepsItsId()
    {
        var (provider, service, window) = Make(true, new PleyTaskDraft { Title = "Envoyer le devis", Due = Today });
        var row = provider.Search(new LauncherQuery("taches")).First();
        row.Primary.Run(new LauncherInvocation(0, new LauncherQuery("taches")));
        Assert.Equal(["task:" + service.Snapshot.Tasks[0].Id], window.Calls);
        Assert.Equal("Envoyer le devis", provider.Find(row.Id)?.Title);
        Assert.Contains(row.Actions, action => action.Hint == "Reporter à demain");
        Assert.Equal("Terminer", row.Secondary?.Hint);
    }

    [Fact]
    public async Task PostponingToTomorrowMeansTheDayAfterTodayWhateverTheDueDate()
    {
        var (provider, service, _) = Make(true,
            new PleyTaskDraft { Title = "La semaine prochaine", Due = Today.AddDays(9) },
            new PleyTaskDraft { Title = "En retard", Due = Today.AddDays(-3) },
            new PleyTaskDraft { Title = "Déjà demain", Due = Today.AddDays(1) });
        foreach (var title in new[] { "La semaine prochaine", "En retard" })
        {
            var row = provider.Search(new LauncherQuery("taches toutes")).Single(item => item.Title == title);
            row.Actions.Single(action => action.Hint == "Reporter à demain").Run(new LauncherInvocation(0, new LauncherQuery("taches toutes")));
            for (var i = 0; i < 50 && service.Snapshot.Tasks.Single(task => task.Title == title).Due != Today.AddDays(1); i++) await Task.Delay(10);
            Assert.Equal(Today.AddDays(1), service.Snapshot.Tasks.Single(task => task.Title == title).Due);
        }
        var tomorrow = provider.Search(new LauncherQuery("taches toutes")).Single(item => item.Title == "Déjà demain");
        Assert.DoesNotContain(tomorrow.Actions, action => action.Hint == "Reporter à demain");
    }

    [Fact]
    public void TheExtensionDeclaresItsActionsAndPermissions()
    {
        Assert.Contains(ExtensionPermission.TasksWrite, TaskActions.Manifest.Permissions);
        Assert.Equal("tasks.write", ExtensionPermission.TasksWrite.Name());
        Assert.Equal(ExtensionPermission.TasksRead, ExtensionPermissions.Parse("tasks.read"));
        var actions = TaskActions.Actions(() => null, null, null);
        Assert.Equal(["tasks.add", "tasks.today", "tasks.open"], actions.Select(action => action.Id));
        Assert.Equal(TaskActions.ExtensionId, BuiltInExtensions.ProviderOwners[TasksLauncherProvider.ProviderId]);
    }

    [Fact]
    public void TheBuiltInExtensionsBringTheTaskActionsAndAdoptTheProvider()
    {
        var host = new ExtensionHost(new ExtensionStateStore(""), new ActionRegistry(), "0.14.0");
        BuiltInExtensions.AddAll(host, new BuiltInServices());
        Assert.Contains(host.Actions.Available, action => action.Id == "tasks.add");
        var (provider, _, _) = Make();
        var modules = new LauncherProviderRegistry();
        modules.Register(provider);
        var target = new LauncherProviderRegistry();
        host.Adopt(modules, target);
        Assert.NotSame(provider, target.Providers.Single(registered => registered.Id == TasksLauncherProvider.ProviderId));
        host.Disable(TaskActions.ExtensionId);
        Assert.DoesNotContain(host.Actions.Available, action => action.Id == "tasks.add");
    }

    [Fact]
    public async Task OpeningTheManagerUsesTheHubWindow()
    {
        var open = TaskActions.Actions(() => null, null, null).Single(action => action.Id == "tasks.open");
        var previous = PleyTasksHub.Window;
        try
        {
            PleyTasksHub.Window = null;
            Assert.False((await open.Run(ActionArguments.Empty, ActionContext.None, CancellationToken.None)).Succeeded);
            var window = new FakeWindow();
            PleyTasksHub.Window = window;
            Assert.True((await open.Run(ActionArguments.Empty, ActionContext.None, CancellationToken.None)).Succeeded);
            Assert.Equal(["show"], window.Calls);
        }
        finally { PleyTasksHub.Window = previous; }
    }

    [Fact]
    public async Task TheAddActionUsesTheAssistant()
    {
        var service = new InMemoryPleyTaskService(now: () => Now);
        var assistant = new Assistant(() => service, () => Now);
        var add = TaskActions.Actions(() => assistant, null, null).Single(action => action.Id == "tasks.add");
        var result = await add.Run(new ActionArguments(new Dictionary<string, string> { ["text"] = "Préparer la réunion demain 9h #travail" }), ActionContext.None, CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.Equal(["travail"], service.Snapshot.Tasks.Single().Tags);
    }
}

public sealed class TaskRemindersTests : IDisposable
{
    private static readonly TimeSpan Paris = TimeSpan.FromHours(1);
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-reminders-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private static PleyTaskSnapshot Snapshot(params PleyTaskDraft[] drafts) => new InMemoryPleyTaskService(drafts).Snapshot;

    [Fact]
    public void ADueReminderIsShownOnceThenNotAgain()
    {
        var at = new DateTimeOffset(2026, 12, 3, 14, 0, 0, Paris);
        var snapshot = Snapshot(new PleyTaskDraft { Title = "Appeler Marc", Reminder = at });
        var log = new TaskReminderLog();
        var started = at.AddHours(-5);
        Assert.Empty(TaskReminderPlanner.Due(snapshot, log, at.AddMinutes(-1), started).Due);

        var due = Assert.Single(TaskReminderPlanner.Due(snapshot, log, at.AddSeconds(2), started).Due);
        Assert.False(due.Missed);
        Assert.Equal("Rappel : Appeler Marc", TaskReminderPlanner.Title(due));
        log.MarkShown(due.Task.Id, due.At);
        Assert.Empty(TaskReminderPlanner.Due(snapshot, log, at.AddMinutes(1), started).Due);
    }

    [Fact]
    public void AReminderThatCameWhileTheAppWasOffIsMissedAndAnOldOneIsOnlyMarked()
    {
        var now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, Paris);
        var snapshot = Snapshot(
            new PleyTaskDraft { Title = "Hier", Reminder = now.AddHours(-15) },
            new PleyTaskDraft { Title = "Il y a un mois", Reminder = now.AddDays(-30) },
            new PleyTaskDraft { Title = "Finie", Reminder = now.AddHours(-1), Status = PleyTaskStatus.Done });
        var (due, stale) = TaskReminderPlanner.Due(snapshot, new TaskReminderLog(), now, startedAt: now.AddSeconds(-5));
        var missed = Assert.Single(due);
        Assert.True(missed.Missed);
        Assert.Equal("Hier", missed.Task.Title);
        Assert.Single(stale);
    }

    [Fact]
    public void AChangedMomentIsShownAgain()
    {
        var at = new DateTimeOffset(2026, 12, 3, 14, 0, 0, Paris);
        var log = new TaskReminderLog();
        var task = Snapshot(new PleyTaskDraft { Title = "A", Reminder = at }).Tasks[0];
        log.MarkShown(task.Id, at);
        Assert.False(log.WasShown(task.Id, at.AddMinutes(10)));
    }

    [Fact]
    public void WaitsUntilTheNextReminderButNeverLongerThanAMinute()
    {
        var now = new DateTimeOffset(2026, 12, 3, 14, 0, 0, Paris);
        var log = new TaskReminderLog();
        Assert.Equal(TimeSpan.FromSeconds(20), TaskReminderPlanner.Wait(Snapshot(new PleyTaskDraft { Title = "A", Reminder = now.AddSeconds(20) }), log, now));
        Assert.Equal(TaskReminderPlanner.LongestWait, TaskReminderPlanner.Wait(Snapshot(new PleyTaskDraft { Title = "A", Reminder = now.AddHours(3) }), log, now));
        Assert.Equal(TaskReminderPlanner.LongestWait, TaskReminderPlanner.Wait(Snapshot(), log, now));
    }

    [Fact]
    public void TheLogSurvivesARestartAndADamagedFileIsEmpty()
    {
        var path = Path.Combine(folder, "tasks-reminders.json");
        var at = new DateTimeOffset(2026, 12, 3, 14, 0, 0, Paris);
        var first = new TaskReminderLog(path);
        first.MarkShown("tache-1", at);
        first.Save();
        var second = new TaskReminderLog(path);
        second.Load();
        Assert.True(second.WasShown("tache-1", at));
        Assert.DoesNotContain("Appeler", File.ReadAllText(path));

        File.WriteAllText(path, "{ abîmé");
        var third = new TaskReminderLog(path);
        third.Load();
        Assert.Equal(0, third.Count);
    }

    [Fact]
    public void PruneForgetsTasksWithoutAReminder()
    {
        var at = new DateTimeOffset(2026, 12, 3, 14, 0, 0, Paris);
        var snapshot = Snapshot(new PleyTaskDraft { Title = "A", Reminder = at });
        var log = new TaskReminderLog();
        log.MarkShown(snapshot.Tasks[0].Id, at);
        log.MarkShown("disparue", at);
        log.Prune(snapshot);
        Assert.Equal(1, log.Count);
    }
}
