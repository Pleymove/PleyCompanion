using OpenClicky.Core.Answers;
using OpenClicky.Core.Notes;
using Xunit;

namespace OpenClicky.Core.Tests.Answers;

public sealed class WrittenAnswerTests
{
    private static Dictionary<string, string> Arguments(params (string Key, string Value)[] pairs) => pairs.ToDictionary(pair => pair.Key, pair => pair.Value);

    [Fact]
    public void TheToolAsksForATitleAndMarkdown()
    {
        var tool = WrittenAnswer.AnthropicToolDefinition();
        Assert.Equal(WrittenAnswer.ToolName, (string?)tool["name"]);
        var schema = tool["input_schema"]!;
        Assert.NotNull(schema["properties"]!["title"]);
        Assert.NotNull(schema["properties"]!["markdown"]);
        Assert.Equal(["title", "markdown"], schema["required"]!.AsArray().Select(node => (string?)node));
    }

    [Fact]
    public void ArgumentsAreTrimmedAndAnEmptyAnswerShowsNothing()
    {
        var answer = WrittenAnswer.FromArguments(Arguments(("title", "  Installer\nPython "), ("markdown", "\n## Étapes\n- un\n")));
        Assert.Equal(new WrittenAnswer("Installer Python", "## Étapes\n- un"), answer);
        Assert.Null(WrittenAnswer.FromArguments(Arguments(("title", "Vide"), ("markdown", "   "))));
        Assert.Null(WrittenAnswer.FromArguments(Arguments()));
        // A model that names the field « text » is still understood.
        Assert.Equal("Bonjour", WrittenAnswer.FromArguments(Arguments(("text", "Bonjour")))!.Markdown);
    }

    [Fact]
    public void AHugeAnswerOrTitleIsCut()
    {
        var answer = WrittenAnswer.FromArguments(Arguments(("title", new string('t', 300)), ("markdown", new string('a', 50_000))))!;
        Assert.True(answer.Markdown.Length < WrittenAnswer.MaximumCharacters + 200);
        Assert.EndsWith("tronquée : elle dépassait la taille d’une fenêtre.)*", answer.Markdown);
        Assert.Equal(WrittenAnswer.MaximumTitleCharacters, answer.Title.Length);
        Assert.EndsWith("…", answer.Title);
    }

    [Fact]
    public void ThePromptNamesTheToolAndAsksForAShortSpokenSummary()
    {
        Assert.Contains(WrittenAnswer.ToolName, WrittenAnswer.PromptInstruction);
        Assert.Contains("short summary", WrittenAnswer.PromptInstruction);
    }

    [Theory]
    // calledTool, longOrStructured, setting, cannotHear, lesson, windows → route
    [InlineData(true, false, false, false, false, true, WrittenAnswerRoute.Floating)]
    [InlineData(true, false, false, false, true, true, WrittenAnswerRoute.Floating)]
    [InlineData(false, true, true, false, false, true, WrittenAnswerRoute.Floating)]
    [InlineData(false, true, false, false, false, true, WrittenAnswerRoute.SpokenOnly)]
    [InlineData(false, false, true, false, false, true, WrittenAnswerRoute.SpokenOnly)]
    [InlineData(false, false, true, true, false, true, WrittenAnswerRoute.Floating)]
    [InlineData(false, true, true, true, true, true, WrittenAnswerRoute.SpokenOnly)]
    [InlineData(false, false, true, true, false, false, WrittenAnswerRoute.TeacherBoard)]
    [InlineData(false, false, true, true, true, false, WrittenAnswerRoute.SpokenOnly)]
    [InlineData(false, true, true, false, false, false, WrittenAnswerRoute.SpokenOnly)]
    public void TheRouteOfAnAnswer(bool calledTool, bool longOrStructured, bool setting, bool cannotHear, bool lesson, bool windows, WrittenAnswerRoute expected)
    {
        Assert.Equal(expected, WrittenAnswerPolicy.Route(calledTool, longOrStructured, setting, cannotHear, lesson, windows));
    }

    [Fact]
    public void AShortStructuredAnswerFloatsAndAShortSentenceDoesNot()
    {
        Assert.False(AnswerDisplayPolicy.ShouldFloat("Il est quinze heures."));
        Assert.False(AnswerDisplayPolicy.ShouldFloat("   "));
        Assert.True(AnswerDisplayPolicy.ShouldFloat("- pain\n- lait"));
        Assert.True(AnswerDisplayPolicy.ShouldFloat("| a | b |\n|---|---|\n| 1 | 2 |"));
        Assert.True(AnswerDisplayPolicy.ShouldFloat(new string('a', AnswerDisplayPolicy.LongAnswerCharacters)));
    }
}
