using System.Text.Json;
using OpenClicky.Core.Diagnostics;

namespace OpenClicky.Core.Tests.Diagnostics;

public class DiagnosticReportTests
{
    private static readonly DiagnosticScrubContext Context = DiagnosticAnonymizerTests.Context;
    private static readonly DateTimeOffset CreatedAt = new(2026, 12, 2, 6, 40, 1, TimeSpan.FromHours(1));

    private static DiagnosticReport Sample() => new(
        CreatedAt,
        [
            new DiagnosticSection("app", "Application",
            [
                new DiagnosticItem("Version", "0.13.0-beta.7", "ok"),
                new DiagnosticItem("Canal", "Bêta", "warning"),
                new DiagnosticItem("Dossier des données", @"C:\Users\jdupont\AppData\Local\PleyCompanion"),
            ]),
            new DiagnosticSection("voice", "Voix",
            [
                new DiagnosticItem("Modèle", @"C:\Users\jdupont\Documents\modèles perso\estelle.onnx", "error"),
                new DiagnosticItem("Poste", "PC-JDUPONT"),
            ]),
        ],
        [
            new DiagnosticLogEntry(new DateTimeOffset(2026, 12, 2, 6, 39, 0, TimeSpan.FromHours(1)), "launcher", "RegisterHotKey failed", 3),
            new DiagnosticLogEntry(null, "app", "mail jdupont@exemple.fr refused", 1),
        ]);

    [Fact]
    public void AnonymizedScrubsEveryLabelValueAndMessage()
    {
        var report = Sample().Anonymized(Context);

        Assert.Equal(CreatedAt, report.CreatedAt);
        Assert.Equal("%PLEY%", report.Sections[0].Items[2].Value);
        Assert.Equal(@"%USERPROFILE%\<chemin>", report.Sections[1].Items[0].Value);
        Assert.Equal("error", report.Sections[1].Items[0].State);
        Assert.Equal("<machine>", report.Sections[1].Items[1].Value);
        Assert.Equal("mail <e-mail> refused", report.RecentProblems[1].Message);
        Assert.Equal(3, report.RecentProblems[0].Count);
        // The original is left as it was.
        Assert.Equal("PC-JDUPONT", Sample().Sections[1].Items[1].Value);
    }

    [Fact]
    public void TextIsReadableFrench()
    {
        var lines = Sample().Anonymized(Context).ToText().Split(["\r\n", "\n"], StringSplitOptions.None);

        Assert.Equal("Diagnostic PleyCompanion", lines[0]);
        Assert.Equal("Créé le 2026-12-02 06:40:01 (UTC+01:00)", lines[1]);
        Assert.Contains("Format : pleycompanion-diagnostic, version 1", lines);
        Assert.Contains("── Application ──", lines);
        Assert.Contains("  Version : 0.13.0-beta.7 (ok)", lines);
        Assert.Contains("  Canal : Bêta (attention)", lines);
        Assert.Contains("  Dossier des données : %PLEY%", lines);
        Assert.Contains(@"  Modèle : %USERPROFILE%\<chemin> (erreur)", lines);
        Assert.Contains("── Erreurs récentes ──", lines);
        Assert.Contains("  2026-12-02 06:39:00 (UTC+01:00) · launcher : RegisterHotKey failed (3 fois)", lines);
        Assert.Contains("  date inconnue · app : mail <e-mail> refused", lines);
        Assert.True(Array.IndexOf(lines, "── Voix ──") < Array.IndexOf(lines, "── Erreurs récentes ──"));
    }

    [Fact]
    public void TextSaysWhenThereIsNoRecentProblem()
    {
        var text = new DiagnosticReport(CreatedAt, [new DiagnosticSection("empty", "Vide", [])], []).ToText();
        Assert.Contains("  (vide)", text);
        Assert.Contains("Aucune erreur récente dans le journal.", text);
    }

    [Fact]
    public void JsonCarriesFormatVersionAndCamelCaseFields()
    {
        var json = Sample().Anonymized(Context).ToJson();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Contains("\n", json);
        Assert.Equal("pleycompanion-diagnostic", root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("formatVersion").GetInt32());
        Assert.Equal(CreatedAt, root.GetProperty("createdAt").GetDateTimeOffset());
        var section = root.GetProperty("sections")[1];
        Assert.Equal("voice", section.GetProperty("id").GetString());
        Assert.Equal("Voix", section.GetProperty("title").GetString());
        var item = section.GetProperty("items")[0];
        Assert.Equal("Modèle", item.GetProperty("label").GetString());
        Assert.Equal(@"%USERPROFILE%\<chemin>", item.GetProperty("value").GetString());
        Assert.Equal("error", item.GetProperty("state").GetString());
        Assert.False(section.GetProperty("items")[1].TryGetProperty("state", out _));
        var problem = root.GetProperty("recentProblems")[0];
        Assert.Equal("launcher", problem.GetProperty("area").GetString());
        Assert.Equal("RegisterHotKey failed", problem.GetProperty("message").GetString());
        Assert.Equal(3, problem.GetProperty("count").GetInt32());
        // Placeholders and accents stay readable in the file.
        Assert.Contains("<chemin>", json);
        Assert.Contains("Modèle", json);
    }

    [Fact]
    public void FileNameUsesTheGivenClock()
    {
        Assert.Equal("pleycompanion-diagnostic-20261202-064001.txt", DiagnosticExport.FileName(CreatedAt));
    }

    [Fact]
    public void BuildAnonymizesTextAndJson()
    {
        var text = DiagnosticExport.Build(Sample(), Context);
        var json = DiagnosticExport.Build(Sample(), Context, json: true);

        foreach (var output in new[] { text, json })
        {
            Assert.DoesNotContain("jdupont", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("exemple.fr", output, StringComparison.Ordinal);
            Assert.True(DiagnosticAnonymizer.LooksClean(output, Context));
        }

        Assert.StartsWith("Diagnostic PleyCompanion", text);
        Assert.StartsWith("{", json);
    }

    [Fact]
    public void BuildRefusesAReportThatStillLooksPersonal()
    {
        // Ids are not scrubbed (they are the app's own keys), so a name slipped into one must stop the export.
        var report = new DiagnosticReport(CreatedAt, [new DiagnosticSection("jdupont", "Section", [new DiagnosticItem("a", "b")])], []);

        Assert.Throws<InvalidOperationException>(() => DiagnosticExport.Build(report, Context, json: true));
        Assert.False(DiagnosticAnonymizer.LooksClean(report.ToJson(), Context));
    }
}
