//
//  SnippetExchange.cs
//  PleyCompanion (Extraits de texte)
//
//  Import and export as local JSON files. The export is the same shape as snippets.json
//  ({"format": "pleycompanion-snippets", "version": 1, "snippets": [...]}), without the use counts.
//  An import also reads a bare array of snippets, and Raycast's own snippet export
//  ([{"name": …, "text": …, "keyword": …}]), so moving from Raycast is a single file.
//  Parsing never touches the store: SnippetStore.Import decides what is added.
//

using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenClicky.Core.Snippets;

/// <summary>What an import file held: the snippets it could read, or why it could not be read (French).</summary>
public sealed record SnippetImportFile(IReadOnlyList<SnippetDraft> Drafts, string? Error)
{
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
            return SnippetImportFile.Failed("Ce fichier n’est pas un fichier JSON valide.");
        }

        JsonArray? items = root switch
        {
            JsonArray array => array,
            JsonObject obj when obj["snippets"] is JsonArray array => array,
            _ => null,
        };
        if (items is null) return SnippetImportFile.Failed("Ce fichier ne contient pas d’extraits reconnus.");
        if (root is JsonObject header && header["version"] is JsonValue version &&
            version.TryGetValue<int>(out var number) && number > SnippetStore.FormatVersion)
            return SnippetImportFile.Failed("Ce fichier vient d’une version plus récente de PleyCompanion. Mettez l’application à jour pour l’importer.");
        if (items.Count > MaxImportCount) return SnippetImportFile.Failed($"Le fichier contient plus de {MaxImportCount} extraits.");

        var drafts = new List<SnippetDraft>();
        foreach (var item in items)
        {
            if (item is not JsonObject entry) continue;
            // PleyCompanion: title/content/abbreviation. Raycast: name/text/keyword.
            var content = Text(entry, "content") ?? Text(entry, "text");
            if (content is null) continue;
            drafts.Add(new SnippetDraft(
                Text(entry, "title") ?? Text(entry, "name") ?? "",
                content,
                Keywords(entry["keywords"]),
                Text(entry, "abbreviation") ?? Text(entry, "keyword"),
                Text(entry, "category"),
                entry["favorite"] is JsonValue favorite && favorite.TryGetValue<bool>(out var isFavorite) && isFavorite));
        }
        if (drafts.Count == 0 && items.Count > 0) return SnippetImportFile.Failed("Aucun extrait lisible dans ce fichier.");
        return new SnippetImportFile(drafts, null);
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
