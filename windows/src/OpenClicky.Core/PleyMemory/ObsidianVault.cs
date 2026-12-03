// The person's Obsidian vault: a folder of Markdown notes on this PC, chosen by them, read and written as plain files
// (no plugin, no Obsidian process, no network). Pley Memory can:
//   - read it: the notes are indexed off the interface thread (bounded: MaximumNotes notes, the first
//     MaximumNoteCharacters characters of each), and the few that match a question give an excerpt to the answer;
//   - write it: the memory goes to « <vault>/<folder>/Pley Memory.md », and lines added or changed there in Obsidian
//     come back into the memory.
// Never read: hidden folders (.obsidian, .trash, .git), links and junctions (so nothing outside the vault is reached),
// files over MaximumFileBytes, Pley Memory's own file, and any note marked private in its front matter
// (« pley: false », « private: true », « prive: true ») or tagged #prive / #private. Never written: anything but the
// memory file, and only inside the vault.

using System.Text;
using System.Text.RegularExpressions;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.PleyMemory;

/// <summary>One note of the vault, as indexed.</summary>
/// <param name="RelativePath">Its path inside the vault, with « / » (« Projets/Maison.md »).</param>
/// <param name="Title">Its file name without « .md ».</param>
/// <param name="Text">Its first characters, without the front matter.</param>
public sealed record VaultNote(string RelativePath, string Title, string Text, DateTimeOffset Modified)
{
    /// <summary>Its tags and aliases (front matter and « #tag »), searched as well as its title.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    private KnowledgeDocument? document;

    /// <summary>Its words for the search, counted once (the index is built off the interface thread, then only read).</summary>
    public KnowledgeDocument Document => document ??= KnowledgeSearch.Document(Text, Title, Keywords);
}

/// <summary>A note that matches a question, and the part of it that does.</summary>
public sealed record VaultExcerpt(string RelativePath, string Title, string Excerpt, int Score);

/// <summary>What checking a chosen folder found.</summary>
public sealed record VaultCheck(bool IsUsable, bool LooksLikeObsidian, string? Problem)
{
    /// <summary>One French line for the window.</summary>
    public string Sentence => Problem ?? (LooksLikeObsidian ? "Coffre Obsidian reconnu." : "Dossier accepté. Il ne contient pas de dossier .obsidian : est-ce bien un coffre ?");
}

/// <summary>The notes of a vault, read once and searched many times.</summary>
public sealed record VaultIndex(string VaultPath, IReadOnlyList<VaultNote> Notes, DateTimeOffset BuiltAt, bool IsTruncated, int SkippedPrivate)
{
    public static VaultIndex Empty(string vaultPath) => new(vaultPath, [], DateTimeOffset.MinValue, false, 0);

    private KnowledgeCorpus? corpus;

    /// <summary>How many notes hold each word, for the weight of the question's words.</summary>
    public KnowledgeCorpus Corpus => corpus ??= new KnowledgeCorpus(Notes.Select(note => note.Document));
}

public static partial class ObsidianVault
{
    public const string MemoryFileName = "Pley Memory.md";
    public const int MaximumNotes = 2000;
    public const int MaximumNoteCharacters = 4000;
    public const long MaximumFileBytes = 1_000_000;
    public const int MaximumDepth = 12;
    public const int ExcerptLength = 600;

