using System.Text.Json.Nodes;
using OpenClicky.Core.PleyMemory;
using Xunit;

namespace OpenClicky.Core.Tests.PleyMemory;

public sealed class MemoryVoiceToolTests
{
    private static JsonObject Call(string request, string action, string? text = null)
    {
        var arguments = new JsonObject { ["request"] = request, ["action"] = action };
        if (text is not null) arguments["text"] = text;
        return arguments;
    }

    [Fact]
    public void TheDefinitionIsAFunctionThatNeverErasesEverything()
    {
        var definition = MemoryVoiceTool.Definition();
        Assert.Equal("function", (string?)definition["type"]);
        Assert.Equal(MemoryVoiceTool.Name, (string?)definition["name"]);
        var actions = definition["parameters"]!["properties"]!["action"]!["enum"]!.AsArray().Select(node => (string?)node).ToList();
        Assert.Equal(["remember", "forget", "forget_last", "show"], actions);
    }

    [Fact]
    public void ThePersonsOwnWordsComeFirst()
    {
        // Parsed the same way as on the other voice lanes, whatever the model put in text.
        var command = MemoryVoiceTool.Command(Call("Retiens que je préfère le thé", "remember", "L'utilisateur aime le thé"));
        Assert.Equal(new MemoryVoiceCommand.Remember("Je préfère le thé."), command);
        Assert.IsType<MemoryVoiceCommand.ForgetEverything>(MemoryVoiceTool.Command(Call("Oublie tout ce que tu sais sur moi", "forget", "tout")));
    }

    [Fact]
    public void TheModelsActionCountsWhenTheWordsAreNotACommand()
    {
        Assert.Equal(new MemoryVoiceCommand.Remember("Je travaille sur Atlas."),
            MemoryVoiceTool.Command(Call("Note bien que je travaille sur Atlas", "remember", "je travaille sur Atlas")));
        Assert.Equal(new MemoryVoiceCommand.Forget("Lyon"), MemoryVoiceTool.Command(Call("Tu peux enlever Lyon", "forget", "Lyon")));
        Assert.IsType<MemoryVoiceCommand.ForgetLast>(MemoryVoiceTool.Command(Call("Non, pas ça", "forget_last")));
        Assert.IsType<MemoryVoiceCommand.Show>(MemoryVoiceTool.Command(Call("Tu te souviens de quoi ?", "show")));
    }

    [Fact]
    public void NothingIsDoneWithoutAClearRequest()
    {
        Assert.Null(MemoryVoiceTool.Command(null));
        Assert.Null(MemoryVoiceTool.Command(Call("Quel temps fait-il ?", "remember", "")));
        Assert.Null(MemoryVoiceTool.Command(Call("Quel temps fait-il ?", "erase_all", "tout")));
        Assert.Null(MemoryVoiceTool.Command(new JsonObject { ["request"] = 42 }));
    }

    [Fact]
    public void TheOutputIsTheSameSentenceAsOnTheOtherLanes()
    {
        var output = MemoryVoiceTool.Output(new MemoryCommandOutcome("C’est noté : « Je préfère le thé. ».", true));
        Assert.StartsWith("C’est noté : « Je préfère le thé. ».", output);
    }
}
