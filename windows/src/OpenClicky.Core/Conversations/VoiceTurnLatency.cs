// Detailed latency of one spoken turn (Mission 2, 2 December 2026): from the end of the person's speech to the first
// sound of the answer, split into recognition, the AI provider (first words, then the whole answer), and synthesis
// (from the first words to the first sound, which includes waiting for the first whole sentence). Kept in memory only:
// the last MaximumTurns turns, a median for each step, and one log line per turn (durations only, never the words).

using System.Globalization;

namespace OpenClicky.Core.Conversations;

public enum VoiceTurnMark
{
    /// <summary>The person stopped speaking (key released, or the end of a hands-free turn).</summary>
    SpeechEnded,
    /// <summary>The words are known.</summary>
    TranscriptReady,
    /// <summary>The question leaves for the provider (after the screen capture).</summary>
    RequestSent,
    /// <summary>The provider's first words came back.</summary>
    FirstToken,
    /// <summary>The provider's whole answer came back.</summary>
    AnswerComplete,
    /// <summary>The answer's first sound plays.</summary>
    FirstSound,
}

/// <summary>One turn's durations; null when a step did not happen (a typed question has no recognition).</summary>
public sealed record VoiceTurnLatencyReport(
    DateTimeOffset At,
    TimeSpan? Recognition,
    TimeSpan? Preparation,
    TimeSpan? ProviderFirstToken,
    TimeSpan? ProviderComplete,
    TimeSpan? Synthesis,
    TimeSpan? FirstSound,
    string Route)
{
    /// <summary>« Reconnaissance 0,32 s · IA 1,10 s (complète 2,40 s) · Synthèse 0,52 s · Premier son 2,05 s ».</summary>
    public string FrenchSummary()
    {
        var parts = new List<string>();
        if (Recognition is { } recognition) parts.Add($"Reconnaissance {Seconds(recognition)}");
        if (Preparation is { } preparation) parts.Add($"Préparation {Seconds(preparation)}");
        if (ProviderFirstToken is { } first)
            parts.Add(ProviderComplete is { } complete ? $"IA {Seconds(first)} (complète {Seconds(complete)})" : $"IA {Seconds(first)}");
        if (Synthesis is { } synthesis) parts.Add($"Synthèse {Seconds(synthesis)}");
        if (FirstSound is { } sound) parts.Add($"Premier son {Seconds(sound)}");
        return parts.Count == 0 ? "Aucune mesure" : string.Join(" · ", parts);
    }

    /// <summary>For the log: durations in milliseconds only.</summary>
    public string LogLine() => FormattableString.Invariant(
        $"latency: recognition {Ms(Recognition)}, preparation {Ms(Preparation)}, provider first {Ms(ProviderFirstToken)}, provider complete {Ms(ProviderComplete)}, synthesis {Ms(Synthesis)}, first sound {Ms(FirstSound)} ({Route})");

    public static string Seconds(TimeSpan duration) => duration.TotalSeconds.ToString("0.00", CultureInfo.GetCultureInfo("fr-FR")) + " s";

    private static string Ms(TimeSpan? duration) => duration is { } value ? FormattableString.Invariant($"{value.TotalMilliseconds:0} ms") : "-";
}

/// <summary>Collects the marks of the turn in progress. Thread-safe: marks come from the capture, network and audio threads.</summary>
public sealed class VoiceTurnLatency
{
    public const int MaximumTurns = 20;

    private readonly object gate = new();
    private readonly Func<DateTimeOffset> now;
    private readonly Dictionary<VoiceTurnMark, DateTimeOffset> marks = [];
    private readonly List<VoiceTurnLatencyReport> reports = [];
    private string route = "";

    public VoiceTurnLatency(Func<DateTimeOffset>? now = null) => this.now = now ?? (() => DateTimeOffset.UtcNow);

    /// <summary>A report is ready (raised outside the lock).</summary>
    public event Action<VoiceTurnLatencyReport>? Reported;

    /// <summary>Starts a new turn; marks of the old one are forgotten.</summary>
    public void Begin(VoiceTurnMark firstMark = VoiceTurnMark.SpeechEnded, DateTimeOffset? at = null)
    {
        lock (gate)
        {
            marks.Clear();
            route = "";
            marks[firstMark] = at ?? now();
        }
    }

