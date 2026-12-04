using OpenClicky.Core.TaskAssistant;
using Xunit;

namespace OpenClicky.Core.Tests.TaskAssistant;

public sealed class TaskVoiceCommandsTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0);

    private static TaskVoiceCommand? Parse(string text) => TaskVoiceCommands.Parse(text, Now);

    [Theory]
    [InlineData("Ajoute une tâche : appeler Marc demain à 14h", "Appeler Marc demain à 14h")]
    [InlineData("Ajoute une tâche appeler Marc", "Appeler Marc")]
    [InlineData("Crée une nouvelle tâche, envoyer le devis.", "Envoyer le devis")]
    [InlineData("Peux-tu ajouter une tâche pour réserver le train ?", "Réserver le train")]
    [InlineData("Ajoute une tâche d'appeler le garage", "Appeler le garage")]
    [InlineData("Nouvelle tâche : payer le loyer le 5 #maison", "Payer le loyer le 5 #maison")]
    [InlineData("Ajoute acheter du pain à ma liste de tâches", "Acheter du pain")]
    [InlineData("Mets relire le contrat dans mes tâches s'il te plaît", "Relire le contrat")]
    public void AddsATask(string text, string expected)
    {
        var add = Assert.IsType<TaskVoiceCommand.Add>(Parse(text));
        Assert.Equal(expected, add.Text);
        Assert.False(add.WithReminder);
    }

    [Theory]
    [InlineData("Rappelle-moi d'appeler Marc demain à 14h", "Appeler Marc demain à 14h")]
    [InlineData("Rappelle moi de sortir les poubelles ce soir", "Sortir les poubelles ce soir")]
    [InlineData("Fais-moi penser à acheter des fleurs", "Acheter des fleurs")]
    public void AddsATaskWithAReminder(string text, string expected)
    {
        var add = Assert.IsType<TaskVoiceCommand.Add>(Parse(text));
        Assert.Equal(expected, add.Text);
        Assert.True(add.WithReminder);
    }

    [Theory]
    [InlineData("Qu'ai-je à faire aujourd'hui ?", TaskListRequest.Today)]
    [InlineData("Qu’est-ce que j’ai à faire ?", TaskListRequest.Today)]
    [InlineData("Qu'est-ce que j'ai de prévu demain", TaskListRequest.Tomorrow)]
    [InlineData("Quelles sont mes tâches du jour ?", TaskListRequest.Today)]
    [InlineData("Mes tâches de demain", TaskListRequest.Tomorrow)]
    [InlineData("Lis-moi mes tâches en retard", TaskListRequest.Overdue)]
    [InlineData("Quelles tâches sont en retard ?", TaskListRequest.Overdue)]
    [InlineData("Qu'est-ce que j'ai à faire cette semaine", TaskListRequest.ThisWeek)]
    [InlineData("Mes tâches à venir", TaskListRequest.Upcoming)]
    [InlineData("Quelles sont mes tâches terminées", TaskListRequest.Done)]
    public void ListsTasks(string text, TaskListRequest expected) =>
        Assert.Equal(expected, Assert.IsType<TaskVoiceCommand.List>(Parse(text)).Request);

    [Theory]
    [InlineData("Termine cette tâche", null)]
    [InlineData("Coche la tâche appeler Marc", "appeler Marc")]
    [InlineData("Marque cette tâche comme faite", null)]
    [InlineData("J'ai terminé la tâche devis", "devis")]
    [InlineData("Valide ma dernière tâche", null)]
    public void CompletesATask(string text, string? title) =>
        Assert.Equal(title, Assert.IsType<TaskVoiceCommand.Complete>(Parse(text)).Title);

    [Fact]
    public void PostponesToAMoment()
    {
        var postpone = Assert.IsType<TaskVoiceCommand.Postpone>(Parse("Reporte cette tâche à demain"));
        Assert.Null(postpone.Title);
        Assert.Equal(new DateOnly(2026, 12, 4), postpone.To!.Date);
        Assert.Equal(0, postpone.ByDays);
    }

    [Fact]
    public void PostponesANamedTaskToAWeekday()
    {
        var postpone = Assert.IsType<TaskVoiceCommand.Postpone>(Parse("Décale la tâche appeler Marc à lundi 9h"));
        Assert.Equal("appeler Marc", postpone.Title);
        Assert.Equal(new DateOnly(2026, 12, 7), postpone.To!.Date);
        Assert.Equal(new TimeOnly(9, 0), postpone.To.Time);
    }

    [Theory]
    [InlineData("Repousse cette tâche de deux jours", null, 2)]
    [InlineData("Reporte la tâche appel de Marc d'une semaine", "appel de Marc", 7)]
    [InlineData("Reporte cette tâche", null, 1)]
    public void PostponesByDays(string text, string? title, int days)
    {
        var postpone = Assert.IsType<TaskVoiceCommand.Postpone>(Parse(text));
        Assert.Equal(title, postpone.Title);
        Assert.Null(postpone.To);
        Assert.Equal(days, postpone.ByDays);
    }

    [Fact]
    public void RemindsOfATask()
    {
        var remind = Assert.IsType<TaskVoiceCommand.Remind>(Parse("Rappelle-moi cette tâche dans une heure"));
        Assert.Null(remind.Title);
        Assert.Equal(new TimeOnly(11, 0), remind.At!.Time);

        var named = Assert.IsType<TaskVoiceCommand.Remind>(Parse("Mets un rappel sur la tâche devis à 16h"));
        Assert.Equal("devis", named.Title);
        Assert.Equal(new TimeOnly(16, 0), named.At!.Time);

        var bare = Assert.IsType<TaskVoiceCommand.Remind>(Parse("Rappelle-moi cette tâche"));
        Assert.Null(bare.At);
    }

    [Theory]
    [InlineData("Transforme ta réponse en tâches")]
    [InlineData("Mets cette liste dans mes tâches")]
    [InlineData("Fais-en des tâches")]
    [InlineData("Ajoute tout ça à mes tâches")]
    public void TurnsTheAnswerIntoTasks(string text) => Assert.IsType<TaskVoiceCommand.AnswerToTasks>(Parse(text));

    [Theory]
    [InlineData("Ouvre mes tâches")]
    [InlineData("Affiche le gestionnaire de tâches")]
    [InlineData("Ouvre Pley Tasks")]
    public void OpensTheManager(string text) => Assert.IsType<TaskVoiceCommand.OpenManager>(Parse(text));

    [Theory]
    [InlineData("Oui", typeof(TaskVoiceCommand.Confirm))]
    [InlineData("Oui, vas-y.", typeof(TaskVoiceCommand.Confirm))]
    [InlineData("D'accord", typeof(TaskVoiceCommand.Confirm))]
    [InlineData("Non merci", typeof(TaskVoiceCommand.Decline))]
    [InlineData("Laisse tomber", typeof(TaskVoiceCommand.Decline))]
    [InlineData("Annule ça", typeof(TaskVoiceCommand.Undo))]
    [InlineData("Annule la dernière modification", typeof(TaskVoiceCommand.Undo))]
    public void AnswersAProposal(string text, Type expected) => Assert.IsType(expected, Parse(text));

    [Theory]
    [InlineData("Comment terminer une tâche planifiée dans Windows ?")]
    [InlineData("C'est quoi une tâche de fond ?")]
    [InlineData("Aide-moi à organiser ma journée")]
    [InlineData("Rappelle-toi que je préfère le thé")]
    [InlineData("Crée une note : acheter du pain")]
    [InlineData("Quelle heure est-il ?")]
    [InlineData("Ouvre mes notes")]
    [InlineData("")]
    public void LeavesQuestionsAlone(string text) => Assert.Null(Parse(text));
}
