// Checkbox tasks: « - [ ] … » lines in any note, with the Obsidian Tasks emoji format when present (📅 ⏳ 🛫 ➕ ✅ ❌,
// 🔺 ⏫ 🔼 🔽 ⏬, 🔁, 🏁, 🆔, ⛔) and « ⏰ » reminders. Fields are read from the end of the line, as Obsidian Tasks does:
// text between them stays in the description. A changed line keeps its words, tags and unknown fields; only the
// changed fields are replaced, new ones are added in Obsidian Tasks' order.
//
// Identity: « 🆔 » when the line has one, else its « ^bloc »; a line without either gets « ^pley-… » the first time
// PleyCompanion changes it (the same identity it was known by), so it keeps it when it moves.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.PleyTasks;

/// <summary>One checkbox line, split into its parts.</summary>
public sealed class CheckboxLine
{
    public required string Indent { get; init; }
    public required string Bullet { get; init; }
    public char StatusMark { get; set; }
    /// <summary>The words of the task (with its inline tags), without the trailing fields.</summary>
    public required string Description { get; set; }
    /// <summary>Trailing fields in file order: (emoji, value), value empty for a priority.</summary>
    public List<(string Emoji, string Value)> Fields { get; init; } = [];
    public string? BlockId { get; set; }

    public int IndentWidth => Indent.Replace("\t", "    ").Length;

    public string ToText()
    {
        var builder = new StringBuilder();
        builder.Append(Indent).Append(Bullet).Append(" [").Append(StatusMark).Append("] ").Append(Description.Trim());
        foreach (var (emoji, value) in Fields)
        {
            builder.Append(' ').Append(emoji);
            if (value.Length > 0) builder.Append(' ').Append(value);
        }
        if (BlockId is { Length: > 0 } block) builder.Append(" ^").Append(block);
        return builder.ToString();
    }

    public string? Field(string emoji) => Fields.FirstOrDefault(field => field.Emoji == emoji) is { Emoji: not null } found ? found.Value : null;

    public bool HasField(string emoji) => Fields.Any(field => field.Emoji == emoji);

    public void SetField(string emoji, string? value)
    {
        var index = Fields.FindIndex(field => field.Emoji == emoji);
        if (value is null)
        {
            if (index >= 0) Fields.RemoveAt(index);
            return;
        }
        if (index >= 0) { Fields[index] = (emoji, value); return; }
        // A new field goes where Obsidian Tasks puts it.
        var rank = CheckboxCodec.FieldOrder.IndexOf(emoji);
        var at = Fields.FindIndex(field => CheckboxCodec.FieldOrder.IndexOf(field.Emoji) > rank);
        if (at < 0) Fields.Add((emoji, value));
        else Fields.Insert(at, (emoji, value));
    }
}

public static partial class CheckboxCodec
{
    public const string Due = "📅";
    public const string Scheduled = "⏳";
    public const string Start = "🛫";
    public const string Created = "➕";
    public const string Done = "✅";
    public const string Cancelled = "❌";
    public const string Recurrence = "🔁";
    public const string OnCompletion = "🏁";
    public const string TaskId = "🆔";
    public const string DependsOn = "⛔";
    public const string Reminder = "⏰";
    public const string Highest = "🔺";
    public const string High = "⏫";
    public const string Medium = "🔼";
    public const string Low = "🔽";
    public const string Lowest = "⏬";

    /// <summary>Obsidian Tasks' order of fields after the description.</summary>
    internal static readonly List<string> FieldOrder = [TaskId, DependsOn, Highest, High, Medium, Low, Lowest, Recurrence, OnCompletion, Created, Start, Scheduled, Due, Reminder, Cancelled, Done];

    private static readonly string[] PriorityEmoji = [Highest, High, Medium, Low, Lowest];
    private static readonly string[] DateEmoji = [Due, Scheduled, Start, Created, Done, Cancelled];

    public static bool IsCheckbox(string line) => CheckboxPattern().IsMatch(line);

