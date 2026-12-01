//
//  ClipItem.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  One copy kept in the history, and one copy just read from the clipboard (ClipCapture). Texts and
//  file lists live in the history file; an image's PNG lives in its own protected file beside it,
//  and a small thumbnail in the thumbnails folder for the launcher's preview.
//

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using OpenClicky.Core.Plugins.ClipboardList;

namespace OpenClicky.Core.ClipHistory;

[JsonConverter(typeof(JsonStringEnumConverter<ClipKind>))]
public enum ClipKind
{
    Text,
    /// <summary>A single http, https or mailto address and nothing else.</summary>
    Link,
    Files,
    Image,
}

/// <summary>What was read from the clipboard, before the history decides to keep it.</summary>
public sealed record ClipCapture
{
    public required ClipKind Kind { get; init; }
    public string? Text { get; init; }
    public IReadOnlyList<string>? Paths { get; init; }
    /// <summary>The image as PNG.</summary>
    public byte[]? Png { get; init; }
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
    /// <summary>The executable that put it on the clipboard, or the app in front when Windows does not say ("WINWORD.EXE").</summary>
    public string? SourceApp { get; init; }
    /// <summary>Its name for people ("Microsoft Word").</summary>
    public string? SourceName { get; init; }

    public static ClipCapture FromText(string text, string? sourceApp = null, string? sourceName = null) => new()
    {
        Kind = ClipboardContent.LinkIn(text.Trim()) is not null ? ClipKind.Link : ClipKind.Text,
        Text = text,
        SourceApp = sourceApp,
        SourceName = sourceName,
    };

    /// <summary>The fingerprint two equal copies share (SHA-256 of the kind and the content), so a copy made again moves up.</summary>
    public string Fingerprint()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(Kind + "\n"));
        switch (Kind)
        {
            case ClipKind.Image:
                hash.AppendData(Png ?? []);
                break;
            case ClipKind.Files:
                foreach (var path in Paths ?? []) hash.AppendData(Encoding.UTF8.GetBytes(path.ToUpperInvariant() + "\n"));
                break;
            default:
                hash.AppendData(Encoding.UTF8.GetBytes(Text ?? ""));
                break;
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}

/// <summary>One copy in the history. Field names are the history file's; keep them.</summary>
public sealed record ClipItem
{
    [JsonPropertyName("id")] public required Guid Id { get; init; }
    [JsonPropertyName("kind")] public required ClipKind Kind { get; init; }
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("paths")] public IReadOnlyList<string>? Paths { get; init; }
    [JsonPropertyName("imageWidth")] public int ImageWidth { get; init; }
    [JsonPropertyName("imageHeight")] public int ImageHeight { get; init; }
    [JsonPropertyName("imageBytes")] public long ImageBytes { get; init; }
    [JsonPropertyName("fingerprint")] public required string Fingerprint { get; init; }
    /// <summary>The last time it was copied (the list's order).</summary>
    [JsonPropertyName("copiedAt")] public required DateTimeOffset CopiedAt { get; init; }
    [JsonPropertyName("firstCopiedAt")] public DateTimeOffset? FirstCopiedAt { get; init; }
    [JsonPropertyName("copyCount")] public int CopyCount { get; init; } = 1;
    [JsonPropertyName("pinned")] public bool Pinned { get; init; }
    [JsonPropertyName("sourceApp")] public string? SourceApp { get; init; }
    [JsonPropertyName("sourceName")] public string? SourceName { get; init; }

    /// <summary>One line for a row: the text's first line, the address without its scheme, the file names, « Image 1200 × 800 ».</summary>
    [JsonIgnore]
    public string Title => Kind switch
    {
        ClipKind.Text => FirstLine(Text ?? "", 120) is { Length: > 0 } line ? line : "Texte vide",
        ClipKind.Link => WithoutScheme(Text ?? ""),
        ClipKind.Files => FilesTitle(Paths ?? []),
        ClipKind.Image => ImageWidth > 0 && ImageHeight > 0 ? $"Image {ImageWidth} × {ImageHeight}" : "Image",
        _ => "",
    };

    /// <summary>« Texte · 142 caractères », « Lien », « 3 fichiers », « Image PNG · 1,2 Mo ».</summary>
    [JsonIgnore]
    public string KindLabel => Kind switch
    {
        ClipKind.Text => Text is { } text ? Characters(text) : "Texte",
        ClipKind.Link => "Lien",
        ClipKind.Files => (Paths?.Count ?? 0) <= 1 ? "Fichier" : $"{Paths!.Count} fichiers",
        ClipKind.Image => ImageBytes > 0 ? $"Image · {Size(ImageBytes)}" : "Image",
        _ => "",
    };

    /// <summary>Segoe Fluent Icons: Page, Link, Document / Copy (several), Photo; a pin when pinned.</summary>
    [JsonIgnore]
    public string Glyph => Pinned ? "" : Kind switch
    {
        ClipKind.Link => "",
        ClipKind.Files => (Paths?.Count ?? 0) > 1 ? "" : "",
        ClipKind.Image => "",
        _ => "",
    };

    /// <summary>The text shown in a preview: the text (cut), the address, the full paths one per line.</summary>
    public string PreviewText(int maxCharacters = 4000) => Kind switch
    {
        ClipKind.Files => string.Join(Environment.NewLine, Paths ?? []),
        ClipKind.Image => Title,
        _ => Cut(Text ?? "", maxCharacters),
    };

    /// <summary>What the search looks at: the text (its start), the paths, the source app.</summary>
    [JsonIgnore]
    public string SearchText => string.Join(" ", new[]
    {
        Kind == ClipKind.Files ? string.Join(" ", Paths ?? []) : Cut(Text ?? "", 4000),
        Kind == ClipKind.Image ? "image capture" : "",
        SourceName ?? "",
        SourceApp is { } app ? Path.GetFileNameWithoutExtension(app) : "",
    }.Where(part => part.Length > 0));

    internal static string FirstLine(string text, int max)
    {
        var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(part => part.Trim()).FirstOrDefault(part => part.Length > 0) ?? "";
        var collapsed = string.Join(" ", line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return Cut(collapsed, max);
    }

    internal static string Cut(string text, int max)
    {
        if (text.Length <= max) return text;
        var cut = max - 1;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut].TrimEnd() + "…";
    }

    private static string WithoutScheme(string address)
    {
        var trimmed = address.Trim();
        var schemeEnd = trimmed.IndexOf("://", StringComparison.Ordinal);
        return Cut(schemeEnd > 0 ? trimmed[(schemeEnd + 3)..] : trimmed, 120);
    }

    private static string FilesTitle(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return "Fichiers";
        var first = Path.GetFileName(paths[0].TrimEnd('\\', '/'));
        if (first.Length == 0) first = paths[0];
        return paths.Count > 1 ? $"{first} et {paths.Count - 1} autre{(paths.Count > 2 ? "s" : "")}" : first;
    }

    private static string Characters(string text)
    {
        var count = new StringInfo(text).LengthInTextElements;
        return count <= 1 ? $"Texte · {count} caractère" : $"Texte · {count.ToString("N0", French)} caractères";
    }

    internal static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} o",
        < 1024 * 1024 => $"{(bytes / 1024.0).ToString("0", French)} Ko",
        _ => $"{(bytes / (1024.0 * 1024)).ToString("0.0", French)} Mo",
    };

    internal static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");
}
