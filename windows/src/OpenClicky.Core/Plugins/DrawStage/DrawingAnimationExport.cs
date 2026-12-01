//
//  DrawingAnimationExport.cs
//  PleyCompanion (Windows)
//
//  A finished drawing as one HTML page that plays it in any browser, offline: the stage's own page
//  (stage.js, figure3d.js and three.js, its styles) and a player (player.js: Lire / Pause,
//  Recommencer, a progress bar, the voice on or off), all inside the file, with the drawing's
//  recording (DrawingRecording), its timeline (DrawingTimeline) and, when asked, each line's voice.
//
//  What it never holds: the program the model wrote (the page draws the recorded marks, it runs no
//  code from the drawing), the screen it was drawn over, the question, keys or settings. The page's
//  policy forbids the network and any script but the app's own (data: URLs) and its import map
//  (by hash): no inline code can run, nothing can be fetched or sent.
//

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace OpenClicky.Core.Plugins.DrawStage;

/// <summary>The files of Assets/DrawStage an exported animation is made of.</summary>
public sealed record DrawingExportAssets(
    string Template, string StageCss, string PlayerCss, string StageJs, string Figure3DJs,
    string ThreeModule, string ThreeCore, string RoomEnvironment, string PlayerJs)
{
    /// <summary>Their paths in Assets/DrawStage, in the order of the record.</summary>
    public static readonly IReadOnlyList<string> Files =
    [
        "export.html", "stage.css", "player.css", "stage.js", "figure3d.js",
        "vendor/three/three.module.min.js", "vendor/three/three.core.min.js", "vendor/three/RoomEnvironment.js", "player.js",
    ];

    /// <summary>Reads each file with <paramref name="read"/> (its path in Assets/DrawStage → its text).</summary>
    public static DrawingExportAssets Load(Func<string, string> read)
    {
        var text = Files.Select(read).ToArray();
        return new DrawingExportAssets(text[0], text[1], text[2], text[3], text[4], text[5], text[6], text[7], text[8]);
    }
}

public static class DrawingAnimationExport
{
    public const string Format = "pleycompanion.animation";
    public const string Extension = ".html";

    /// <summary>The page's policy, with the hashes of its one inline script (the import map) and its one style block.</summary>
    internal static string Policy(string importMap, string style) =>
        "default-src 'none'; " +
        $"script-src data: '{Hash(importMap)}'; " +
        $"style-src '{Hash(style)}'; " +
        "img-src data:; media-src data:; font-src data:; connect-src 'none'; worker-src 'none'; frame-src 'none'; " +
        "object-src 'none'; manifest-src 'none'; form-action 'none'; base-uri 'none'";

    /// <summary>The HTML page that plays <paramref name="recordingJson"/> (the stage's recordingData) on the timeline of
    /// <paramref name="lines"/>, with each line's voice when <paramref name="withVoice"/> and it has one.</summary>
    public static string Build(DrawingExportAssets assets, string title, string recordingJson, IReadOnlyList<DrawnLine> lines, bool withVoice)
    {
        var recording = DrawingRecording.Clean(recordingJson) ?? throw new InvalidDataException("the drawing's recording is not readable");
        var timeline = DrawingTimeline.Of(lines);
        var data = new JsonObject
        {
            ["format"] = Format,
            ["version"] = 1,
            ["title"] = title,
            ["recording"] = recording,
            ["timeline"] = new JsonObject
            {
                ["lines"] = new JsonArray([.. timeline.Lines.Select((line, k) => (JsonNode)new JsonObject
                {
                    ["start"] = Math.Round(line.Start, 3),
                    ["end"] = Math.Round(line.End, 3),
                    ["text"] = lines[k].Text,
                })]),
                ["end"] = Math.Round(timeline.End, 3),
            },
        };
        if (withVoice && lines.Any(line => line.Audio is { Length: > 0 }))
            data["voice"] = new JsonArray([.. lines.Select(line => (JsonNode?)(AudioDataUrl(line.Audio) is { } url ? JsonValue.Create(url) : null))]);

        var importMap = new JsonObject
        {
            ["imports"] = new JsonObject
            {
                ["three"] = Script(Rewrite(assets.ThreeModule, "from\"./three.core.min.js\"", "from\"three/core\"")),
                ["three/core"] = Script(assets.ThreeCore),
                ["three/room-environment"] = Script(Rewrite(assets.RoomEnvironment, "from './three.module.min.js'", "from 'three'")),
            },
        }.ToJsonString();
        var figure3d = Rewrite(Rewrite(assets.Figure3DJs,
            "from './vendor/three/three.module.min.js'", "from 'three'"),
            "from './vendor/three/RoomEnvironment.js'", "from 'three/room-environment'");
        var style = assets.StageCss.TrimEnd() + "\n\n" + assets.PlayerCss.TrimEnd() + "\n";

        return Fill(assets.Template,
            ("{{data}}", SafeInScript(data.ToJsonString())),
            ("{{title}}", HtmlText(string.IsNullOrWhiteSpace(title) ? "Dessin" : title.Trim())),
            ("{{style}}", style),
            ("{{importmap}}", importMap),
            ("{{stage}}", Script(assets.StageJs)),
            ("{{figure3d}}", Script(figure3d)),
            ("{{player}}", Script(assets.PlayerJs)),
            ("{{csp}}", Policy(importMap, style)));
    }