    /// <summary>A folder name inside the vault (« PleyCompanion », « Assistant/Mémoire »), or null when it is empty or
    /// unsafe: rooted, with « .. », a hidden segment, or characters Windows refuses.</summary>
    public static string? CleanFolderName(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        var segments = folder.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0 || segments.Length > 4) return null;
        if (folder.TrimStart().StartsWith('/') || folder.TrimStart().StartsWith('\\') || folder.Contains(':')) return null;
        char[] refused = ['<', '>', ':', '"', '|', '?', '*'];
        foreach (var segment in segments)
        {
            if (segment is "." or ".." || segment.StartsWith('.') || segment.Length > 80) return null;
            if (segment.IndexOfAny(refused) >= 0 || segment.Any(char.IsControl)) return null;
            if (segment.EndsWith('.') || segment.EndsWith(' ')) return null;
        }
        return string.Join('/', segments);
    }

    /// <summary>Whether a folder can be used as a vault: it exists, is a folder with a full path, and is not a drive's root.</summary>
    public static VaultCheck Check(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return new(false, false, "Aucun coffre choisi.");
        try
        {
            if (!Path.IsPathFullyQualified(path)) return new(false, false, "Le chemin du coffre doit être complet.");
            var full = Path.GetFullPath(path);
            if (!Directory.Exists(full)) return new(false, false, "Ce dossier n’existe pas ou n’est pas accessible.");
            if (Path.GetPathRoot(full) is { } root && string.Equals(Path.TrimEndingDirectorySeparator(root), Path.TrimEndingDirectorySeparator(full), StringComparison.OrdinalIgnoreCase))
                return new(false, false, "Choisissez le dossier du coffre, pas la racine d’un disque.");
            var appData = Path.TrimEndingDirectorySeparator(Path.GetFullPath(OpenClickyPaths.AppDataDirectory));
            if (IsInside(full, appData) || string.Equals(Path.TrimEndingDirectorySeparator(full), appData, StringComparison.OrdinalIgnoreCase))
                return new(false, false, "Le coffre ne peut pas être dans le dossier de données de PleyCompanion.");
            return new(true, Directory.Exists(Path.Combine(full, ".obsidian")), null);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            return new(false, false, "Ce dossier n’est pas accessible.");
        }
    }

    /// <summary>The memory file's full path, or null when the vault or the folder is not safe.</summary>
    public static string? MemoryFilePath(string vaultPath, string? folder)
    {
        if (!Check(vaultPath).IsUsable) return null;
        var clean = CleanFolderName(folder) ?? MemorySettings.DefaultVaultFolder;
        var vault = Path.TrimEndingDirectorySeparator(Path.GetFullPath(vaultPath));
        var file = Path.GetFullPath(Path.Combine([vault, .. clean.Split('/'), MemoryFileName]));
        return IsInside(file, vault) ? file : null;
    }

    /// <summary>Whether <paramref name="path"/> is strictly inside <paramref name="folder"/> (both full paths).</summary>
    public static bool IsInside(string path, string folder)
    {
        var root = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads the vault's notes. Off the interface thread; never throws for an unreadable file or folder.</summary>
    public static VaultIndex BuildIndex(string vaultPath, string? memoryFolder = null, CancellationToken cancellationToken = default, DateTimeOffset? now = null)
    {
        var check = Check(vaultPath);
        if (!check.IsUsable) return VaultIndex.Empty(vaultPath);
        var vault = Path.TrimEndingDirectorySeparator(Path.GetFullPath(vaultPath));
        var ownFile = MemoryFilePath(vault, memoryFolder);
        var notes = new List<VaultNote>();
        var truncated = false;
        var skippedPrivate = 0;
        // Walked by hand: a symbolic link or a junction is never followed (nothing out of the vault), but a OneDrive or
        // Dropbox folder, whose entries are reparse points too, is read like any other. A note only in the cloud is not
        // downloaded for the index.
        try
        {
            var folders = new Stack<(string Path, int Depth)>();
            folders.Push((vault, 0));
            while (folders.Count > 0 && !truncated)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (folder, depth) = folders.Pop();
                IEnumerable<FileSystemInfo> entries;
                try { entries = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }).ToList(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
                foreach (var entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry.Name.StartsWith('.') || IsLink(entry)) continue;
                    if (entry is DirectoryInfo)
                    {
                        if (depth < MaximumDepth) folders.Push((entry.FullName, depth + 1));
                        continue;
                    }
                    if (!entry.Name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || IsCloudOnly(entry.Attributes)) continue;
                    if (ownFile is not null && string.Equals(entry.FullName, ownFile, StringComparison.OrdinalIgnoreCase)) continue;
                    if (notes.Count >= MaximumNotes) { truncated = true; break; }
                    var relative = Path.GetRelativePath(vault, entry.FullName);
                    var note = ReadNote(entry.FullName, relative.Replace('\\', '/'));
                    if (note is null) continue;
                    if (note.Value.IsPrivate) { skippedPrivate++; continue; }
                    notes.Add(note.Value.Note);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { truncated = true; }
        return new VaultIndex(vaultPath, notes, now ?? DateTimeOffset.Now, truncated, skippedPrivate);
    }

    private static (VaultNote Note, bool IsPrivate)? ReadNote(string file, string relative)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > MaximumFileBytes || IsLink(info)) return null;
            // The whole note is read (at most MaximumFileBytes): a private mark anywhere in it keeps it out (Revue Codex),
            // only the first MaximumNoteCharacters are kept in the index.
            string text;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                text = reader.ReadToEnd();
            var (frontMatter, body) = SplitFrontMatter(text);
            var isPrivate = IsPrivate(frontMatter, body);
            if (body.Length > MaximumNoteCharacters) body = body[..MaximumNoteCharacters];
            var title = Path.GetFileNameWithoutExtension(file);
            var note = new VaultNote(relative, title, body.Trim(), info.LastWriteTimeUtc) { Keywords = KnowledgeSearch.Keywords(frontMatter, body) };
            // Counted here, off the interface thread, so a question never waits for it.
            _ = note.Document;
            return (note, isPrivate);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// A symbolic link or a junction (the only reparse points that lead elsewhere). A OneDrive, Dropbox or deduplicated file
    /// is a reparse point too, but stays where it is: it is read and written like any file.
    /// </summary>
    public static bool IsLink(FileSystemInfo info)
    {
        try { return info.LinkTarget is not null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>A file only in the cloud (OneDrive « disponible en ligne »): reading it would download it.</summary>
    public static bool IsCloudOnly(FileAttributes attributes) =>
        ((int)attributes & (RecallOnOpen | RecallOnDataAccess)) != 0 || attributes.HasFlag(FileAttributes.Offline);

    private const int RecallOnOpen = 0x0004_0000;
    private const int RecallOnDataAccess = 0x0040_0000;

    /// <summary>The YAML front matter (between the first two « --- » lines) and the rest.</summary>
    public static (string FrontMatter, string Body) SplitFrontMatter(string text)
    {
        var normalized = text.Replace("\r\n", "\n");
        if (!normalized.StartsWith("---\n", StringComparison.Ordinal)) return ("", normalized);
        var end = normalized.IndexOf("\n---", 4, StringComparison.Ordinal);
        if (end < 0) return ("", normalized);
        var afterEnd = normalized.IndexOf('\n', end + 4);
        var body = afterEnd < 0 ? "" : normalized[(afterEnd + 1)..];
        return (normalized[4..end], body);
    }

    /// <summary>Whether a note asked to stay out of PleyCompanion.</summary>
    public static bool IsPrivate(string frontMatter, string body)
    {
        if (PrivateFrontMatter().IsMatch(frontMatter)) return true;
        if (PrivateTagList().IsMatch(frontMatter)) return true;
        if (HasPrivateTagItem(frontMatter)) return true;
        return PrivateTag().IsMatch(body);
    }

    /// <summary>« tags: » followed by a YAML list on the next lines (« - prive »), which the one-line pattern misses
    /// (Revue Codex de la stable 0.14.0).</summary>
    private static bool HasPrivateTagItem(string frontMatter)
    {
        var inTags = false;
        foreach (var raw in frontMatter.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (FrontMatterKeyLine().Match(line) is { Success: true } key)
            {
                inTags = key.Groups["key"].Value.ToLowerInvariant() is "tags" or "tag";
                continue;
            }
            if (!inTags) continue;
            if (TagListItem().Match(line) is { Success: true } item)
            {
                if (PrivateWord().IsMatch(item.Groups["value"].Value)) return true;
            }
            else if (line.Trim().Length > 0) inTags = false;
        }
        return false;
    }

    [GeneratedRegex(@"^(?<key>[A-Za-z][\w-]*)\s*:")]
    private static partial Regex FrontMatterKeyLine();

    [GeneratedRegex(@"^\s*-\s*(?<value>.*)$")]
    private static partial Regex TagListItem();

    [GeneratedRegex(@"(?i)\b(?:prive|privé|private)\b")]
    private static partial Regex PrivateWord();

    [GeneratedRegex(@"(?im)^\s*(?:pley|pley-memory|pleycompanion)\s*:\s*(?:false|non|no|off)\s*$|^\s*(?:private|prive|privé)\s*:\s*(?:true|oui|yes|on)\s*$")]
    private static partial Regex PrivateFrontMatter();

    [GeneratedRegex(@"(?im)^\s*tags?\s*:.*\b(?:prive|privé|private)\b")]
    private static partial Regex PrivateTagList();

    [GeneratedRegex(@"(?i)(?:^|\s)#(?:prive|privé|private)\b")]
    private static partial Regex PrivateTag();

    /// <summary>The notes that best match a question (KnowledgeSearch): at most <paramref name="maximum"/>, each with the
    /// part of it where the question's words gather.</summary>
    public static IReadOnlyList<VaultExcerpt> Search(VaultIndex index, string? question, int maximum = 3)
    {
        var roots = KnowledgeSearch.QueryRoots(question);
        if (roots.Count == 0 || index.Notes.Count == 0) return [];
        // One shared word is enough for a short question; a longer one needs two, so a common word alone doesn't pull notes in.
        var needed = roots.Count >= 4 ? 2 : 1;
        var corpus = index.Corpus;
        var scored = new List<(VaultNote Note, double Score)>();
        foreach (var note in index.Notes)
        {
            var document = note.Document;
            if (KnowledgeSearch.Matched(roots, document) < needed) continue;
            scored.Add((note, KnowledgeSearch.Score(roots, document, corpus)));
        }
        return scored
            .OrderByDescending(entry => entry.Score)
            .ThenByDescending(entry => entry.Note.Modified)
            .Take(maximum)
            .Select(entry => new VaultExcerpt(entry.Note.RelativePath, entry.Note.Title, Excerpt(entry.Note.Text, roots), (int)Math.Round(entry.Score * 100)))
            .ToList();
    }

    /// <summary>About <see cref="ExcerptLength"/> characters of the note, where the question's words gather most.</summary>
    public static string Excerpt(string text, IReadOnlyList<string> roots) => KnowledgeSearch.Excerpt(text, roots, ExcerptLength);

    /// <summary>
    /// The memory file's folder, walked from the vault one folder at a time: every folder on the way must be a real
    /// folder, never a junction or a link (which could lead outside the vault, Revue Codex). With <paramref name="create"/>,
    /// a missing folder is created only after its parent was checked. Null when the way is not safe or not there.
    /// </summary>
    public static string? SafeMemoryFolder(string vaultPath, string? folder, bool create)
    {
        if (MemoryFilePath(vaultPath, folder) is not { } file) return null;
        var vault = Path.TrimEndingDirectorySeparator(Path.GetFullPath(vaultPath));
        var target = Path.GetDirectoryName(file)!;
        var relative = Path.GetRelativePath(vault, target);
        var current = vault;
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            var info = new DirectoryInfo(current);
            if (info.Exists)
            {
                if (IsLink(info)) return null;
                continue;
            }
            if (File.Exists(current) || !create) return null;
            Directory.CreateDirectory(current);
        }
        return target;
    }

    /// <summary>Writes the memory file (creating its folders), only inside the vault. Returns null on success, else why (French).</summary>
    public static string? WriteMemoryFile(string vaultPath, string? folder, string markdown)
    {
        if (MemoryFilePath(vaultPath, folder) is not { } file) return "Le coffre ou le dossier choisi n’est pas utilisable.";
        try
        {
            if (SafeMemoryFolder(vaultPath, folder, create: true) is null) return "Un dossier du chemin est un lien ou une jonction : rien n’est écrit.";
            if (File.Exists(file) && IsLink(new FileInfo(file))) return "Le fichier de mémoire est un lien : il n’est pas remplacé.";
            AtomicFile.WriteAllBytes(file, Encoding.UTF8.GetBytes(markdown));
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return "Le fichier n’a pas pu être écrit dans le coffre.";
        }
    }

    /// <summary>The memory file's text, or null when there is none, it can't be read, or a folder on its way is a link.</summary>
    public static string? ReadMemoryFile(string vaultPath, string? folder)
    {
        if (MemoryFilePath(vaultPath, folder) is not { } file) return null;
        try
        {
            if (SafeMemoryFolder(vaultPath, folder, create: false) is null) return null;
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > MaximumFileBytes || IsLink(info)) return null;
            return File.ReadAllText(file, Encoding.UTF8);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }
}
