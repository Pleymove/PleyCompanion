// Written answers (Mission 1 of 1 December 2026): what the assistant writes for the person to read, shown in a floating
// window that works like a Pley note (move, resize, keep above, keep as a note, copy) and is rendered from Markdown.
//
// The spoken answer is written for the ear, without lists or formatting (AskLanePrompts). When the person asks for
// something to read (steps, a list, a table, code, a text to copy) or the full answer is too long to listen to, the
// model calls `show_written_answer` with the answer in Markdown and says only a short summary. Without the tool, a long
// or structured spoken answer, or an answer to someone who cannot hear (a typed question, muted or low sound), is shown
// written as well. The pointer's small caption (a few words beside the cursor while it points) stays a caption.

using System.Text.Json.Nodes;

namespace OpenClicky.Core.Answers;

/// <summary>An answer to show written: a short title and its Markdown text.</summary>
public sealed record WrittenAnswer(string Title, string Markdown)
{
    public const string ToolName = "show_written_answer";

    /// <summary>A written answer longer than this is cut (with a note saying so): a window, not a book.</summary>
    public const int MaximumCharacters = 20_000;

    public const int MaximumTitleCharacters = 80;

    /// <summary>
    /// The output budget of a question that may call the tool: a written answer of steps, code or a comparison does not fit
    /// in the 1 024 tokens a spoken answer needs. Only the tokens produced are spent.
    /// </summary>
    public const int MaximumOutputTokens = 4096;

    /// <summary>Set by <see cref="SalvageArguments"/> on arguments cut off by the output budget.</summary>
    public const string TruncatedArgument = "_truncated";

    public static JsonObject AnthropicToolDefinition() => new()
    {
        ["name"] = ToolName,
        ["description"] =
            "Show a written answer in a floating window on the user's screen, rendered from Markdown. The user can move and resize it, "
            + "keep it as a note and copy it. It never takes the keyboard focus. Use it for anything meant to be read rather than heard.",
        ["input_schema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["title"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "What the answer is about, 2 to 6 words, in the user's language.",
                },
                ["markdown"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] =
                        "The full written answer in Markdown: ## headings, **bold**, bullet or numbered lists, task lists, tables, fenced code blocks, links. "
                        + "No HTML and no images. Write it in the user's language.",
                },
            },
            ["required"] = new JsonArray("title", "markdown"),
        },
    };

    /// <summary>Added to the ask lane's system prompt when written answers can be shown.</summary>
    public const string PromptInstruction =
        "written answers: when the user asks for something to read rather than hear (steps to follow, a list, a table, a comparison, code, a command, "
        + "a text to copy, an address, a recipe), or when the full answer would take more than about twenty seconds to say, call show_written_answer "
        + "with a short title and the complete answer in Markdown. Then speak only a short summary, one or two sentences, and say it is on the screen. "
        + "Never read the written answer aloud word for word. Don't use it for a short conversational answer, and don't use it to point at things. "
        + "Never use it to show a drawing, a diagram, an animation or a 3D model as HTML, SVG, canvas or JavaScript: those are drawn on the screen.";

    /// <summary>The tool's arguments, or null when there is nothing to show.</summary>
    public static WrittenAnswer? FromArguments(IReadOnlyDictionary<string, string> arguments)
    {
        var markdown = (arguments.GetValueOrDefault("markdown") ?? arguments.GetValueOrDefault("text") ?? "").Trim();
        if (markdown.Length == 0) return null;
        if (markdown.Length > MaximumCharacters)
            markdown = markdown[..MaximumCharacters].TrimEnd() + "\n\n*(Réponse tronquée : elle dépassait la taille d’une fenêtre.)*";
        else if (arguments.GetValueOrDefault(TruncatedArgument) == "true")
            markdown = markdown.TrimEnd() + "\n\n*(Réponse incomplète : elle dépassait la longueur maximale d’une réponse. Demandez la suite.)*";
        var title = (arguments.GetValueOrDefault("title") ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (title.Length > MaximumTitleCharacters) title = title[..(MaximumTitleCharacters - 1)].TrimEnd() + "…";
        return new WrittenAnswer(title, markdown);
    }

    /// <summary>
    /// The string fields of the tool's arguments when their JSON was cut off (the answer reached the output budget), so the
    /// part already written is still shown. Null when nothing usable was written. Only for <see cref="ToolName"/>: other
    /// tools act on their arguments and must not run on half of them.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? SalvageArguments(string partialJson)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var position = 0;
        SkipSpace(partialJson, ref position);
        if (position >= partialJson.Length || partialJson[position] != '{') return null;
        position++;
        while (true)
        {
            SkipSpace(partialJson, ref position);
            if (position >= partialJson.Length || partialJson[position] != '"') break;
            var (key, keyClosed) = ReadString(partialJson, ref position);
            if (!keyClosed) break;
            SkipSpace(partialJson, ref position);
            if (position >= partialJson.Length || partialJson[position] != ':') break;
            position++;
            SkipSpace(partialJson, ref position);
            if (position >= partialJson.Length) break;
            if (partialJson[position] == '"')
            {
                var (value, closed) = ReadString(partialJson, ref position);
                fields[key] = value;
                if (!closed) break;
            }
            else
            {
                // A number, a boolean or null: not a field this tool reads.
                while (position < partialJson.Length && partialJson[position] is not (',' or '}')) position++;
            }
            SkipSpace(partialJson, ref position);
            if (position >= partialJson.Length || partialJson[position] != ',') break;
            position++;
        }
        if (fields.Count == 0) return null;
        fields[TruncatedArgument] = "true";
        return fields;

        static void SkipSpace(string text, ref int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        }

        static (string Value, bool Closed) ReadString(string text, ref int index)
        {
            var value = new System.Text.StringBuilder();
            index++; // the opening quote
            while (index < text.Length)
            {
                var character = text[index];
                if (character == '"') { index++; return (value.ToString(), true); }
                if (character != '\\') { value.Append(character); index++; continue; }
                if (index + 1 >= text.Length) break;
                var escaped = text[index + 1];
                if (escaped == 'u')
                {
                    if (index + 6 > text.Length
                        || !int.TryParse(text.AsSpan(index + 2, 4), System.Globalization.NumberStyles.HexNumber, null, out var code)) break;
                    value.Append((char)code);
                    index += 6;
                    continue;
                }
                value.Append(escaped switch { 'n' => '\n', 't' => '\t', 'r' => '\r', 'b' => '\b', 'f' => '\f', _ => escaped });
                index += 2;
            }
            index = text.Length;
            return (value.ToString(), false);
        }
    }

    /// <summary>Where a written answer begins in what the conversation remembers (<see cref="ForHistory"/>).</summary>
    public const string HistoryMarker = "[Written answer shown on the screen: ";

    /// <summary>
    /// What the conversation remembers of an answer: the spoken words and, when one was shown, the written answer, so a
    /// follow-up (« explique la troisième étape ») knows the steps the person is reading.
    /// </summary>
    public static string ForHistory(string spoken, WrittenAnswer? written)
    {
        if (written is null) return spoken;
        var shown = $"{HistoryMarker}{written.Title}]\n{written.Markdown}";
        return spoken.Trim().Length == 0 ? shown : $"{spoken.Trim()}\n\n{shown}";
    }
}

