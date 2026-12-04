// Moving Pley Notes into the Obsidian vault, with the person (Espace personnel, 0.14):
//   1. Preview: what would be written, matched or renamed, without writing anything.
//   2. Backup: a copy of notes.json in « Notes\sauvegardes » before anything changes.
//   3. Migration: the first vault pass, after the person confirmed.
//   4. Verification: every note read back from its file and compared; only then does the vault become the notes'
//      source of truth (« notes.vault.enabled »). A failed verification leaves the notes on this PC as before: the
//      files already written stay in the vault, and a new attempt matches them through their « pley-id » (no copy).
// Going back (« Garder mes notes sur ce PC ») keeps every note in notes.json and leaves the files in the vault.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.PersonalSpace;

public sealed record NoteVaultPreview(int Notes, int ToWrite, int AlreadyThere, int FromVault, int Conflicts, IReadOnlyList<NoteVaultPlanned> Items, string? Problem)
{
    public string Sentence => Problem ?? (Notes + FromVault == 0
        ? "Vous n’avez encore aucune note : les prochaines seront créées directement dans le coffre."
        : string.Join(" ", new[]
        {
            ToWrite > 0 ? $"{ToWrite} note{(ToWrite > 1 ? "s" : "")} {(ToWrite > 1 ? "seront écrites" : "sera écrite")} dans le coffre." : null,
            AlreadyThere > 0 ? $"{AlreadyThere} {(AlreadyThere > 1 ? "y sont" : "y est")} déjà (aucun doublon)." : null,
            FromVault > 0 ? $"{FromVault} note{(FromVault > 1 ? "s" : "")} du dossier {(FromVault > 1 ? "rejoindront" : "rejoindra")} Pley Notes." : null,
            Conflicts > 0 ? $"{Conflicts} note{(Conflicts > 1 ? "s diffèrent" : " diffère")} de sa copie du coffre : les deux versions seront gardées." : null,
        }.Where(part => part is not null)));
}

public sealed record NoteVaultVerification(int Checked, IReadOnlyList<string> Problems)
{
    public bool Succeeded => Problems.Count == 0;

    public string Sentence => Succeeded
        ? $"{Checked} note{(Checked > 1 ? "s" : "")} {(Checked > 1 ? "vérifiées" : "vérifiée")} dans le coffre : contenu identique."
        : $"{Problems.Count} note{(Problems.Count > 1 ? "s" : "")} sur {Checked} {(Problems.Count > 1 ? "ne correspondent" : "ne correspond")} pas à {(Problems.Count > 1 ? "leur" : "sa")} fichier. Vos notes restent sur ce PC.";
}

public static class NoteVaultMigration
{
    public const string BackupFolderName = "sauvegardes";

    public static NoteVaultPreview Preview(IReadOnlyList<PleyNote> notes, string? vaultPath, string folder)
    {
        var pass = NoteVaultReconciler.Run(notes, vaultPath, folder, new NoteVaultPassOptions { DryRun = true, CreateFolder = true });
        if (pass.Status.State is NoteVaultState.VaultMissing or NoteVaultState.FolderMissing)
            return new(0, 0, 0, 0, 0, [], pass.Status.Sentence);
        var kept = notes.Count(note => !note.IsDeleted && note.IsKept);
        return new(kept, pass.Count(NoteVaultChange.Written), pass.Count(NoteVaultChange.Linked) + notes.Count(note => !note.IsDeleted && note.Vault is not null),
            pass.Count(NoteVaultChange.Created), pass.Count(NoteVaultChange.Conflict), pass.Planned, null);
    }

    /// <summary>Copies notes.json beside it, in « sauvegardes », before the migration. Null when there is nothing to copy.</summary>
    public static string? Backup(string notesFilePath, DateTimeOffset now)
    {
        if (!File.Exists(notesFilePath)) return null;
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(notesFilePath))!, BackupFolderName);
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, $"notes-avant-obsidian-{now:yyyyMMdd-HHmmss}.json");
        for (var index = 2; File.Exists(copy) && index < 100; index++) copy = Path.Combine(folder, $"notes-avant-obsidian-{now:yyyyMMdd-HHmmss}-{index}.json");
        File.Copy(notesFilePath, copy, overwrite: false);
        return copy;
    }

    /// <summary>Reads every kept note's file back and compares it with the note (title, text, favourite).</summary>
    public static NoteVaultVerification Verify(IReadOnlyList<PleyNote> notes, string vaultPath)
    {
        var problems = new List<string>();
        var kept = notes.Where(note => !note.IsDeleted && note.IsKept).ToList();
        var vault = Path.GetFullPath(vaultPath);
        foreach (var note in kept)
        {
            if (note.Vault is not { } link)
            {
                problems.Add($"« {note.DisplayTitle} » n’a pas de fichier.");
                continue;
            }
            try
            {
                var full = Path.GetFullPath(Path.Combine([vault, .. link.File.Split('/')]));
                if (!PleyMemory.ObsidianVault.IsInside(full, vault) || !File.Exists(full))
                {
                    problems.Add($"« {note.DisplayTitle} » : fichier introuvable.");
                    continue;
                }
                var file = NoteVaultFormat.Parse(link.File, File.ReadAllText(full));
                if (file.Id != note.Id || NoteVaultFormat.NoteHash(file, note, link.File) != NoteVaultFormat.NoteHash(note))
                    problems.Add($"« {note.DisplayTitle} » : le fichier ne correspond pas à la note.");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                problems.Add($"« {note.DisplayTitle} » : fichier illisible.");
            }
        }
        return new(kept.Count, problems);
    }

    /// <summary>The vault becomes the notes' source of truth (after a verification that succeeded).</summary>
    public static void Activate(Preferences preferences, string folder, DateTimeOffset now)
    {
        preferences.Set(NoteVaultSettings.FolderKey, PleyMemory.ObsidianVault.CleanFolderName(folder) ?? NoteVaultSettings.DefaultFolder);
        preferences.Set(NoteVaultSettings.MigratedAtKey, now.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        preferences.Set(NoteVaultSettings.EnabledKey, true);
    }

    /// <summary>« Garder mes notes sur ce PC » : the notes stay in notes.json, their files stay in the vault, unlinked.</summary>
    public static void Leave(Preferences preferences, PleyNotesStore store)
    {
        preferences.Set(NoteVaultSettings.EnabledKey, false);
        store.VaultIsSource = false;
        foreach (var note in store.Notes.Concat(store.Bin).ToList())
            if (note.Vault is not null) store.SetVaultLink(note.Id, null);
    }
}
