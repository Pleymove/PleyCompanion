// The Obsidian setup assistant's logic: finds Obsidian on this PC and the vaults it already knows, finds vaults in the
// usual folders when it doesn't, creates a new vault when there is none, and builds the links that open a vault or a
// note in Obsidian. Installing Obsidian is the person's choice: the official download page (obsidian.md) or the
// official winget package, never a copy carried by PleyCompanion. Nothing here sends anything anywhere.

using System.Text;
using System.Text.Json;

namespace OpenClicky.Core.PleyMemory;

/// <summary>Where this PC keeps what the assistant looks at (the user's own folders).</summary>
/// <param name="RoamingAppData">%APPDATA%, where Obsidian keeps « obsidian\obsidian.json ».</param>
/// <param name="LocalAppData">%LOCALAPPDATA%, where Obsidian installs for one account (« Programs\Obsidian »).</param>
/// <param name="ProgramFiles">Where Obsidian installs for every account, when it does.</param>
/// <param name="SearchRoots">Folders looked through for vaults (Documents, OneDrive, the user's folder).</param>
/// <param name="ProtocolRegistered">Whether « obsidian:// » links open an app (read in the registry by the Windows side).</param>
public sealed record ObsidianEnvironment(string? RoamingAppData, string? LocalAppData, string? ProgramFiles, IReadOnlyList<string> SearchRoots, bool ProtocolRegistered);

/// <summary>A vault found on this PC.</summary>
/// <param name="KnownToObsidian">Listed by Obsidian itself (opened there before).</param>
public sealed record FoundVault(string Path, string Name, bool KnownToObsidian, bool IsOpen, DateTimeOffset? LastOpened);

/// <summary>What the assistant found.</summary>
public sealed record ObsidianDetection(bool IsInstalled, string? ExecutablePath, IReadOnlyList<FoundVault> Vaults)
{
    public string Sentence => (IsInstalled, Vaults.Count) switch
    {
        (true, 0) => "Obsidian est installé, mais aucun coffre n’a été trouvé sur ce PC.",
        (true, 1) => "Obsidian est installé. Un coffre a été trouvé.",
        (true, var count) => $"Obsidian est installé. {count} coffres ont été trouvés.",
        (false, 0) => "Obsidian n’est pas installé et aucun coffre n’a été trouvé. Vous pouvez créer un coffre maintenant : c’est un simple dossier.",
        (false, 1) => "Obsidian n’est pas installé, mais un coffre a été trouvé.",
        (false, var count) => $"Obsidian n’est pas installé, mais {count} coffres ont été trouvés.",
    };
}

public sealed record VaultCreation(string? Path, string? Problem, bool AlreadyExisted = false);

public static class ObsidianSetup
{
    public const string DownloadPage = "https://obsidian.md/download";
    public const string WingetPackage = "Obsidian.Obsidian";
    public const string DefaultVaultName = "Pley Vault";
    public const string WelcomeNoteName = "Bienvenue.md";
    private const int MaximumVaults = 30;
    private const int MaximumFoldersVisited = 400;
    private const int SearchDepth = 2;

    /// <summary>The usual places of Obsidian.exe.</summary>
    public static IEnumerable<string> ExecutableCandidates(ObsidianEnvironment environment)
    {
        if (!string.IsNullOrEmpty(environment.LocalAppData))
        {
            yield return Path.Combine(environment.LocalAppData, "Programs", "Obsidian", "Obsidian.exe");
            yield return Path.Combine(environment.LocalAppData, "Obsidian", "Obsidian.exe");
        }
        if (!string.IsNullOrEmpty(environment.ProgramFiles)) yield return Path.Combine(environment.ProgramFiles, "Obsidian", "Obsidian.exe");
    }

