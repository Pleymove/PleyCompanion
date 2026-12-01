// The folders the file search never shows. Two kinds of entries, one per line in the settings:
// - a full path ("C:\Users\Pierre\Documents\Archives", "%USERPROFILE%\OneDrive\Perso"): that folder and everything in it;
// - a bare folder name ("node_modules", ".git"): every folder with that name, wherever it is.
// Stored as a string array in the preferences (FileSearchSettings.Excluded). A missing value means the defaults; an
// empty array means "exclude nothing", which the person can choose.

namespace OpenClicky.Core.FileSearch;

public sealed class FileExclusions
{
    /// <summary>Program data and developer folders: thousands of files nobody opens from a launcher.</summary>
    public static readonly IReadOnlyList<string> Defaults = ["AppData", "node_modules", ".git", "$Recycle.Bin"];

    /// <summary>More entries are ignored: each one is a condition of every index query.</summary>
    public const int MaxEntries = 64;

    private readonly List<string> prefixes = [];
    private readonly HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The cleaned entries, in the order given (paths expanded, duplicates and blanks removed).</summary>
    public IReadOnlyList<string> Entries { get; }

    /// <summary>Full folder paths, without a trailing separator.</summary>
    public IReadOnlyList<string> Paths => prefixes;

    /// <summary>Bare folder names.</summary>
    public IReadOnlyCollection<string> Names => names;

    public static FileExclusions None { get; } = new([]);

    public FileExclusions(IEnumerable<string?> entries, Func<string, string>? expand = null)
    {
        expand ??= Environment.ExpandEnvironmentVariables;
        var kept = new List<string>();
        foreach (var raw in entries)
        {
            if (kept.Count >= MaxEntries) break;
            if (Clean(raw, expand) is not { } entry) continue;
            if (kept.Contains(entry, StringComparer.OrdinalIgnoreCase)) continue;
            kept.Add(entry);
            if (IsPath(entry)) prefixes.Add(entry);
            else names.Add(entry);
        }
        Entries = kept;
    }

    /// <summary>The exclusions saved in the preferences: the defaults when nothing was ever saved.</summary>
    public static FileExclusions FromPreferences(string[]? stored) => new(stored ?? Defaults);

    /// <summary>The settings' text: one entry per line.</summary>
    public static FileExclusions FromText(string? text) =>
        new((text ?? "").Split(['\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The settings' text for these entries: one per line.</summary>
    public string ToText() => string.Join(Environment.NewLine, Entries);

    /// <summary>The stored entries plus <paramref name="folder"/>, or the same entries when it is already excluded.</summary>
    public static string[] With(string[]? stored, string folder)
    {
        var current = (stored ?? Defaults).ToList();
        var cleaned = Clean(folder, path => path);
        if (cleaned is null || current.Any(entry => string.Equals(Clean(entry, path => path), cleaned, StringComparison.OrdinalIgnoreCase)))
            return current.ToArray();
        current.Add(cleaned);
        return current.ToArray();
    }

    /// <summary>The stored entries without <paramref name="entry"/> (the defaults when nothing was saved yet).</summary>
    public static string[] Without(string[]? stored, string entry)
    {
        var cleaned = Clean(entry, path => path);
        return (stored ?? Defaults)
            .Where(current => !string.Equals(Clean(current, Environment.ExpandEnvironmentVariables), cleaned, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    /// <summary>True when <paramref name="path"/> is an excluded folder or lies inside one.</summary>
    public bool Excludes(string path)
    {
        if (string.IsNullOrEmpty(path)) return true;
        var normal = Normalize(path);
        foreach (var prefix in prefixes)
            if (Within(normal, prefix)) return true;
        if (names.Count == 0) return false;
        foreach (var segment in normal.Split('\\', StringSplitOptions.RemoveEmptyEntries))
            if (names.Contains(segment)) return true;
        return false;
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or inside it (no partial name: "C:\A" doesn't hold "C:\AB").</summary>
    public static bool Within(string path, string folder)
    {
        if (folder.EndsWith('\\')) return path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
        return path.Length == folder.Length ? path.Equals(folder, StringComparison.OrdinalIgnoreCase)
            : path.Length > folder.Length && path[folder.Length] == '\\' && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPath(string entry) => entry.Contains('\\') || entry.Contains(':');

    private static string Normalize(string path) => path.Replace('/', '\\');

    private static string? Clean(string? raw, Func<string, string> expand)
    {
        var entry = raw?.Trim().Trim('"').Trim();
        if (string.IsNullOrEmpty(entry)) return null;
        entry = Normalize(expand(entry));
        // "C:\" stays "C:\" (a whole drive); "C:\Archives\" becomes "C:\Archives".
        if (entry.Length > 3 || !entry.EndsWith(":\\", StringComparison.Ordinal)) entry = entry.TrimEnd('\\');
        if (entry.Length < 2 || entry.Any(char.IsControl)) return null;
        // A relative path with separators ("Projets\Vieux") can't be matched reliably: keep names and absolute paths only.
        if (entry.Contains('\\') && !(entry.Length >= 3 && entry[1] == ':' && entry[2] == '\\') && !entry.StartsWith("\\\\", StringComparison.Ordinal))
            return null;
        return entry;
    }
}
