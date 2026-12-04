// A Pley note as a Markdown file of the Obsidian vault (Espace personnel, 0.14).
//
//   ---
//   pley-id: 3f2a…            the note's identity: a file renamed or moved in Obsidian is still the same note
//   created: 2026-12-04T10:12:00+01:00
//   origin: assistant         only for a note the assistant wrote
//   favorite: true            only for a favourite
//   ---
//   The note's text, as written.
//
// The note's title is the file's name, as in Obsidian. A note without a title gets a file named after its first line,
// and keeps no title when it comes back. Every other property of the file (added in Obsidian), its order and its line
// endings are kept when PleyCompanion rewrites it (MarkdownNote). What is only about this PC (the floating window's
// place, size, look, pinning) never goes into the file.

using System.Security.Cryptography;
using System.Text;
using OpenClicky.Core.Notes;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.PersonalSpace;

/// <summary>A note as read from its file.</summary>
/// <param name="Id">The file's « pley-id », null when it has none (a note written in Obsidian).</param>
public sealed record VaultNoteFile(string RelativePath, string? Id, string Title, string Content, bool Favorite, NoteOrigin Origin, DateTimeOffset? Created, string FileHash);

public static class NoteVaultFormat
{
    public const string IdKey = "pley-id";
    public const string CreatedKey = "created";
    public const string OriginKey = "origin";
    public const string FavoriteKey = "favorite";
    public const int MaximumFileNameLength = 80;

    /// <summary>The note's text, with « \n » line endings (Windows text boxes write « \r\n »).</summary>
    public static string Normalize(string? text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>The empreinte of what the vault and PleyCompanion share about a note: title, text, favourite.</summary>
    public static string NoteHash(PleyNote note) => NoteHash(note.Title, note.Content, note.Favorite);

    public static string NoteHash(string title, string content, bool favorite) =>
        Hash($"{title.Trim()}\u0001{Normalize(content)}\u0001{(favorite ? "1" : "0")}");

    /// <summary>The empreinte of a file's text (line endings folded).</summary>
    public static string FileHash(string text) => Hash(Normalize(text.TrimStart('﻿')));

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32].ToLowerInvariant();

    /// <summary>
    /// A file name for a title: the characters Windows or Obsidian refuse (« \ / : * ? " &lt; &gt; | # ^ [ ] ») become
    /// spaces, then trimmed and shortened; « Note sans titre » when nothing is left, and never a reserved name (« CON »).
    /// </summary>
    public static string FileStem(string title)
    {
        var refused = new HashSet<char>(Path.GetInvalidFileNameChars()) { '\\', '/', ':', '*', '?', '"', '<', '>', '|', '#', '^', '[', ']' };
        var builder = new StringBuilder();
        foreach (var character in title.Replace('\n', ' ').Replace('\r', ' '))
            builder.Append(refused.Contains(character) || char.IsControl(character) ? ' ' : character);
        var stem = string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim().TrimEnd('.').Trim();
        if (stem.StartsWith('.')) stem = stem.TrimStart('.').Trim();
        if (stem.Length > MaximumFileNameLength) stem = stem[..MaximumFileNameLength].TrimEnd().TrimEnd('.').Trim();
        if (stem.Length == 0) stem = PleyNote.EmptyTitle;
        string[] reserved = ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"];
        return reserved.Contains(stem.ToUpperInvariant()) ? stem + " (note)" : stem;
    }

    /// <summary>The file's name for a note (without « .md »): its title, else its first line.</summary>
    public static string StemFor(PleyNote note) => FileStem(note.DisplayTitle);

    /// <summary>
    /// The file still has a name PleyCompanion gives this note: its stem, or its stem with « (2) », « (3) »… when the
    /// name was taken. Such a name says nothing new about the title (characters Windows refuses, shortening, first line).
    /// </summary>
    public static bool NameFits(string relativePath, PleyNote note)
    {
        var name = Path.GetFileNameWithoutExtension(relativePath.Replace('/', Path.DirectorySeparatorChar));
        var wanted = StemFor(note);
        if (string.Equals(name, wanted, StringComparison.Ordinal)) return true;
        return name.Length >= wanted.Length + 4 && name.StartsWith(wanted + " (", StringComparison.Ordinal) && name.EndsWith(')')
            && name[(wanted.Length + 2)..^1].All(char.IsAsciiDigit);
    }

    /// <summary>
    /// The title a file gives back to its note: the note's own title while the file keeps the name it was written
    /// under (<paramref name="writtenPath"/>) or a name that fits the note; the file's name once it was renamed in Obsidian.
    /// </summary>
    public static string TitleFrom(VaultNoteFile file, PleyNote note, string? writtenPath) =>
        string.Equals(file.RelativePath, writtenPath, StringComparison.Ordinal) || NameFits(file.RelativePath, note) ? note.Title : file.Title;

    /// <summary>The empreinte of the note a file holds, seen from the note it belongs to (see <see cref="TitleFrom"/>).</summary>
    public static string NoteHash(VaultNoteFile file, PleyNote note, string? writtenPath) =>
        NoteHash(TitleFrom(file, note, writtenPath), file.Content, file.Favorite);

    /// <summary>
    /// The note written into <paramref name="existingText"/> (the file as it is now, or null for a new file): only the
    /// properties PleyCompanion owns change, the rest of the file stays as it was.
    /// </summary>
    public static string Render(PleyNote note, string? existingText)
    {
        var file = existingText is null ? MarkdownNote.Create() : MarkdownNote.Parse(existingText);
        file.Set(IdKey, note.Id);
        if (file.Property(CreatedKey) is null) file.Set(CreatedKey, note.CreatedAt.ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture));
        if (note.Origin == NoteOrigin.Assistant) file.Set(OriginKey, "assistant");
        else file.Remove(OriginKey);
        if (note.Favorite) file.SetRaw(FavoriteKey, "true");
        else file.Remove(FavoriteKey);
        file.Body = Normalize(note.Content);
        return file.ToText();
    }

    /// <summary>Reads a note file. <paramref name="relativePath"/> gives the title (the file's name).</summary>
    public static VaultNoteFile Parse(string relativePath, string text)
    {
        var file = MarkdownNote.Parse(text);
        var id = file.Text(IdKey)?.Trim();
        if (id is { Length: 0 } || id is { Length: > 64 } || (id is not null && !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))) id = null;
        var stem = Path.GetFileNameWithoutExtension(relativePath.Replace('/', Path.DirectorySeparatorChar));
        var content = file.Body;
        // A note without a title was written under its first line: it comes back without a title.
        var title = FileStem(PleyNote.TitleFor("", content)) == stem ? "" : stem;
        var favorite = file.Property(FavoriteKey) is { IsReadable: true, Value: var value } && value is string flag
            && (flag.Equals("true", StringComparison.OrdinalIgnoreCase) || flag.Equals("yes", StringComparison.OrdinalIgnoreCase) || flag.Equals("oui", StringComparison.OrdinalIgnoreCase));
        var origin = string.Equals(file.Text(OriginKey), "assistant", StringComparison.OrdinalIgnoreCase) ? NoteOrigin.Assistant : NoteOrigin.Personal;
        DateTimeOffset? created = DateTimeOffset.TryParse(file.Text(CreatedKey), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeLocal, out var parsed) ? parsed : null;
        return new VaultNoteFile(relativePath, id, title, content, favorite, origin, created, FileHash(text));
    }

    /// <summary>The empreinte of the note a file holds (same as <see cref="NoteHash(PleyNote)"/> for the same note).</summary>
    public static string NoteHash(VaultNoteFile file) => NoteHash(file.Title, file.Content, file.Favorite);
}
