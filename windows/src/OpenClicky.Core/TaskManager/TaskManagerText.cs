// The Pley Tasks manager's words and field input (lot 2), kept out of the window so they are tested: how a due day reads
// (« Aujourd’hui 14:00 », « Demain », « En retard · 3 déc. »), how the person types a day, an hour and tags in the
// detail panel (« 05/12 », « 5/12/2027 », « demain », « 14h30 », « perso, #travail »), and the reminder choices
// (« À l’échéance », « 15 min avant », « 1 h avant », « La veille à 18 h »). French only; never throws.
//
// The model itself (PleyTask, its words for statuses and priorities) belongs to Core/PleyTasks (lot 1): nothing of it
// is copied here.

using System.Globalization;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.TaskManager;

public static class TaskManagerText
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>The due day as the list shows it, or null when the task has none.</summary>
    public static string? Due(PleyTask task, DateTime now)
    {
        if (task.Due is not { } due) return null;
        var day = Day(due, DateOnly.FromDateTime(now));
        var text = task.DueTime is { } time ? $"{day} {Time(time)}" : day;
        return task.IsOverdue(now) && due < DateOnly.FromDateTime(now) ? $"En retard · {text}" : text;
    }

    /// <summary>« Aujourd’hui », « Demain », « Hier », the weekday within the coming week (« lundi »), else « 8 déc. »
    /// (« 8 déc. 2027 » in another year).</summary>
    public static string Day(DateOnly day, DateOnly today)
    {
        var difference = day.DayNumber - today.DayNumber;
        if (difference == 0) return "Aujourd’hui";
        if (difference == 1) return "Demain";
        if (difference == -1) return "Hier";
        if (difference is > 1 and < 7) return Capitalize(day.ToString("dddd", French));
        var text = day.ToString("d MMM", French);
        return day.Year == today.Year ? text : $"{text} {day.Year}";
    }

    public static string Time(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The day as the detail field shows it: « 05/12/2026 », empty for none.</summary>
    public static string DateField(DateOnly? day) => day?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "";

    /// <summary>Reads a day typed in the detail panel: empty (none), « aujourd’hui », « demain », « après-demain », a
    /// weekday (« lundi », the next one, today excluded), « 5/12 » (this year, or next year when already past by more
    /// than a month), « 05/12/2026 », « 5-12-26 », « 2026-12-05 ». False when it can't be read.</summary>
    public static bool TryParseDate(string? text, DateOnly today, out DateOnly? day)
    {
        day = null;
        var words = Normalize(text);
        if (words.Length == 0) return true;
        switch (words)
        {
            case "aujourd'hui" or "aujourdhui" or "auj":
                day = today;
                return true;
            case "demain":
                day = today.AddDays(1);
                return true;
            case "apres-demain" or "apres demain":
                day = today.AddDays(2);
                return true;
        }
        if (Weekday(words) is { } weekday)
        {
            var ahead = ((int)weekday - (int)today.DayOfWeek + 7) % 7;
            day = today.AddDays(ahead == 0 ? 7 : ahead);
            return true;
        }
        if (DateOnly.TryParseExact(words, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso))
        {
            day = iso;
            return true;
        }
        var parts = words.Split(['/', '-', '.', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 3 || !parts.All(part => part.All(char.IsAsciiDigit))) return false;
        if (!int.TryParse(parts[0], out var dayOfMonth) || !int.TryParse(parts[1], out var month)) return false;
        int year;
        if (parts.Length == 3)
        {
            if (!int.TryParse(parts[2], out year)) return false;
            if (parts[2].Length <= 2) year += 2000;
        }
        else
        {
            year = today.Year;
            if (IsValid(year, month, dayOfMonth) && new DateOnly(year, month, dayOfMonth).AddMonths(1) < today) year++;
        }
        if (!IsValid(year, month, dayOfMonth)) return false;
        day = new DateOnly(year, month, dayOfMonth);
        return true;
    }

    /// <summary>Reads an hour: empty (none), « 14:30 », « 14h30 », « 14h », « 9 h 05 », « 9.05 ». False otherwise.</summary>
    public static bool TryParseTime(string? text, out TimeOnly? time)
    {
        time = null;
        var words = Normalize(text).Replace(" ", "", StringComparison.Ordinal);
        if (words.Length == 0) return true;
        var parts = words.Split([':', 'h', '.'], StringSplitOptions.None);
        if (parts.Length is < 1 or > 2 || parts[0].Length is 0 or > 2 || !parts.All(part => part.All(char.IsAsciiDigit))) return false;
        var hours = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var minutes = parts.Length == 2 && parts[1].Length > 0 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
        if (parts.Length == 2 && parts[1].Length is 1 or > 2) return false;
        if (parts.Length == 1 && !words.EndsWith('h') && words.Length > 2) return false;
        if (hours > 23 || minutes > 59) return false;
        time = new TimeOnly(hours, minutes);
        return true;
    }

    /// <summary>Tags typed as « perso, #travail  maison/courses »: without « # », trimmed, each once (first spelling kept).</summary>
    public static IReadOnlyList<string> ParseTags(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var tags = new List<string>();
        foreach (var raw in text.Split([',', ';', ' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            var tag = raw.Trim().TrimStart('#').Trim();
            if (tag.Length == 0 || tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) continue;
            tags.Add(tag);
        }
        return tags;
    }

    public static string TagsField(IReadOnlyList<string> tags) => string.Join(", ", tags);

    /// <summary>The reminder choices of the detail panel. « Custom » keeps the reminder already in the file.</summary>
    public enum ReminderChoice
    {
        None,
        AtDue,
        FifteenMinutesBefore,
        OneHourBefore,
        DayBeforeEvening,
        Custom,
    }

    public static IReadOnlyList<(ReminderChoice Choice, string Label)> ReminderChoices { get; } =
    [
        (ReminderChoice.None, "Aucun rappel"),
        (ReminderChoice.AtDue, "À l’échéance"),
        (ReminderChoice.FifteenMinutesBefore, "15 min avant"),
        (ReminderChoice.OneHourBefore, "1 h avant"),
        (ReminderChoice.DayBeforeEvening, "La veille à 18 h"),
    ];

    /// <summary>The moment a reminder choice gives for a due day and hour (9 h when the task has no hour), in the local
    /// offset of that moment. Null for none, or when the task has no due day.</summary>
    public static DateTimeOffset? Reminder(ReminderChoice choice, DateOnly? due, TimeOnly? dueTime, TimeZoneInfo? zone = null)
    {
        if (choice is ReminderChoice.None or ReminderChoice.Custom || due is not { } day) return null;
        var at = day.ToDateTime(dueTime ?? new TimeOnly(9, 0));
        var local = choice switch
        {
            ReminderChoice.FifteenMinutesBefore => at.AddMinutes(-15),
            ReminderChoice.OneHourBefore => at.AddHours(-1),
            ReminderChoice.DayBeforeEvening => day.AddDays(-1).ToDateTime(new TimeOnly(18, 0)),
            _ => at,
        };
        return new DateTimeOffset(local, (zone ?? TimeZoneInfo.Local).GetUtcOffset(local));
    }

    /// <summary>Which choice a task's reminder matches (None, one of the presets, or Custom).</summary>
    public static ReminderChoice ChoiceOf(DateTimeOffset? reminder, DateOnly? due, TimeOnly? dueTime, TimeZoneInfo? zone = null)
    {
        if (reminder is not { } value) return ReminderChoice.None;
        foreach (var (choice, _) in ReminderChoices)
        {
            if (Reminder(choice, due, dueTime, zone) is { } preset && preset.UtcDateTime == value.UtcDateTime) return choice;
        }
        return ReminderChoice.Custom;
    }

    /// <summary>« Le 5 déc. à 13:45 » for a reminder that matches no preset.</summary>
    public static string CustomReminder(DateTimeOffset reminder, DateTime now)
    {
        var local = reminder.LocalDateTime;
        return $"{Day(DateOnly.FromDateTime(local), DateOnly.FromDateTime(now))} à {Time(TimeOnly.FromDateTime(local))}";
    }

    /// <summary>« 3 tâches », « 1 tâche », « Aucune tâche ».</summary>
    public static string Count(int count) => count switch
    {
        0 => "Aucune tâche",
        1 => "1 tâche",
        _ => $"{count} tâches",
    };

    private static bool IsValid(int year, int month, int day) =>
        year is >= 1900 and <= 2200 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month);

    private static DayOfWeek? Weekday(string words) => words switch
    {
        "lundi" => DayOfWeek.Monday,
        "mardi" => DayOfWeek.Tuesday,
        "mercredi" => DayOfWeek.Wednesday,
        "jeudi" => DayOfWeek.Thursday,
        "vendredi" => DayOfWeek.Friday,
        "samedi" => DayOfWeek.Saturday,
        "dimanche" => DayOfWeek.Sunday,
        _ => null,
    };

    private static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var lowered = text.Trim().ToLowerInvariant().Replace('’', '\'').Replace("é", "e", StringComparison.Ordinal).Replace("è", "e", StringComparison.Ordinal);
        return string.Join(' ', lowered.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], French) + text[1..];
}
