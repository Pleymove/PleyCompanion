//
//  RaycastImport.cs
//  PleyCompanion (import depuis Raycast)
//
//  Which kind of file the person picked. Raycast's « Export Snippets » and « Export Quicklinks »
//  commands write plain JSON arrays ([{"name", "text", "keyword"}] and [{"name", "link", "openWith",
//  "iconName"}]); « Export Settings & Data » writes an encrypted .rayconfig file that cannot be read
//  without Raycast. Knowing the kind lets each window say where a file belongs instead of « not recognised ».
//

using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenClicky.Core.Raycast;

public enum ImportFileKind
{
    Unknown,
    /// <summary>Snippets: Raycast's export or PleyCompanion's own.</summary>
    Snippets,
    /// <summary>Quicklinks: Raycast's export or PleyCompanion's own.</summary>
    Quicklinks,
    /// <summary>Not JSON at all: most likely Raycast's encrypted .rayconfig.</summary>
    Encrypted,
}

public static class RaycastImport
{
    public const string EncryptedMessage =
        "Ce fichier n’est pas lisible : l’export complet de Raycast (.rayconfig) est chiffré. Dans Raycast, utilisez plutôt les commandes « Export Snippets » et « Export Quicklinks », qui créent des fichiers JSON.";

    public const string QuicklinksInSnippetsMessage =
        "Ce fichier contient des liens rapides : importez-le depuis la fenêtre Liens rapides (bouton « Importer »).";

    public const string SnippetsInQuicklinksMessage =
        "Ce fichier contient des extraits de texte : importez-le depuis la fenêtre Extraits (bouton « Importer »).";

    /// <summary>Guesses the kind from the content, never from the file name. Never throws.</summary>
    public static ImportFileKind Detect(ReadOnlySpan<byte> bytes)
    {
        var start = bytes;
        if (start.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) start = start[3..];
        var trimmed = start.TrimStart((ReadOnlySpan<byte>)[(byte)' ', (byte)'\t', (byte)'\r', (byte)'\n']);
        if (trimmed.IsEmpty) return ImportFileKind.Unknown;
        if (trimmed[0] != (byte)'[' && trimmed[0] != (byte)'{')
            return trimmed.Contains((byte)0) || LooksBinary(trimmed) ? ImportFileKind.Encrypted : ImportFileKind.Unknown;

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(trimmed, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            return ImportFileKind.Unknown;
        }
        switch (root)
        {
            case JsonObject obj when obj["snippets"] is JsonArray:
                return ImportFileKind.Snippets;
            case JsonObject obj when obj["links"] is JsonArray:
                return ImportFileKind.Quicklinks;
            case JsonArray array:
                int snippets = 0, links = 0;
                foreach (var item in array.OfType<JsonObject>())
                {
                    if (item["text"] is JsonValue || item["content"] is JsonValue) snippets++;
                    else if (item["link"] is JsonValue || item["url"] is JsonValue) links++;
                }
                if (snippets == 0 && links == 0) return ImportFileKind.Unknown;
                return links > snippets ? ImportFileKind.Quicklinks : ImportFileKind.Snippets;
            default:
                return ImportFileKind.Unknown;
        }
    }

    private static bool LooksBinary(ReadOnlySpan<byte> bytes)
    {
        var sample = bytes[..Math.Min(bytes.Length, 512)];
        var control = 0;
        foreach (var b in sample)
            if (b < 0x09 || (b > 0x0D && b < 0x20)) control++;
        return control > sample.Length / 20;
    }
}
