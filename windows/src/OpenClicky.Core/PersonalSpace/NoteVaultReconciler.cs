// Pley Notes ⇄ the Obsidian vault (Espace personnel, 0.14): one pass that brings the notes and their Markdown files
// back in agreement, in both directions. It is the only mechanism that touches the notes' files: Pley Sync leaves the
// notes alone while they live in the vault (the vault's own synchronisation carries them between PCs), and Pley Tasks
// and Pley Memory work in their own folders.
//
// For a note linked to its file (NoteVaultLink), the two empreintes say who changed since the last agreement:
//   - nobody: nothing (a file renamed or moved in Obsidian is followed through its « pley-id »);
//   - PleyCompanion only: the file is rewritten (renamed when the title changed), the rest of the file kept;
//   - Obsidian only: the note takes the file's title, text and favourite;
//   - both, differently: the note takes the vault's version (the vault is the source of truth) and what was typed in
//     PleyCompanion goes to a new note « … (conflit du …) », in the vault too: nothing is lost, nothing is merged blindly;
//   - the file is gone: a note changed here since is written again (a change wins over a removal); otherwise the note
//     goes to Pley Notes' bin (30 days). When many notes vanish at once (a folder moved, a vault half synchronised),
//     nothing is removed: the pass holds them and the Espace personnel page asks the person.
// A note sent to Pley Notes' bin sends its file to the vault's own bin (« .trash », as Obsidian does); a file put back
// from there in Obsidian brings its note back. A note new here gets a file; a file new in Obsidian gets a note.
//
// Safety: only inside the vault and the notes' folder; hidden folders, links and junctions, files only in the cloud and
// files over 1 Mo are never read or written; a vault or a folder that can't be reached changes nothing (the notes stay
// readable and editable here, and are written when the vault is back: never a second storage). The pass does its file
// work on the calling thread (a background thread) and returns what the store must do (applied on the interface thread
// by NoteVaultApply, each change only if the note is still as the pass saw it).

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Notes;
using OpenClicky.Core.PleyMemory;

namespace OpenClicky.Core.PersonalSpace;

public enum NoteVaultState
{
    /// <summary>The notes are kept on this PC only.</summary>
    Off,
    Ready,
    /// <summary>The vault can't be reached (disk unplugged, folder renamed, access refused).</summary>
    VaultMissing,
    /// <summary>The vault is there, but not the notes' folder.</summary>
    FolderMissing,
    /// <summary>Many notes vanished from the vault at once: nothing was removed, the person decides.</summary>
    Holding,
}

/// <summary>What the Espace personnel page shows about the notes' storage.</summary>
public sealed record NoteVaultStatus(NoteVaultState State, string Sentence, int Linked = 0, int Conflicts = 0, int HeldRemovals = 0, DateTimeOffset? At = null)
{
    public static NoteVaultStatus Off { get; } = new(NoteVaultState.Off, "Vos notes sont gardées sur ce PC.");
}

/// <summary>What one change does, for the migration's preview and the log.</summary>
public enum NoteVaultChange
{
    /// <summary>A note written to a new file.</summary>
    Written,
    /// <summary>A note matched with a file that already held it (no copy).</summary>
    Linked,
    /// <summary>A file rewritten from a note changed here.</summary>
    Updated,
    /// <summary>A note taking a file's changes.</summary>
    Imported,
    /// <summary>A note created from a file new in the vault.</summary>
    Created,
    /// <summary>Changed on both sides: the vault's version kept, this PC's version in a « conflit » note.</summary>
    Conflict,
    /// <summary>A note whose file is gone from the vault, sent to Pley Notes' bin.</summary>
    Removed,
    /// <summary>A file sent to the vault's bin because its note went to Pley Notes' bin.</summary>
    Trashed,
}

public sealed record NoteVaultPlanned(NoteVaultChange Change, string Title, string RelativePath);

/// <summary>One change for the store, applied on the interface thread.</summary>
public abstract record NoteVaultAction(string NoteId);

/// <summary>The note's file moved, or was written: its link changes, nothing else.</summary>
public sealed record NoteVaultLinkAction(string NoteId, NoteVaultLink? Link) : NoteVaultAction(NoteId);