    /// <summary>Splits a line, or null when it is not a checkbox.</summary>
    public static CheckboxLine? Parse(string line)
    {
        var cleaned = line.Replace(' ', ' ').Replace("️", "");
        var match = CheckboxPattern().Match(cleaned);
        if (!match.Success) return null;
        var rest = match.Groups["rest"].Value.TrimEnd();
        string? block = null;
        if (BlockPattern().Match(rest) is { Success: true } blockMatch)
        {
            block = blockMatch.Groups["id"].Value;
            rest = rest[..blockMatch.Index].TrimEnd();
        }
        var fields = new List<(string, string)>();
        while (true)
        {
            var found = false;
            foreach (var emoji in DateEmoji)
            {
                if (Regex.Match(rest, $@"(?:^|\s){Regex.Escape(emoji)}\s*(?<value>\d{{4}}-\d{{2}}-\d{{2}})$") is { Success: true } date)
                {
                    fields.Insert(0, (emoji, date.Groups["value"].Value));
                    rest = rest[..date.Index].TrimEnd();
                    found = true;
                    break;
                }
            }
            if (found) continue;
            if (ReminderPattern().Match(rest) is { Success: true } reminder)
            {
                fields.Insert(0, (Reminder, reminder.Groups["value"].Value));
                rest = rest[..reminder.Index].TrimEnd();
                continue;
            }
            foreach (var emoji in PriorityEmoji)
            {
                if (rest.EndsWith(emoji, StringComparison.Ordinal) && (rest.Length == emoji.Length || char.IsWhiteSpace(rest[^(emoji.Length + 1)])))
                {
                    fields.Insert(0, (emoji, ""));
                    rest = rest[..^emoji.Length].TrimEnd();
                    found = true;
                    break;
                }
            }
            if (found) continue;
            if (RecurrencePattern().Match(rest) is { Success: true } recurrence)
            {
                fields.Insert(0, (Recurrence, recurrence.Groups["value"].Value.Trim()));
                rest = rest[..recurrence.Index].TrimEnd();
                continue;
            }
            if (WordFieldPattern().Match(rest) is { Success: true } word)
            {
                fields.Insert(0, (word.Groups["emoji"].Value, word.Groups["value"].Value));
                rest = rest[..word.Index].TrimEnd();
                continue;
            }
            break;
        }
        return new CheckboxLine
        {
            Indent = match.Groups["indent"].Value,
            Bullet = match.Groups["bullet"].Value,
            StatusMark = match.Groups["status"].Value[0],
            Description = rest.Trim(),
            Fields = fields,
            BlockId = block,
        };
    }

    public static PleyTaskStatus Status(char mark) => mark switch
    {
        'x' or 'X' => PleyTaskStatus.Done,
        '/' => PleyTaskStatus.InProgress,
        '-' => PleyTaskStatus.Cancelled,
        _ => PleyTaskStatus.Todo,
    };

    public static char Mark(PleyTaskStatus status, char previous) => status switch
    {
        PleyTaskStatus.Done => previous is 'X' ? 'X' : 'x',
        PleyTaskStatus.InProgress => '/',
        PleyTaskStatus.Cancelled => '-',
        // Another « à faire » mark the file uses (« [>] », « [?] »…) is kept.
        _ => Status(previous) == PleyTaskStatus.Todo ? previous : ' ',
    };

    public static PleyTaskPriority Priority(CheckboxLine line) =>
        line.HasField(Highest) ? PleyTaskPriority.Highest
        : line.HasField(High) ? PleyTaskPriority.High
        : line.HasField(Medium) ? PleyTaskPriority.Medium
        : line.HasField(Low) ? PleyTaskPriority.Low
        : line.HasField(Lowest) ? PleyTaskPriority.Lowest
        : PleyTaskPriority.Normal;

    public static string? PriorityEmojiFor(PleyTaskPriority priority) => priority switch
    {
        PleyTaskPriority.Highest => Highest,
        PleyTaskPriority.High => High,
        PleyTaskPriority.Medium => Medium,
        PleyTaskPriority.Low => Low,
        PleyTaskPriority.Lowest => Lowest,
        _ => null,
    };

