// Pley Tasks (0.14): dates and times said or typed in French, read on this PC (« demain à 14h », « lundi prochain »,
// « le 12 décembre », « dans 2 heures », « ce soir », « à la semaine prochaine »). Used by the spoken and typed task
// commands (reporter, rappeler, ajouter) and by quick add. Pure: the clock is given, nothing is read from the system.
//
// Rules:
// - A time without a day is today when it is still to come, tomorrow otherwise (« à 9h » said at 10 h → demain 9 h).
// - A weekday is the next one, never today (« lundi » said on a Monday → the Monday after); « ce lundi » is today's
//   or the coming one.
// - « le 12 » is this month's 12th, or next month's when it has passed; a date without a year that has passed is next year's.
// - « ce matin » 9 h, « cet après-midi » 14 h, « ce soir » 19 h, « demain matin » 9 h (only when no hour is said).
// - Nothing else is guessed: an expression it does not know is left in the text.

using System.Globalization;
using System.Text.RegularExpressions;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.TaskAssistant;

/// <summary>A day, and an hour when one was said.</summary>
public sealed record TaskMoment(DateOnly Date, TimeOnly? Time)
{
    /// <summary>The local date and time (midnight when no hour was said).</summary>
    public DateTime At => Date.ToDateTime(Time ?? TimeOnly.MinValue);

    /// <summary>« demain à 14 h », « lundi 8 décembre », « aujourd’hui » — for the spoken sentence.</summary>
    public string Describe(DateTime now) => TaskWhen.Describe(Date, Time, now);
}

/// <summary>The text with the date taken out (« Appeler Marc ») and the moment found, if any.</summary>
public sealed record TaskWhenSplit(string Rest, TaskMoment? Moment);

