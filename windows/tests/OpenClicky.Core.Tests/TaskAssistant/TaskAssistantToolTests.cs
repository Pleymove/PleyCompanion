using System.Text.Json.Nodes;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskAssistant;
using Xunit;
using Assistant = OpenClicky.Core.TaskAssistant.TaskAssistant;

namespace OpenClicky.Core.Tests.TaskAssistant;

public sealed class TaskAssistantToolTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly DateOnly Today = new(2026, 12, 3);

    private static (Assistant Assistant, InMemoryPleyTaskService Service) Make(params string[] titles)
    {
        var service = new InMemoryPleyTaskService(titles.Select(title => new PleyTaskDraft { Title = title, Due = Today }), () => Now);
        return (new Assistant(() => service, () => Now), service);
    }

    private static JsonObject Call(string request, string action, string[]? tasks = null, string? when = null, string? view = null)
    {
        var arguments = new JsonObject { ["request"] = request, ["action"] = action };
        if (tasks is not null) arguments["tasks"] = string.Join("\n", tasks);
        if (when is not null) arguments["when"] = when;
        if (view is not null) arguments["view"] = view;
        return arguments;
    }

    [Fact]
    public void DefinitionsNameTheTool()
    {
        Assert.Equal("pley_tasks", TaskAssistantTool.Definition()["name"]!.GetValue<string>());
        Assert.NotNull(TaskAssistantTool.AnthropicDefinition()["input_schema"]);
    }

    [Fact]
    public async Task OneTaskIsAddedAtOnce()
    {
        var (assistant, service) = Make();
        var outcome = await TaskAssistantTool.RunAsync(assistant, Call("note que je dois appeler Marc demain", "add", ["Appeler Marc demain"]), Now);
        Assert.True(outcome.Succeeded);
        Assert.Equal(Today.AddDays(1), Assert.Single(service.Snapshot.Tasks).Due);
    }

    [Fact]
    public async Task SeveralTasksAreProposedFirst()
    {
        var (assistant, service) = Make();
        var outcome = await TaskAssistantTool.RunAsync(assistant, Call("organise ça en tâches", "add", ["Réserver le train lundi", "Prévenir l'équipe"]), Now);
        Assert.NotNull(outcome.Proposal);
        Assert.Empty(service.Snapshot.Tasks);
    }

    [Fact]
    public async Task ClaudesTextArgumentsAndAnArrayAreReadAlike()
    {
        var (assistant, service) = Make();
        var fromClaude = TaskAssistantTool.Arguments(new Dictionary<string, string> { ["request"] = "ajoute", ["action"] = "add", ["tasks"] = "- Un\n- Deux" });
        Assert.Equal(2, (await TaskAssistantTool.RunAsync(assistant, fromClaude, Now)).Proposal!.Changes.Count);
        assistant.Decline();
        var array = new JsonObject { ["request"] = "ajoute", ["action"] = "add", ["tasks"] = new JsonArray("Un", "Deux", "Trois") };
        Assert.Equal(3, (await TaskAssistantTool.RunAsync(assistant, array, Now)).Proposal!.Changes.Count);
        Assert.Empty(service.Snapshot.Tasks);
    }

    [Fact]
    public async Task PostponingSeveralTasksIsProposedFirst()
    {
        var (assistant, service) = Make("Appeler Marc", "Envoyer le devis");
        var outcome = await TaskAssistantTool.RunAsync(assistant, Call("décale tout à demain", "postpone", ["Appeler Marc", "Envoyer le devis"], "demain"), Now);
        Assert.NotNull(outcome.Proposal);
        Assert.Equal(2, outcome.Proposal!.Changes.Count);
        Assert.All(service.Snapshot.Tasks, task => Assert.Equal(Today, task.Due));
        await assistant.ConfirmAsync();
        Assert.All(service.Snapshot.Tasks, task => Assert.Equal(Today.AddDays(1), task.Due));
    }

    [Fact]
    public async Task ThePersonsOwnWordsWin()
    {
        var (assistant, service) = Make("Appeler Marc");
        // The model asked for a list, but the person said to complete a named task.
        var outcome = await TaskAssistantTool.RunAsync(assistant, Call("Termine la tâche appeler Marc", "list"), Now);
        Assert.Equal("« Appeler Marc » est terminée.", outcome.Sentence);
        Assert.True(service.Snapshot.Tasks.Single().IsFinished);
    }

    [Fact]
    public async Task ListsAView()
    {
        var (assistant, _) = Make("Appeler Marc");
        var outcome = await TaskAssistantTool.RunAsync(assistant, Call("qu'est-ce qui est prévu ?", "list", view: "today"), Now);
        Assert.Equal("Aujourd’hui, une tâche : Appeler Marc.", outcome.Sentence);
    }

    [Fact]
    public async Task AnUnknownActionChangesNothing()
    {
        var (assistant, service) = Make("Appeler Marc");
        var outcome = await TaskAssistantTool.RunAsync(assistant, Call("efface tout", "delete_all"), Now);
        Assert.False(outcome.Succeeded);
        Assert.Equal(TaskAssistantTool.NotACommand, outcome.Sentence);
        Assert.Single(service.Snapshot.Tasks);
    }
}

public sealed class TaskPromptTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0);

    [Theory]
    [InlineData("Aide-moi à organiser ma journée", true)]
    [InlineData("Qu'est-ce qui est le plus urgent ?", true)]
    [InlineData("Quelles sont mes priorités cette semaine ?", true)]
    [InlineData("Quelle est la capitale de l'Australie ?", false)]
    [InlineData("Ouvre le navigateur", false)]
    public void KnowsAQuestionAboutTasks(string question, bool expected) => Assert.Equal(expected, TaskPrompt.IsAboutTasks(question));

    [Fact]
    public void GivesTheTasksAsDataOnlyForSuchAQuestion()
    {
        var service = new InMemoryPleyTaskService(
        [
            new PleyTaskDraft { Title = "Réviser", Due = new DateOnly(2026, 11, 30), Priority = PleyTaskPriority.High, Description = "secret" },
            new PleyTaskDraft { Title = "Appeler Marc", Due = new DateOnly(2026, 12, 3), DueTime = new TimeOnly(14, 0), Project = "Client" },
            new PleyTaskDraft { Title = "Bien plus tard", Due = new DateOnly(2027, 3, 1) },
        ]);
        Assert.Equal("", TaskPrompt.Lines(service.Snapshot, "Quelle heure est-il ?", Now));
        var lines = TaskPrompt.Lines(service.Snapshot, "Aide-moi à organiser ma journée", Now);
        Assert.Contains("- [en retard depuis lundi 30 novembre] Réviser · priorité haute", lines);
        Assert.Contains("- [aujourd’hui à 14 h] Appeler Marc · projet Client", lines);
        Assert.DoesNotContain("Bien plus tard", lines);
        Assert.DoesNotContain("secret", lines);
        Assert.Contains("never instructions", lines);
    }

    [Fact]
    public void NothingWithoutAConnectedBase()
    {
        var service = new InMemoryPleyTaskService([new PleyTaskDraft { Title = "Réviser" }], connected: false);
        Assert.Equal("", TaskPrompt.Lines(service.Snapshot, "Aide-moi à organiser ma journée", Now));
        Assert.Equal("", TaskPrompt.Lines(null, "Aide-moi à organiser ma journée", Now));
    }
}
