// A repeating task's rule, read from French (« chaque semaine », « tous les 2 jours », « chaque lundi et jeudi »,
// « chaque mois quand terminée ») or from the Obsidian Tasks English rule (« every week », « every 2 days »,
// « every week on Monday, Thursday », « every month when done »). A rule PleyCompanion can't read is kept word for word
// (IsUnderstood false): it is shown and written back unchanged, and completing the task creates no next occurrence.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.PleyTasks;

public enum PleyTaskFrequency
{
    Daily,
    Weekly,
    Monthly,
    Yearly,
}

/// <param name="Text">The rule as written in the file (kept when it is not understood).</param>
public sealed partial record PleyTaskRecurrence(string Text)
{
    public PleyTaskFrequency Frequency { get; init; }

    /// <summary>Every <see cref="Interval"/> days, weeks, months or years (at least 1).</summary>
    public int Interval { get; init; } = 1;

    /// <summary>For a weekly rule, the days it falls on (empty: the due day's weekday).</summary>
    public IReadOnlyList<DayOfWeek> Days { get; init; } = [];

    /// <summary>The next occurrence counts from the day the task was finished, not from its due day (« when done »).</summary>
    public bool WhenDone { get; init; }

    /// <summary>False when the rule could not be read: it is kept as text, and no next occurrence is created.</summary>
    public bool IsUnderstood { get; init; } = true;

    public static PleyTaskRecurrence Daily(int interval = 1) => Make(PleyTaskFrequency.Daily, interval, [], false);
    public static PleyTaskRecurrence Weekly(int interval = 1, params DayOfWeek[] days) => Make(PleyTaskFrequency.Weekly, interval, days, false);
    public static PleyTaskRecurrence Monthly(int interval = 1) => Make(PleyTaskFrequency.Monthly, interval, [], false);
    public static PleyTaskRecurrence Yearly(int interval = 1) => Make(PleyTaskFrequency.Yearly, interval, [], false);

    private static PleyTaskRecurrence Make(PleyTaskFrequency frequency, int interval, IReadOnlyList<DayOfWeek> days, bool whenDone)
    {
        var rule = new PleyTaskRecurrence("") { Frequency = frequency, Interval = Math.Max(1, interval), Days = Ordered(days), WhenDone = whenDone };
        return rule with { Text = rule.ToTasksText() };
    }

    /// <summary>The same rule, counted from the day the task is finished.</summary>
    public PleyTaskRecurrence AfterCompletion() => IsUnderstood ? (this with { WhenDone = true }) with { Text = (this with { WhenDone = true }).ToTasksText() } : this;

    /// <summary>Reads a rule, French or English. Null for an empty text; never throws.</summary>
    public static PleyTaskRecurrence? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var original = text.Trim();
        var words = Normalize(original);
        var whenDone = false;
        foreach (var tail in WhenDoneTails)
        {
            if (words.EndsWith(" " + tail, StringComparison.Ordinal) || words == tail)
            {
                whenDone = true;
                words = words[..^tail.Length].TrimEnd(' ', ',');
                break;
            }
        }

