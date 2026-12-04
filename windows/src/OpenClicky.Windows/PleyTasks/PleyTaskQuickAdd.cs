// The quick add field's French reading (« Appeler Marc demain 14h #perso !haute ») belongs to lot 4
// (OpenClicky.Core.TaskAssistant.TaskQuickAdd.Parse(text, now, zone) → PleyTaskDraft?), which is developed in its own PR
// next to this one. Until both are on integration/0.14 the manager finds it at run time, once, and falls back on the
// text as the title when it is not there. Replace with a direct call once lot 4 is merged (one line, below).

using System.Reflection;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Windows.PleyTasks;

internal static class PleyTaskQuickAdd
{
    private static readonly Lazy<Func<string, DateTimeOffset, PleyTaskDraft?>?> Parser = new(Find);

    /// <summary>Whether the French reading of dates, tags and priorities is available.</summary>
    public static bool UnderstandsFrench => Parser.Value is not null;

    /// <summary>The draft for the typed text (null when nothing is left for a title).</summary>
    public static PleyTaskDraft? Parse(string text, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (Parser.Value is { } parse)
        {
            try { return parse(text, now); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Write($"tasks manager: quick add parser failed ({error.GetType().Name})");
            }
        }
        return new PleyTaskDraft { Title = text.Trim() };
    }

    private static Func<string, DateTimeOffset, PleyTaskDraft?>? Find()
    {
        try
        {
            var type = typeof(PleyTaskDraft).Assembly.GetType("OpenClicky.Core.TaskAssistant.TaskQuickAdd");
            var method = type?.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(DateTimeOffset), typeof(TimeZoneInfo)]);
            if (method is null || method.ReturnType != typeof(PleyTaskDraft)) return null;
            return (text, now) => (PleyTaskDraft?)method.Invoke(null, [text, now, TimeZoneInfo.Local]);
        }
        catch (Exception error) when (error is AmbiguousMatchException or ArgumentException)
        {
            return null;
        }
    }
}