    /// <summary>Looks for Obsidian and its vaults. Reads files only; off the interface thread.</summary>
    public static ObsidianDetection Detect(ObsidianEnvironment environment, CancellationToken cancellationToken = default)
    {
        var executable = ExecutableCandidates(environment).FirstOrDefault(SafeFileExists);
        var vaults = new List<FoundVault>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var vault in KnownVaults(environment.RoamingAppData))
            if (seen.Add(Normalize(vault.Path))) vaults.Add(vault);
        foreach (var path in SearchVaults(environment.SearchRoots, cancellationToken))
        {
            if (vaults.Count >= MaximumVaults) break;
            if (seen.Add(Normalize(path))) vaults.Add(new FoundVault(path, Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), false, false, null));
        }
        var ordered = vaults
            .OrderByDescending(vault => vault.IsOpen)
            .ThenByDescending(vault => vault.KnownToObsidian)
            .ThenByDescending(vault => vault.LastOpened ?? DateTimeOffset.MinValue)
            .ThenBy(vault => vault.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaximumVaults)
            .ToList();
        var installed = executable is not null || environment.ProtocolRegistered || File.Exists(ObsidianConfigPath(environment.RoamingAppData) ?? "");
        return new ObsidianDetection(installed, executable, ordered);
    }

    public static string? ObsidianConfigPath(string? roamingAppData) =>
        string.IsNullOrEmpty(roamingAppData) ? null : Path.Combine(roamingAppData, "obsidian", "obsidian.json");

    /// <summary>The vaults listed in Obsidian's own « obsidian.json » that still exist.</summary>
    public static IReadOnlyList<FoundVault> KnownVaults(string? roamingAppData)
    {
        var file = ObsidianConfigPath(roamingAppData);
        if (file is null) return [];
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > 1_000_000) return [];
            return ParseKnownVaults(File.ReadAllText(file, Encoding.UTF8));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Reads « obsidian.json » (« vaults »: { id: { path, ts, open } }); keeps the folders that exist.</summary>
    public static IReadOnlyList<FoundVault> ParseKnownVaults(string json)
    {
        var vaults = new List<FoundVault>();
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("vaults", out var list) || list.ValueKind != JsonValueKind.Object) return [];
            foreach (var entry in list.EnumerateObject())
            {
                if (vaults.Count >= MaximumVaults) break;
                var value = entry.Value;
                if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("path", out var pathElement) || pathElement.ValueKind != JsonValueKind.String) continue;
                var path = pathElement.GetString();
                if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !SafeDirectoryExists(path)) continue;
                DateTimeOffset? opened = value.TryGetProperty("ts", out var ts) && ts.ValueKind == JsonValueKind.Number && ts.TryGetInt64(out var milliseconds) && milliseconds > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(Math.Min(milliseconds, 253402300799999)) : null;
                var isOpen = value.TryGetProperty("open", out var open) && open.ValueKind == JsonValueKind.True;
                vaults.Add(new FoundVault(path, Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), true, isOpen, opened));
            }
        }
        catch (JsonException) { return []; }
        return vaults;
    }

    /// <summary>Folders holding « .obsidian » within two levels of the search roots (hidden folders and links skipped).</summary>
    public static IReadOnlyList<string> SearchVaults(IReadOnlyList<string> roots, CancellationToken cancellationToken = default)
    {
        var found = new List<string>();
        var visited = 0;
        var queue = new Queue<(string Path, int Depth)>();
        foreach (var root in roots.Where(root => !string.IsNullOrWhiteSpace(root)).Distinct(StringComparer.OrdinalIgnoreCase))
            queue.Enqueue((root, 0));
        while (queue.Count > 0 && visited < MaximumFoldersVisited && found.Count < MaximumVaults)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (folder, depth) = queue.Dequeue();
            visited++;
            if (!SafeDirectoryExists(folder) || IsLinkOrHidden(folder, isRoot: depth == 0)) continue;
            if (SafeDirectoryExists(Path.Combine(folder, ".obsidian")))
            {
                found.Add(folder);
                continue;
            }
            if (depth >= SearchDepth) continue;
            try
            {
                foreach (var child in Directory.EnumerateDirectories(folder))
                {
                    var name = Path.GetFileName(child);
                    if (name.StartsWith('.') || name.StartsWith('$') || name is "AppData" or "node_modules") continue;
                    queue.Enqueue((child, depth + 1));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    /// <summary>A vault name the person typed, made safe for a folder name; null when nothing usable is left.</summary>
    public static string? CleanVaultName(string? name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var clean = new string((name ?? "").Where(character => !invalid.Contains(character) && !char.IsControl(character)).ToArray()).Trim().Trim('.').Trim();
        if (clean.Length == 0) return null;
        if (clean.Length > 60) clean = clean[..60].Trim();
        var reserved = new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
        return reserved.Contains(clean.ToUpperInvariant()) ? null : clean;
    }

    /// <summary>
    /// Creates a vault: « <paramref name="parent"/>\<paramref name="name"/> » with its « .obsidian » folder and a welcome
    /// note. An existing vault there is kept as it is; an existing folder with files that isn't a vault is refused.
    /// </summary>
    public static VaultCreation CreateVault(string parent, string? name)
    {
        if (string.IsNullOrWhiteSpace(parent) || !Path.IsPathFullyQualified(parent) || !SafeDirectoryExists(parent))
            return new(null, "Le dossier choisi n’existe pas.");
        if (IsLinkOrHidden(parent, isRoot: true)) return new(null, "Le dossier choisi est un lien ou une jonction : choisissez un dossier ordinaire.");
        if (CleanVaultName(name) is not { } clean) return new(null, "Donnez un nom au coffre, sans caractères spéciaux.");
        var path = Path.Combine(Path.GetFullPath(parent), clean);
        try
        {
            if (Directory.Exists(path))
            {
                if (IsLinkOrHidden(path, isRoot: true)) return new(null, "Ce dossier est un lien ou une jonction : rien n’est créé.");
                if (Directory.Exists(Path.Combine(path, ".obsidian"))) return new(path, null, AlreadyExisted: true);
                if (Directory.EnumerateFileSystemEntries(path).Any()) return new(null, $"Le dossier « {clean} » existe déjà et contient des fichiers : choisissez un autre nom.");
            }
            Directory.CreateDirectory(path);
            Directory.CreateDirectory(Path.Combine(path, ".obsidian"));
            var welcome = Path.Combine(path, WelcomeNoteName);
            if (!File.Exists(welcome)) File.WriteAllText(welcome, WelcomeNote, new UTF8Encoding(false));
            return new(path, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new(null, "Le coffre n’a pas pu être créé ici (accès refusé ou disque plein).");
        }
    }

    public const string WelcomeNote =
        "# Bienvenue dans votre coffre\n\n" +
        "Ce dossier est un coffre Obsidian : de simples fichiers Markdown, gardés sur votre PC.\n\n" +
        "- PleyCompanion y écrit sa mémoire dans le dossier « PleyCompanion », si vous le lui demandez.\n" +
        "- Si vous l’autorisez, il lit vos notes pour répondre. Une note marquée #prive n’est jamais lue.\n" +
        "- Ouvrez ce dossier dans Obsidian avec « Ouvrir un dossier comme coffre ».\n";

    /// <summary>The link that opens a vault, or a note inside it, in Obsidian (« obsidian://open?path=… »).</summary>
    public static string OpenLink(string vaultPath, string? relativePath = null)
    {
        var target = relativePath is null ? vaultPath : Path.Combine(vaultPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
        return "obsidian://open?path=" + Uri.EscapeDataString(Path.GetFullPath(target));
    }

    /// <summary>A note's full path when it really is a Markdown note inside the vault (never a path out of it).</summary>
    public static string? NotePath(string vaultPath, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(vaultPath) || string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)) return null;
        try
        {
            var vault = Path.GetFullPath(vaultPath);
            var full = Path.GetFullPath(Path.Combine(vault, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!ObsidianVault.IsInside(full, vault) || !full.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return null;
            return full;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsLinkOrHidden(string folder, bool isRoot)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            if (ObsidianVault.IsLink(info)) return true;
            return !isRoot && (info.Attributes.HasFlag(FileAttributes.Hidden) || info.Attributes.HasFlag(FileAttributes.System));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return true; }
    }

    private static bool SafeFileExists(string path)
    {
        try { return File.Exists(path); }
        catch (Exception) { return false; }
    }

    private static bool SafeDirectoryExists(string path)
    {
        try { return Directory.Exists(path); }
        catch (Exception) { return false; }
    }
}