        var match = RulePattern().Match(words);
        if (!match.Success) return new PleyTaskRecurrence(original) { IsUnderstood = false };
        var interval = 1;
        if (match.Groups["n"].Success && !int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out interval))
            return new PleyTaskRecurrence(original) { IsUnderstood = false };
        if (interval is < 1 or > 999) return new PleyTaskRecurrence(original) { IsUnderstood = false };

        var unit = match.Groups["unit"].Value;
        var rest = match.Groups["rest"].Value.Trim();
        PleyTaskFrequency frequency;
        var days = new List<DayOfWeek>();
        if (Day(unit) is { } single)
        {
            frequency = PleyTaskFrequency.Weekly;
            days.Add(single);
        }
        else
        {
            switch (unit)
            {
                case "jour" or "jours" or "day" or "days": frequency = PleyTaskFrequency.Daily; break;
                case "semaine" or "semaines" or "week" or "weeks": frequency = PleyTaskFrequency.Weekly; break;
                case "mois" or "month" or "months": frequency = PleyTaskFrequency.Monthly; break;
                case "an" or "ans" or "annee" or "annees" or "year" or "years": frequency = PleyTaskFrequency.Yearly; break;
                case "weekday" or "weekdays" or "jour ouvre" or "jours ouvres" or "jour de semaine":
                    frequency = PleyTaskFrequency.Weekly;
                    days.AddRange([DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday]);
                    break;
                default: return new PleyTaskRecurrence(original) { IsUnderstood = false };
            }
        }

        if (rest.Length > 0)
        {
            // « on Monday, Thursday », « le lundi et le jeudi », « et jeudi »: only days are understood after the unit.
            var tokens = rest.Replace(",", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(token => token is not ("on" or "le" or "les" or "et" or "and" or "the"))
                .ToList();
            foreach (var token in tokens)
            {
                if (Day(token) is not { } day) return new PleyTaskRecurrence(original) { IsUnderstood = false };
                days.Add(day);
            }
            if (frequency != PleyTaskFrequency.Weekly) return new PleyTaskRecurrence(original) { IsUnderstood = false };
        }

        return new PleyTaskRecurrence(original) { Frequency = frequency, Interval = interval, Days = Ordered(days), WhenDone = whenDone };
    }

    /// <summary>The day of the next occurrence. <paramref name="due"/> is the finished task's due day (or its scheduled
    /// or start day), <paramref name="completedOn"/> the day it was finished. Null when the rule is not understood.</summary>
    public DateOnly? Next(DateOnly? due, DateOnly completedOn)
    {
        if (!IsUnderstood) return null;
        var from = WhenDone || due is null ? completedOn : due.Value;
        switch (Frequency)
        {
            case PleyTaskFrequency.Daily:
                return from.AddDays(Interval);
            case PleyTaskFrequency.Weekly when Days.Count > 0:
            {
                // The next listed weekday after « from »; past the week's last listed day, jump « Interval » weeks.
                var start = from.AddDays(1);
                var weekStart = StartOfWeek(from);
                for (var offset = 0; offset < 7 * (Interval + 1); offset++)
                {
                    var day = start.AddDays(offset);
                    var weeksAway = (StartOfWeek(day).DayNumber - weekStart.DayNumber) / 7;
                    if (weeksAway != 0 && weeksAway % Interval != 0) continue;
                    if (Days.Contains(day.DayOfWeek)) return day;
                }
                return from.AddDays(7 * Interval);
            }
            case PleyTaskFrequency.Weekly:
                return from.AddDays(7 * Interval);
            case PleyTaskFrequency.Monthly:
                return AddMonthsKeepingDay(from, Interval, due?.Day ?? from.Day);
            default:
                return AddMonthsKeepingDay(from, 12 * Interval, due?.Day ?? from.Day);
        }
    }

    /// <summary>The rule in Obsidian Tasks' English (« every 2 weeks on Monday, Thursday when done »).</summary>
    public string ToTasksText()
    {
        if (!IsUnderstood) return Text;
        var builder = new StringBuilder("every ");
        var unit = Frequency switch
        {
            PleyTaskFrequency.Daily => "day",
            PleyTaskFrequency.Weekly => "week",
            PleyTaskFrequency.Monthly => "month",
            _ => "year",
        };
        builder.Append(Interval == 1 ? unit : $"{Interval} {unit}s");
        if (Frequency == PleyTaskFrequency.Weekly && Days.Count > 0)
            builder.Append(" on ").Append(string.Join(", ", Days.Select(day => day.ToString())));
        if (WhenDone) builder.Append(" when done");
        return builder.ToString();
    }

    /// <summary>The rule in French, for the interface (« Toutes les 2 semaines, lundi et jeudi, après chaque fin »).</summary>
    public string ToFrench()
    {
        if (!IsUnderstood) return Text;
        var text = (Frequency, Interval) switch
        {
            (PleyTaskFrequency.Daily, 1) => "Chaque jour",
            (PleyTaskFrequency.Daily, var n) => $"Tous les {n} jours",
            (PleyTaskFrequency.Weekly, 1) => "Chaque semaine",
            (PleyTaskFrequency.Weekly, var n) => $"Toutes les {n} semaines",
            (PleyTaskFrequency.Monthly, 1) => "Chaque mois",
            (PleyTaskFrequency.Monthly, var n) => $"Tous les {n} mois",
            (_, 1) => "Chaque année",
            (_, var n) => $"Tous les {n} ans",
        };
        if (Frequency == PleyTaskFrequency.Weekly && Days.Count > 0)
        {
            var names = Days.Select(FrenchDay).ToList();
            text += ", " + (names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " et " + names[^1]);
        }
        if (WhenDone) text += ", à partir de la fin";
        return text;
    }

    public static string FrenchDay(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "lundi",
        DayOfWeek.Tuesday => "mardi",
        DayOfWeek.Wednesday => "mercredi",
        DayOfWeek.Thursday => "jeudi",
        DayOfWeek.Friday => "vendredi",
        DayOfWeek.Saturday => "samedi",
        _ => "dimanche",
    };

    private static readonly string[] WhenDoneTails = ["when done", "quand terminee", "quand termine", "a partir de la fin", "apres la fin", "apres chaque fin"];

    private static DayOfWeek? Day(string word) => word.TrimEnd('s') switch
    {
        "lundi" or "monday" or "mon" => DayOfWeek.Monday,
        "mardi" or "tuesday" or "tue" => DayOfWeek.Tuesday,
        "mercredi" or "wednesday" or "wed" => DayOfWeek.Wednesday,
        "jeudi" or "thursday" or "thu" => DayOfWeek.Thursday,
        "vendredi" or "friday" or "fri" => DayOfWeek.Friday,
        "samedi" or "saturday" or "sat" => DayOfWeek.Saturday,
        "dimanche" or "sunday" or "sun" => DayOfWeek.Sunday,
        _ => null,
    };

    private static IReadOnlyList<DayOfWeek> Ordered(IEnumerable<DayOfWeek> days) =>
        days.Distinct().OrderBy(day => ((int)day + 6) % 7).ToList();

    private static DateOnly StartOfWeek(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private static DateOnly AddMonthsKeepingDay(DateOnly from, int months, int wantedDay)
    {
        var first = new DateOnly(from.Year, from.Month, 1).AddMonths(months);
        return new DateOnly(first.Year, first.Month, Math.Min(wantedDay, DateTime.DaysInMonth(first.Year, first.Month)));
    }

    /// <summary>Lower case, no accents, one space between words.</summary>
    internal static string Normalize(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark) builder.Append(character);
        return Spaces().Replace(builder.ToString().Normalize(NormalizationForm.FormC), " ").Trim();
    }

    // « every 2 weeks on monday », « chaque semaine », « tous les 3 jours », « toutes les 2 semaines le lundi »,
    // « chaque lundi », « every monday », « every weekday », « chaque jour ouvre », « tous les ans ».
    [GeneratedRegex(@"^(?:every|chaque|tous les|toutes les|tou(?:te)?s les)\s+(?:(?<n>\d+)\s+)?(?<unit>jours? ouvres?|jour de semaine|weekdays?|[a-z]+)(?<rest>.*)$")]
    private static partial Regex RulePattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
