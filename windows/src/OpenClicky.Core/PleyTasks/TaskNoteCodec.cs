// A task note (one note per task, its fields in the front matter, as in an Obsidian base): read into a PleyTask, and
// changed field by field. Only the properties of the changed fields are rewritten; a value is written in the form the
// file already uses (French or English word, link or text, time in the due property or apart).

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.PleyTasks;

public static partial class TaskNoteCodec
{
    /// <summary>The prefix of a parent read from a link, before it is resolved to the parent's identity.</summary>
    internal const string ParentLinkPrefix = "link:";

    /// <summary>The identity of a note task: its « pley-id », else one derived from its path (and written as its
    /// « pley-id » at its first change, so it stays the same after a move).</summary>
    public static string Id(MarkdownNote note, string relativePath) =>
        note.Text(PleyTaskFieldMap.IdProperty) is { Length: > 0 } own ? own.Trim() : PathId(relativePath);

    public static string PathId(string relativePath) => "n" + Hash(relativePath.ToLowerInvariant())[..10];

    internal static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    public static string Version(string fileText) => Hash(fileText)[..16];

    public static PleyTask Read(MarkdownNote note, string relativePath, string fileText, PleyTaskFieldMap map)
    {
        var title = map.Title is { } titleKey && note.Text(titleKey) is { Length: > 0 } named ? named.Trim() : FileTitle(relativePath);
        var status = PleyTaskValues.ReadStatus(note.Text(map.Status)) ?? PleyTaskStatus.Todo;
        if (map.DoneCheckbox is { } doneKey && note.Text(doneKey) is { } doneText && IsTrue(doneText) && status is not PleyTaskStatus.Cancelled)
            status = PleyTaskStatus.Done;

        var (due, dueTime) = ReadDateTime(note.Text(map.Due));
        if (map.DueTime is { } timeKey && ReadTime(note.Text(timeKey)) is { } separateTime) dueTime = separateTime;
        if (due is null) dueTime = null;

        var tags = new List<string>();
        if (note.Property(map.Tags) is { IsReadable: true } tagProperty)
            foreach (var tag in MarkdownNote.AsList(tagProperty.Value).SelectMany(item => item.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
                if (tag.TrimStart('#') is { Length: > 0 } clean && !tags.Contains(clean, StringComparer.OrdinalIgnoreCase)) tags.Add(clean);

        var parent = note.Text(map.Parent) is { Length: > 0 } link ? LinkTarget(link) : null;
        var (description, _) = SplitBody(note.Body);
        var (reminderDay, reminderTime) = ReadDateTime(note.Text(map.Reminder));

        return new PleyTask
        {
            Id = Id(note, relativePath),
            Title = title,
            Status = status,
            Due = due,
            DueTime = dueTime,
            Start = ReadDateTime(note.Text(map.Start)).Day,
            Scheduled = ReadDateTime(note.Text(map.Scheduled)).Day,
            Priority = PleyTaskValues.ReadPriority(note.Text(map.Priority)) ?? PleyTaskPriority.Normal,
            Project = note.Text(map.Project) is { Length: > 0 } project ? LinkTarget(project) ?? project.Trim() : null,
            Tags = tags,
            Description = description,
            ParentId = parent is null ? null : ParentLinkPrefix + parent,
            Recurrence = PleyTaskRecurrence.Parse(note.Text(map.Recurrence)),
            Reminder = reminderDay is { } day ? new DateTimeOffset(day.ToDateTime(reminderTime ?? new TimeOnly(9, 0))) : null,
            Created = ReadDateTime(note.Text(map.Created)) is { Day: { } createdDay } created ? new DateTimeOffset(createdDay.ToDateTime(created.Time ?? TimeOnly.MinValue)) : null,
            Completed = ReadDateTime(note.Text(map.Completed)).Day,
            Source = new PleyTaskSource(PleyTaskKind.Note, relativePath),
            Version = Version(fileText),
        };
    }

    /// <summary>The note's file name without « .md ».</summary>
    public static string FileTitle(string relativePath)
    {
        var name = relativePath.Contains('/') ? relativePath[(relativePath.LastIndexOf('/') + 1)..] : relativePath;
        return name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? name[..^3] : name;
    }

    /// <summary>The note's description (its text before the first checkbox) and the rest.</summary>
    public static (string Description, string Remainder) SplitBody(string body)
    {
        var lines = body.Split('\n');
        var first = Array.FindIndex(lines, line => CheckboxCodec.IsCheckbox(line));
        var head = first < 0 ? body : string.Join('\n', lines[..first]);
        var rest = first < 0 ? "" : string.Join('\n', lines[first..]);
        return (head.Trim('\n').TrimEnd(), rest);
    }

    public static string JoinBody(string description, string rest)
    {
        var text = description.Replace("\r\n", "\n").Trim('\n').TrimEnd();
        if (rest.Length == 0) return text.Length == 0 ? "" : text + "\n";
        return text.Length == 0 ? rest : text + "\n\n" + rest;
    }

    /// <summary>Writes <paramref name="fields"/> of <paramref name="task"/> into the note. <paramref name="parentLink"/>
    /// gives the « [[…]] » target of a parent identity (null: not a note, then refused before).</summary>
    public static void Apply(MarkdownNote note, PleyTask task, IReadOnlyCollection<PleyTaskField> fields, PleyTaskFieldMap map, Func<string, string?> parentLink, DateTimeOffset now)
    {
        if (note.Text(PleyTaskFieldMap.IdProperty) is null) note.Set(PleyTaskFieldMap.IdProperty, task.Id);
        foreach (var field in fields)
        {
            switch (field)
            {
                case PleyTaskField.Title when map.Title is { } titleKey:
                    note.Set(titleKey, task.Title.Trim());
                    break;
                case PleyTaskField.Status:
                    note.Set(map.Status, PleyTaskValues.WriteStatus(task.Status, note.Text(map.Status)));
                    if (map.DoneCheckbox is { } doneKey) note.SetRaw(doneKey, task.Status == PleyTaskStatus.Done ? "true" : "false");
                    break;
                case PleyTaskField.Due:
                    WriteDue(note, task, map);
                    break;
                case PleyTaskField.Start:
                    SetOrRemove(note, map.Start, task.Start?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    break;
                case PleyTaskField.Scheduled:
                    SetOrRemove(note, map.Scheduled, task.Scheduled?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    break;
                case PleyTaskField.Priority:
                    if (task.Priority == PleyTaskPriority.Normal && note.Property(map.Priority) is null) break;
                    note.Set(map.Priority, PleyTaskValues.WritePriority(task.Priority, note.Text(map.Priority)));
                    break;
                case PleyTaskField.Project:
                {
                    var previous = note.Text(map.Project);
                    var wantsLink = previous is not null && LinkTarget(previous) is not null;
                    SetOrRemove(note, map.Project, string.IsNullOrWhiteSpace(task.Project) ? null : wantsLink ? $"[[{task.Project.Trim()}]]" : task.Project.Trim());
                    break;
                }
                case PleyTaskField.Tags:
                    if (task.Tags.Count == 0) note.Remove(map.Tags);
                    else note.SetList(map.Tags, task.Tags.Select(tag => tag.TrimStart('#')).ToList());
                    break;
                case PleyTaskField.Description:
                {
                    var (_, rest) = SplitBody(note.Body);
                    note.Body = JoinBody(task.Description, rest);
                    break;
                }
                case PleyTaskField.Parent:
                    SetOrRemove(note, map.Parent, task.ParentId is { } parentId && parentLink(parentId) is { } target ? $"[[{target}]]" : null);
                    break;
                case PleyTaskField.Recurrence:
                    SetOrRemove(note, map.Recurrence, task.Recurrence?.Text);
                    break;
                case PleyTaskField.Reminder:
                    SetOrRemove(note, map.Reminder, task.Reminder?.ToLocalTime().ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
                    break;
                case PleyTaskField.Completed:
                    SetOrRemove(note, map.Completed, task.Completed?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    break;
            }
        }
    }

    /// <summary>A new task note.</summary>
    public static MarkdownNote New(PleyTask task, PleyTaskFieldMap map, Func<string, string?> parentLink, DateTimeOffset now)
    {
        var note = MarkdownNote.Create();
        note.Set(PleyTaskFieldMap.IdProperty, task.Id);
        note.Set(map.Status, PleyTaskValues.WriteStatus(task.Status, null));
        var fields = PleyTaskFields.All.Where(field => field is not (PleyTaskField.Status or PleyTaskField.Title or PleyTaskField.Description)).ToList();
        if (map.Title is not null) fields.Insert(0, PleyTaskField.Title);
        var empty = task with { Due = null, DueTime = null, Start = null, Scheduled = null, Priority = PleyTaskPriority.Normal, Project = null, Tags = [], ParentId = null, Recurrence = null, Reminder = null, Completed = null, Title = "" };
        Apply(note, task, fields.Where(field => !PleyTaskFields.Same(empty, task, field)).ToList(), map, parentLink, now);
        note.Set(map.Created, now.LocalDateTime.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
        note.Body = task.Description.Length > 0 ? JoinBody(task.Description, "") : "";
        return note;
    }

    private static void WriteDue(MarkdownNote note, PleyTask task, PleyTaskFieldMap map)
    {
        if (task.Due is not { } day)
        {
            note.Remove(map.Due);
            if (map.DueTime is { } key) note.Remove(key);
            return;
        }
        var date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var time = task.DueTime?.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (map.DueTime is { } timeKey)
        {
            note.Set(map.Due, date);
            if (time is null) note.Remove(timeKey);
            else note.Set(timeKey, time);
        }
        else note.Set(map.Due, time is null ? date : $"{date}T{time}");
    }

    private static void SetOrRemove(MarkdownNote note, string key, string? value)
    {
        if (value is null) note.Remove(key);
        else note.Set(key, value);
    }

    private static bool IsTrue(string text) => text.Trim().ToLowerInvariant() is "true" or "yes" or "oui" or "x" or "1";

    /// <summary>« 2026-12-05 », « 2026-12-05T14:00 », « 2026-12-05 14:00 » → day and time (null when unreadable).</summary>
    public static (DateOnly? Day, TimeOnly? Time) ReadDateTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, null);
        var cleaned = text.Trim().Trim('[', ']');
        if (!BaseExpression.TryParseDate(cleaned, out var date)) return (null, null);
        return (DateOnly.FromDateTime(date.Value), date.HasTime ? TimeOnly.FromDateTime(date.Value) : null);
    }

    public static TimeOnly? ReadTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var cleaned = text.Trim().Replace('h', ':').Replace('H', ':');
        if (cleaned.EndsWith(':')) cleaned += "00";
        return TimeOnly.TryParseExact(cleaned, ["H:mm", "HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
    }

    /// <summary>« [[Note]] », « [[Dossier/Note|alias]] », « [[Note#Titre]] » → « Note »; null when it is not a link.</summary>
    public static string? LinkTarget(string text)
    {
        var match = WikiLink().Match(text.Trim());
        if (!match.Success) return null;
        var target = match.Groups["target"].Value;
        var hash = target.IndexOf('#');
        if (hash >= 0) target = target[..hash];
        if (target.Contains('/')) target = target[(target.LastIndexOf('/') + 1)..];
        if (target.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) target = target[..^3];
        return target.Trim().Length == 0 ? null : target.Trim();
    }

    [GeneratedRegex(@"^\[\[(?<target>[^\]|]+)(?:\|[^\]]*)?\]\]$")]
    private static partial Regex WikiLink();

    /// <summary>A file name for a title: characters Windows or Obsidian refuse are replaced, at most 120 characters.
    /// Null when nothing usable is left.</summary>
    public static string? SafeFileName(string title)
    {
        var builder = new StringBuilder();
        foreach (var character in title.Trim())
        {
            if (character is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' or '#' or '^' or '[' or ']' || char.IsControl(character)) builder.Append(' ');
            else builder.Append(character);
        }
        var name = Spaces().Replace(builder.ToString(), " ").Trim().TrimEnd('.').Trim();
        if (name.Length > 120) name = name[..120].TrimEnd();
        if (name.Length == 0 || name.StartsWith('.')) return null;
        var upper = name.ToUpperInvariant();
        if (upper is "CON" or "PRN" or "AUX" or "NUL" || (upper.Length == 4 && (upper.StartsWith("COM") || upper.StartsWith("LPT")) && char.IsDigit(upper[3]))) name = "_" + name;
        return name;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
