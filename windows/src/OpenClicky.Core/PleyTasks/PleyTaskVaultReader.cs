// Reads the tasks of a vault: the task notes of the connected base (notes its global filters match) and, when on,
// checkbox lines in the allowed folders and inside task notes (sub-tasks). Same safety rules as Pley Memory: only
// inside the vault, hidden folders, links, junctions, files only in the cloud and large files skipped, private notes
// never read. Off the interface thread; never throws for one unreadable file.

using System.Text;
using System.Text.RegularExpressions;
using OpenClicky.Core.PleyMemory;

namespace OpenClicky.Core.PleyTasks;

/// <summary>What one note gave.</summary>
public sealed record PleyTaskFileRead(string RelativePath, IReadOnlyList<PleyTask> Tasks, IReadOnlyList<string> Views, bool IsTaskNote, string? Skipped)
{
    public static PleyTaskFileRead Nothing(string relativePath) => new(relativePath, [], [], false, null);
}

public sealed partial class PleyTaskVaultReader
{
    public const int MaximumNotes = 5000;
    public const int MaximumTasks = 20000;
    public const int MaximumDepth = 16;
    public const int MaximumSkipped = 50;

    private readonly string vault;
    private readonly PleyTasksSettings settings;
    private readonly ObsidianBaseFile? baseFile;
    private readonly string? baseRelativePath;
    private readonly IReadOnlyList<string> checkboxFolders;
    private readonly DateTime now;

    public PleyTaskVaultReader(string vaultPath, PleyTasksSettings settings, ObsidianBaseFile? baseFile, string? baseRelativePath, DateTime now)
    {
        vault = Path.TrimEndingDirectorySeparator(Path.GetFullPath(vaultPath));
        this.settings = settings;
        this.baseFile = baseFile;
        this.baseRelativePath = baseRelativePath;
        this.now = now;
        checkboxFolders = settings.CheckboxFolders.Select(folder => ObsidianVault.CleanFolderName(folder)).OfType<string>().ToList() is { Count: > 0 } chosen
            ? chosen
            : [BaseFolder(baseRelativePath) ?? ""];
    }

    public string Vault => vault;

    /// <summary>The folder holding a « .base » file (« » for the vault's root).</summary>
    public static string? BaseFolder(string? baseRelativePath) =>
        baseRelativePath is null ? null : baseRelativePath.Contains('/') ? baseRelativePath[..baseRelativePath.LastIndexOf('/')] : "";

    /// <summary>Every Markdown note of the vault that can be read (relative paths), bounded.</summary>
    public (IReadOnlyList<string> Notes, bool Truncated) ListNotes(CancellationToken cancellationToken) => ListFiles(".md", MaximumNotes, cancellationToken);