public static partial class TaskWhen
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    private const string Before = @"(?<![\p{L}\d])";
    private const string After = @"(?![\p{L}\d])";
    private const string Numbers = @"\d{1,3}|un|une|deux|trois|quatre|cinq|six|sept|huit|neuf|dix|onze|douze|quinze|vingt|trente|quarante-cinq|quarante cinq";
    private const string Months = "janvier|fevrier|mars|avril|mai|juin|juillet|aout|septembre|octobre|novembre|decembre";
    private const string Weekdays = "lundi|mardi|mercredi|jeudi|vendredi|samedi|dimanche";
    private const string DayLead = @"(?:(?:pour|a|au|en|d'ici|avant|des|jusqu'a|jusqu'au)\s+)?";

    // Run on NoteSearch.Fold(text): lower case, no accents, same length, so a match indexes the original text.
    [GeneratedRegex(Before + DayLead + "(?:" +
        @"(?<aftertomorrow>apres[- ]demain)" +
        @"|(?<tomorrow>demain)(?:\s+(?<tomorrowpart>matin|apres[- ]midi|soir))?" +
        @"|(?<today>aujourd'hui|aujourd hui|ce jour)" +
        @"|(?<part>ce matin|cet apres[- ]midi|ce soir|cette nuit)" +
        @"|(?<nextweek>la semaine prochaine)" +
        @"|(?<weekend>ce week-?end)" +
        @"|(?<endweek>(?:la\s+)?fin de (?:la\s+)?semaine)" +
        @"|(?<endmonth>(?:la\s+)?fin (?:du|de) mois)" +
        @"|dans\s+(?<halfhour>une demi-heure|une demi heure|un quart d'heure)" +
        @"|dans\s+(?<n>" + Numbers + @")\s+(?<unit>minutes?|min|heures?|h|jours?|semaines?|mois)" +
        @"|(?:le\s+)?(?<dd>\d{1,2}|1er|premier)\s+(?<month>" + Months + @")(?:\s+(?<yyyy>\d{4}))?" +
        @"|(?:le\s+)?(?<sd>\d{1,2})/(?<sm>\d{1,2})(?:/(?<sy>\d{2}|\d{4}))?" +
        @"|(?<thisday>ce|cette)\s+(?<thisweekday>" + Weekdays + ")" +
        @"|(?:le\s+)?(?<weekday>" + Weekdays + @")(?:\s+(?<next>prochain|d'apres))?" +
        @"|le\s+(?<donly>\d{1,2}|1er)(?![\d/:h])" +
        ")" + After)]
    private static partial Regex DayPattern();

    [GeneratedRegex(Before + @"(?:(?:a|vers|pour|avant|des|jusqu'a)\s+)?(?:" +
        @"(?<h>\d{1,2})\s*(?:h|heures?)\s*(?<m>\d{2})?(?:\s+et\s+(?<frac>demie|quart))?" +
        @"|(?<hc>\d{1,2}):(?<mc>\d{2})" +
        @"|(?<noon>midi|minuit)(?:\s+et\s+(?<noonfrac>demie|demi|quart))?" +
        @"|(?<hw>une|deux|trois|quatre|cinq|six|sept|huit|neuf|dix|onze)\s+heures?(?:\s+et\s+(?<wfrac>demie|quart))?" +
        ")" + After)]
    private static partial Regex TimePattern();

    /// <summary>The date and the time in <paramref name="text"/>, or null when it holds none.</summary>
    public static TaskMoment? Find(string text, DateTime now) => Split(text, now).Moment;

    /// <summary>Takes the date and the time out of <paramref name="text"/> (« Appeler Marc demain à 14h » → « Appeler Marc »).</summary>
    public static TaskWhenSplit Split(string? text, DateTime now)
    {
        var original = text ?? "";
        if (Locate(original, now) is not { } found) return new(original.Trim(), null);
        return new(Remove(original, found.Spans), found.Moment);
    }

    /// <summary>The moment in <paramref name="text"/> and where its words are (one span for the day, one for the hour).</summary>
    public static (TaskMoment Moment, IReadOnlyList<(int Start, int Length)> Spans)? Locate(string? text, DateTime now)
    {
        var original = text ?? "";
        if (original.Length == 0 || original.Length > 2000) return null;
        var folded = NoteSearch.Fold(original);
        var day = DayPattern().Match(folded);
        // The hour is looked for outside the day's words, so « dans 2 heures » is not read twice.
        Match? time = null;
        foreach (Match candidate in TimePattern().Matches(folded))
        {
            if (day.Success && candidate.Index < day.Index + day.Length && candidate.Index + candidate.Length > day.Index) continue;
            time = candidate;
            break;
        }
        if (!day.Success && time is null) return null;

        DateOnly? date = null;
        TimeOnly? at = null;
        if (day.Success) (date, at) = ReadDay(day, now);
        var dayUnderstood = date is not null || at is not null;
        if (time is not null && ReadTime(time) is { } spokenTime) at = spokenTime;
        else time = null;
        if (date is null && at is null) return null;

        var today = DateOnly.FromDateTime(now);
        date ??= at is { } onlyTime && onlyTime.ToTimeSpan() <= now.TimeOfDay ? today.AddDays(1) : today;

        var spans = new List<(int Start, int Length)>();
        if (dayUnderstood) spans.Add((day.Index, day.Length));
        if (time is not null) spans.Add((time.Index, time.Length));
        return (new TaskMoment(date.Value, at), spans);
    }

    /// <summary>A whole phrase that is only a moment (« demain », « à 15h »); null when anything else is said.</summary>
    public static TaskMoment? ParseWhole(string? text, DateTime now)
    {
        var split = Split(text, now);
        return split.Moment is not null && split.Rest.Trim(' ', ',', '.', '!', '?').Length == 0 ? split.Moment : null;
    }

    private static (DateOnly? Date, TimeOnly? Time) ReadDay(Match day, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var groups = day.Groups;
        if (groups["aftertomorrow"].Success) return (today.AddDays(2), null);
        if (groups["tomorrow"].Success) return (today.AddDays(1), PartOfDay(groups["tomorrowpart"].Value));
        if (groups["today"].Success) return (today, null);
        if (groups["part"].Success) return (today, PartOfDay(groups["part"].Value));
        if (groups["nextweek"].Success) return (NextWeekday(today, DayOfWeek.Monday, strictlyAfter: true), null);
        if (groups["weekend"].Success) return (NextWeekday(today, DayOfWeek.Saturday, strictlyAfter: false), null);
        if (groups["endweek"].Success) return (NextWeekday(today, DayOfWeek.Friday, strictlyAfter: false), null);
        if (groups["endmonth"].Success) return (new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month)), null);
        if (groups["halfhour"].Success)
        {
            var later = now.AddMinutes(groups["halfhour"].Value.Contains("quart") ? 15 : 30);
            return (DateOnly.FromDateTime(later), TimeOnly.FromDateTime(later));
        }
        if (groups["unit"].Success && Number(groups["n"].Value) is { } count and > 0)
        {
            var unit = groups["unit"].Value;
            if (unit.StartsWith("min", StringComparison.Ordinal) || unit.StartsWith('h'))
            {
                var later = unit.StartsWith('h') ? now.AddHours(Math.Min(count, 24 * 31)) : now.AddMinutes(Math.Min(count, 60 * 24 * 31));
                return (DateOnly.FromDateTime(later), TimeOnly.FromDateTime(later));
            }
            if (unit.StartsWith('j')) return (today.AddDays(Math.Min(count, 3660)), null);
            if (unit.StartsWith('s')) return (today.AddDays(7 * Math.Min(count, 520)), null);
            return (today.AddMonths(Math.Min(count, 120)), null);
        }
        if (groups["month"].Success)
        {
            var dayOfMonth = DayNumber(groups["dd"].Value);
            var month = Array.IndexOf(Months.Split('|'), groups["month"].Value) + 1;
            int? year = groups["yyyy"].Success ? int.Parse(groups["yyyy"].Value, CultureInfo.InvariantCulture) : null;
            return (CalendarDate(today, dayOfMonth, month, year), null);
        }
        if (groups["sd"].Success)
        {
            var dayOfMonth = int.Parse(groups["sd"].Value, CultureInfo.InvariantCulture);
            var month = int.Parse(groups["sm"].Value, CultureInfo.InvariantCulture);
            int? year = groups["sy"].Success ? int.Parse(groups["sy"].Value, CultureInfo.InvariantCulture) : null;
            if (year is < 100) year += 2000;
            return (CalendarDate(today, dayOfMonth, month, year), null);
        }
        if (groups["thisweekday"].Success) return (NextWeekday(today, Weekday(groups["thisweekday"].Value), strictlyAfter: false), null);
        if (groups["weekday"].Success)
        {
            var next = NextWeekday(today, Weekday(groups["weekday"].Value), strictlyAfter: true);
            // « lundi d’après » / « mardi prochain » said early in the week still means the coming one, as people use it.
            return (next, null);
        }
        if (groups["donly"].Success)
        {
            var dayOfMonth = DayNumber(groups["donly"].Value);
            if (dayOfMonth is < 1 or > 31) return (null, null);
            var month = new DateOnly(today.Year, today.Month, 1);
            for (var tries = 0; tries < 3; tries++, month = month.AddMonths(1))
            {
                if (dayOfMonth > DateTime.DaysInMonth(month.Year, month.Month)) continue;
                var candidate = new DateOnly(month.Year, month.Month, dayOfMonth);
                if (candidate >= today) return (candidate, null);
            }
            return (null, null);
        }
        return (null, null);
    }

    private static TimeOnly? ReadTime(Match time)
    {
        var groups = time.Groups;
        int hour, minute = 0;
        string fraction;
        if (groups["h"].Success)
        {
            hour = int.Parse(groups["h"].Value, CultureInfo.InvariantCulture);
            if (groups["m"].Success) minute = int.Parse(groups["m"].Value, CultureInfo.InvariantCulture);
            fraction = groups["frac"].Value;
        }
        else if (groups["hc"].Success)
        {
            hour = int.Parse(groups["hc"].Value, CultureInfo.InvariantCulture);
            minute = int.Parse(groups["mc"].Value, CultureInfo.InvariantCulture);
            fraction = "";
        }
        else if (groups["noon"].Success)
        {
            hour = groups["noon"].Value == "midi" ? 12 : 0;
            fraction = groups["noonfrac"].Value;
        }
        else if (groups["hw"].Success && Number(groups["hw"].Value) is { } wordHour)
        {
            hour = wordHour;
            fraction = groups["wfrac"].Value;
        }
        else return null;
        if (fraction.StartsWith("demi", StringComparison.Ordinal) && minute == 0) minute = 30;
        else if (fraction == "quart" && minute == 0) minute = 15;
        if (hour == 24 && minute == 0) hour = 0;
        if (hour is < 0 or > 23 || minute is < 0 or > 59) return null;
        return new TimeOnly(hour, minute);
    }

    private static TimeOnly? PartOfDay(string part) => part switch
    {
        "" => null,
        _ when part.EndsWith("matin", StringComparison.Ordinal) => new TimeOnly(9, 0),
        _ when part.Contains("midi", StringComparison.Ordinal) => new TimeOnly(14, 0),
        _ when part.EndsWith("soir", StringComparison.Ordinal) => new TimeOnly(19, 0),
        _ when part.EndsWith("nuit", StringComparison.Ordinal) => new TimeOnly(22, 0),
        _ => null,
    };

    private static DateOnly? CalendarDate(DateOnly today, int day, int month, int? year)
    {
        if (month is < 1 or > 12 || day < 1) return null;
        var wantedYear = year ?? today.Year;
        if (wantedYear is < 2000 or > 2200 || day > DateTime.DaysInMonth(wantedYear, month)) return null;
        var date = new DateOnly(wantedYear, month, day);
        if (year is null && date < today)
        {
            if (day > DateTime.DaysInMonth(wantedYear + 1, month)) return null;
            date = new DateOnly(wantedYear + 1, month, day);
        }
        return date;
    }

    private static DateOnly NextWeekday(DateOnly from, DayOfWeek wanted, bool strictlyAfter)
    {
        var days = ((int)wanted - (int)from.DayOfWeek + 7) % 7;
        if (days == 0 && strictlyAfter) days = 7;
        return from.AddDays(days);
    }

    private static DayOfWeek Weekday(string name) => name switch
    {
        "lundi" => DayOfWeek.Monday,
        "mardi" => DayOfWeek.Tuesday,
        "mercredi" => DayOfWeek.Wednesday,
        "jeudi" => DayOfWeek.Thursday,
        "vendredi" => DayOfWeek.Friday,
        "samedi" => DayOfWeek.Saturday,
        _ => DayOfWeek.Sunday,
    };

    private static int DayNumber(string text) => text is "1er" or "premier" ? 1 : int.TryParse(text, CultureInfo.InvariantCulture, out var day) ? day : 0;

    /// <summary>« 3 », « trois », « une » → 3, 3, 1.</summary>
    public static int? Number(string text) => text.Trim() switch
    {
        "un" or "une" => 1,
        "deux" => 2,
        "trois" => 3,
        "quatre" => 4,
        "cinq" => 5,
        "six" => 6,
        "sept" => 7,
        "huit" => 8,
        "neuf" => 9,
        "dix" => 10,
        "onze" => 11,
        "douze" => 12,
        "quinze" => 15,
        "vingt" => 20,
        "trente" => 30,
        "quarante-cinq" or "quarante cinq" => 45,
        var digits when int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) => number,
        _ => null,
    };

    /// <summary>The text without these spans, its spaces and edge punctuation tidied.</summary>
    public static string Remove(string original, IEnumerable<(int Start, int Length)> spans)
    {
        var text = original;
        foreach (var (start, length) in spans.OrderByDescending(span => span.Start)) text = text.Remove(start, length);
        text = Spaces().Replace(text, " ").Trim();
        return text.Trim(' ', ',', ';', '-', ':').Trim();
    }

    [GeneratedRegex(@"\s{2,}|\s+(?=[,.;:!?])")]
    private static partial Regex Spaces();

    /// <summary>« aujourd’hui à 14 h », « demain », « lundi 8 décembre à 9 h 30 », « le 12 janvier 2028 ».</summary>
    public static string Describe(DateOnly date, TimeOnly? time, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var days = date.DayNumber - today.DayNumber;
        var day = days switch
        {
            0 => "aujourd’hui",
            1 => "demain",
            2 => "après-demain",
            -1 => "hier",
            (> 2 and < 7) or (< -1 and > -7) => date.ToString("dddd d MMMM", French),
            _ when date.Year == today.Year => "le " + date.ToString("d MMMM", French),
            _ => "le " + date.ToString("d MMMM yyyy", French),
        };
        return time is { } at ? $"{day} à {Hour(at)}" : day;
    }

    /// <summary>« 14 h », « 9 h 30 ».</summary>
    public static string Hour(TimeOnly time) => time.Minute == 0 ? $"{time.Hour} h" : $"{time.Hour} h {time.Minute:00}";
}