    /// <summary>Notes a step once; a second mark of the same step is ignored (the first one counts).</summary>
    public void Mark(VoiceTurnMark mark, DateTimeOffset? at = null)
    {
        lock (gate)
        {
            if (marks.Count == 0) return;
            marks.TryAdd(mark, at ?? now());
        }
    }

    /// <summary>Which provider and voice answered (« claude · estelle »): no words, no keys.</summary>
    public void SetRoute(string value)
    {
        lock (gate) route = value;
    }

    /// <summary>Closes the turn: a report when there is anything to measure, else null.</summary>
    public VoiceTurnLatencyReport? Finish()
    {
        VoiceTurnLatencyReport? report;
        lock (gate)
        {
            report = Build(marks, route);
            marks.Clear();
            if (report is not null)
            {
                reports.Add(report);
                if (reports.Count > MaximumTurns) reports.RemoveAt(0);
            }
        }
        if (report is not null) Reported?.Invoke(report);
        return report;
    }

    /// <summary>The turn was abandoned (interrupted, failed): nothing is reported.</summary>
    public void Cancel()
    {
        lock (gate) marks.Clear();
    }

    public IReadOnlyList<VoiceTurnLatencyReport> Reports
    {
        get { lock (gate) return reports.ToList(); }
    }

    public VoiceTurnLatencyReport? Last
    {
        get { lock (gate) return reports.Count == 0 ? null : reports[^1]; }
    }

    /// <summary>The median of each step over the kept turns.</summary>
    public VoiceTurnLatencyReport? Median()
    {
        List<VoiceTurnLatencyReport> kept;
        lock (gate) kept = reports.ToList();
        if (kept.Count == 0) return null;
        return new VoiceTurnLatencyReport(kept[^1].At,
            MedianOf(kept.Select(report => report.Recognition)),
            MedianOf(kept.Select(report => report.Preparation)),
            MedianOf(kept.Select(report => report.ProviderFirstToken)),
            MedianOf(kept.Select(report => report.ProviderComplete)),
            MedianOf(kept.Select(report => report.Synthesis)),
            MedianOf(kept.Select(report => report.FirstSound)),
            $"médiane de {kept.Count} tours");
    }

    public static TimeSpan? MedianOf(IEnumerable<TimeSpan?> values)
    {
        var sorted = values.OfType<TimeSpan>().Order().ToList();
        if (sorted.Count == 0) return null;
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }

    public static VoiceTurnLatencyReport? Build(IReadOnlyDictionary<VoiceTurnMark, DateTimeOffset> marks, string route)
    {
        TimeSpan? Between(VoiceTurnMark from, VoiceTurnMark to) =>
            marks.TryGetValue(from, out var start) && marks.TryGetValue(to, out var end) && end >= start ? end - start : null;

        // The first sound measured from the end of speech when there was speech, else from the request.
        var origin = marks.ContainsKey(VoiceTurnMark.SpeechEnded) ? VoiceTurnMark.SpeechEnded
            : marks.ContainsKey(VoiceTurnMark.TranscriptReady) ? VoiceTurnMark.TranscriptReady
            : VoiceTurnMark.RequestSent;
        var report = new VoiceTurnLatencyReport(
            marks.TryGetValue(origin, out var at) ? at : DateTimeOffset.UtcNow,
            Between(VoiceTurnMark.SpeechEnded, VoiceTurnMark.TranscriptReady),
            Between(VoiceTurnMark.TranscriptReady, VoiceTurnMark.RequestSent),
            Between(VoiceTurnMark.RequestSent, VoiceTurnMark.FirstToken),
            Between(VoiceTurnMark.RequestSent, VoiceTurnMark.AnswerComplete),
            Between(VoiceTurnMark.FirstToken, VoiceTurnMark.FirstSound),
            Between(origin, VoiceTurnMark.FirstSound),
            route);
        return report.ProviderFirstToken is null && report.FirstSound is null && report.Recognition is null ? null : report;
    }
}
