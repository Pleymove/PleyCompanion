// Exporting a note (night mission of 1 December 2026): as Markdown (.md, the text as written, with its title) or as plain
// text (.txt, without the Markdown signs). The file is written where the person chooses; nothing else leaves the PC.

using OpenClicky.Core.Markdown;

namespace OpenClicky.Core.Notes;

public enum NoteExportFormat
{
    Markdown,
    Text,
}

public static class NoteExport
{
    /// <summary>The file's text. The title comes first unless the text already starts with it.</summary>
    public static string Content(PleyNote note, NoteExportFormat format)
    {
        var text = note.Content.Replace("\r\n", "\n").Trim();
        var title = note.Title.Trim();
        var startsWithTitle = title.Length == 0
            || MarkdownDocument.PlainText(MarkdownParser.ParseInlines(text.Split('\n', 2)[0].TrimStart('#', ' '))).Trim() == title;
        if (format == NoteExportFormat.Markdown)
        {
            var body = startsWithTitle ? text : $"# {title}\n\n{text}";
            return body.TrimEnd() + "\n";
        }
        var plain = MarkdownDocument.Parse(text).ToPlainText().Trim();
        return (startsWithTitle ? plain : $"{title}\n\n{plain}").TrimEnd() + "\n";
    }

    public static string Extension(NoteExportFormat format) => format == NoteExportFormat.Markdown ? ".md" : ".txt";

    /// <summary>A file name from the note's title, without the characters Windows refuses, at most 80 characters.</summary>
    public static string FileName(PleyNote note, NoteExportFormat format)
    {
        var invalid = new HashSet<char>("<>:\"/\\|?*");
        var name = new string(note.DisplayTitle.Select(c => invalid.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray());
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (name.Length > 80) name = name[..80].TrimEnd('.', ' ');
        if (name.Length == 0 || IsReserved(name)) name = "Note";
        return name + Extension(format);
    }

    private static bool IsReserved(string name)
    {
        var stem = name.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && char.IsDigit(stem[3]));
    }
}
