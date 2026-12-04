// Pley Tasks (0.14): the pley_tasks tool, offered to the fast voice (Realtime) and to Claude's answers while a base is
// connected. It runs the same changes as the spoken commands, through the same rules (TaskAssistant): one change is made
// at once, several always wait for the person's « oui »; a task that can't be written is never changed; nothing but the
// connected base is read. The person's own words are parsed first (TaskVoiceCommands); the model's action only counts
// when they are not a command on their own, as for pley_memory.

using System.Text.Json;
using System.Text.Json.Nodes;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.TaskAssistant;

public static class TaskAssistantTool
{
    public const string Name = "pley_tasks";

    /// <summary>At most this many tasks in one call; more are cut (and still confirmed).</summary>
    public const int MaximumTasks = 20;

    public const string Description =
        "Pley Tasks, the user's to-do list kept in their Obsidian vault. Call it only when the user asks to add tasks, to hear " +
        "their tasks, to complete, postpone or be reminded of a task, or to turn your answer into tasks. Never call it on your own " +
        "initiative and never claim a task was changed without it. Several changes in one call are not made at once: the user is " +
        "asked to confirm them, so say that you propose them. Dates are French words (« demain 14h », « lundi », « dans 2 heures »).";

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
                    ["enum"] = new JsonArray("add", "list", "complete", "postpone", "remind"),
                    ["description"] = "add: new tasks; list: read tasks; complete: mark tasks done; postpone: move tasks to a new date; remind: set a reminder on a task.",
                },
                ["tasks"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "One task per line. add: each new task in the user's language, with its date if any (« Appeler Marc demain 14h », « Réserver le train lundi »). " +
                        "complete, postpone, remind: the titles of existing tasks as the user said them; empty for « this task ».",
                },
                ["when"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "postpone: the new date; remind: when to remind (« demain 9h », « dans une heure »). In French.",
                },
                ["view"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray("today", "tomorrow", "overdue", "week", "upcoming", "in_progress", "done"),
                    ["description"] = "list: which tasks.",
                },
            },
            ["required"] = new JsonArray("request", "action"),
        },
    };

    /// <summary>The same tool for Claude's answers (Anthropic's input_schema).</summary>
    public static JsonObject AnthropicDefinition()
    {
        var definition = Definition();
        return new JsonObject
        {
            ["name"] = Name,
            ["description"] = Description,
            ["input_schema"] = definition["parameters"]!.DeepClone(),
        };
    }

    /// <summary>Runs a call. Never throws; returns the outcome to say (or show).</summary>
    public static async Task<TaskCommandOutcome> RunAsync(TaskAssistant assistant, JsonObject? arguments, DateTimeOffset now, string? lastAnswer = null,
        CancellationToken cancellationToken = default)
    {
        if (arguments is null) return new(NotACommand, false);
        var request = Text(arguments, "request");
        // The person's own words win: « termine cette tâche » is that, whatever the model chose.
        if (TaskVoiceCommands.Parse(request, now.DateTime) is { } spoken && spoken is not (TaskVoiceCommand.Confirm or TaskVoiceCommand.Decline or TaskVoiceCommand.Undo)
            && assistant.Claims(spoken))
            return await assistant.ExecuteAsync(spoken, lastAnswer, cancellationToken).ConfigureAwait(false);

        var tasks = Strings(arguments, "tasks").Take(MaximumTasks + 1).ToList();
        var when = Text(arguments, "when");
        switch (Text(arguments, "action").Trim().ToLowerInvariant())
        {
            case "list":
                return await assistant.ExecuteAsync(new TaskVoiceCommand.List(View(Text(arguments, "view"))), cancellationToken: cancellationToken).ConfigureAwait(false);
            case "add" when tasks.Count == 1:
                return await assistant.ExecuteAsync(new TaskVoiceCommand.Add(tasks[0]), cancellationToken: cancellationToken).ConfigureAwait(false);
            case "add" when tasks.Count > 1:
            {
                var drafts = tasks.Select(text => TaskQuickAdd.Parse(text, now)).OfType<PleyTaskDraft>()
                    .Select(draft => (TaskChange)new TaskChange.Create(draft)).ToList();
                return drafts.Count == 0 ? new("Je n’ai pas compris les tâches à ajouter.", false) : await assistant.RequestAsync(drafts, cancellationToken).ConfigureAwait(false);
            }
            case "complete" when tasks.Count <= 1:
                return await assistant.ExecuteAsync(new TaskVoiceCommand.Complete(tasks.FirstOrDefault()), cancellationToken: cancellationToken).ConfigureAwait(false);
            case "postpone" when tasks.Count <= 1:
                return await assistant.ExecuteAsync(Postpone(tasks.FirstOrDefault(), when, now), cancellationToken: cancellationToken).ConfigureAwait(false);
            case "remind" when tasks.Count <= 1:
                return await assistant.ExecuteAsync(new TaskVoiceCommand.Remind(tasks.FirstOrDefault(), TaskWhen.Find(when, now.DateTime)), cancellationToken: cancellationToken).ConfigureAwait(false);
            case "complete" or "postpone":
                return await ManyAsync(assistant, Text(arguments, "action").Trim().ToLowerInvariant(), tasks, when, now, cancellationToken).ConfigureAwait(false);
            default:
                return new(NotACommand, false);
        }
    }

    /// <summary>Several existing tasks to complete or postpone: found by title, then always proposed.</summary>
    private static async Task<TaskCommandOutcome> ManyAsync(TaskAssistant assistant, string action, IReadOnlyList<string> titles, string when, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (assistant.NotReadyToWrite() is { } notReady) return notReady;
        var snapshot = assistant.Snapshot!;
        var moment = TaskWhen.Find(when, now.DateTime);
        var changes = new List<TaskChange>();
        var missing = new List<string>();
        foreach (var title in titles.Take(MaximumTasks))
        {
            var task = snapshot.Tasks.Where(candidate => !candidate.IsFinished && candidate.IsWritable)
                .Select(candidate => (Task: candidate, Score: Launcher.LauncherSearch.Score(candidate.Title, title)))
                .Where(entry => entry.Score >= 70)
                .OrderByDescending(entry => entry.Score)
                .Select(entry => entry.Task)
                .FirstOrDefault();
            if (task is null) { missing.Add(title); continue; }
            if (changes.Any(change => change is TaskChange.Complete c && c.Id == task.Id || change is TaskChange.Reschedule r && r.Id == task.Id)) continue;
            if (action == "complete") changes.Add(new TaskChange.Complete(task.Id, task.Title));
            else
            {
                var today = DateOnly.FromDateTime(now.DateTime);
                var due = moment?.Date ?? (task.Due is { } current && current >= today ? current : today).AddDays(1);
                changes.Add(new TaskChange.Reschedule(task.Id, task.Title, due, moment?.Time ?? task.DueTime));
            }
        }
        if (changes.Count == 0) return new(missing.Count > 0 ? $"Je ne trouve pas ces tâches : {TaskAssistant.JoinFrench(missing.Take(3).Select(t => $"« {t} »").ToList())}." : NotACommand, false);
        var outcome = await assistant.RequestAsync(changes, cancellationToken).ConfigureAwait(false);
        return missing.Count > 0 ? outcome with { Sentence = outcome.Sentence + $" Je ne trouve pas : {TaskAssistant.JoinFrench(missing.Take(3).Select(t => $"« {t} »").ToList())}." } : outcome;
    }

    private static TaskVoiceCommand.Postpone Postpone(string? title, string when, DateTimeOffset now)
    {
        var moment = TaskWhen.Find(when, now.DateTime);
        return new TaskVoiceCommand.Postpone(string.IsNullOrWhiteSpace(title) ? null : title.Trim(), moment, moment is null ? 1 : 0);
    }

    private static TaskListRequest View(string view) => view.Trim().ToLowerInvariant() switch
    {
        "tomorrow" => TaskListRequest.Tomorrow,
        "overdue" => TaskListRequest.Overdue,
        "week" => TaskListRequest.ThisWeek,
        "upcoming" => TaskListRequest.Upcoming,
        "in_progress" => TaskListRequest.InProgress,
        "done" => TaskListRequest.Done,
        _ => TaskListRequest.Today,
    };

    /// <summary>What the fast voice is told after the call: the sentence to say, and nothing more.</summary>
    public static string Output(TaskCommandOutcome outcome) =>
        $"{outcome.Sentence} Say only that, in a few words, in the user's language; do not add tasks or details that are not in it.";

    public const string NotACommand =
        "Nothing was changed: this was not a request about the user's tasks. Answer the user normally and do not mention their tasks.";

    private static string Text(JsonObject arguments, string name) =>
        arguments[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    /// <summary>The lines of a text argument (an array of texts is read too), each trimmed, empty ones left out.</summary>
    private static IEnumerable<string> Strings(JsonObject arguments, string name)
    {
        IEnumerable<string> texts = arguments[name] is JsonArray array
            ? array.OfType<JsonValue>().Where(value => value.GetValueKind() == JsonValueKind.String).Select(value => value.GetValue<string>())
            : [Text(arguments, name)];
        foreach (var text in texts)
            foreach (var line in text.Split('\n'))
                if (line.Trim().TrimStart('-', '*', '•').Trim() is { Length: > 0 and <= 500 } clean) yield return clean;
    }

    /// <summary>Claude's tool call arguments (texts by name) as the JSON object RunAsync reads.</summary>
    public static JsonObject Arguments(IReadOnlyDictionary<string, string> arguments)
    {
        var json = new JsonObject();
        foreach (var (key, value) in arguments) json[key] = value;
        return json;
    }
}
