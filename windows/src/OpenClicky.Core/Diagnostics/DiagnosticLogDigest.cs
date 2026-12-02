// Reads app.log for the diagnostic (0.13.0): only the lines that tell of a problem, anonymized, without their stack
// traces (one frame of ours is enough to find the code), and with repeats folded into one line with a count.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.Diagnostics;

/// <summary>One problem seen in the log. <see cref="Time"/> is its latest occurrence, null when the line had no time.</summary>
public sealed record DiagnosticLogEntry(DateTimeOffset? Time, string Area, string Message, int Count);

public static class DiagnosticLogDigest
{
    public const int MaxMessageLength = 300;
    public const int MaxFrameLength = 160;
    public const int MaxAreaLength = 40;
    public const string DefaultArea = "app";

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static readonly Regex HeaderPattern = new(
        @"^(?<time>\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}(?:[.,]\d{1,7})?)\s+(?<rest>.*)$", Options);

    private static readonly Regex ProblemPattern = new(
        @"error|erreur|failed|échec|echec|exception|unhandled|crash|has not answered|did not answer|stall|timeout|timed out|refused|refusé",
        Options | RegexOptions.IgnoreCase);

    /// <summary>The watchdog's end-of-run summary with no stall is not a problem.</summary>
    private static readonly Regex HarmlessPattern = new(@"(?<!\d)0 stall\(s\)", Options | RegexOptions.IgnoreCase);

    private static readonly Regex NumberPattern = new(@"\d+", Options);

    private static readonly Regex FrameLocationPattern = new(@"\s+in\s+.*$", Options);