    /// <summary>The inline tags of a description, without « # », in order.</summary>
    public static IReadOnlyList<string> Tags(string description) =>
        TagPattern().Matches(description).Select(match => match.Groups["tag"].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The description without its tags (the title shown).</summary>
    public static string TitleOf(string description) => Spaces().Replace(TagPattern().Replace(description, " "), " ").Trim();

    /// <summary>The words that identify a line (its title and tags, lower case), whatever its status and fields.</summary>
    public static string Core(CheckboxLine line) => PleyTaskRecurrence.Normalize(line.Description);

    private static DateOnly? Date(string? value) =>
        value is not null && DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static string DateText(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The task a line holds. <paramref name="description"/> is its indented text below.</summary>
    public static PleyTask Read(CheckboxLine line, string id, string relativePath, int lineNumber, string? parentId, string? project, string description, string version, string? ignoredTag)
    {
        var tags = Tags(line.Description).Where(tag => ignoredTag is null || !string.Equals(tag, ignoredTag, StringComparison.OrdinalIgnoreCase)).ToList();
        DateTimeOffset? reminder = null;
        if (line.Field(Reminder) is { } reminderText && TaskNoteCodec.ReadDateTime(reminderText) is { Day: { } day } at)
            reminder = new DateTimeOffset(day.ToDateTime(at.Time ?? new TimeOnly(9, 0)));
        var status = Status(line.StatusMark);
        return new PleyTask
        {
            Id = id,
            Title = TitleOf(line.Description) is { Length: > 0 } title ? title : line.Description,
            Status = status,
            Due = Date(line.Field(Due)),
            Start = Date(line.Field(Start)),
            Scheduled = Date(line.Field(Scheduled)),
            Priority = Priority(line),
            Project = project,
            Tags = tags,
            Description = description,
            ParentId = parentId,
            Recurrence = PleyTaskRecurrence.Parse(line.Field(Recurrence)),
            Reminder = reminder,
            Created = Date(line.Field(Created)) is { } created ? new DateTimeOffset(created.ToDateTime(TimeOnly.MinValue)) : null,
            Completed = Date(line.Field(status == PleyTaskStatus.Cancelled ? Cancelled : Done)) ?? Date(line.Field(Done)),
            Source = new PleyTaskSource(PleyTaskKind.Checkbox, relativePath, lineNumber, line.BlockId),
            Version = version,
        };
    }

    /// <summary>Fields a checkbox can't hold (written in a note task instead), in French; empty when all can be written.</summary>
    public static IReadOnlyList<string> Unsupported(PleyTask before, PleyTask after)
    {
        var problems = new List<string>();
        if (after.DueTime is not null && !PleyTaskFields.Same(before, after, PleyTaskField.Due) && after.DueTime != before.DueTime)
            problems.Add("une case à cocher n’a pas d’heure d’échéance (utilisez un rappel ⏰)");
        if (!PleyTaskFields.Same(before, after, PleyTaskField.Project)) problems.Add("le projet d’une case à cocher est sa note");
        if (!PleyTaskFields.Same(before, after, PleyTaskField.Parent)) problems.Add("une case à cocher ne change pas de tâche parente");
        return problems;
    }

    /// <summary>Writes the fields of <paramref name="task"/> into the line.</summary>
    public static void Apply(CheckboxLine line, PleyTask task, IReadOnlyCollection<PleyTaskField> fields, string? keptTag)
    {
        foreach (var field in fields)
        {
            switch (field)
            {
                case PleyTaskField.Title or PleyTaskField.Tags:
                {
                    // Words and tags are rewritten together, the tag that makes the line a task (« #task ») first.
                    var tags = task.Tags.Select(tag => "#" + tag.TrimStart('#')).ToList();
                    if (keptTag is { Length: > 0 } && Tags(line.Description).Contains(keptTag, StringComparer.OrdinalIgnoreCase)) tags.Insert(0, "#" + keptTag);
                    line.Description = string.Join(' ', new[] { task.Title.Trim() }.Concat(tags.Distinct(StringComparer.OrdinalIgnoreCase)).Where(part => part.Length > 0));
                    break;
                }
                case PleyTaskField.Status:
                    line.StatusMark = Mark(task.Status, line.StatusMark);
                    break;
                case PleyTaskField.Completed:
                    line.SetField(Done, task.Status == PleyTaskStatus.Done && task.Completed is { } done ? DateText(done) : null);
                    line.SetField(Cancelled, task.Status == PleyTaskStatus.Cancelled && task.Completed is { } cancelled ? DateText(cancelled) : null);
                    break;
                case PleyTaskField.Due: line.SetField(Due, task.Due is { } due ? DateText(due) : null); break;
                case PleyTaskField.Start: line.SetField(Start, task.Start is { } start ? DateText(start) : null); break;
                case PleyTaskField.Scheduled: line.SetField(Scheduled, task.Scheduled is { } scheduled ? DateText(scheduled) : null); break;
                case PleyTaskField.Priority:
                    foreach (var emoji in PriorityEmoji) line.SetField(emoji, null);
                    if (PriorityEmojiFor(task.Priority) is { } priority) line.SetField(priority, "");
                    break;
                case PleyTaskField.Recurrence:
                    line.SetField(Recurrence, task.Recurrence is { } rule ? (rule.IsUnderstood ? rule.ToTasksText() : rule.Text) : null);
                    break;
                case PleyTaskField.Reminder:
                    line.SetField(Reminder, task.Reminder?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                    break;
            }
        }
        // A status change brings its date along, as Obsidian Tasks does.
        if (fields.Contains(PleyTaskField.Status) && !fields.Contains(PleyTaskField.Completed))
            Apply(line, task, [PleyTaskField.Completed], keptTag);
    }

    /// <summary>A new line for a task.</summary>
    public static CheckboxLine New(PleyTask task, string indent, string? keptTag, DateOnly today)
    {
        var line = new CheckboxLine { Indent = indent, Bullet = "-", StatusMark = Mark(task.Status, ' '), Description = "" };
        var fields = PleyTaskFields.All.Where(field => field is not (PleyTaskField.Description or PleyTaskField.Parent or PleyTaskField.Project)).ToList();
        Apply(line, task, fields, null);
        if (keptTag is { Length: > 0 } && !Tags(line.Description).Contains(keptTag, StringComparer.OrdinalIgnoreCase))
            line.Description = $"{line.Description} #{keptTag}";
        line.SetField(Created, DateText(today));
        return line;
    }

    [GeneratedRegex(@"^(?<indent>[ \t]*)(?<bullet>[-*+]|\d{1,9}[.)])[ \t]+\[(?<status>[^\]])\][ \t]+(?<rest>.*)$")]
    private static partial Regex CheckboxPattern();

    [GeneratedRegex(@"(?:^|\s)\^(?<id>[A-Za-z0-9-]+)$")]
    private static partial Regex BlockPattern();

    [GeneratedRegex(@"(?:^|\s)⏰\s*(?<value>\d{4}-\d{2}-\d{2}(?:[ T]\d{2}:\d{2})?)$")]
    private static partial Regex ReminderPattern();

    [GeneratedRegex(@"(?:^|\s)🔁\s*(?<value>[A-Za-z0-9 ,!'àâçéèêëîïôûùüÿœÀÂÇÉÈÊËÎÏÔÛÙÜŸŒ-]+?)$")]
    private static partial Regex RecurrencePattern();

    [GeneratedRegex(@"(?:^|\s)(?<emoji>🏁|🆔|⛔)\s*(?<value>[A-Za-z0-9_,-]+)$")]
    private static partial Regex WordFieldPattern();

    [GeneratedRegex(@"(?:^|(?<=\s))#(?<tag>[\p{L}\p{N}_/-]*[\p{L}_/-][\p{L}\p{N}_/-]*)")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
