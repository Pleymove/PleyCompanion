// Where a note lives in the Obsidian vault, and what was there the last time PleyCompanion and the vault agreed
// (Espace personnel, 0.14). The vault is the notes' source of truth once the person moved their notes there; notes.json
// keeps a copy of each note (and everything that is only about this PC: the floating window's place, size and look),
// so the notes stay readable when the vault is out of reach, and nothing is lost if it never comes back.

using System.Text.Json.Serialization;

namespace OpenClicky.Core.Notes;

/// <param name="File">The note's path inside the vault, with « / » (« PleyCompanion/Notes/Courses.md »).</param>
/// <param name="FileHash">The empreinte of the file's text as last written or read: a different one means the file was
/// changed in Obsidian (or by another PC through the vault's own synchronisation).</param>
/// <param name="NoteHash">The empreinte of the note (title, text, favourite) at that moment: a different one means the
/// note was changed in PleyCompanion since.</param>
public sealed record NoteVaultLink(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("fileHash")] string FileHash,
    [property: JsonPropertyName("noteHash")] string NoteHash);
