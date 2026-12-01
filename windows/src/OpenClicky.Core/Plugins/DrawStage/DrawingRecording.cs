//
//  DrawingRecording.cs
//  PleyCompanion (Windows)
//
//  What drew a drawing, as the stage's page recorded it (stage.js exportRecording): each statement's
//  result from the program worker (its marks and lines: plain data, never the program), the photos
//  and the 3D pieces the app sent, the canvas size and the drawing's box on it. An exported
//  animation and a drawing's project file carry it, and the page draws it again with playRecording,
//  with no worker and no program.
//
//  Clean keeps only what playRecording reads, in the shapes it expects: a recording read from a
//  file (someone else's, perhaps) can't add anything else to a page, and a photo or a piece is
//  only ever an image or a 3D model inline (data: URL), never a link.
//

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.Plugins.DrawStage;

public static partial class DrawingRecording
{
    /// <summary>The largest recording kept (photos and 3D pieces are most of it).</summary>
    public const int LongestJson = 48 * 1024 * 1024;

    /// <summary>The recording's own JSON (from the page or from a file) with only what playRecording reads; null when it isn't
    /// a recording.</summary>
    public static JsonObject? Clean(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > LongestJson) return null;
        try
        {
            return JsonNode.Parse(json) is JsonObject recording ? Clean(recording) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static JsonObject? Clean(JsonObject recording)
    {
        if (recording["results"] is not JsonArray results) return null;
        var clean = new JsonObject
        {
            ["version"] = 1,
            ["w"] = Size(recording["w"], 1280),
            ["h"] = Size(recording["h"], 720),
        };
        if (recording["box"] is JsonObject box && Number(box["w"]) is > 0 && Number(box["h"]) is > 0)
        {
            clean["box"] = new JsonObject
            {
                ["x"] = Number(box["x"]) ?? 0, ["y"] = Number(box["y"]) ?? 0, ["w"] = Number(box["w"]), ["h"] = Number(box["h"]),
            };
        }
        var keptResults = new JsonArray();
        foreach (var result in results)
        {
            if (result is not JsonObject each) continue;
            keptResults.Add(new JsonObject
            {
                // The worker's marks and lines as it made them: stage.js draws them as data (each mark's kind, points, text).
                ["marks"] = each["marks"] is JsonArray marks ? marks.DeepClone() : new JsonArray(),
                ["says"] = each["says"] is JsonArray says ? says.DeepClone() : new JsonArray(),
            });
        }
        clean["results"] = keptResults;
        var photos = new JsonArray();
        foreach (var photo in recording["photos"] as JsonArray ?? [])
        {
            if (photo is not JsonObject each) continue;
            var data = Text(each["data"]);
            var kept = new JsonObject { ["query"] = Text(each["query"]) ?? "", ["text"] = Text(each["text"]) ?? "" };
            if (data is not null && ImageData().IsMatch(data))
            {
                kept["data"] = data;
                kept["credit"] = Text(each["credit"]) ?? "";
            }
            else kept["failed"] = true;
            photos.Add(kept);
        }
        clean["photos"] = photos;
        var pieces = new JsonArray();
        foreach (var piece in recording["pieces"] as JsonArray ?? [])
        {
            if (piece is not JsonObject each || Text(each["id"]) is not { Length: > 0 } id) continue;
            var kept = new JsonObject { ["type"] = "piece", ["id"] = id };
            switch (Text(each["kind"]))
            {
                case "glb" when Text(each["data"]) is { } glb && glb.StartsWith("data:model/gltf-binary;base64,", StringComparison.Ordinal):
                    kept["kind"] = "glb";
                    kept["data"] = glb;
                    break;
                case "obj" when Text(each["text"]) is { } obj:
                    kept["kind"] = "obj";
                    kept["text"] = obj;
                    break;
                case "parts" when each["parts"] is JsonArray parts:
                    kept["kind"] = "parts";
                    kept["parts"] = parts.DeepClone();
                    break;
                default:
                    kept["failed"] = true;
                    break;
            }
            if (Text(each["madeBy"]) is { } madeBy) kept["madeBy"] = madeBy;
            pieces.Add(kept);
        }
        clean["pieces"] = pieces;
        return clean;
    }

    private static int Size(JsonNode? node, int fallback) => Number(node) is { } n && n >= 1 && n <= 20_000 ? (int)n : fallback;

    private static double? Number(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<double>(out var d) && double.IsFinite(d) ? Math.Round(d, 2) : null;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

    [GeneratedRegex(@"^data:image/(png|jpeg|gif|webp);base64,[A-Za-z0-9+/=]+$")]
    private static partial Regex ImageData();
}
