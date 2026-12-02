//
//  SnippetExchange.cs
//  PleyCompanion (Extraits de texte)
//
//  Import and export as local JSON files. The export is the same shape as snippets.json
//  ({"format": "pleycompanion-snippets", "version": 1, "snippets": [...]}), without the use counts.
//  An import also reads a bare array of snippets, and Raycast's own snippet export
//  ([{"name": …, "text": …, "keyword": …}]), so moving from Raycast is a single file. Raycast's
//  placeholders are converted on the way in (RaycastPlaceholders), and what could not be kept is listed
//  in Notes. A quicklinks file or an encrypted .rayconfig gets a message saying where it belongs.
//  Parsing never touches the store: SnippetStore.Import decides what is added.
//

using System.Text.Json;
using System.Text.Json.Nodes;
using OpenClicky.Core.Raycast;

namespace OpenClicky.Core.Snippets;

/// <summary>What an import file held: the snippets it could read, or why it could not be read (French).</summary>
public sealed record SnippetImportFile(IReadOnlyList<SnippetDraft> Drafts, string? Error)
{
    /// <summary>What a Raycast import could not keep exactly, one French line per snippet concerned.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    public static SnippetImportFile Failed(string error) => new([], error);
}

public static class SnippetExchange
{
    /// <summary>Bigger files are refused before they are read (a snippet file is a few hundred kilobytes at most).</summary>
    public const long MaxImportBytes = 10 * 1024 * 1024;

    /// <summary>More snippets than this in one file are refused.</summary>
    public const int MaxImportCount = 5_000;

    /// <summary>The suggested file name in the save dialog.</summary>
    public static string SuggestedFileName(DateTimeOffset date) => $"extraits-pleycompanion-{date:yyyy-MM-dd}.json";

    /// <summary>The export file's bytes (UTF-8 JSON). Use counts and dates of use stay on this PC.</summary>
    public static byte[] Export(IEnumerable<Snippet> snippets) =>
        SnippetStore.Serialize(snippets.Select(snippet => snippet with { UseCount = 0, LastUsedAt = null }));

    /// <summary>Reads an import file; never throws on bad content.</summary>
    public static SnippetImportFile Parse(byte[] bytes)
    {
        if (bytes.LongLength > MaxImportBytes) return SnippetImportFile.Failed("Le fichier est trop volumineux (plus de 10 Mo).");
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            return SnippetImportFile.Failed(RaycastImport.Detect(bytes) == ImportFileKind.Encrypted
                ? RaycastImport.EncryptedMessage
                : "Ce fichier n’est pas un fichier JSON valide.");
        }

        JsonArray? items = root switch
        {
            JsonArray array => array,
            JsonObject obj when obj["snippets"] is JsonArray array => array,
            _ => null,
        };
        var kind = RaycastImport.Detect(bytes);
        if (kind == ImportFileKind.Quicklinks) return SnippetImportFile.Failed(RaycastImport.QuicklinksInSnippetsMessage);
        if (items is null) return SnippetImportFile.Failed("Ce fichier ne contient pas d’extraits reconnus.");
        if (root is JsonObject header && header["version"] is JsonValue version &&
            version.TryGetValue<int>(out var number) && number > SnippetStore.FormatVersion)
            return SnippetImportFile.Failed("Ce fichier vient d’une version plus récente de PleyCompanion. Mettez l’application à jour pour l’importer.");
        if (items.Count > MaxImportCount) return SnippetImportFile.Failed($"Le fichier contient plus de {MaxImportCount} extraits.");

        // Raycast's {snippet name="X"} includes another snippet of the same file.
        var raycastTexts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in items.OfType<JsonObject>())
            if (Text(entry, "content") is null && Text(entry, "name") is { } name && Text(entry, "text") is { } text)
                raycastTexts.TryAdd(name.Trim(), text);

        var drafts = new List<SnippetDraft>();
        var notes = new List<string>();
        foreach (var item in items)
        {
            if (item is not JsonObject entry) continue;
            // PleyCompanion: title/content/abbreviation. Raycast: name/text/keyword.
            var content = Text(entry, "content");
            var title = Text(entry, "title") ?? Text(entry, "name") ?? "";
            if (content is null && Text(entry, "text") is { } raycastText)
            {
                var conversion = RaycastPlaceholders.ConvertSnippetText(raycastText,
                    name => raycastTexts.TryGetValue(name.Trim(), out var included) ? included : null);
                content = conversion.Text;
                var label = title.Trim().Length > 0 ? title.Trim() : SnippetRules.FirstLine(raycastText, 40);
                notes.AddRange(conversion.Notes.Select(note => $"« {label} » : {note}"));
                // A snippet that was only {cursor} is empty now: validation will reject it with a reason.
            }
            if (content is null) continue;
            drafts.Add(new SnippetDraft(
                title,
                content,
                Keywords(entry["keywords"]),
                Text(entry, "abbreviation") ?? Text(entry, "keyword"),
                Text(entry, "category"),
                entry["favorite"] is JsonValue favorite && favorite.TryGetValue<bool>(out var isFavorite) && isFavorite));
        }
        if (drafts.Count == 0 && items.Count > 0) return SnippetImportFile.Failed("Aucun extrait lisible dans ce fichier.");
        return new SnippetImportFile(drafts, null) { Notes = notes };
    }

    private static string? Text(JsonObject entry, string name) =>
        entry[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static IReadOnlyList<string> Keywords(JsonNode? node) => node switch
    {
        JsonArray array => array.OfType<JsonValue>().Select(value => value.TryGetValue<string>(out var text) ? text : null).OfType<string>().ToArray(),
        JsonValue value when value.TryGetValue<string>(out var text) => SnippetRules.ParseKeywords(text),
        _ => [],
    };
}