    public (IReadOnlyList<string> Files, bool Truncated) ListFiles(string extension, int maximum, CancellationToken cancellationToken)
    {
        var files = new List<string>();
        var truncated = false;
        var folders = new Stack<(string Path, int Depth)>();
        folders.Push((vault, 0));
        while (folders.Count > 0 && !truncated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (folder, depth) = folders.Pop();
            List<FileSystemInfo> entries;
            try { entries = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System }).ToList(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
            foreach (var entry in entries.OrderBy(entry => entry.Name, StringComparer.Ordinal))
            {
                if (entry.Name.StartsWith('.') || ObsidianVault.IsLink(entry)) continue;
                if (entry is DirectoryInfo)
                {
                    if (depth < MaximumDepth) folders.Push((entry.FullName, depth + 1));
                    continue;
                }
                if (!entry.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) || ObsidianVault.IsCloudOnly(entry.Attributes)) continue;
                if (files.Count >= maximum) { truncated = true; break; }
                files.Add(Path.GetRelativePath(vault, entry.FullName).Replace('\\', '/'));
            }
        }
        return (files, truncated);
    }

    /// <summary>The full path of a note inside the vault, or null when it would leave the vault or crosses a link.</summary>
    public string? FullPath(string relativePath)
    {
        if (relativePath.Length == 0 || relativePath.Split('/').Any(segment => segment is "" or "." or ".." || segment.StartsWith('.'))) return null;
        try
        {
            var full = Path.GetFullPath(Path.Combine([vault, .. relativePath.Split('/')]));
            if (!ObsidianVault.IsInside(full, vault)) return null;
            // No folder on the way may be a junction or a link.
            var current = vault;
            foreach (var segment in relativePath.Split('/')[..^1])
            {
                current = Path.Combine(current, segment);
                var info = new DirectoryInfo(current);
                if (info.Exists && ObsidianVault.IsLink(info)) return null;
            }
            return full;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A note's text, or null when it can't or mustn't be read (too large, a link, only in the cloud).</summary>
    public string? ReadText(string relativePath)
    {
        if (FullPath(relativePath) is not { } full) return null;
        try
        {
            var info = new FileInfo(full);
            if (!info.Exists || info.Length > ObsidianVault.MaximumFileBytes || ObsidianVault.IsLink(info) || ObsidianVault.IsCloudOnly(info.Attributes)) return null;
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            // The byte order mark is kept for the writing, as the file had it.
            return reader.CurrentEncoding.GetPreamble().Length > 0 && stream.Length >= 3 ? "﻿" + text : text;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return null;
        }
    }

    public bool IsInCheckboxFolders(string relativePath) =>
        checkboxFolders.Any(folder => folder.Length == 0 || relativePath.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase));

    /// <summary>The tasks of one note.</summary>
    public PleyTaskFileRead ReadFile(string relativePath)
    {
        if (string.Equals(relativePath, baseRelativePath, StringComparison.OrdinalIgnoreCase)) return PleyTaskFileRead.Nothing(relativePath);
        var text = ReadText(relativePath);
        if (text is null) return PleyTaskFileRead.Nothing(relativePath);
        return ReadFile(relativePath, text, Info(relativePath));
    }

    /// <summary>The file's own dates and size, for filters on « file.ctime », « file.mtime » or « file.size ».</summary>
    public FileInfo? Info(string relativePath) => FullPath(relativePath) is { } full ? SafeInfo(full) : null;

    /// <summary>The tasks of one note, from its text (tests give the text directly).</summary>
    public PleyTaskFileRead ReadFile(string relativePath, string text, FileInfo? info)
    {
        MarkdownNote note;
        try { note = MarkdownNote.Parse(text); }
        catch (Exception error) when (error is MiniYamlException or ArgumentException) { return PleyTaskFileRead.Nothing(relativePath); }
        var (frontMatterText, bodyText) = ObsidianVault.SplitFrontMatter(text.TrimStart('﻿'));
        if (ObsidianVault.IsPrivate(frontMatterText, bodyText)) return PleyTaskFileRead.Nothing(relativePath);

        var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in note.Properties()) if (property.IsReadable) properties[property.Key] = property.Value;
        var tags = new List<string>();
        foreach (var key in new[] { "tags", "tag" })
            if (properties.FirstOrDefault(pair => string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase)).Value is { } value)
                tags.AddRange(MarkdownNote.AsList(value).SelectMany(item => item.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Select(tag => tag.TrimStart('#')));
        tags.AddRange(InlineTag().Matches(note.Body).Select(match => match.Groups["tag"].Value));
        var context = new BaseNoteContext
        {
            Properties = properties,
            RelativePath = relativePath,
            Size = info?.Length ?? Encoding.UTF8.GetByteCount(text),
            Created = info?.CreationTime ?? now,
            Modified = info?.LastWriteTime ?? now,
            Tags = tags.Where(tag => tag.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Formulas = baseFile?.Formulas ?? new Dictionary<string, BaseExpression>(),
            Now = now,
        };

        var tasks = new List<PleyTask>();
        var views = new List<string>();
        var isTaskNote = false;
        string? skipped = null;
        if (baseFile is { IsCompatible: true } && baseRelativePath is not null)
        {
            try
            {
                if (baseFile.Filter!.Matches(context))
                {
                    isTaskNote = true;
                    var task = TaskNoteCodec.Read(note, relativePath, text, settings.FieldMap);
                    if (note.Properties().Any(property => !property.IsReadable && IsMapped(property.Key)))
                        task = task with { IsWritable = false, ReadOnlyReason = "Une propriété de cette note n’est pas lisible : modifiez-la dans Obsidian." };
                    tasks.Add(task);
                    foreach (var view in baseFile.Views)
                    {
                        if (!view.IsInterpretable) continue;
                        try
                        {
                            if (view.Filter!.Matches(context)) views.Add(PleyTaskViews.BaseViewId(baseRelativePath, view.Name));
                        }
                        catch (BaseNotInterpretableException) { }
                    }
                }
            }
            catch (BaseNotInterpretableException error) { skipped = $"{relativePath} : {error.Message}"; }
        }

        if (settings.ReadCheckboxes && (isTaskNote || IsInCheckboxFolders(relativePath)))
        {
            var parentNote = isTaskNote ? tasks[0] : null;
            var normalized = text.TrimStart('\uFEFF').Replace("\r\n", "\n");
            var offset = normalized.Length >= note.Body.Length ? normalized[..^note.Body.Length].Count(c => c == '\n') : 0;
            tasks.AddRange(ReadCheckboxes(relativePath, note.Body, parentNote, requireTag: !isTaskNote, offset));
        }
        return new PleyTaskFileRead(relativePath, tasks, views, isTaskNote, skipped);
    }

    private bool IsMapped(string key) => settings.FieldMap.Fields().Any(field => string.Equals(field.Property, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The checkbox tasks of a note body. Lines inside code blocks are skipped.</summary>
    public IReadOnlyList<PleyTask> ReadCheckboxes(string relativePath, string body, PleyTask? parentNote, bool requireTag, int lineOffset = 0)
    {
        var lines = body.Split('\n');
        var result = new List<PleyTask>();
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<(int Indent, string Id)>();
        var inCode = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].TrimEnd('\r');
            if (raw.TrimStart().StartsWith("```", StringComparison.Ordinal) || raw.TrimStart().StartsWith("~~~", StringComparison.Ordinal)) { inCode = !inCode; continue; }
            if (inCode) continue;
            var line = CheckboxCodec.Parse(raw);
            if (line is null) continue;
            if (requireTag && settings.CheckboxTag is { } tag && !CheckboxCodec.Tags(line.Description).Contains(tag, StringComparer.OrdinalIgnoreCase)) continue;
            while (stack.Count > 0 && stack[^1].Indent >= line.IndentWidth) stack.RemoveAt(stack.Count - 1);
            var core = CheckboxCodec.Core(line);
            occurrences[core] = occurrences.GetValueOrDefault(core) + 1;
            var id = CheckboxId(relativePath, line, core, occurrences[core]);
            var (description, end) = IndentedText(lines, i, line.IndentWidth);
            var version = TaskNoteCodec.Hash(relativePath.ToLowerInvariant() + "\n" + string.Join('\n', lines[i..(end + 1)]))[..16];
            var parent = stack.Count > 0 ? stack[^1].Id : parentNote?.Id;
            result.Add(CheckboxCodec.Read(line, id, relativePath, lineOffset + i + 1, parent, parentNote?.Project ?? TaskNoteCodec.FileTitle(relativePath), description, version, settings.CheckboxTag));
            stack.Add((line.IndentWidth, id));
            if (result.Count >= 2000) break;
        }
        return result;
    }

    /// <summary>The non-checkbox lines indented under line <paramref name="index"/> (its description), and the index of
    /// the last line of its block (sub-tasks included).</summary>
    public static (string Description, int End) IndentedText(string[] lines, int index, int indent)
    {
        var description = new List<string>();
        var end = index;
        var inChildren = false;
        for (var j = index + 1; j < lines.Length; j++)
        {
            var raw = lines[j].TrimEnd('\r');
            if (raw.Trim().Length == 0)
            {
                // A blank line ends the block unless more indented content follows.
                var next = j + 1 < lines.Length ? lines[j + 1].TrimEnd('\r') : "";
                if (next.Trim().Length > 0 && Width(next) > indent) continue;
                break;
            }
            if (Width(raw) <= indent) break;
            end = j;
            if (CheckboxCodec.IsCheckbox(raw)) { inChildren = true; continue; }
            if (!inChildren) description.Add(raw.Trim());
        }
        return (string.Join('\n', description), end);
    }

    private static int Width(string line)
    {
        var expanded = line.Replace("\t", "    ");
        return expanded.Length - expanded.TrimStart(' ').Length;
    }

    /// <summary>A checkbox's identity (see CheckboxCodec).</summary>
    public static string CheckboxId(string relativePath, CheckboxLine line, string core, int occurrence)
    {
        if (line.Field(CheckboxCodec.TaskId) is { Length: > 0 } taskId) return "c" + TaskNoteCodec.Hash("id|" + taskId)[..10];
        if (line.BlockId is { } block)
        {
            if (block.StartsWith("pley-", StringComparison.Ordinal) && block.Length > 5) return "c" + block[5..];
            return "c" + TaskNoteCodec.Hash(relativePath.ToLowerInvariant() + "|^" + block)[..10];
        }
        return "c" + TaskNoteCodec.Hash(relativePath.ToLowerInvariant() + "|" + core + "|" + occurrence)[..10];
    }

    private static FileInfo? SafeInfo(string full)
    {
        try { return new FileInfo(full); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    [GeneratedRegex(@"(?:^|(?<=\s))#(?<tag>[\p{L}\p{N}_/-]*[\p{L}_/-][\p{L}\p{N}_/-]*)")]
    private static partial Regex InlineTag();
}
