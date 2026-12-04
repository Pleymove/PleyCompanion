using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskAssistant;
using Xunit;
using Assistant = OpenClicky.Core.TaskAssistant.TaskAssistant;

namespace OpenClicky.Core.Tests.TaskAssistant;

public sealed class TaskAssistantTests
{
    // Thursday 3 December 2026, 10:00.
    private DateTimeOffset now = new(2026, 12, 3, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly DateOnly Today = new(2026, 12, 3);

    private (Assistant Assistant, InMemoryPleyTaskService Service) Make(params PleyTaskDraft[] seed)
    {
        var service = new InMemoryPleyTaskService(seed, () => now);
        return (new Assistant(() => service, () => now), service);
    }

    private static PleyTaskDraft Draft(string title, DateOnly? due = null, TimeOnly? time = null, PleyTaskPriority priority = PleyTaskPriority.Normal) =>
        new() { Title = title, Due = due, DueTime = time, Priority = priority };

    private static TaskVoiceCommand Command(string text) => TaskVoiceCommands.Parse(text, new DateTime(2026, 12, 3, 10, 0, 0))!;

    [Fact]
    public async Task AddsATaskWithItsDate()
    {
        var (assistant, service) = Make();
        var outcome = await assistant.ExecuteAsync(Command("Ajoute une tâche : appeler Marc demain à 14h #perso"));
        Assert.True(outcome.Succeeded);
        Assert.Equal("Tâche ajoutée : « Appeler Marc », demain à 14 h.", outcome.Sentence);
        var task = Assert.Single(service.Snapshot.Tasks);
        Assert.Equal(Today.AddDays(1), task.Due);
        Assert.Equal(["perso"], task.Tags);
        Assert.Null(task.Reminder);
    }

    [Fact]
    public async Task RemindMeToAddsATaskWithAReminderAtItsMoment()
    {
        var (assistant, service) = Make();
        var outcome = await assistant.ExecuteAsync(Command("Rappelle-moi d'appeler Marc demain à 14h"));
        Assert.Contains("Je vous le rappellerai demain à 14 h", outcome.Sentence);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 14, 0, 0, TimeSpan.FromHours(1)), Assert.Single(service.Snapshot.Tasks).Reminder);
    }

    [Fact]
    public async Task RemindMeWithoutAMomentRemindsInAnHour()
    {
        var (assistant, service) = Make();
        var outcome = await assistant.ExecuteAsync(Command("Fais-moi penser à acheter des fleurs"));
        Assert.Equal(now.AddHours(1), Assert.Single(service.Snapshot.Tasks).Reminder);
        Assert.Contains("aujourd’hui à 11 h", outcome.Sentence);
    }

    [Fact]
    public async Task ListsTodayWithTheLateOnesFirst()
    {
        var (assistant, _) = Make(
            Draft("Réviser", Today.AddDays(-3)),
            Draft("Appeler Marc", Today, new TimeOnly(14, 0)),
            Draft("Plus tard", Today.AddDays(5)));
        var outcome = await assistant.ExecuteAsync(Command("Qu'ai-je à faire aujourd'hui ?"));
        Assert.Equal("Aujourd’hui, 2 tâches : Réviser, en retard depuis lundi 30 novembre et Appeler Marc à 14 h.", outcome.Sentence);
    }

    [Fact]
    public async Task AnEmptyDaySaysSo()
    {
        var (assistant, _) = Make(Draft("Plus tard", Today.AddDays(5)));
        Assert.Equal("Rien à faire aujourd’hui : aucune tâche prévue ni en retard.", (await assistant.ExecuteAsync(Command("Qu'est-ce que j'ai à faire"))).Sentence);
    }

    [Fact]
    public async Task ThisTaskIsTheOneJustAdded()
    {
        var (assistant, service) = Make();
        await assistant.ExecuteAsync(Command("Ajoute une tâche envoyer le devis"));
        var outcome = await assistant.ExecuteAsync(Command("Termine cette tâche"));
        Assert.Equal("« Envoyer le devis » est terminée.", outcome.Sentence);
        Assert.Equal(PleyTaskStatus.Done, Assert.Single(service.Snapshot.Tasks).Status);
    }

    [Fact]
    public async Task ThisTaskWithoutContextAsksWhichOne()
    {
        var (assistant, service) = Make(Draft("Envoyer le devis"));
        var outcome = await assistant.ExecuteAsync(Command("Termine cette tâche"));
        Assert.False(outcome.Succeeded);
        Assert.StartsWith("De quelle tâche parlez-vous", outcome.Sentence);
        Assert.Equal(PleyTaskStatus.Todo, Assert.Single(service.Snapshot.Tasks).Status);
    }

    [Fact]
    public async Task ThisTaskForgetsAfterTenMinutes()
    {
        var (assistant, _) = Make();
        await assistant.ExecuteAsync(Command("Ajoute une tâche envoyer le devis"));
        now = now.AddMinutes(11);
        Assert.False((await assistant.ExecuteAsync(Command("Termine cette tâche"))).Succeeded);
    }

    [Fact]
    public async Task FindsANamedTaskAndAsksWhenSeveralMatch()
    {
        var (assistant, service) = Make(Draft("Appeler Marc"), Draft("Appeler le garage"), Draft("Envoyer le devis"));
        var ambiguous = await assistant.ExecuteAsync(Command("Termine la tâche appeler"));
        Assert.False(ambiguous.Succeeded);
        Assert.StartsWith("Plusieurs tâches correspondent", ambiguous.Sentence);

        var done = await assistant.ExecuteAsync(Command("Coche la tâche appeler Marc"));
        Assert.True(done.Succeeded);
        Assert.Equal(PleyTaskStatus.Done, service.Snapshot.Tasks.Single(task => task.Title == "Appeler Marc").Status);
    }

    [Fact]
    public async Task UnknownTaskIsSaid()
    {
        var (assistant, _) = Make(Draft("Appeler Marc"));
        Assert.Equal("Je ne trouve pas de tâche « payer la cantine ».", (await assistant.ExecuteAsync(Command("Termine la tâche payer la cantine"))).Sentence);
    }

    [Fact]
    public async Task PostponesToTomorrowAndMovesItsReminder()
    {
        var reminder = new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.FromHours(1));
        var (assistant, service) = Make(Draft("Appeler Marc", Today, new TimeOnly(14, 0)) with { Reminder = reminder });
        assistant.Focus(service.Snapshot.Tasks[0].Id);
        var outcome = await assistant.ExecuteAsync(Command("Reporte cette tâche à demain"));
        Assert.Equal("« Appeler Marc » est reportée à demain à 14 h.", outcome.Sentence);
        var task = Assert.Single(service.Snapshot.Tasks);
        Assert.Equal(Today.AddDays(1), task.Due);
        Assert.Equal(reminder.AddDays(1), task.Reminder);
    }

    [Fact]
    public async Task PostponesALateTaskFromToday()
    {
        var (assistant, service) = Make(Draft("Réviser", Today.AddDays(-4)));
        await assistant.ExecuteAsync(Command("Repousse la tâche réviser de deux jours"));
        Assert.Equal(Today.AddDays(2), Assert.Single(service.Snapshot.Tasks).Due);
    }

    [Fact]
    public async Task SetsAReminderInTheFutureOnly()
    {
        var (assistant, service) = Make(Draft("Envoyer le devis", Today.AddDays(1)));
        var past = await assistant.ExecuteAsync(Command("Mets un rappel sur la tâche devis à 8h aujourd'hui"));
        Assert.False(past.Succeeded);
        Assert.Null(service.Snapshot.Tasks[0].Reminder);

        var later = await assistant.ExecuteAsync(Command("Rappelle-moi la tâche devis dans 20 minutes"));
        Assert.Equal("Je vous rappellerai « Envoyer le devis » dans 20 minutes.", later.Sentence);
        Assert.Equal(now.AddMinutes(20), service.Snapshot.Tasks[0].Reminder);
    }

    [Fact]
    public async Task AnswerToTasksWaitsForYes()
    {
        var (assistant, service) = Make();
        const string answer = "Voici un plan :\n\n1. **Réserver** le train demain\n2. Prévenir l'équipe\n- [x] Déjà fait\n\nBon courage !";
        var proposal = await assistant.ExecuteAsync(Command("Transforme ta réponse en tâches"), answer);
        Assert.NotNull(proposal.Proposal);
        Assert.Equal(2, proposal.Proposal!.Changes.Count);
        Assert.Empty(service.Snapshot.Tasks);
        Assert.Contains("Je les ajoute ?", proposal.Sentence);

        Assert.True(assistant.Claims(Command("Oui")));
        var done = await assistant.ExecuteAsync(Command("Oui"));
        Assert.Equal("2 tâches ajoutées.", done.Sentence);
        Assert.Equal(["Réserver le train", "Prévenir l'équipe"], service.Snapshot.Tasks.Select(task => task.Title));
        Assert.Equal(Today.AddDays(1), service.Snapshot.Tasks[0].Due);

        // « Annule ça » takes the whole proposal back.
        var undone = await assistant.ExecuteAsync(Command("Annule ça"));
        Assert.Equal("2 modifications annulées.", undone.Sentence);
        Assert.Empty(service.Snapshot.Tasks);
    }

    [Fact]
    public async Task NoAndAnExpiredProposalWriteNothing()
    {
        var (assistant, service) = Make();
        await assistant.ExecuteAsync(Command("Transforme ta réponse en tâches"), "- Un\n- Deux");
        Assert.Equal("D’accord, je ne change rien.", (await assistant.ExecuteAsync(Command("Non"))).Sentence);
        Assert.False(assistant.Claims(Command("Oui")));

        await assistant.ExecuteAsync(Command("Transforme ta réponse en tâches"), "- Un\n- Deux");
        now = now.AddMinutes(3);
        Assert.False(assistant.Claims(Command("Oui")));
        Assert.Empty(service.Snapshot.Tasks);
    }

    [Fact]
    public async Task AnAnswerWithoutAListProposesNothing()
    {
        var (assistant, _) = Make();
        var outcome = await assistant.ExecuteAsync(Command("Transforme ta réponse en tâches"), "Il fait beau aujourd'hui.");
        Assert.False(outcome.Succeeded);
        Assert.Null(assistant.Pending);
    }

    [Fact]
    public async Task SeveralChangesFromTheModelAreProposedOneIsMade()
    {
        var (assistant, service) = Make(Draft("A", Today), Draft("B", Today));
        var tasks = service.Snapshot.Tasks;
        var many = await assistant.RequestAsync(
        [
            new TaskChange.Reschedule(tasks[0].Id, "A", Today.AddDays(1), null),
            new TaskChange.Reschedule(tasks[1].Id, "B", Today.AddDays(1), null),
        ]);
        Assert.NotNull(many.Proposal);
        Assert.All(service.Snapshot.Tasks, task => Assert.Equal(Today, task.Due));
        assistant.Decline();

        var one = await assistant.RequestAsync([new TaskChange.Reschedule(tasks[0].Id, "A", Today.AddDays(2), null)]);
        Assert.Null(one.Proposal);
        Assert.Equal(Today.AddDays(2), service.Snapshot.Find(tasks[0].Id)!.Due);
    }

    [Fact]
    public async Task UndoTakesBackTheLastChangeForFiveMinutes()
    {
        var (assistant, service) = Make();
        await assistant.ExecuteAsync(Command("Ajoute une tâche réviser"));
        Assert.True(assistant.CanUndo);
        now = now.AddMinutes(6);
        Assert.False(assistant.CanUndo);
        Assert.False(assistant.Claims(Command("Annule ça")));
        Assert.Single(service.Snapshot.Tasks);
    }

    [Fact]
    public async Task ARepeatingTaskSaysItsNextTime()
    {
        var (assistant, service) = Make(Draft("Sortir les poubelles", Today) with { Recurrence = PleyTaskRecurrence.Weekly() });
        var outcome = await assistant.ExecuteAsync(Command("Termine la tâche sortir les poubelles"));
        Assert.Equal("« Sortir les poubelles » est terminée. Prochaine fois : le 10 décembre.", outcome.Sentence);
        Assert.Equal(2, service.Snapshot.Tasks.Count);
    }

    [Fact]
    public async Task WithoutABaseNothingIsWrittenAndTheConnectScreenOpens()
    {
        var service = new InMemoryPleyTaskService(connected: false, now: () => now);
        var assistant = new Assistant(() => service, () => now);
        var outcome = await assistant.ExecuteAsync(Command("Ajoute une tâche appeler Marc"));
        Assert.False(outcome.Succeeded);
        Assert.Equal(TaskWindowRequest.ConnectBase, outcome.Open);
        Assert.Empty(service.Snapshot.Tasks);
    }

    [Fact]
    public async Task WithoutTheEngineItSaysSo()
    {
        var assistant = new Assistant(() => null, () => now);
        Assert.False((await assistant.ExecuteAsync(Command("Qu'ai-je à faire aujourd'hui"))).Succeeded);
    }

    [Fact]
    public void YesAndUndoAreOnlyClaimedWhenTheyAnswerSomething()
    {
        var (assistant, _) = Make();
        Assert.False(assistant.Claims(Command("Oui")));
        Assert.False(assistant.Claims(Command("Non")));
        Assert.False(assistant.Claims(Command("Annule ça")));
        Assert.True(assistant.Claims(Command("Ajoute une tâche réviser")));
    }
}