/// <summary>What the ask lane does with an answer's text once it is complete.</summary>
public enum WrittenAnswerRoute
{
    /// <summary>Only spoken (a short answer to someone who can hear).</summary>
    SpokenOnly,

    /// <summary>Shown in a floating answer window.</summary>
    Floating,

    /// <summary>Handwritten on the Teacher's board: only when no floating window can be shown.</summary>
    TeacherBoard,
}

public static class WrittenAnswerPolicy
{
    /// <param name="calledTool">The model called show_written_answer.</param>
    /// <param name="isLongOrStructured">The spoken text is long or has a list, a table, a heading or code.</param>
    /// <param name="longAnswersInWindow">Setting « notes.longAnswersInNote » (on by default).</param>
    /// <param name="cannotHear">The Teacher would write the answer down: a typed question, muted or low sound.</param>
    /// <param name="lessonShown">A lesson or drawing already shows this answer.</param>
    /// <param name="windowsAvailable">Floating answers can be shown (Pley Notes is running).</param>
    public static WrittenAnswerRoute Route(bool calledTool, bool isLongOrStructured, bool longAnswersInWindow, bool cannotHear, bool lessonShown, bool windowsAvailable)
    {
        if (!windowsAvailable) return cannotHear && !lessonShown ? WrittenAnswerRoute.TeacherBoard : WrittenAnswerRoute.SpokenOnly;
        // Asked for explicitly by the model: shown even next to a drawing, which may illustrate it.
        if (calledTool) return WrittenAnswerRoute.Floating;
        if (lessonShown) return WrittenAnswerRoute.SpokenOnly;
        if (cannotHear) return WrittenAnswerRoute.Floating;
        return isLongOrStructured && longAnswersInWindow ? WrittenAnswerRoute.Floating : WrittenAnswerRoute.SpokenOnly;
    }
}
