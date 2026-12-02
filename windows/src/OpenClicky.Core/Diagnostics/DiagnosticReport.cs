// The diagnostic a person can copy or save from the settings (0.13.0): what the app knows about itself, in sections,
// plus the recent problems from the log. It is anonymized before it is shown as text or JSON, and refused if anything
// personal is still in it.

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenClicky.Core.Diagnostics;

/// <summary>One line of a section. <see cref="State"/> is "ok", "warning", "error" or null.</summary>
public sealed record DiagnosticItem(string Label, string Value, string? State = null);

public sealed record DiagnosticSection(string Id, string Title, IReadOnlyList<DiagnosticItem> Items);

public sealed class DiagnosticReport
{
    public const string FormatName = "pleycompanion-diagnostic";
    public const int FormatVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // A file for people and issues, not HTML: keep accents and the <placeholders> readable.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public DiagnosticReport(DateTimeOffset createdAt, IReadOnlyList<DiagnosticSection> sections, IReadOnlyList<DiagnosticLogEntry> recentProblems)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(recentProblems);
        CreatedAt = createdAt;
        Sections = sections.ToArray();
        RecentProblems = recentProblems.ToArray();
    }

    public DateTimeOffset CreatedAt { get; }

    public IReadOnlyList<DiagnosticSection> Sections { get; }

    public IReadOnlyList<DiagnosticLogEntry> RecentProblems { get; }

    /// <summary>A copy with every title, label, value, area and message passed through <see cref="DiagnosticAnonymizer.Scrub"/>.</summary>
    public DiagnosticReport Anonymized(DiagnosticScrubContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sections = Sections
            .Select(section => new DiagnosticSection(
                section.Id,
                DiagnosticAnonymizer.Scrub(section.Title, context),
                (section.Items ?? []).Select(item => new DiagnosticItem(
                    DiagnosticAnonymizer.Scrub(item.Label, context),
                    DiagnosticAnonymizer.Scrub(item.Value, context),
                    item.State)).ToArray()))
            .ToArray();
        var problems = RecentProblems
            .Select(entry => entry with
            {
                Area = DiagnosticAnonymizer.Scrub(entry.Area, context),
                Message = DiagnosticAnonymizer.Scrub(entry.Message, context),
            })
            .ToArray();
        return new DiagnosticReport(CreatedAt, sections, problems);
    }

    /// <summary>The report as plain French text, one block per section, then the recent problems.</summary>
    public string ToText()
    {
        var builder = new StringBuilder();
        builder.AppendLine("Diagnostic PleyCompanion");
        builder.AppendLine("Créé le " + FormatTime(CreatedAt));
        builder.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Format : {FormatName}, version {FormatVersion}"));

        foreach (var section in Sections)
        {
            builder.AppendLine();
            builder.AppendLine("── " + section.Title + " ──");
            var items = section.Items ?? [];
            if (items.Count == 0) builder.AppendLine("  (vide)");
            foreach (var item in items)
            {
                builder.Append("  ").Append(item.Label).Append(" : ").Append(item.Value);
                if (StateLabel(item.State) is { } state) builder.Append(" (").Append(state).Append(')');
                builder.AppendLine();
            }
        }

        builder.AppendLine();
        builder.AppendLine("── Erreurs récentes ──");
        if (RecentProblems.Count == 0) builder.AppendLine("  Aucune erreur récente dans le journal.");
        foreach (var entry in RecentProblems)
        {
            builder.Append("  ").Append(entry.Time is { } time ? FormatTime(time) : "date inconnue")
                .Append(" · ").Append(entry.Area).Append(" : ").Append(entry.Message);
            if (entry.Count > 1) builder.Append(string.Create(CultureInfo.InvariantCulture, $" ({entry.Count} fois)"));
            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>The report as indented camelCase JSON with its format name and version.</summary>
    public string ToJson()
    {
        var document = new
        {
            Format = FormatName,
            FormatVersion,
            CreatedAt,
            Sections = Sections.Select(section => new
            {
                section.Id,
                section.Title,
                Items = (section.Items ?? []).Select(item => new { item.Label, item.Value, item.State }),
            }),
            RecentProblems = RecentProblems.Select(entry => new { entry.Time, entry.Area, entry.Message, entry.Count }),
        };
        return JsonSerializer.Serialize(document, JsonOptions);
    }

    private static string FormatTime(DateTimeOffset time)
    {
        var offset = time.Offset;
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        return time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
               + " (UTC" + sign + offset.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture) + ")";
    }

    private static string? StateLabel(string? state) => state?.ToLowerInvariant() switch
    {
        null or "" => null,
        "ok" => "ok",
        "warning" => "attention",
        "error" => "erreur",
        _ => state,
    };
}

public static class DiagnosticExport
{
    /// <summary>"pleycompanion-diagnostic-yyyyMMdd-HHmmss.txt", in the clock of <paramref name="now"/>.</summary>
    public static string FileName(DateTimeOffset now) =>
        DiagnosticReport.FormatName + "-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt";

    /// <summary>
    /// The anonymized report as text (or JSON). Throws <see cref="InvalidOperationException"/> when the result still
    /// looks personal: nothing leaves the PC on a doubt.
    /// </summary>
    public static string Build(DiagnosticReport report, DiagnosticScrubContext context, bool json = false)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);
        var anonymized = report.Anonymized(context);
        var output = json ? anonymized.ToJson() : anonymized.ToText();
        if (!DiagnosticAnonymizer.LooksClean(output, context))
        {
            throw new InvalidOperationException(
                "Le diagnostic contient encore des données personnelles après anonymisation ; il n’a pas été créé.");
        }

        return output;
    }
}