/// <summary>The note takes the file's version, if it is still as the pass saw it (<paramref name="ExpectedHash"/>).</summary>
public sealed record NoteVaultImportAction(string NoteId, string ExpectedHash, string Title, string Content, bool Favorite, DateTimeOffset Modified, NoteVaultLink Link)
    : NoteVaultAction(NoteId);

/// <summary>A note made from a file (new in Obsidian, a conflict's copy, or put back from the vault's bin).</summary>
public sealed record NoteVaultCreateAction(string NoteId, string Title, string Content, bool Favorite, NoteOrigin Origin, DateTimeOffset Created,
    DateTimeOffset Modified, NoteVaultLink Link, bool RestoresFromBin) : NoteVaultAction(NoteId);

/// <summary>The note's file is gone: the note goes to the bin, if it is still as the pass saw it.</summary>
public sealed record NoteVaultBinAction(string NoteId, string ExpectedHash) : NoteVaultAction(NoteId);

public sealed record NoteVaultPassOptions
{
    /// <summary>Count what would change, write nothing (the migration's preview).</summary>
    public bool DryRun { get; init; }

    /// <summary>The migration: the notes' folder may be created even though notes are linked.</summary>
    public bool CreateFolder { get; init; }

    /// <summary>The person confirmed that the notes gone from the vault really are to be removed.</summary>
    public bool ConfirmRemovals { get; init; }

    public DateTimeOffset? Now { get; init; }
}

public sealed record NoteVaultPassResult(NoteVaultStatus Status, IReadOnlyList<NoteVaultAction> Actions, IReadOnlyList<NoteVaultPlanned> Planned)
{
    public int Count(NoteVaultChange change) => Planned.Count(item => item.Change == change);
}

public static class NoteVaultReconciler
{
    public const int MaximumFiles = 3000;
    public const int MaximumDepth = 6;
    public const long MaximumFileBytes = 1_000_000;
    /// <summary>At least this many notes gone at once, and more than half of them: held for the person.</summary>
    public const int MassRemovalMinimum = 3;

    private sealed record FileEntry(string RelativePath, string FullPath, VaultNoteFile Note, string Text, DateTimeOffset Modified);

