// Pley Tasks (0.14): quick add, the one line typed in the manager, the notch or Alt + Espace, or said after « ajoute une
// tâche », read on this PC:
//
//   « Appeler Marc demain 14h #perso !haute »        → « Appeler Marc », demain 14 h, étiquette perso, priorité haute
//   « Payer le loyer le 5 chaque mois +Maison »       → « Payer le loyer », le 5, tous les mois, projet Maison
//   « Envoyer le devis vendredi rappel jeudi 9h »     → « Envoyer le devis », vendredi, rappel jeudi à 9 h
//
// Markers: « #étiquette », « +Projet » (or « projet: Nom »), « !urgente », « !haute », « !moyenne », « !basse »
// (« !!! », « !! », « ! » too), « rappel <moment> », and a repeat rule PleyTaskRecurrence understands (« chaque lundi »,
// « tous les 2 jours », « toutes les semaines »). The date and the hour are read by TaskWhen. Whatever is left is the
// title. Nothing is guessed: a word it does not know stays in the title.

using System.Text.RegularExpressions;
using OpenClicky.Core.Notes;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.TaskAssistant;

public static partial class TaskQuickAdd
{
    /// <summary>Longest title kept (a pasted paragraph is cut, the rest goes to the description).</summary>
    public const int MaximumTitleLength = 200;

