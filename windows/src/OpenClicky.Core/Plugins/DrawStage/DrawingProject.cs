//
//  DrawingProject.cs
//  PleyCompanion (Windows)
//
//  A drawing's project file (.pleydessin): everything PleyCompanion needs to open a finished
//  drawing again, play it, and go on with it (a follow-up adds to it as it would on the screen).
//  JSON, version 1 (windows/docs/draw-explain.md, « Format de projet »):
//
//    format "pleycompanion.drawing", version, app, title, saved (UTC), thumbnail? (a small JPEG or PNG
//    data URL, for the library), canvas {w, h},
//    lines [{text, seconds, pauseBefore, audio? {type, base64}}],
//    program (the model's drawing program: run again only in the stage's sandboxed worker),
//    recording (DrawingRecording: what the worker drew, played without running anything).
//
//  Never in it: the screen the drawing was made over, the questions asked, where on the screen it
//  was, keys, settings or anything about the PC.
//

using System.Text.Json;
using System.Text.Json.Nodes;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Plugins.DrawStage;

public sealed partial record DrawingProject(
    string Title,
    int CanvasWidth,
    int CanvasHeight,
    IReadOnlyList<DrawnLine> Lines,
    string Program,
    JsonObject? Recording)
{
    public const string Format = "pleycompanion.drawing";
    public const int Version = 1;
    public const string Extension = ".pleydessin";

    /// <summary>Limits on what is read back (a project can come from anyone).</summary>
    public const int MostLines = 400, LongestLine = 4000, LongestProgram = 512 * 1024, LargestAudio = 24 * 1024 * 1024,
        LargestThumbnail = 256 * 1024;

    /// <summary>A small picture of the finished drawing ("data:image/jpeg;base64,…"), shown in the library; null without one.</summary>
    public string? Thumbnail { get; init; }

    /// <summary>When it was saved, as its file says (null when it doesn't, or not readably).</summary>
    public DateTimeOffset? Saved { get; init; }

    /// <summary>The project of a finished drawing, with the page's recording of it (null when the page gave none).</summary>
    public static DrawingProject Of(DrawnAnswer drawing, string? recordingJson) => new(
        drawing.Title, drawing.CanvasWidth, drawing.CanvasHeight, drawing.Lines, drawing.Program,
        recordingJson is null ? null : DrawingRecording.Clean(recordingJson));

    /// <summary>The project as JSON; <paramref name="app"/> names what saved it ("PleyCompanion 0.13.0").</summary>
    public string ToJson(string app, DateTimeOffset saved)
    {
        var project = new JsonObject
        {
            ["format"] = Format,
            ["version"] = Version,
            ["app"] = app,
            ["title"] = Title,
            ["saved"] = saved.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
            ["thumbnail"] = CleanThumbnail(Thumbnail),
            ["canvas"] = new JsonObject { ["w"] = CanvasWidth, ["h"] = CanvasHeight },
            ["lines"] = new JsonArray([.. Lines.Select(line =>
            {
                var each = new JsonObject
                {
                    ["text"] = line.Text,
                    ["seconds"] = Math.Round(line.Seconds, 3),
                    ["pauseBefore"] = Math.Round(line.PauseBefore, 3),
                };
                if (DrawingAnimationExport.AudioMediaType(line.Audio) is { } type)
                    each["audio"] = new JsonObject { ["type"] = type, ["base64"] = Convert.ToBase64String(line.Audio!) };
                return (JsonNode)each;
            })]),
            ["program"] = Program,
            ["recording"] = Recording?.DeepClone(),
        };
        return project.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>A project read from its JSON; null with <paramref name="problem"/> when it isn't one this version reads.</summary>
    public static DrawingProject? Read(string json, out string? problem)
    {
        problem = null;
        JsonObject? project;
        try
        {
            project = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 256 }) as JsonObject;
        }
        catch (JsonException)
        {
            project = null;
        }
        if (project is null || Text(project["format"]) != Format)
        {
            problem = "ce fichier n’est pas un dessin PleyCompanion";
            return null;
        }
        if (project["version"] is not JsonValue version || !version.TryGetValue<int>(out var number) || number < 1 || number > Version)
        {
            problem = "ce dessin a été enregistré par une version plus récente de PleyCompanion";
            return null;
        }
        var canvas = project["canvas"] as JsonObject;
        var lines = new List<DrawnLine>();
        foreach (var node in project["lines"] as JsonArray ?? [])
        {
            if (lines.Count >= MostLines) break;
            if (node is not JsonObject line || Text(line["text"]) is not { } text) continue;
            byte[]? audio = null;
            if (line["audio"] is JsonObject sound && Text(sound["base64"]) is { Length: > 0 and <= LargestAudio / 3 * 4 + 4 } base64)
            {
                try
                {
                    audio = Convert.FromBase64String(base64);
                }
                catch (FormatException)
                {
                    audio = null;
                }
                if (DrawingAnimationExport.AudioMediaType(audio) is null) audio = null;
            }
            lines.Add(new DrawnLine(text.Length > LongestLine ? text[..LongestLine] : text,
                Seconds(line["seconds"]), Seconds(line["pauseBefore"]), audio));
        }
        var program = Text(project["program"]) ?? "";
        if (program.Length > LongestProgram)
        {
            problem = "le programme de ce dessin est trop long";
            return null;
        }
        var recording = project["recording"] is JsonObject recorded ? DrawingRecording.Clean(recorded) : null;
        if (program.Trim().Length == 0 && recording is null)
        {
            problem = "ce dessin est vide";
            return null;
        }
        return new DrawingProject(
            CleanTitle(Text(project["title"])), Dimension(canvas?["w"], 1280), Dimension(canvas?["h"], 720), lines, program, recording)
        {
            Thumbnail = CleanThumbnail(Text(project["thumbnail"])),
            Saved = SavedAt(Text(project["saved"])),
        };
    }

    /// <summary>A title as read from a file: trimmed, at most 200 characters, without control characters; "Dessin" for none.</summary>
    public static string CleanTitle(string? title)
    {
        var clean = new string((title ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (clean.Length > 200) clean = clean[..200].TrimEnd();
        return clean.Length == 0 ? "Dessin" : clean;
    }

    /// <summary>The thumbnail when it is a JPEG or PNG data URL no larger than <see cref="LargestThumbnail"/>; null otherwise.</summary>
    public static string? CleanThumbnail(string? thumbnail) =>
        thumbnail is { Length: > 0 and <= LargestThumbnail } && ThumbnailUrl().IsMatch(thumbnail) ? thumbnail : null;

    /// <summary>The "saved" time of a project ("2026-12-01T21:30:00Z"); null when it isn't one.</summary>
    public static DateTimeOffset? SavedAt(string? saved) =>
        DateTimeOffset.TryParse(saved, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var when)
            ? when : null;

    [System.Text.RegularExpressions.GeneratedRegex(@"\Adata:image/(?:jpeg|png);base64,[A-Za-z0-9+/]+={0,2}\z")]
    private static partial System.Text.RegularExpressions.Regex ThumbnailUrl();

    /// <summary>The drawing again, to be put on the stage over <paramref name="frame"/> (the screen it opens on).</summary>
    public DrawnAnswer ToDrawnAnswer(PixelRect frame, double scale) => new([Title], Program, frame, scale, CanvasWidth, CanvasHeight, Lines);

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

    private static double Seconds(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<double>(out var d) && double.IsFinite(d) ? Math.Clamp(d, 0, 120) : 0;

    private static int Dimension(JsonNode? node, int fallback) =>
        node is JsonValue value && value.TryGetValue<double>(out var d) && d is >= 1 and <= 20_000 ? (int)d : fallback;
}
