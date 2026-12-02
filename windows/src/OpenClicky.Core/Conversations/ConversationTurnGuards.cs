// Two guards for continuous conversation (Mission 2, 2 December 2026).
//
// SelfEchoFilter: the microphone is already deaf while Estelle speaks and for 0.6 s after (StandardHandsFreeAccepts),
// and a voice over the answer must be clearly louder than its echo (BargeInDetector). What can still slip through is
// the tail of the answer heard back through loudspeakers in a reverberant room: a turn whose words are the answer's
// own words is dropped before it is asked, so the assistant never answers itself. A short turn (« oui », « stop »,
// « merci ») is never taken for an echo.
//
// HandsFreeIdleWatch: continuous listening stops by itself after the chosen time without anyone speaking.

using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Conversations;

public static class SelfEchoFilter
{
    /// <summary>A turn this short is always the person's own.</summary>
    public const int MinimumWords = 4;
    /// <summary>Share of the turn's words that must be in the answer.</summary>
    public const double SharedWordsRatio = 0.8;
    /// <summary>Words in a row, in the answer's order, that the turn must share.</summary>
    public const int SharedRun = 3;
    /// <summary>After this long the answer is over and cannot come back through the microphone.</summary>
    public static readonly TimeSpan EchoWindow = TimeSpan.FromSeconds(8);

    /// <summary>True when <paramref name="heard"/> is most likely the assistant's own last answer heard back.</summary>
    public static bool IsEchoOfAnswer(string? heard, string? lastSpokenAnswer, TimeSpan? sinceAnswerEnded)
    {
        if (sinceAnswerEnded is not { } elapsed || elapsed > EchoWindow) return false;
        var turn = Words(heard);
        if (turn.Count < MinimumWords) return false;
        var answer = Words(lastSpokenAnswer);
        if (answer.Count == 0) return false;
        var answerWords = answer.ToHashSet(StringComparer.Ordinal);
        var shared = turn.Count(answerWords.Contains);
        if (shared < turn.Count * SharedWordsRatio) return false;
        return HasSharedRun(turn, answer);
    }

    private static bool HasSharedRun(IReadOnlyList<string> turn, IReadOnlyList<string> answer)
    {
        var runs = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index + SharedRun <= answer.Count; index++) runs.Add(string.Join(' ', answer.Skip(index).Take(SharedRun)));
        for (var index = 0; index + SharedRun <= turn.Count; index++)
            if (runs.Contains(string.Join(' ', turn.Skip(index).Take(SharedRun)))) return true;
        return false;
    }

    public static IReadOnlyList<string> Words(string? text)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        foreach (var character in NoteSearch.Fold(text ?? ""))
        {
            if (char.IsLetterOrDigit(character))
            {
                word.Append(character);
                continue;
            }
            if (word.Length > 0) words.Add(word.ToString());
            word.Clear();
        }
        if (word.Length > 0) words.Add(word.ToString());
        return words;
    }
}

/// <summary>When continuous listening has been quiet for too long. Not thread-safe: used on the UI thread.</summary>
public sealed class HandsFreeIdleWatch
{
    private DateTimeOffset lastActivity;

    public HandsFreeIdleWatch(DateTimeOffset startedAt) => lastActivity = startedAt;

    public DateTimeOffset LastActivity => lastActivity;

    /// <summary>Someone spoke, or the assistant is thinking or speaking.</summary>
    public void NoteActivity(DateTimeOffset at)
    {
        if (at > lastActivity) lastActivity = at;
    }

    /// <summary>True once nothing has happened for <paramref name="timeout"/>; never when the timeout is off or while busy.</summary>
    public bool ShouldStop(DateTimeOffset now, bool isBusy, TimeSpan? timeout)
    {
        if (isBusy)
        {
            NoteActivity(now);
            return false;
        }
        return timeout is { } limit && now - lastActivity >= limit;
    }

    /// <summary>« La conversation continue s’est arrêtée après 10 minutes sans parole. »</summary>
    public static string StoppedSentence(TimeSpan timeout)
    {
        var minutes = (int)Math.Round(timeout.TotalMinutes);
        var duration = minutes >= 60 && minutes % 60 == 0
            ? (minutes == 60 ? "1 heure" : $"{minutes / 60} heures")
            : (minutes == 1 ? "1 minute" : $"{minutes} minutes");
        return $"La conversation continue s’est arrêtée après {duration} sans parole.";
    }
}
