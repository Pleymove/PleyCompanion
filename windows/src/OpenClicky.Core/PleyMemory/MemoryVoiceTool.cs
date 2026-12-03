// Pley Memory in the fast voice (Realtime): the model hears the audio itself, so « retiens que… » can't be caught before
// it answers as on the other voice lanes. It gets one tool instead, pley_memory, that runs the same commands
// (MemoryVoiceCommand) through the same rules (PleyMemoryService.Execute: never a secret, never everything at once, nothing
// while Pley Memory is off) and says the same sentence. The person's own words are parsed first (MemoryVoiceCommands);
// the model's action and text only count when they aren't a command on their own.

using System.Text.Json.Nodes;

namespace OpenClicky.Core.PleyMemory;

public static class MemoryVoiceTool
{
    public const string Name = "pley_memory";

    public const string Description =
        "Pley Memory, the user's personal memory kept on their PC. Call it only when the user explicitly asks you to remember " +
        "something about them (« retiens que… », « souviens-toi que… », « n'oublie pas que… »), to forget something you " +
        "remembered (« oublie que… », « oublie ça »), or to show what you remember. Never call it on your own initiative, and " +
        "never claim you remembered or forgot something without it. Then say only the result it returns, in a few words. " +
        "It can never erase the whole memory.";

    /// <summary>The Realtime function definition.</summary>
    public static JsonObject Definition() => new()
    {
        ["type"] = "function",
        ["name"] = Name,
        ["description"] = Description,
        ["parameters"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["request"] = new JsonObject { ["type"] = "string", ["description"] = "The user's request, word for word, in their language." },
                ["action"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray("remember", "forget", "forget_last", "show"),
                    ["description"] = "remember: keep a fact; forget: forget the memory about a subject; forget_last: forget the memory just kept; show: open the memory.",
                },
                ["text"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "remember: the fact in the user's own words, first person, in their language (« Je préfère le thé. »). forget: the subject (« Lyon »).",
                },
            },
            ["required"] = new JsonArray("request", "action"),
        },
    };

    /// <summary>The command a tool call asks for, or null when it asks for none (or for erasing everything).</summary>
    public static MemoryVoiceCommand? Command(JsonObject? arguments)
    {
        if (arguments is null) return null;
        var request = Text(arguments, "request");
        if (MemoryVoiceCommands.Parse(request) is { } spoken) return spoken;
        var text = MemoryText.Clean(Text(arguments, "text"));
        return Text(arguments, "action").Trim().ToLowerInvariant() switch
        {
            "remember" when text.Length > 0 => new MemoryVoiceCommand.Remember(MemoryVoiceCommands.FirstPerson(text)),
            "forget" when text.Length > 0 => new MemoryVoiceCommand.Forget(text),
            "forget_last" => new MemoryVoiceCommand.ForgetLast(),
            "show" => new MemoryVoiceCommand.Show(),
            _ => null,
        };
    }

    /// <summary>What the model is told after the command ran: the sentence to say, and nothing more.</summary>
    public static string Output(MemoryCommandOutcome outcome) =>
        $"{outcome.Sentence} Say only that, in a few words, in the user's language; do not add anything about their memory.";

    public const string NotACommand =
        "Nothing was changed: this was not a request to remember, forget or show a memory. Answer the user normally and do not mention their memory.";

    private static string Text(JsonObject arguments, string name) =>
        arguments[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";
}
