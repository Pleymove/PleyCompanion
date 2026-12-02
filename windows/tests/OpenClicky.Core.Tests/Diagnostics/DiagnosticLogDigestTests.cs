using System.Globalization;
using OpenClicky.Core.Diagnostics;

namespace OpenClicky.Core.Tests.Diagnostics;

public class DiagnosticLogDigestTests
{
    private static readonly DiagnosticScrubContext Context = DiagnosticAnonymizerTests.Context;

    private static IReadOnlyList<DiagnosticLogEntry> Digest(int max = 40, params string[] lines) =>
        DiagnosticLogDigest.RecentProblems(lines, Context, max);

    private static string Stamp(DiagnosticLogEntry entry) =>
        entry.Time?.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) ?? "none";

    [Fact]
    public void OnlyProblemLinesAreKept()
    {
        var entries = Digest(40,
            "2026-12-02 06:40:00.000 app: started 0.13.0",
            "2026-12-02 06:40:01.123 launcher: RegisterHotKey failed with 1409",
            "2026-12-02 06:40:02.000 voice: model loaded in 812 ms",
            "2026-12-02 06:40:03.000 ui: the window did not answer for 2.30 s",
            "2026-12-02 06:40:04.000 update: échec du téléchargement",
            "2026-12-02 06:40:05.000 ui: 0 stall(s), longest 0.00 s, slowest heartbeat 0.12 s",
            "2026-12-02 06:40:06.000 route: request timeout after 30 s",
            "2026-12-02 06:40:07.000 ui: 2 stall(s), longest 2.30 s, slowest heartbeat 2.30 s");

        Assert.Equal(["ui", "route", "update", "ui", "launcher"], entries.Select(entry => entry.Area));
        Assert.Equal("RegisterHotKey failed with 1409", entries[^1].Message);
        Assert.Equal("2026-12-02 06:40:01.123", Stamp(entries[^1]));
    }

    [Fact]
    public void AStackIsReducedToOurFirstFrame()
    {
        var entries = Digest(40,
            "2026-12-02 06:40:01.123 error: unhandled on the UI thread: System.InvalidOperationException: Collection was modified",
            "   at System.Collections.Generic.List`1.Enumerator.MoveNext()",
            "   at OpenClicky.Windows.Launcher.LauncherWindow.Refresh() in C:\\src\\PleyCompanion\\windows\\LauncherWindow.cs:line 120",
            "   at OpenClicky.Windows.App.OnStartup()",
            "--- End of stack trace from previous location ---",
            "2026-12-02 06:40:02.000 app: still running");

        var entry = Assert.Single(entries);
        Assert.Equal("error", entry.Area);
        Assert.Equal("unhandled on the UI thread: System.InvalidOperationException: Collection was modified "
                     + "(at OpenClicky.Windows.Launcher.LauncherWindow.Refresh())", entry.Message);
    }

    [Fact]
    public void RepeatsAreFoldedWithTheirCountAndLatestTime()
    {
        var entries = Digest(40,
            "2026-12-02 06:40:01.000 launcher: RegisterHotKey failed with 1409",
            "2026-12-02 06:41:00.000 voice: Pocket refused the connection",
            "2026-12-02 06:42:00.000 launcher: RegisterHotKey failed with 1410",
            "2026-12-02 06:43:00.000 launcher: RegisterHotKey failed with 1411");

        Assert.Equal(2, entries.Count);
        Assert.Equal("launcher", entries[0].Area);
        Assert.Equal(3, entries[0].Count);
        Assert.Equal("RegisterHotKey failed with 1411", entries[0].Message);
        Assert.Equal("2026-12-02 06:43:00.000", Stamp(entries[0]));
        Assert.Equal(1, entries[1].Count);
    }

    [Fact]
    public void TheMostRecentComeFirstUpToMax()
    {
        var lines = Enumerable.Range(0, 100)
            .Select(index => $"2026-12-02 06:{index / 60:00}:{index % 60:00}.000 area{index}: problem {index} failed")
            .ToArray();
        var entries = Digest(5, lines);

        Assert.Equal(5, entries.Count);
        Assert.Equal("area99", entries[0].Area);
        Assert.Equal("area95", entries[4].Area);
    }

    [Fact]
    public void ManyDistinctProblemsStayBoundedAndExact()
    {
        // 10 000 distinct problems, then the same one twice: the recent ones are right whatever was evicted before.
        var lines = Enumerable.Range(0, 10_000)
            .Select(index => $"2026-12-02 07:00:00.000 area{index}: failed")
            .Concat(["2026-12-02 08:00:00.000 last: failed", "2026-12-02 08:00:01.000 last: failed"]);
        var entries = DiagnosticLogDigest.RecentProblems(lines, Context, 3);

        Assert.Equal(["last", "area9999", "area9998"], entries.Select(entry => entry.Area));
        Assert.Equal(2, entries[0].Count);
    }

    [Fact]
    public void MalformedAndEmptyLinesDoNotBreakIt()
    {
        var entries = Digest(40,
            "",
            "   ",
            "garbage with no time but an exception inside",
            "2026-13-45 99:99:99.000 weird: failed date",
            ":",
            "   at OpenClicky.Orphan.Frame()",
            "2026-12-02 06:40:01 short: failed without milliseconds");

        Assert.Equal(3, entries.Count);
        Assert.Equal("short", entries[0].Area);
        Assert.Equal("2026-12-02 06:40:01.000", Stamp(entries[0]));
        Assert.Equal("weird", entries[1].Area);
        Assert.Null(entries[1].Time);
        Assert.Equal("app", entries[2].Area);
        Assert.Null(entries[2].Time);
        Assert.Equal("garbage with no time but an exception inside", entries[2].Message);
    }

    [Fact]
    public void ALongAreaFallsBackToAppAndLongMessagesAreCut()
    {
        var longArea = new string('z', 41);
        var entries = Digest(40,
            $"2026-12-02 06:40:01.000 {longArea}: failed",
            "2026-12-02 06:40:02.000 voice: failed " + new string('x', 400));

        Assert.Equal("voice", entries[0].Area);
        Assert.Equal(DiagnosticLogDigest.MaxMessageLength, entries[0].Message.Length);
        Assert.EndsWith("…", entries[0].Message);
        Assert.Equal("app", entries[1].Area);
        Assert.Equal($"{longArea}: failed", entries[1].Message);
    }

    [Fact]
    public void MessagesAreAnonymized()
    {
        var entries = Digest(40,
            @"2026-12-02 06:40:01.000 notes: failed to save C:\Users\jdupont\Documents\Mes notes\courses.md: disk full",
            "2026-12-02 06:40:02.000 route: request failed for jean@exemple.fr with Bearer abc123");

        Assert.Equal(@"request failed for <e-mail> with Bearer <secret>", entries[0].Message);
        Assert.Equal(@"failed to save %USERPROFILE%\<chemin>: disk full", entries[1].Message);
        Assert.All(entries, entry => Assert.True(DiagnosticAnonymizer.LooksClean(entry.Message, Context)));
    }

    [Fact]
    public void ZeroMaxGivesNothing()
    {
        Assert.Empty(Digest(0, "2026-12-02 06:40:01.000 a: failed"));
    }

    [Fact]
    public void ReadTailReadsTheEndAndDropsThePartialLine()
    {
        var path = Path.Combine(Path.GetTempPath(), "pley-digest-" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            File.WriteAllText(path, "first line\nsecond line\nthird line\n");
            Assert.Equal(["first line", "second line", "third line"], DiagnosticLogDigest.ReadTail(path));
            // The last 16 bytes start in the middle of "second line".
            Assert.Equal(["third line"], DiagnosticLogDigest.ReadTail(path, 16));

            // The app keeps the log open for writing while the diagnostic reads it.
            using var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            Assert.Equal(3, DiagnosticLogDigest.ReadTail(path).Count());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReadTailOfAMissingFileIsEmpty()
    {
        Assert.Empty(DiagnosticLogDigest.ReadTail(Path.Combine(Path.GetTempPath(), "pley-missing-" + Guid.NewGuid().ToString("N") + ".log")));
        Assert.Empty(DiagnosticLogDigest.ReadTail(""));
    }
}
