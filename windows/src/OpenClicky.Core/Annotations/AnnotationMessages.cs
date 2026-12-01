// Annotation contextuelle : les messages entre la scène de dessin (Assets/DrawStage/annotate.js) et l'application pour
// les tracés ancrés. La page demande une ancre (anchorWanted), l'application répond avec son rectangle et sa précision
// réelle (anchor) ; la page demande au curseur de se poser (cursorTo) et peut enregistrer l'explication (saveNote).
// Coordonnées en unités du canevas (= pixels de la capture). Pur et testé.

using System.Text.Json;
using System.Text.Json.Nodes;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Annotations;

/// <summary>Comment une ancre est connue, donc ce que la page a le droit d'y dessiner.</summary>
public enum AnchorPrecision
{
    /// <summary>Le rectangle réel de l'élément : souligner, entourer, surligner.</summary>
    Element,
    /// <summary>Un point seulement : un petit cercle, une flèche, une légende ; jamais de soulignement.</summary>
    Point,
    /// <summary>Une estimation : une zone en pointillés, « environ ici ».</summary>
    Zone,
    /// <summary>Introuvable : rien n'est dessiné.</summary>
    Lost,
}

/// <summary>Une ancre demandée par la page : son identifiant, ce qui est cherché, et pour area() la zone donnée.</summary>
public sealed record AnchorRequest(string Id, ElementQuery Query, ScreenRect? Zone);

/// <summary>La réponse à une ancre, en unités du canevas.</summary>
public sealed record AnchorReply(string Id, AnchorPrecision Precision, ScreenRect? Rect, PointingConfidence? Confidence, string Source)
{
    public string ToJson()
    {
        var message = new JsonObject
        {
            ["type"] = "anchor",
            ["id"] = Id,
            ["precision"] = Precision.ToString().ToLowerInvariant(),
            ["source"] = Source,
        };
        if (Confidence is { } confidence) message["confidence"] = confidence.ToString().ToLowerInvariant();
        if (Rect is { } rect)
        {
            message["x"] = Math.Round(rect.X, 1);
            message["y"] = Math.Round(rect.Y, 1);
            message["w"] = Math.Round(rect.Width, 1);
            message["h"] = Math.Round(rect.Height, 1);
        }
        return message.ToJsonString();
    }
}

/// <summary>Un élément annoté, tel que la page le rapporte pour la note : son texte et ce qui y a été tracé.</summary>
public sealed record AnnotatedItem(string Text, string Kind);

public static class AnnotationMessages
{
    /// <summary>Le plus petit rectangle dessiné autour d'un simple point, en unités du canevas.</summary>
    public const double PointSize = 12;

    /// <summary>La réponse pour <paramref name="request"/> selon ce qui a été retrouvé, sans jamais afficher plus de précision
    /// que la source n'en donne : un rectangle connu est un élément, un point reste un point, une estimation reste une zone,
    /// et rien de retrouvé devient une zone autour du point de Claude (ou rien, sans point).</summary>
    public static AnchorReply Decide(AnchorRequest request, FoundElement? found, CompanionScreenCapture capture)
    {
        var zoneRadius = AnchorGeometry.ZoneRadiusInScreenshot(capture);
        if (request.Zone is { } zone && zone.Width > 0 && zone.Height > 0)
            return new AnchorReply(request.Id, AnchorPrecision.Zone, zone, PointingConfidence.Low, "area");
        if (found is not null)
        {
            var target = found.Target;
            switch (target.Precision)
            {
                case PointingPrecision.Element when found.BoundsInScreenshot is { } bounds && bounds.Width > 0 && bounds.Height > 0:
                    return new AnchorReply(request.Id, AnchorPrecision.Element, bounds, target.Confidence ?? PointingConfidence.High, found.Source);
                case PointingPrecision.Zone:
                {
                    var centre = InScreenshot(capture, target.Location);
                    var radius = target.ZoneRadius > 0 ? target.ZoneRadius / Math.Max(AnchorGeometry.ScaleX(capture), 0.01) : zoneRadius;
                    return new AnchorReply(request.Id, AnchorPrecision.Zone, Around(centre, radius), PointingConfidence.Low, found.Source);
                }
                default:
                {
                    var centre = InScreenshot(capture, target.Location);
                    return new AnchorReply(request.Id, AnchorPrecision.Point, Around(centre, PointSize / 2), target.Confidence, found.Source);
                }
            }
        }
        if (request.Query.Near is { } near) return new AnchorReply(request.Id, AnchorPrecision.Zone, Around(near, zoneRadius), PointingConfidence.Low, "estimate");
        return new AnchorReply(request.Id, AnchorPrecision.Lost, null, null, "none");
    }