    private static readonly string[] TimeFormats =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.F", "yyyy-MM-dd HH:mm:ss.FF", "yyyy-MM-dd HH:mm:ss.FFF",
        "yyyy-MM-dd HH:mm:ss.FFFF", "yyyy-MM-dd HH:mm:ss.FFFFF", "yyyy-MM-dd HH:mm:ss.FFFFFF", "yyyy-MM-dd HH:mm:ss.FFFFFFF",
    ];

    /// <summary>
    /// The <paramref name="max"/> most recent problems in <paramref name="lines"/> (app.log lines, oldest first),
    /// newest first, anonymized with <paramref name="context"/>. Lines are read once and only the groups that can
    /// still make the result are kept, so a huge log costs time, not memory.
    /// </summary>
    public static IReadOnlyList<DiagnosticLogEntry> RecentProblems(IEnumerable<string> lines, DiagnosticScrubContext context, int max = 40)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(context);
        if (max <= 0) return [];

        var groups = new Dictionary<string, Group>(StringComparer.Ordinal);
        var evictAbove = Math.Max(max * 4, 64);
        var keepAfterEviction = Math.Max(max * 2, 32);
        Pending? pending = null;
        long index = 0;

        foreach (var rawLine in lines)
        {
            index++;
            if (string.IsNullOrWhiteSpace(rawLine)) continue;
            var line = rawLine.TrimEnd('\r');

            if (IsContinuation(line))
            {
                if (pending is { Keep: true, Frame: null } && OurFrame(line) is { } frame) pending.Frame = frame;
                continue;
            }

            Flush(pending, groups, context);
            if (groups.Count > evictAbove) Evict(groups, keepAfterEviction);
            pending = Parse(line, index);
        }

        Flush(pending, groups, context);
        return groups.Values
            .OrderByDescending(group => group.LastIndex)
            .Take(max)
            .Select(group => new DiagnosticLogEntry(group.Time, group.Area, group.Message, group.Count))
            .ToList();
    }

    /// <summary>
    /// The last <paramref name="maxBytes"/> of a log as lines, read while the app may still be writing it. The first,
    /// partial line is dropped. A missing or unreadable file gives no lines.
    /// </summary>
    public static IEnumerable<string> ReadTail(string path, long maxBytes = 1_000_000)
    {
        if (string.IsNullOrWhiteSpace(path) || maxBytes <= 0) return [];
        try
        {
            if (!File.Exists(path)) return [];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, stream.Length - maxBytes);
            stream.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: start == 0);
            var lines = new List<string>();
            var skipPartial = start > 0;
            while (reader.ReadLine() is { } line)
            {
                if (skipPartial)
                {
                    skipPartial = false;
                    continue;
                }

                lines.Add(line);
            }

            return lines;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>Stack frames, "--- End of …" markers and " ---> Inner" lines belong to the line above.</summary>
    private static bool IsContinuation(string line) =>
        char.IsWhiteSpace(line[0]) || line.StartsWith("---", StringComparison.Ordinal);

    private static string? OurFrame(string line)
    {
        var trimmed = line.Trim();
        if (!trimmed.StartsWith("at OpenClicky.", StringComparison.Ordinal)
            && !trimmed.StartsWith("at PleyCompanion.", StringComparison.Ordinal)) return null;
        return FrameLocationPattern.Replace(trimmed, "");
    }

    private static Pending Parse(string line, long index)
    {
        DateTimeOffset? time = null;
        var rest = line;
        var header = HeaderPattern.Match(line);
        if (header.Success)
        {
            var stamp = header.Groups["time"].Value.Replace('T', ' ').Replace(',', '.');
            if (DateTimeOffset.TryParseExact(stamp, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
            {
                time = parsed;
            }

            rest = header.Groups["rest"].Value;
        }

        var area = DefaultArea;
        var message = rest;
        var separator = rest.IndexOf(": ", StringComparison.Ordinal);
        if (separator > 0 && separator <= MaxAreaLength)
        {
            area = rest[..separator].Trim();
            message = rest[(separator + 2)..];
        }

        var keep = ProblemPattern.IsMatch(rest) && !HarmlessPattern.IsMatch(rest);
        return new Pending(index, time, area.Length == 0 ? DefaultArea : area, message.Trim(), keep);
    }

    private static void Flush(Pending? pending, Dictionary<string, Group> groups, DiagnosticScrubContext context)
    {
        if (pending is not { Keep: true }) return;
        var area = Truncate(DiagnosticAnonymizer.Scrub(pending.Area, context), MaxAreaLength);
        var message = Truncate(DiagnosticAnonymizer.Scrub(pending.Message, context), MaxMessageLength);
        if (pending.Frame is { } frame)
        {
            message += " (" + Truncate(DiagnosticAnonymizer.Scrub(frame, context), MaxFrameLength) + ")";
        }

        var key = area + "\n" + NumberPattern.Replace(message, "#");
        if (groups.TryGetValue(key, out var group))
        {
            group.Count++;
            group.LastIndex = pending.Index;
            group.Message = message;
            if (pending.Time is { } time && (group.Time is null || time > group.Time)) group.Time = time;
        }
        else
        {
            groups[key] = new Group(area, message, pending.Time, pending.Index);
        }
    }

    /// <summary>
    /// Drops the groups last seen longest ago. They can only come back into the result by occurring again, in which
    /// case their count starts over: an undercount on a log with hundreds of distinct problems, never a memory blowup.
    /// </summary>
    private static void Evict(Dictionary<string, Group> groups, int keep)
    {
        foreach (var stale in groups.OrderByDescending(entry => entry.Value.LastIndex).Skip(keep).Select(entry => entry.Key).ToList())
        {
            groups.Remove(stale);
        }
    }

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..(maxLength - 1)].TrimEnd() + "…";

    private sealed class Pending(long index, DateTimeOffset? time, string area, string message, bool keep)
    {
        public long Index { get; } = index;
        public DateTimeOffset? Time { get; } = time;
        public string Area { get; } = area;
        public string Message { get; } = message;
        public bool Keep { get; } = keep;
        public string? Frame { get; set; }
    }

    private sealed class Group(string area, string message, DateTimeOffset? time, long lastIndex)
    {
        public string Area { get; } = area;
        public string Message { get; set; } = message;
        public DateTimeOffset? Time { get; set; } = time;
        public long LastIndex { get; set; } = lastIndex;
        public int Count { get; set; } = 1;
    }
}