    /// <summary>"data:audio/wav;base64,…" for a line's audio (WAV, MP3, Ogg or FLAC); null for none or another kind.</summary>
    public static string? AudioDataUrl(byte[]? audio) =>
        AudioMediaType(audio) is { } type ? $"data:{type};base64,{Convert.ToBase64String(audio!)}" : null;

    /// <summary>The audio's media type from its first bytes; null when it isn't audio a browser plays.</summary>
    public static string? AudioMediaType(byte[]? audio)
    {
        if (audio is not { Length: > 12 }) return null;
        static bool Starts(byte[] b, string magic) => b.Length >= magic.Length && magic.Select((c, i) => b[i] == c).All(x => x);
        if (Starts(audio, "RIFF") && audio[8] == 'W' && audio[9] == 'A' && audio[10] == 'V' && audio[11] == 'E') return "audio/wav";
        if (Starts(audio, "ID3") || (audio[0] == 0xFF && (audio[1] & 0xE0) == 0xE0)) return "audio/mpeg";
        if (Starts(audio, "OggS")) return "audio/ogg";
        if (Starts(audio, "fLaC")) return "audio/flac";
        return null;
    }

    /// <summary>Text in an element: its markup characters escaped, the rest (accents included) as it is.</summary>
    private static string HtmlText(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal);

    private static string Script(string code) => "data:text/javascript;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(code));

    private static string Hash(string inline) => "sha256-" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(inline)));

    /// <summary>JSON inside a script element: no "&lt;" (so no "&lt;/script" or "&lt;!--"), and no line separators.</summary>
    internal static string SafeInScript(string json) =>
        json.Replace("<", "\\u003C", StringComparison.Ordinal).Replace("\u2028", "\\u2028", StringComparison.Ordinal).Replace("\u2029", "\\u2029", StringComparison.Ordinal);

    private static string Rewrite(string code, string from, string to) =>
        code.Contains(from, StringComparison.Ordinal) ? code.Replace(from, to, StringComparison.Ordinal)
            : throw new InvalidDataException($"an asset no longer imports {from}");

    /// <summary>The template with each {{key}} replaced, in one pass: what is put in is never read again for a key.</summary>
    private static string Fill(string template, params (string Key, string Value)[] values)
    {
        var page = new StringBuilder(template.Length + values.Sum(v => v.Value.Length));
        var seen = new HashSet<string>();
        var at = 0;
        while (true)
        {
            var open = template.IndexOf("{{", at, StringComparison.Ordinal);
            if (open < 0) break;
            var close = template.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0) break;
            var key = template[open..(close + 2)];
            var value = values.FirstOrDefault(v => v.Key == key).Value ?? throw new InvalidDataException($"the export template holds an unknown {key}");
            if (!seen.Add(key)) throw new InvalidDataException($"the export template must hold {key} once");
            page.Append(template, at, open - at).Append(value);
            at = close + 2;
        }
        page.Append(template, at, template.Length - at);
        if (seen.Count != values.Length) throw new InvalidDataException("the export template is missing a placeholder");
        return page.ToString();
    }
}
