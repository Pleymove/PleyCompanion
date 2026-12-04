// The quick add field's French reading (« Appeler Marc demain 14h #perso !haute ») is lot 4's
// OpenClicky.Core.TaskAssistant.TaskQuickAdd.Parse, the same one as the launcher and the voice commands. If it ever
// fails, the typed text becomes the title, so nothing typed is lost.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskAssistant;

namespace OpenClicky.Windows.PleyTasks;

internal static class PleyTaskQuickAdd
{
    /// <summary>Whether the French reading of dates, tags and priorities is available (always, since lot 4).</summary>
    public static bool UnderstandsFrench => true;

    /// <summary>The draft for the typed text (null when nothing is left for a title).</summary>
    public static PleyTaskDraft? Parse(string text, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return TaskQuickAdd.Parse(text, now, TimeZoneInfo.Local); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"tasks manager: quick add parser failed ({error.GetType().Name})");
        }
        return new PleyTaskDraft { Title = text.Trim() };
    }
}
