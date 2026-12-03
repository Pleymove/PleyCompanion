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
    [Fact]
    public void ArgumentsCutOffByTheOutputBudgetStillShowWhatWasWritten()
    {
        var arguments = WrittenAnswer.SalvageArguments("{\"title\": \"Étapes\", \"markdown\": \"## Un\\n- pain\\n- \\u00e9t\\\"é\\\"\\n- la");
        Assert.NotNull(arguments);
        Assert.Equal("Étapes", arguments!["title"]);
        Assert.Equal("## Un\n- pain\n- ét\"é\"\n- la", arguments["markdown"]);
        var answer = WrittenAnswer.FromArguments(arguments)!;
        Assert.StartsWith("## Un", answer.Markdown, StringComparison.Ordinal);
        Assert.EndsWith("Demandez la suite.)*", answer.Markdown, StringComparison.Ordinal);
        // A half escape at the very end is dropped, not shown as a backslash.
        Assert.Equal("ab", WrittenAnswer.SalvageArguments("{\"markdown\": \"ab\\")!["markdown"]);
        Assert.Null(WrittenAnswer.SalvageArguments(""));
        Assert.Null(WrittenAnswer.SalvageArguments("{\"tit"));
        Assert.Equal(4096, WrittenAnswer.MaximumOutputTokens);
    }

    [Fact]
    public void TheParsedStreamKeepsACutOffWrittenAnswerButNoOtherCutOffTool()
    {
        string Event(string json) => "data: " + json;
        var lines = new[]
        {
            Event("{\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"tool_use\",\"id\":\"t1\",\"name\":\"show_written_answer\"}}"),
            Event("{\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"{\\\"title\\\":\\\"Code\\\",\\\"markdown\\\":\\\"```\\\\nprint(1)\"}}"),
            Event("{\"type\":\"content_block_stop\",\"index\":0}"),
            Event("{\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"tool_use\",\"id\":\"t2\",\"name\":\"run_action\"}}"),
            Event("{\"type\":\"content_block_delta\",\"index\":1,\"delta\":{\"type\":\"input_json_delta\",\"partial_json\":\"{\\\"command\\\":\\\"del\"}}"),
            Event("{\"type\":\"content_block_stop\",\"index\":1}"),
        };
        var call = Assert.Single(ClaudeAPI.ParseToolCalls(lines));
        Assert.Equal(WrittenAnswer.ToolName, call.Name);
        Assert.Equal("```\nprint(1)", call.Arguments["markdown"]);
        Assert.Equal("true", call.Arguments[WrittenAnswer.TruncatedArgument]);
    }

    [Fact]
    public void TheConversationRemembersTheWrittenAnswer()
    {
        var written = new WrittenAnswer("Installer Python", "1. Télécharger\n2. Installer\n3. Vérifier");
        var remembered = WrittenAnswer.ForHistory("Voici les étapes, elles sont à l’écran.", written);
        Assert.StartsWith("Voici les étapes", remembered, StringComparison.Ordinal);
        Assert.Contains("3. Vérifier", remembered, StringComparison.Ordinal);
        Assert.StartsWith("[Written answer shown on the screen: Installer Python]", WrittenAnswer.ForHistory("", written), StringComparison.Ordinal);
        Assert.Equal("Il est midi.", WrittenAnswer.ForHistory("Il est midi.", null));
    }
}
