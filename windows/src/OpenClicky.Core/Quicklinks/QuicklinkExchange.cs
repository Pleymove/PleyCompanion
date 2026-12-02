// Reading a quicklinks import file. Two shapes are understood:
//  - Raycast's « Export Quicklinks »: [{"name", "link", "openWith"?, "iconName"?}]. The link's argument
//    ({argument name="query"}) becomes {query}; folders, files and app links (~/Downloads, shortcuts://…)
//    are skipped with a reason, since a PleyCompanion quicklink only ever opens a web page.
//  - PleyCompanion's own quicklinks.json ({"version": 1, "links": [{"name", "url", "keywords"…}]}) or a bare array.
// Parsing never touches the store: QuicklinkStore.Import decides what is added, and checks every address again.

using System.Text.Json;
using System.Text.Json.Nodes;
using OpenClicky.Core.Raycast;

namespace OpenClicky.Core.Quicklinks;

/// <summary>What an import file held: the links to add, those skipped (with why), notes on what changed, or an error.</summary>
public sealed record QuicklinkImportFile(
    IReadOnlyList<QuicklinkDraft> Drafts,
    IReadOnlyList<string> Skipped,
    IReadOnlyList<string> Notes,
    string? Error)
{
    public static QuicklinkImportFile Failed(string error) => new([], [], [], error);
}

public static class QuicklinkExchange
{
    /// <summary>Bigger files are refused before they are read.</summary>
    public const long MaxImportBytes = 5 * 1024 * 1024;

    /// <summary>More entries than this in one file are refused (the store keeps 500 links at most).</summary>
    public const int MaxImportCount = 2_000;

    /// <summary>Reads an import file; never throws on bad content.</summary>
    public static QuicklinkImportFile Parse(byte[] bytes)
    {
        if (bytes.LongLength > MaxImportBytes) return QuicklinkImportFile.Failed("Le fichier est trop volumineux (plus de 5 Mo).");
        var kind = RaycastImport.Detect(bytes);
        if (kind == ImportFileKind.Encrypted) return QuicklinkImportFile.Failed(RaycastImport.EncryptedMessage);
        if (kind == ImportFileKind.Snippets) return QuicklinkImportFile.Failed(RaycastImport.SnippetsInQuicklinksMessage);

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            return QuicklinkImportFile.Failed("Ce fichier n’est pas un fichier JSON valide.");
        }
        var items = root switch
        {
            JsonArray array => array,
            JsonObject obj when obj["links"] is JsonArray array => array,
            _ => null,
        };
        if (items is null || kind != ImportFileKind.Quicklinks)
            return QuicklinkImportFile.Failed("Ce fichier ne contient pas de liens rapides reconnus.");
        if (root is JsonObject header && header["version"] is JsonValue version &&
            version.TryGetValue<int>(out var number) && number > QuicklinkStore.FileVersion)
            return QuicklinkImportFile.Failed("Ce fichier vient d’une version plus récente de PleyCompanion. Mettez l’application à jour pour l’importer.");
        if (items.Count > MaxImportCount) return QuicklinkImportFile.Failed($"Le fichier contient plus de {MaxImportCount} liens.");

        var drafts = new List<QuicklinkDraft>();
        var skipped = new List<string>();
        var notes = new List<string>();
        var openWith = 0;
        foreach (var entry in items.OfType<JsonObject>())
        {
            var name = Clip((Text(entry, "name") ?? "").Trim());
            if (Text(entry, "url") is { } url)
            {
                // PleyCompanion's own shape: the address is already in its terms.
                drafts.Add(new QuicklinkDraft(name, url, Keywords(entry["keywords"]), Text(entry, "icon"),
                    entry["favorite"] is JsonValue favorite && favorite.TryGetValue<bool>(out var isFavorite) && isFavorite));
                continue;
            }
            if (Text(entry, "link") is not { } link) continue;
            var label = name.Length > 0 ? name : link;
            var conversion = RaycastPlaceholders.ConvertQuicklinkLink(link);
            if (!conversion.IsValid)
            {
                skipped.Add($"{label} : {conversion.Error}");
                continue;
            }
            notes.AddRange(conversion.Notes.Select(note => $"« {label} » : {note}"));
            if (Text(entry, "openWith") is { Length: > 0 }) openWith++;
            // No name in Raycast is unusual; the site's host is the best stand-in.
            if (name.Length == 0) name = Clip(QuicklinkUrl.DisplayHost(conversion.Url));
            drafts.Add(new QuicklinkDraft(name, conversion.Url!));
        }
        if (openWith > 0)
            notes.Add(openWith == 1
                ? "1 lien s’ouvrira dans le navigateur par défaut, et non dans l’application choisie dans Raycast."
                : $"{openWith} liens s’ouvriront dans le navigateur par défaut, et non dans l’application choisie dans Raycast.");
        if (drafts.Count == 0 && skipped.Count == 0) return QuicklinkImportFile.Failed("Aucun lien lisible dans ce fichier.");
        return new QuicklinkImportFile(drafts, skipped, notes, null);
    }

    private static string Clip(string name) =>
        name.Length <= QuicklinkDraft.MaxNameLength ? name : name[..(QuicklinkDraft.MaxNameLength - 1)].TrimEnd() + "…";

    private static string? Text(JsonObject entry, string name) =>
        entry[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string Keywords(JsonNode? node) => node switch
    {
        JsonArray array => string.Join(", ", array.OfType<JsonValue>().Select(value => value.TryGetValue<string>(out var text) ? text : null).OfType<string>()),
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        _ => "",
    };
}
