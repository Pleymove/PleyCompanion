// A Markdown note edited in place: its front matter is kept line by line, and only the properties PleyCompanion
// changes are rewritten (their own lines). Every other property, its order, its comments and its formatting, the body,
// the line endings and the byte order mark stay exactly as they were.

using System.Text;

namespace OpenClicky.Core.PleyTasks;

/// <summary>One property as read: its value (null for an empty one), or unreadable (kept as raw lines).</summary>
public sealed record NoteProperty(string Key, object? Value, bool IsReadable);

public sealed class MarkdownNote
{
    private readonly string newline;
    private readonly bool hasBom;
    private List<string>? frontMatter;

    private MarkdownNote(string newline, bool hasBom, List<string>? frontMatter, string body)
    {
        this.newline = newline;
        this.hasBom = hasBom;
        this.frontMatter = frontMatter;
        Body = body;
    }

    /// <summary>Everything after the front matter, with « \n » line endings.</summary>
    public string Body { get; set; }

    public bool HasFrontMatter => frontMatter is not null;

    public static MarkdownNote Parse(string text)
    {
        var hasBom = text.StartsWith('﻿');
        if (hasBom) text = text[1..];
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var normalized = text.Replace("\r\n", "\n");
        if (normalized.StartsWith("---\n", StringComparison.Ordinal) || normalized == "---")
        {
            var lines = normalized.Split('\n');
            for (var i = 1; i < lines.Length; i++)
            {
                if (lines[i].TrimEnd() is "---" or "...")
                {
                    var front = lines[1..i].ToList();
                    var body = string.Join('\n', lines[(i + 1)..]);
                    return new MarkdownNote(newline, hasBom, front, body);
                }
            }
        }
        return new MarkdownNote(newline, hasBom, null, normalized);
    }

    public static MarkdownNote Create(string body = "") => new("\n", false, [], body);

    /// <summary>The note as text, with its own line endings and byte order mark.</summary>
    public string ToText()
    {
        var builder = new StringBuilder();
        if (hasBom) builder.Append('﻿');
        if (frontMatter is not null)
        {
            builder.Append("---\n");
            foreach (var line in frontMatter) builder.Append(line).Append('\n');
            builder.Append("---\n");
        }
        builder.Append(Body);
        var text = builder.ToString();
        return newline == "\n" ? text : text.Replace("\n", newline);
    }

    // MARK: - Reading

    /// <summary>The properties in file order. A property whose YAML can't be read is listed as unreadable.</summary>
    public IReadOnlyList<NoteProperty> Properties()
    {
        var result = new List<NoteProperty>();
        if (frontMatter is null) return result;
        foreach (var block in Blocks())
        {
            var text = string.Join('\n', frontMatter.Skip(block.Start).Take(block.Length));
            try
            {
                if (MiniYaml.Parse(text) is Dictionary<string, object?> map && map.Count == 1)
                {
                    var (key, value) = map.First();
                    result.Add(new NoteProperty(key, value, true));
                    continue;
                }
            }
            catch (MiniYamlException) { }
            result.Add(new NoteProperty(block.Key, null, false));
        }
        return result;
    }

    public NoteProperty? Property(string key) =>
        Properties().FirstOrDefault(property => string.Equals(property.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>A property's value as text (a list gives its first item), null when absent, empty or unreadable.</summary>
    public string? Text(string key) => Property(key) is { IsReadable: true } property ? AsText(property.Value) : null;

    public static string? AsText(object? value) => value switch
    {
        string text => text,
        List<object?> list => list.Select(AsText).FirstOrDefault(item => item is not null),
        _ => null,
    };

    public static IReadOnlyList<string> AsList(object? value) => value switch
    {
        string text => text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        List<object?> list => list.Select(AsText).OfType<string>().Where(item => item.Length > 0).ToList(),
        _ => [],
    };

    // MARK: - Writing

    /// <summary>Sets a property to one text value (written plainly or quoted as YAML needs).</summary>
    public void Set(string key, string value) => Replace(key, [$"{Key(key)}: {MiniYaml.Quote(value)}"]);

    /// <summary>Sets a property to a value written as is (« true », « 3 »).</summary>
    public void SetRaw(string key, string rawValue) => Replace(key, [$"{Key(key)}: {rawValue}"]);

    /// <summary>Sets a property to a list (Obsidian's block form; an empty list is written « [] »).</summary>
    public void SetList(string key, IReadOnlyList<string> values)
    {
        if (values.Count == 0) { Replace(key, [$"{Key(key)}: []"]); return; }
        Replace(key, [$"{Key(key)}:", .. values.Select(value => $"  - {MiniYaml.Quote(value)}")]);
    }

    /// <summary>Removes a property (nothing when it is absent).</summary>
    public void Remove(string key)
    {
        if (frontMatter is null) return;
        var block = Blocks().FirstOrDefault(candidate => string.Equals(candidate.Key, key, StringComparison.OrdinalIgnoreCase));
        if (block.Key is null) return;
        frontMatter.RemoveRange(block.Start, block.Length);
    }

    private void Replace(string key, IReadOnlyList<string> lines)
    {
        frontMatter ??= [];
        var block = Blocks().FirstOrDefault(candidate => string.Equals(candidate.Key, key, StringComparison.OrdinalIgnoreCase));
        if (block.Key is not null)
        {
            // Keeps the key exactly as the file writes it (« Statut » stays « Statut »).
            var first = frontMatter[block.Start];
            var colon = MiniYaml.FindKeyColon(first);
            var ownKey = colon > 0 ? first[..colon] : Key(key);
            var replaced = lines.ToList();
            replaced[0] = ownKey + replaced[0][Key(key).Length..];
            frontMatter.RemoveRange(block.Start, block.Length);
            frontMatter.InsertRange(block.Start, replaced);
            return;
        }
        // A new property goes after the last one (before trailing blank lines).
        var at = frontMatter.Count;
        while (at > 0 && frontMatter[at - 1].Trim().Length == 0) at--;
        frontMatter.InsertRange(at, lines);
    }

    private static string Key(string key) => MiniYaml.FindKeyColon(key + ": x") == key.Length && !key.StartsWith('-') && !key.StartsWith('#') && key.Trim() == key ? key : MiniYaml.Quote(key);

    private readonly record struct Block(string Key, int Start, int Length);

    /// <summary>Each top-level property: its key line and the lines that belong to it (indented lines, and « - » items
    /// at the key's indent).</summary>
    private List<Block> Blocks()
    {
        var blocks = new List<Block>();
        if (frontMatter is null) return blocks;
        var i = 0;
        while (i < frontMatter.Count)
        {
            var line = frontMatter[i];
            var colon = line.Length > 0 && line[0] != ' ' && line[0] != '#' && line[0] != '-' ? MiniYaml.FindKeyColon(line) : -1;
            if (colon <= 0) { i++; continue; }
            var key = MiniYaml.Unquote(line[..colon].Trim());
            var end = i + 1;
            var lastContent = i;
            while (end < frontMatter.Count)
            {
                var next = frontMatter[end];
                if (next.Trim().Length == 0) { end++; continue; }
                if (next.StartsWith(' ') || next.StartsWith('\t') || next.StartsWith("- ") || next == "-") { lastContent = end; end++; continue; }
                break;
            }
            blocks.Add(new Block(key, i, lastContent - i + 1));
            i = lastContent + 1;
        }
        return blocks;
    }
}
