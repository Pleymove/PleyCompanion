// How a file appears in the launcher: its glyph, its subtitle ("PDF · Documents\Factures · 2,1 Mo · hier à 14:05"),
// the facts of its preview, and whether opening it starts a program (then the launcher asks first).

using System.Globalization;

namespace OpenClicky.Core.FileSearch;

public enum FilePreviewKind
{
    /// <summary>Only the facts (type, size, date, location).</summary>
    None,

    /// <summary>The first lines of a text file.</summary>
    Text,

    /// <summary>A picture WPF decodes itself.</summary>
    Image,

    /// <summary>A folder: its first entries.</summary>
    Folder,
}

public static class FileFacts
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".log", ".csv", ".tsv", ".json", ".jsonc", ".xml", ".yml", ".yaml", ".ini", ".cfg",
        ".conf", ".toml", ".env.example", ".cs", ".csproj", ".props", ".targets", ".sln", ".xaml", ".js", ".mjs", ".ts",
        ".tsx", ".jsx", ".py", ".ps1", ".psm1", ".bat", ".cmd", ".sh", ".html", ".htm", ".css", ".scss", ".sql", ".java",
        ".c", ".h", ".cpp", ".hpp", ".go", ".rs", ".rb", ".php", ".swift", ".kt", ".lua", ".r", ".tex", ".srt", ".vtt",
        ".reg", ".gitignore", ".editorconfig",
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".ico",
    };

    // Files that run code when opened: the launcher asks before Enter starts them, as Windows does for downloads.
    private static readonly HashSet<string> ProgramExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".bat", ".cmd", ".com", ".ps1", ".psm1", ".vbs",
        ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".scr", ".pif", ".reg", ".cpl", ".msc", ".jar", ".application",
    };

    private static readonly Dictionary<string, string> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "PDF", [".docx"] = "Word", [".doc"] = "Word", [".xlsx"] = "Excel", [".xls"] = "Excel", [".csv"] = "CSV",
        [".pptx"] = "PowerPoint", [".ppt"] = "PowerPoint", [".txt"] = "Texte", [".md"] = "Markdown", [".zip"] = "Archive ZIP",
        [".7z"] = "Archive 7-Zip", [".rar"] = "Archive RAR", [".png"] = "Image PNG", [".jpg"] = "Image JPEG",
        [".jpeg"] = "Image JPEG", [".gif"] = "Image GIF", [".webp"] = "Image WebP", [".heic"] = "Photo HEIC",
        [".mp4"] = "Vidéo MP4", [".mov"] = "Vidéo MOV", [".mkv"] = "Vidéo MKV", [".mp3"] = "Audio MP3", [".wav"] = "Audio WAV",
        [".m4a"] = "Audio M4A", [".exe"] = "Application", [".msi"] = "Installateur", [".lnk"] = "Raccourci",
        [".pleydessin"] = "Dessin PleyCompanion", [".html"] = "Page web", [".htm"] = "Page web", [".json"] = "JSON",
    };

    public static bool StartsProgram(string path) => ProgramExtensions.Contains(Path.GetExtension(path));

    public static FilePreviewKind PreviewKind(FileHit hit)
    {
        if (hit.IsFolder) return FilePreviewKind.Folder;
        var extension = Path.GetExtension(hit.Path);
        if (ImageExtensions.Contains(extension)) return FilePreviewKind.Image;
        if (TextExtensions.Contains(extension) || hit.Name.Equals(".gitignore", StringComparison.OrdinalIgnoreCase)) return FilePreviewKind.Text;
        return FilePreviewKind.None;
    }

    /// <summary>"PDF", "Dossier", the type Windows gave, or the extension in capitals.</summary>
    public static string Kind(FileHit hit)
    {
        if (hit.IsFolder) return "Dossier";
        var extension = Path.GetExtension(hit.Path);
        if (Kinds.TryGetValue(extension, out var known)) return known;
        if (hit.TypeText.Length is > 0 and <= 40) return hit.TypeText;
        return extension.Length > 1 ? extension[1..].ToUpperInvariant() : "Fichier";
    }

    /// <summary>A Segoe Fluent Icons glyph for the kind of file.</summary>
    public static string Glyph(FileHit hit)
    {
        if (hit.IsFolder) return "";
        return Path.GetExtension(hit.Path).ToLowerInvariant() switch
        {
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".heic" or ".tif" or ".tiff" or ".ico" or ".svg" => "",
            ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm" or ".wmv" => "",
            ".mp3" or ".wav" or ".m4a" or ".flac" or ".ogg" or ".wma" => "",
            ".zip" or ".7z" or ".rar" or ".tar" or ".gz" => "",
            ".exe" or ".msi" or ".msix" or ".appx" or ".lnk" => "",
            ".cs" or ".js" or ".ts" or ".py" or ".ps1" or ".json" or ".xml" or ".html" or ".css" or ".sql" or ".sh" or ".bat" or ".cmd" => "",
            _ => "",
        };
    }

    /// <summary>"PDF · Documents\Factures · 2,1 Mo · hier à 14:05"</summary>
    public static string Subtitle(FileHit hit, string? home, DateTimeOffset now)
    {
        var parts = new List<string> { Kind(hit), Location(hit.Path, home) };
        if (!hit.IsFolder && hit.Size is { } size) parts.Add(Size(size));
        if (hit.Modified is { } modified) parts.Add(Modified(modified, now));
        return string.Join(" · ", parts.Where(part => part.Length > 0));
    }

    /// <summary>The folder holding <paramref name="path"/>, relative to the personal folder when it is inside it, shortened from the left.</summary>
    public static string Location(string path, string? home, int maxLength = 56)
    {
        var folder = FileSearchText.DirectoryName(path);
        if (home is { Length: > 0 } && FileExclusions.Within(folder, home.TrimEnd('\\')))
        {
            folder = folder.Length > home.TrimEnd('\\').Length ? folder[(home.TrimEnd('\\').Length + 1)..] : "Dossier personnel";
        }
        if (folder.Length <= maxLength) return folder;
        return "…" + folder[^(maxLength - 1)..];
    }

    /// <summary>"0 octet", "512 octets", "12,4 Ko", "3,1 Mo", "1,2 Go".</summary>
    public static string Size(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return bytes <= 1 ? $"{bytes} octet" : $"{bytes} octets";
        string[] units = ["Ko", "Mo", "Go", "To"];
        double value = bytes;
        var unit = -1;
        do { value /= 1024; unit++; } while (value >= 1024 && unit < units.Length - 1);
        var format = value >= 100 ? "0" : "0.#";
        return value.ToString(format, French) + " " + units[unit];
    }

    /// <summary>"à l’instant", "il y a 5 min", "aujourd’hui à 14:05", "hier à 09:12", "12 nov.", "12 nov. 2025".</summary>
    public static string Modified(DateTimeOffset modified, DateTimeOffset now)
    {
        var local = modified.ToOffset(now.Offset);
        var age = now - local;
        if (age < TimeSpan.Zero) return local.ToString("d MMM yyyy", French);
        if (age < TimeSpan.FromMinutes(1)) return "à l’instant";
        if (age < TimeSpan.FromHours(1)) return $"il y a {(int)age.TotalMinutes} min";
        if (local.Date == now.Date) return "aujourd’hui à " + local.ToString("HH:mm", French);
        if (local.Date == now.Date.AddDays(-1)) return "hier à " + local.ToString("HH:mm", French);
        return local.Year == now.Year ? local.ToString("d MMM", French) : local.ToString("d MMM yyyy", French);
    }

    /// <summary>The preview's facts, in display order.</summary>
    public static IReadOnlyList<(string Label, string Value)> Details(FileHit hit, string? home, DateTimeOffset now)
    {
        var facts = new List<(string, string)> { ("Type", Kind(hit)) };
        if (!hit.IsFolder && hit.Size is { } size) facts.Add(("Taille", Size(size)));
        if (hit.Modified is { } modified) facts.Add(("Modifié", Modified(modified, now)));
        facts.Add(("Emplacement", Location(hit.Path, home, maxLength: 80)));
        return facts;
    }
}
