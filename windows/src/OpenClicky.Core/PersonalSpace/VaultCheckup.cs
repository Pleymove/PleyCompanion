// The real check at the end of the Obsidian tour (and on the Espace personnel page): nothing is assumed, each line is
// a file operation that really happened. A small test file is written into PleyCompanion's folder of the vault, read
// back and deleted; the notes' files, the memory file and the task base are looked at where they should be. Runs off
// the interface thread.

using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Core.PersonalSpace;

public sealed record VaultCheckLine(string Label, bool Succeeded, string Detail, bool IsOptional = false);

public sealed record VaultCheckupResult(IReadOnlyList<VaultCheckLine> Lines)
{
    /// <summary>Every required line passed.</summary>
    public bool Succeeded => Lines.Count > 0 && Lines.All(line => line.Succeeded || line.IsOptional);

    public string Sentence => Succeeded
        ? "Tout fonctionne : PleyCompanion lit et écrit dans votre coffre."
        : "Une vérification n’a pas réussi. Le détail est ci-dessous.";
}

public sealed record VaultCheckupInput(
    string? VaultPath,
    string PleyFolder,
    bool NotesInVault,
    string NotesFolder,
    int NotesLinked,
    bool MemoryWritesVault,
    string MemoryFolder,
    bool TasksEnabled,
    string? TaskBase);

public static class VaultCheckup
{
    public const string ProbeName = ".pley-verification";

    public static VaultCheckupResult Run(VaultCheckupInput input)
    {
        var lines = new List<VaultCheckLine>();
        var check = ObsidianVault.Check(input.VaultPath);
        if (!check.IsUsable || input.VaultPath is null)
        {
            lines.Add(new("Coffre accessible", false, check.Sentence));
            return new(lines);
        }
        var vault = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input.VaultPath));
        lines.Add(new("Coffre accessible", true, vault));

        // Write, read back, delete.
        var pleyFolder = ObsidianVault.CleanFolderName(input.PleyFolder) ?? MemorySettings.DefaultVaultFolder;
        var folder = Path.GetFullPath(Path.Combine([vault, .. pleyFolder.Split('/')]));
        var probe = Path.Combine(folder, $"{ProbeName}-{Guid.NewGuid():N}.md");
        try
        {
            if (!ObsidianVault.IsInside(folder, vault)) throw new IOException("outside");
            Directory.CreateDirectory(folder);
            var expected = $"Vérification de PleyCompanion du {DateTimeOffset.Now:O}";
            File.WriteAllText(probe, expected);
            var read = File.ReadAllText(probe);
            File.Delete(probe);
            lines.Add(read == expected && !File.Exists(probe)
                ? new("Écriture et lecture", true, $"Fichier de test écrit, relu et effacé dans « {pleyFolder} ».")
                : new("Écriture et lecture", false, "Le fichier de test relu ne correspond pas."));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { if (File.Exists(probe)) File.Delete(probe); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            lines.Add(new("Écriture et lecture", false, $"Impossible d’écrire dans « {pleyFolder} » (accès refusé ou disque plein)."));
        }

        if (input.NotesInVault)
        {
            var notes = ObsidianVault.CleanFolderName(input.NotesFolder) ?? NoteVaultSettings.DefaultFolder;
            var notesFull = Path.GetFullPath(Path.Combine([vault, .. notes.Split('/')]));
            lines.Add(Directory.Exists(notesFull)
                ? new("Notes", true, $"{input.NotesLinked} note{(input.NotesLinked > 1 ? "s" : "")} dans « {notes} ».")
                : new("Notes", false, $"Le dossier « {notes} » est introuvable."));
        }
        else lines.Add(new("Notes", true, "Gardées sur ce PC (vous pourrez les ranger dans le coffre plus tard).", IsOptional: true));

        if (input.MemoryWritesVault)
        {
            var memory = ObsidianVault.MemoryFilePath(vault, input.MemoryFolder);
            lines.Add(memory is not null && File.Exists(memory)
                ? new("Mémoire", true, $"« {ObsidianVault.MemoryFileName} » est dans le coffre.")
                : new("Mémoire", false, "Le fichier de la mémoire n’est pas encore dans le coffre.", IsOptional: true));
        }
        else lines.Add(new("Mémoire", true, "Gardée sur ce PC.", IsOptional: true));

        if (input.TasksEnabled && input.TaskBase is { Length: > 0 } baseFile)
        {
            var full = Path.GetFullPath(Path.Combine([vault, .. baseFile.Split('/')]));
            lines.Add(ObsidianVault.IsInside(full, vault) && File.Exists(full)
                ? new("Tâches", true, $"Base « {Path.GetFileNameWithoutExtension(baseFile)} » trouvée.")
                : new("Tâches", false, "La base de tâches est introuvable dans le coffre."));
        }
        else lines.Add(new("Tâches", true, "Pley Tasks n’est pas activé.", IsOptional: true));

        return new(lines);
    }

    /// <summary>The input from the preferences as they are now.</summary>
    public static VaultCheckupInput FromPreferences(Configuration.Preferences preferences, int notesLinked)
    {
        var memory = MemorySettings.Load(preferences);
        var notes = NoteVaultSettings.Load(preferences);
        var tasks = PleyTasksSettings.Load(preferences);
        return new(memory.VaultPath, memory.VaultFolder, notes.IsActive, notes.Folder, notesLinked, memory.WritesVault, memory.VaultFolder, tasks.Enabled, tasks.BasePath);
    }
}