    /// <summary>Un message anchorWanted ; null s'il est mal formé.</summary>
    public static AnchorRequest? ParseAnchorRequest(JsonObject message)
    {
        if (Str(message, "id") is not { Length: > 0 and <= 32 } id) return null;
        var text = (Str(message, "text") ?? "").Trim();
        if (text.Length > ScreenTextMatching.LongestQuery) text = text[..ScreenTextMatching.LongestQuery];
        var zone = Rect(message["zone"]);
        if (text.Length == 0 && zone is null) return null;
        var role = Str(message, "role") is { Length: > 0 and <= 24 } r ? r.Trim().ToLowerInvariant() : null;
        var nth = message["nth"] is JsonValue value && value.TryGetValue<double>(out var n) && double.IsFinite(n) ? (int)Math.Clamp(n, 0, 50) : 0;
        return new AnchorRequest(id, new ElementQuery(text, role, Point(message["near"]), Rect(message["within"]), nth), zone);
    }

    /// <summary>Un message cursorTo : le point du canevas où le curseur se pose, et le mot à afficher dans sa bulle.</summary>
    public static (ScreenPoint Point, string? Label)? ParseCursorTo(JsonObject message)
    {
        if (Point(message["at"]) is not { } point) return null;
        var label = Str(message, "label")?.Trim();
        if (label is { Length: > 32 }) label = label[..31] + "…";
        return (point, string.IsNullOrEmpty(label) ? null : label);
    }

    /// <summary>Un message saveNote : les éléments annotés, dans l'ordre.</summary>
    public static IReadOnlyList<AnnotatedItem> ParseSaveNote(JsonObject message)
    {
        if (message["items"] is not JsonArray items) return [];
        var list = new List<AnnotatedItem>();
        foreach (var item in items.Take(40))
        {
            if (item is not JsonObject entry) continue;
            var text = (Str(entry, "text") ?? "").Trim();
            var kind = (Str(entry, "kind") ?? "").Trim();
            if (text.Length is 0 or > 120 || kind.Length is 0 or > 24) continue;
            list.Add(new AnnotatedItem(text, kind));
        }
        return list;
    }

    /// <summary>Le message JSON de la page, quand c'est un objet avec un "type".</summary>
    public static JsonObject? Parse(string json)
    {
        try { return JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static ScreenPoint InScreenshot(CompanionScreenCapture capture, ScreenPoint global) => new(
        (global.X - capture.DisplayFrame.Left) / Math.Max(AnchorGeometry.ScaleX(capture), 0.01),
        (global.Y - capture.DisplayFrame.Top) / Math.Max(AnchorGeometry.ScaleY(capture), 0.01));

    private static ScreenRect Around(ScreenPoint centre, double radius) => new(centre.X - radius, centre.Y - radius, 2 * radius, 2 * radius);

    private static string? Str(JsonObject message, string key) => message[key] is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

    private static double? Num(JsonNode? node) => node is JsonValue value && value.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    private static ScreenPoint? Point(JsonNode? node) =>
        node is JsonArray { Count: >= 2 } pair && Num(pair[0]) is { } x && Num(pair[1]) is { } y ? new ScreenPoint(x, y) : null;

    private static ScreenRect? Rect(JsonNode? node) =>
        node is JsonArray { Count: >= 4 } box && Num(box[0]) is { } x && Num(box[1]) is { } y && Num(box[2]) is { } w && Num(box[3]) is { } h && w > 0 && h > 0
            ? new ScreenRect(x, y, w, h) : null;
}