    public static NoteVaultPassResult Run(IReadOnlyList<PleyNote> notes, string? vaultPath, string folder, NoteVaultPassOptions? options = null)
    {
        options ??= new NoteVaultPassOptions();
        var now = options.Now ?? DateTimeOffset.Now;
        var planned = new List<NoteVaultPlanned>();
        var actions = new List<NoteVaultAction>();

        var check = ObsidianVault.Check(vaultPath);
        if (!check.IsUsable || vaultPath is null)
            return new(new NoteVaultStatus(NoteVaultState.VaultMissing, "Le coffre Obsidian est introuvable. Vos notes restent modifiables ici et seront réécrites dans le coffre à son retour.", At: now), [], []);
        var vault = Path.TrimEndingDirectorySeparator(Path.GetFullPath(vaultPath));
        var cleanFolder = ObsidianVault.CleanFolderName(folder) ?? NoteVaultSettings.DefaultFolder;
        var root = Path.GetFullPath(Path.Combine([vault, .. cleanFolder.Split('/')]));
        if (!ObsidianVault.IsInside(root, vault) || LinkOnTheWay(vault, root))
            return new(new NoteVaultStatus(NoteVaultState.FolderMissing, "Le dossier des notes n’est pas un dossier ordinaire du coffre (lien ou jonction) : rien n’est écrit.", At: now), [], []);

        var anyLinked = notes.Any(note => note.Vault is not null);
        if (!Directory.Exists(root))
        {
            if (anyLinked && !options.CreateFolder)
                return new(new NoteVaultStatus(NoteVaultState.FolderMissing, $"Le dossier « {cleanFolder} » n’existe plus dans le coffre. Rien n’a été supprimé : recréez-le ou choisissez un autre dossier.", At: now), [], []);
            if (!options.DryRun)
            {
                try { Directory.CreateDirectory(root); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    return new(new NoteVaultStatus(NoteVaultState.FolderMissing, "Le dossier des notes n’a pas pu être créé dans le coffre (accès refusé ?).", At: now), [], []);
                }
            }
        }

        var (files, unavailable) = Directory.Exists(root) ? ListFiles(vault, root) : ([], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var byPath = files.ToDictionary(file => file.RelativePath, StringComparer.OrdinalIgnoreCase);
        var byId = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        foreach (var file in files)
            if (file.Note.Id is { } id) byId.TryAdd(id, file);
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var takenNames = new HashSet<string>(files.Select(file => file.RelativePath), StringComparer.OrdinalIgnoreCase);
        var noteIds = new HashSet<string>(notes.Select(note => note.Id), StringComparer.Ordinal);
        var folderPrefix = cleanFolder;
        var conflicts = 0;
        var removals = new List<PleyNote>();

        string Relative(string full) => Path.GetRelativePath(vault, full).Replace(Path.DirectorySeparatorChar, '/');

        // Writes a file (never in dry run) and returns its link.
        NoteVaultLink Write(PleyNote note, string relativePath, string? existingText)
        {
            var text = NoteVaultFormat.Render(note, existingText);
            if (!options.DryRun)
            {
                var full = Path.GetFullPath(Path.Combine([vault, .. relativePath.Split('/')]));
                if (!ObsidianVault.IsInside(full, root)) throw new IOException("outside the notes' folder");
                AtomicFile.WriteAllText(full, text);
            }
            return new NoteVaultLink(relativePath, NoteVaultFormat.FileHash(text), NoteVaultFormat.NoteHash(note));
        }

        string NewPath(string stem, string? directory = null)
        {
            var dir = directory ?? folderPrefix;
            for (var index = 1; index < 1000; index++)
            {
                var name = index == 1 ? stem : $"{stem} ({index})";
                var candidate = $"{dir}/{name}.md";
                if (takenNames.Add(candidate)) return candidate;
            }
            var fallback = $"{dir}/{stem} {Guid.NewGuid():N}.md";
            takenNames.Add(fallback);
            return fallback;
        }

        string NewId()
        {
            string id;
            do id = Guid.NewGuid().ToString("N"); while (!noteIds.Add(id));
            return id;
        }

        // A conflict: the vault's version goes into the note, this PC's version into a new note and file.
        void Conflict(PleyNote note, FileEntry file, string fileTitle)
        {
            conflicts++;
            var link = new NoteVaultLink(file.RelativePath, file.Note.FileHash, NoteVaultFormat.NoteHash(fileTitle, file.Note.Content, file.Note.Favorite));
            actions.Add(new NoteVaultImportAction(note.Id, NoteVaultFormat.NoteHash(note), fileTitle, file.Note.Content, file.Note.Favorite, file.Modified, link));
            var copyTitle = $"{note.DisplayTitle} (conflit du {now:dd-MM-yyyy HH'h'mm})";
            var copy = note with { Id = NewId(), Title = copyTitle, Vault = null, Origin = note.Origin, IsFavorite = null };
            var path = NewPath(NoteVaultFormat.FileStem(copyTitle), DirectoryOf(file.RelativePath));
            var copyLink = Write(copy, path, null);
            actions.Add(new NoteVaultCreateAction(copy.Id, copy.Title, copy.Content, false, copy.Origin, note.CreatedAt, now, copyLink, false));
            planned.Add(new(NoteVaultChange.Conflict, note.DisplayTitle, path));
        }

        void Rewrite(PleyNote note, FileEntry file)
        {
            // The title changed here: the file follows, in the same folder, unless the name is taken.
            var path = file.RelativePath;
            var wanted = NoteVaultFormat.StemFor(note);
            if (!NoteVaultFormat.NameFits(file.RelativePath, note))
            {
                var renamed = NewPath(wanted, DirectoryOf(file.RelativePath));
                if (!options.DryRun)
                {
                    var target = Path.GetFullPath(Path.Combine([vault, .. renamed.Split('/')]));
                    File.Move(file.FullPath, target);
                }
                path = renamed;
            }
            var link = Write(note, path, file.Text);
            actions.Add(new NoteVaultLinkAction(note.Id, link));
            planned.Add(new(NoteVaultChange.Updated, note.DisplayTitle, path));
        }

        var live = notes.Where(note => !note.IsDeleted).ToList();
        try
        {
            // 1. Notes linked to a file.
            foreach (var note in live.Where(note => note.Vault is not null))
            {
                var link = note.Vault!;
                FileEntry? file = null;
                if (byPath.TryGetValue(link.File, out var atPath) && (atPath.Note.Id is null || atPath.Note.Id == note.Id) && !claimed.Contains(atPath.RelativePath)) file = atPath;
                else if (byId.TryGetValue(note.Id, out var moved) && !claimed.Contains(moved.RelativePath)) file = moved;
                if (file is null)
                {
                    if (unavailable.Contains(link.File)) continue; // in the cloud only: left for later
                    if (NoteVaultFormat.NoteHash(note) != link.NoteHash)
                    {
                        var path = takenNames.Add(link.File) ? link.File : NewPath(NoteVaultFormat.StemFor(note));
                        actions.Add(new NoteVaultLinkAction(note.Id, Write(note, path, null)));
                        planned.Add(new(NoteVaultChange.Written, note.DisplayTitle, path));
                    }
                    else removals.Add(note);
                    continue;
                }
                claimed.Add(file.RelativePath);
                var localChanged = NoteVaultFormat.NoteHash(note) != link.NoteHash;
                // The file's text changed, or its name or folder (a file renamed in Obsidian renames the note).
                var fileChanged = file.Note.FileHash != link.FileHash || !string.Equals(file.RelativePath, link.File, StringComparison.Ordinal);
                // The title the file gives: the note's own while the file keeps a name written for it.
                var fileTitle = NoteVaultFormat.TitleFrom(file.Note, note, link.File);
                var fileNote = NoteVaultFormat.NoteHash(fileTitle, file.Note.Content, file.Note.Favorite);
                if (!localChanged && !fileChanged)
                {
                    if (file.Note.Id is null) Rewrite(note, file); // its « pley-id » was taken out in Obsidian
                }
                else if (localChanged && !fileChanged) Rewrite(note, file);
                else if (fileNote == NoteVaultFormat.NoteHash(note))
                {
                    // The same note on both sides (moved, a property added in Obsidian, the same edit): the link follows
                    // the file, whose identity and name are put back when needed.
                    if (file.Note.Id is null || localChanged && !NoteVaultFormat.NameFits(file.RelativePath, note))
                        Rewrite(note, file);
                    else actions.Add(new NoteVaultLinkAction(note.Id, new NoteVaultLink(file.RelativePath, file.Note.FileHash, fileNote)));
                }
                else if (!localChanged)
                {
                    var newLink = new NoteVaultLink(file.RelativePath, file.Note.FileHash, fileNote);
                    actions.Add(new NoteVaultImportAction(note.Id, NoteVaultFormat.NoteHash(note), fileTitle, file.Note.Content, file.Note.Favorite, file.Modified, newLink));
                    planned.Add(new(NoteVaultChange.Imported, fileTitle.Length > 0 ? fileTitle : note.DisplayTitle, file.RelativePath));
                }
                else Conflict(note, file, fileTitle);
            }

            // 2. Notes in Pley Notes' bin: their file goes to the vault's bin.
            foreach (var note in notes.Where(note => note.IsDeleted && note.Vault is not null))
            {
                var link = note.Vault!;
                FileEntry? file = byPath.TryGetValue(link.File, out var atPath) && (atPath.Note.Id is null || atPath.Note.Id == note.Id) ? atPath
                    : byId.TryGetValue(note.Id, out var moved) ? moved : null;
                if (file is not null && !claimed.Contains(file.RelativePath))
                {
                    claimed.Add(file.RelativePath);
                    if (!options.DryRun) MoveToVaultBin(vault, file.FullPath);
                    planned.Add(new(NoteVaultChange.Trashed, note.DisplayTitle, file.RelativePath));
                }
                actions.Add(new NoteVaultLinkAction(note.Id, null));
            }

            // 3. Notes not yet in the vault (new here, or the migration).
            foreach (var note in live.Where(note => note.Vault is null && note.IsKept))
            {
                if (byId.TryGetValue(note.Id, out var own) && !claimed.Contains(own.RelativePath))
                {
                    // Written by an earlier migration (or another PC with the same notes): no copy.
                    claimed.Add(own.RelativePath);
                    if (NoteVaultFormat.NoteHash(own.Note, note, null) == NoteVaultFormat.NoteHash(note))
                    {
                        actions.Add(new NoteVaultLinkAction(note.Id, new NoteVaultLink(own.RelativePath, own.Note.FileHash, NoteVaultFormat.NoteHash(note))));
                        planned.Add(new(NoteVaultChange.Linked, note.DisplayTitle, own.RelativePath));
                    }
                    else Conflict(note, own, NoteVaultFormat.TitleFrom(own.Note, note, null));
                    continue;
                }
                var stem = NoteVaultFormat.StemFor(note);
                var samePath = $"{folderPrefix}/{stem}.md";
                if (byPath.TryGetValue(samePath, out var same) && !claimed.Contains(same.RelativePath) && same.Note.Id is null
                    && NoteVaultFormat.Normalize(same.Note.Content).Trim() == NoteVaultFormat.Normalize(note.Content).Trim())
                {
                    // The same note already there under its name (copied by hand): it takes the note's identity.
                    claimed.Add(same.RelativePath);
                    actions.Add(new NoteVaultLinkAction(note.Id, Write(note, same.RelativePath, same.Text)));
                    planned.Add(new(NoteVaultChange.Linked, note.DisplayTitle, same.RelativePath));
                    continue;
                }
                var path = NewPath(stem);
                actions.Add(new NoteVaultLinkAction(note.Id, Write(note, path, null)));
                planned.Add(new(NoteVaultChange.Written, note.DisplayTitle, path));
            }

            // 4. Files with no note: new in Obsidian, copied there, or put back from the vault's bin.
            var binned = notes.Where(note => note.IsDeleted).ToDictionary(note => note.Id, StringComparer.Ordinal);
            var liveIds = live.Select(note => note.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var file in files.Where(file => !claimed.Contains(file.RelativePath)))
            {
                claimed.Add(file.RelativePath);
                var restores = file.Note.Id is { } id && binned.ContainsKey(id) && !liveIds.Contains(id);
                var noteId = restores ? file.Note.Id! : file.Note.Id is { } own && !noteIds.Contains(own) && noteIds.Add(own) ? own : NewId();
                var draft = new PleyNote
                {
                    Id = noteId,
                    Title = file.Note.Title,
                    Content = file.Note.Content,
                    IsFavorite = file.Note.Favorite ? true : null,
                    Origin = file.Note.Origin,
                    CreatedAt = file.Note.Created ?? file.Modified,
                    UpdatedAt = file.Modified,
                };
                // A file without its identity (or with another note's) gets this note's « pley-id ».
                var link = file.Note.Id == noteId
                    ? new NoteVaultLink(file.RelativePath, file.Note.FileHash, NoteVaultFormat.NoteHash(file.Note))
                    : Write(draft, file.RelativePath, file.Text);
                actions.Add(new NoteVaultCreateAction(noteId, draft.Title, draft.Content, file.Note.Favorite, draft.Origin, draft.CreatedAt, draft.UpdatedAt, link, restores));
                planned.Add(new(NoteVaultChange.Created, draft.DisplayTitle, file.RelativePath));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"notes vault: pass stopped ({error.GetType().Name})");
            // What was already written is linked; the rest waits for the next pass.
            return new(new NoteVaultStatus(NoteVaultState.Ready, "Une partie des notes n’a pas pu être écrite dans le coffre. Nouvel essai dans un instant.",
                live.Count(note => note.Vault is not null), conflicts, At: now), actions, planned);
        }

        // 5. Notes gone from the vault.
        var linkedCount = live.Count(note => note.Vault is not null);
        var held = 0;
        if (removals.Count > 0)
        {
            var massive = removals.Count >= MassRemovalMinimum && removals.Count * 2 > linkedCount;
            if (massive && !options.ConfirmRemovals) held = removals.Count;
            else
            {
                foreach (var note in removals)
                {
                    actions.Add(new NoteVaultBinAction(note.Id, NoteVaultFormat.NoteHash(note)));
                    planned.Add(new(NoteVaultChange.Removed, note.DisplayTitle, note.Vault!.File));
                }
            }
        }

        // Notes with a file once this pass is applied.
        var linked = live.Count(note => note.Vault is not null) - (held > 0 ? 0 : removals.Count)
            + planned.Count(item => item.Change is NoteVaultChange.Created or NoteVaultChange.Conflict)
            + actions.OfType<NoteVaultLinkAction>().Count(action => action.Link is not null && live.Any(note => note.Id == action.NoteId && note.Vault is null));
        var status = held > 0
            ? new NoteVaultStatus(NoteVaultState.Holding, $"{held} notes ont disparu du coffre en même temps. Rien n’a été supprimé : vérifiez votre coffre, puis confirmez ou gardez-les.", linked, conflicts, held, now)
            : new NoteVaultStatus(NoteVaultState.Ready, conflicts > 0
                ? $"Vos notes sont dans le coffre. {conflicts} conflit{(conflicts > 1 ? "s" : "")} : la version d’Obsidian est gardée, la vôtre est dans une note « conflit »."
                : "Vos notes sont dans le coffre Obsidian, à jour.", linked, conflicts, 0, now);
        return new(status, actions, planned);
    }

    private static string DirectoryOf(string relativePath)
    {
        var index = relativePath.LastIndexOf('/');
        return index < 0 ? "" : relativePath[..index];
    }

    /// <summary>True when a folder between the vault and <paramref name="folder"/> (both included) is a link or a junction.</summary>
    private static bool LinkOnTheWay(string vault, string folder)
    {
        try
        {
            var current = new DirectoryInfo(folder);
            while (current is not null && current.FullName.Length >= vault.Length)
            {
                if (current.Exists && ObsidianVault.IsLink(current)) return true;
                if (string.Equals(Path.TrimEndingDirectorySeparator(current.FullName), vault, StringComparison.OrdinalIgnoreCase)) break;
                current = current.Parent;
            }
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return true; }
    }

    private static (List<FileEntry> Files, HashSet<string> Unavailable) ListFiles(string vault, string root)
    {
        var files = new List<FileEntry>();
        var unavailable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new Stack<(string Path, int Depth)>();
        folders.Push((root, 0));
        while (folders.Count > 0 && files.Count < MaximumFiles)
        {
            var (folder, depth) = folders.Pop();
            IEnumerable<FileSystemInfo> entries;
            try { entries = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System }).ToList(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
            foreach (var entry in entries)
            {
                if (entry.Name.StartsWith('.') || ObsidianVault.IsLink(entry)) continue;
                if (entry is DirectoryInfo directory)
                {
                    if (!directory.Attributes.HasFlag(FileAttributes.Hidden) && depth < MaximumDepth) folders.Push((directory.FullName, depth + 1));
                    continue;
                }
                if (entry is not FileInfo file || !file.Name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || file.Attributes.HasFlag(FileAttributes.Hidden)) continue;
                var relative = Path.GetRelativePath(vault, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
                if (ObsidianVault.IsCloudOnly(file.Attributes) || file.Length > MaximumFileBytes)
                {
                    unavailable.Add(relative);
                    continue;
                }
                try
                {
                    var text = File.ReadAllText(file.FullName);
                    files.Add(new FileEntry(relative, file.FullName, NoteVaultFormat.Parse(relative, text), text, new DateTimeOffset(file.LastWriteTime)));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    unavailable.Add(relative);
                }
                if (files.Count >= MaximumFiles) break;
            }
        }
        return (files, unavailable);
    }

    /// <summary>Moves a file to the vault's « .trash » folder (Obsidian's own bin), under a free name.</summary>
    private static void MoveToVaultBin(string vault, string fullPath)
    {
        var trash = Path.Combine(vault, ".trash");
        if (Directory.Exists(trash) && ObsidianVault.IsLink(new DirectoryInfo(trash))) throw new IOException("the vault's bin is a link");
        Directory.CreateDirectory(trash);
        var stem = Path.GetFileNameWithoutExtension(fullPath);
        var target = Path.Combine(trash, stem + ".md");
        for (var index = 2; File.Exists(target) && index < 1000; index++) target = Path.Combine(trash, $"{stem} ({index}).md");
        File.Move(fullPath, target);
    }
}