    [GeneratedRegex(@"(?<![\p{L}\d&])#(?<tag>[\p{L}\d][\p{L}\d_\-/]{0,60})")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"(?<![\p{L}\d])\+(?<project>[\p{L}\d][\p{L}\d_\-]{0,60})|(?<![\p{L}\d])projet\s*:\s*(?<named>[^#!+,;]{1,60}?)(?=\s*(?:[#!+,;]|$))", RegexOptions.IgnoreCase)]
    private static partial Regex ProjectPattern();

    [GeneratedRegex(@"(?<![\p{L}\d!])(?:!(?<word>urgente?|haute?|importante?|moyenne?|normale?|basse?|faible)|(?<marks>!{1,3})(?=\s|$)|priorite\s+(?<word>urgente?|haute?|importante?|moyenne?|normale?|basse?|faible))(?![\p{L}\d])")]
    private static partial Regex PriorityPattern();

    [GeneratedRegex(@"(?<![\p{L}\d])(?:chaque|tous les|toutes les|every)\s+(?:\d{1,3}\s+)?(?:jours ouvres|jour ouvre|jours?|semaines?|mois|ans?|annees?|days?|weeks?|months?|years?|lundis?|mardis?|mercredis?|jeudis?|vendredis?|samedis?|dimanches?)(?:\s*(?:,|et)\s*(?:le\s+)?(?:lundi|mardi|mercredi|jeudi|vendredi|samedi|dimanche)s?)*(?:\s*,?\s*quand (?:elle est )?terminee)?(?![\p{L}\d])")]
    private static partial Regex RecurrencePattern();

    [GeneratedRegex(@"(?<![\p{L}\d])(?:avec\s+(?:un\s+)?)?rappel\s+")]
    private static partial Regex ReminderPattern();

    /// <summary>
    /// The draft of the task in <paramref name="text"/>, or null when nothing is left for a title. The hour and the
    /// reminder are local times of <paramref name="now"/>'s clock; <paramref name="zone"/> (the PC's, by default the
    /// offset of <paramref name="now"/>) gives a reminder its offset, so one after a change of daylight saving time is right.
    /// </summary>
    public static PleyTaskDraft? Parse(string? text, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var original = (text ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (original.Length == 0) return null;
        if (original.Length > 2000) original = original[..2000];
        var clock = now.DateTime;
        var spans = new List<(int Start, int Length)>();
        var folded = NoteSearch.Fold(original);

        var tags = new List<string>();
        foreach (Match match in TagPattern().Matches(original))
        {
            var tag = match.Groups["tag"].Value.TrimEnd('-', '/', '_');
            if (tag.Length > 0 && !tag.All(char.IsDigit) && !tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) tags.Add(tag);
            if (tag.Length > 0 && !tag.All(char.IsDigit)) spans.Add((match.Index, match.Length));
        }

        string? project = null;
        if (ProjectPattern().Match(original) is { Success: true } projectMatch)
        {
            project = (projectMatch.Groups["project"].Success ? projectMatch.Groups["project"].Value : projectMatch.Groups["named"].Value).Trim();
            if (project.Length == 0) project = null;
            else spans.Add((projectMatch.Index, projectMatch.Length));
        }

        var priority = PleyTaskPriority.Normal;
        if (PriorityPattern().Match(folded) is { Success: true } priorityMatch)
        {
            priority = priorityMatch.Groups["marks"].Success
                ? priorityMatch.Groups["marks"].Length switch { 3 => PleyTaskPriority.Highest, 2 => PleyTaskPriority.High, _ => PleyTaskPriority.Medium }
                : Priority(priorityMatch.Groups["word"].Value);
            spans.Add((priorityMatch.Index, priorityMatch.Length));
        }

        PleyTaskRecurrence? recurrence = null;
        if (RecurrencePattern().Match(folded) is { Success: true } repeat)
        {
            var phrase = original.Substring(repeat.Index, repeat.Length);
            var rule = PleyTaskRecurrence.Parse(phrase) ?? PleyTaskRecurrence.Parse(Singular(phrase));
            if (rule is { IsUnderstood: false }) rule = PleyTaskRecurrence.Parse(Singular(phrase));
            if (rule is { IsUnderstood: true })
            {
                recurrence = rule;
                spans.Add((repeat.Index, repeat.Length));
            }
        }

        // The reminder's moment is read before the due date, from the words that follow « rappel ».
        DateTimeOffset? reminder = null;
        var masked = Mask(original, spans);
        if (ReminderPattern().Match(NoteSearch.Fold(masked)) is { Success: true } reminderWord)
        {
            var after = reminderWord.Index + reminderWord.Length;
            if (TaskWhen.Locate(masked[after..], clock) is { } found && found.Spans.Min(span => span.Start) == 0)
            {
                reminder = At(found.Moment.Date, found.Moment.Time ?? new TimeOnly(9, 0), now, zone);
                spans.Add((reminderWord.Index, reminderWord.Length));
                foreach (var (start, length) in found.Spans) spans.Add((after + start, length));
            }
        }

        DateOnly? due = null;
        TimeOnly? dueTime = null;
        masked = Mask(original, spans);
        if (TaskWhen.Locate(masked, clock) is { } moment)
        {
            due = moment.Moment.Date;
            dueTime = moment.Moment.Time;
            spans.AddRange(moment.Spans);
        }

        var title = TaskWhen.Remove(Mask(original, spans), []);
        title = Spaces().Replace(title, " ").Trim(' ', ',', ';', ':', '-', '.').Trim();
        if (title.Length == 0) return null;
        var description = "";
        if (title.Length > MaximumTitleLength)
        {
            var cut = title.LastIndexOf(' ', MaximumTitleLength);
            if (cut < MaximumTitleLength / 2) cut = MaximumTitleLength;
            description = title[cut..].Trim();
            title = title[..cut].Trim() + "…";
        }
        return new PleyTaskDraft
        {
            Title = TaskVoiceCommands.Capitalize(title),
            Due = due,
            DueTime = dueTime,
            Priority = priority,
            Project = project,
            Tags = tags,
            Recurrence = recurrence,
            Reminder = reminder,
            Description = description,
        };
    }

    /// <summary>A local day and hour as a moment, with the offset the PC will have then.</summary>
    public static DateTimeOffset At(DateOnly date, TimeOnly time, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var local = date.ToDateTime(time);
        var offset = zone?.GetUtcOffset(local) ?? now.Offset;
        return new DateTimeOffset(local, offset);
    }

    private static PleyTaskPriority Priority(string word) => word.TrimEnd('e') switch
    {
        "urgent" => PleyTaskPriority.Highest,
        "haut" or "important" => PleyTaskPriority.High,
        "moyenn" => PleyTaskPriority.Medium,
        "bass" or "faibl" => PleyTaskPriority.Low,
        _ => PleyTaskPriority.Normal,
    };

    /// <summary>« tous les lundis » → « tous les lundi », read by PleyTaskRecurrence.</summary>
    private static string Singular(string phrase) => DayPlural().Replace(phrase, "${day}");

    [GeneratedRegex(@"(?<day>lundi|mardi|mercredi|jeudi|vendredi|samedi|dimanche)s\b", RegexOptions.IgnoreCase)]
    private static partial Regex DayPlural();

    /// <summary>The text with these spans blanked by spaces: indexes stay the same for the next reading.</summary>
    private static string Mask(string original, List<(int Start, int Length)> spans)
    {
        var characters = original.ToCharArray();
        foreach (var (start, length) in spans)
            for (var i = start; i < start + length && i < characters.Length; i++) characters[i] = ' ';
        return new string(characters);
    }

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
