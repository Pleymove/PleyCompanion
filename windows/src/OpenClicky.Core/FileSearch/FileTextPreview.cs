// The first lines of a text file for the launcher's preview. Reads at most MaxBytes from the start of the file and
// never runs or interprets anything: a script is shown as text. A file with NUL bytes (outside UTF-16) is binary and
// gets no text preview.

using System.Text;

namespace OpenClicky.Core.FileSearch;

public static class FileTextPreview
{
    public const int MaxBytes = 32 * 1024;
    public const int MaxLines = 40;
    public const int MaxLineLength = 200;

    /// <summary>The preview text, or null for a binary or unreadable file.</summary>
    public static string? Read(Stream stream, int maxBytes = MaxBytes, int maxLines = MaxLines)
    {
        var buffer = new byte[Math.Max(4, maxBytes)];
        var length = 0;
        int read;
        while (length < buffer.Length && (read = stream.Read(buffer, length, buffer.Length - length)) > 0) length += read;
        var complete = length < buffer.Length || stream.ReadByte() < 0;
        return Decode(buffer.AsSpan(0, length), complete, maxLines);
    }

    /// <summary>Text from the first bytes of a file. <paramref name="complete"/> is false when the file goes on after them.</summary>
    public static string? Decode(ReadOnlySpan<byte> bytes, bool complete, int maxLines = MaxLines)
    {
        string text;
        if (bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) text = Utf8(bytes[3..], complete) ?? "";
        else if (bytes.StartsWith(new byte[] { 0xFF, 0xFE })) text = Encoding.Unicode.GetString(bytes[2..][..((bytes.Length - 2) & ~1)]);
        else if (bytes.StartsWith(new byte[] { 0xFE, 0xFF })) text = Encoding.BigEndianUnicode.GetString(bytes[2..][..((bytes.Length - 2) & ~1)]);
        else
        {
            if (bytes.IndexOf((byte)0) >= 0) return null;
            text = Utf8(bytes, complete) ?? Encoding.Latin1.GetString(bytes);
        }
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var shown = lines.Take(maxLines).Select(Clean).ToList();
        // A last line cut in the middle of the file is still shown; a missing tail is marked.
        if (lines.Length > maxLines || !complete) shown.Add("…");
        while (shown.Count > 0 && shown[^1].Length == 0) shown.RemoveAt(shown.Count - 1);
        return string.Join("\n", shown);
    }

    private static string? Utf8(ReadOnlySpan<byte> bytes, bool complete)
    {
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        // A read that stops inside a multi-byte character: drop up to three trailing bytes.
        for (var drop = 0; drop <= (complete ? 0 : 3) && drop <= bytes.Length; drop++)
        {
            try { return strict.GetString(bytes[..^drop]); }
            catch (DecoderFallbackException) { }
        }
        return null;
    }

    private static string Clean(string line)
    {
        var builder = new StringBuilder(Math.Min(line.Length, MaxLineLength + 1));
        foreach (var letter in line)
        {
            if (builder.Length >= MaxLineLength) { builder.Append('…'); break; }
            if (letter == '\t') builder.Append("    ");
            else if (!char.IsControl(letter)) builder.Append(letter);
        }
        return builder.ToString();
    }
}
