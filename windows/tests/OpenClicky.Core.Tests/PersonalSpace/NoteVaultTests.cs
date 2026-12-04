using OpenClicky.Core.Configuration;
using OpenClicky.Core.DataLibrary;
using OpenClicky.Core.Notes;
using OpenClicky.Core.PersonalSpace;
using OpenClicky.Core.Tests.PleyMemory;
using Xunit;

namespace OpenClicky.Core.Tests.PersonalSpace;

public sealed class NoteVaultTests : IDisposable
{
    private const string Folder = NoteVaultSettings.DefaultFolder;
    private readonly TempVault vault = new();
    private readonly string notesDirectory = Path.Combine(Path.GetTempPath(), $"pley-notes-{Guid.NewGuid():N}");
    private readonly PleyNotesStore store;

    public NoteVaultTests()
    {
        Directory.CreateDirectory(notesDirectory);
        store = new PleyNotesStore(Path.Combine(notesDirectory, "notes.json"), saveDelay: TimeSpan.FromHours(1));
    }

    public void Dispose()
    {
        vault.Dispose();
        try { Directory.Delete(notesDirectory, recursive: true); } catch (IOException) { }
    }

    private IReadOnlyList<PleyNote> All => store.Notes.Concat(store.Bin).ToList();

    private NoteVaultPassResult Pass(NoteVaultPassOptions? options = null)
    {
        var result = NoteVaultReconciler.Run(All, vault.Root, Folder, options ?? new NoteVaultPassOptions { CreateFolder = true });
        NoteVaultApply.To(store, result.Actions);
        return result;
    }

    private string FilePath(PleyNote note) => Path.Combine(vault.Root, store.Find(note.Id)!.Vault!.File.Replace('/', Path.DirectorySeparatorChar));

    private string[] NoteFiles() => Directory.Exists(Path.Combine(vault.Root, "PleyCompanion", "Notes"))
        ? Directory.GetFiles(Path.Combine(vault.Root, "PleyCompanion", "Notes"), "*.md", SearchOption.AllDirectories)
        : [];

    [Fact]
    public void PreviewWritesNothingThenMigrationWritesEachKeptNoteAndVerifies()
    {
        store.Create("Courses", "- lait\n- pain");
        store.Create("", "Idée sans titre\nsuite");
        store.Create("Réponse", "texte", NoteOrigin.Assistant, isKept: false);

        var preview = NoteVaultMigration.Preview(All, vault.Root, Folder);
        Assert.Equal(2, preview.ToWrite);
        Assert.Empty(NoteFiles());
        Assert.Contains("2 notes seront écrites", preview.Sentence);

        var result = Pass();
        Assert.Equal(2, result.Count(NoteVaultChange.Written));
        Assert.Equal(2, NoteFiles().Length);
        var verification = NoteVaultMigration.Verify(All, vault.Root);
        Assert.True(verification.Succeeded, string.Join(" ", verification.Problems));

        var courses = store.Notes.Single(note => note.Title == "Courses");
        var text = File.ReadAllText(FilePath(courses));
        Assert.Contains($"pley-id: {courses.Id}", text);
        Assert.EndsWith("- lait\n- pain", text);
        Assert.True(File.Exists(Path.Combine(vault.Root, "PleyCompanion", "Notes", "Idée sans titre.md")));
        // The temporary answer stays out of the vault.
        Assert.Null(store.Notes.Single(note => note.Title == "Réponse").Vault);
    }

    [Fact]
    public void TitlesTheFileNameCannotHoldExactlyAreVerifiedAndStayStable()
    {
        // A title that is the note's first line, a title with characters Windows refuses, and two notes with one title.
        var shopping = store.Create("Courses", "Courses\n- lait");
        var plan = store.Create("Plan A/B : été", "texte");
        var first = store.Create("Projet", "un");
        var second = store.Create("Projet", "deux");

        Pass();
        var verification = NoteVaultMigration.Verify(All, vault.Root);
        Assert.True(verification.Succeeded, string.Join(" ", verification.Problems));
        Assert.Empty(Pass().Planned);
        Assert.Equal("Courses", store.Find(shopping.Id)!.Title);
        Assert.Equal("Plan A/B : été", store.Find(plan.Id)!.Title);
        var firstFile = store.Find(first.Id)!.Vault!.File;
        var secondFile = store.Find(second.Id)!.Vault!.File;
        Assert.Equal(["Projet (2).md", "Projet.md"], new[] { firstFile, secondFile }.Select(Path.GetFileName).Order(StringComparer.Ordinal));

        // Edits here keep each file's name; an edit in Obsidian keeps each note's title.
        store.Edit(first.Id, "Projet", "un, modifié");
        store.Edit(second.Id, "Projet", "deux, modifié");
        store.Edit(plan.Id, "Plan A/B : été", "texte modifié");
        Pass();
        Assert.Equal(firstFile, store.Find(first.Id)!.Vault!.File);
        Assert.Equal(secondFile, store.Find(second.Id)!.Vault!.File);
        Assert.Equal(4, NoteFiles().Length);
        File.WriteAllText(FilePath(shopping), File.ReadAllText(FilePath(shopping)) + "\n- pain");
        Pass();
        Assert.Equal("Courses", store.Find(shopping.Id)!.Title);
        Assert.EndsWith("- pain", store.Find(shopping.Id)!.Content);
        Assert.Equal("Projet", store.Find(first.Id)!.Title);
        Assert.Empty(Pass().Planned);
        Assert.True(NoteVaultMigration.Verify(All, vault.Root).Succeeded);
    }

    [Fact]
    public void AFileMovedToAnotherFolderKeepsItsNoteWithoutAChange()
    {
        var note = store.Create("Projet", "Projet\ntexte");
        Pass();
        var target = Path.Combine(vault.Root, "PleyCompanion", "Notes", "Archives");
        Directory.CreateDirectory(target);
        File.Move(FilePath(note), Path.Combine(target, "Projet.md"));
        var result = Pass();
        Assert.Empty(result.Actions.OfType<NoteVaultImportAction>());
        Assert.EndsWith("Archives/Projet.md", store.Find(note.Id)!.Vault!.File);
        Assert.Equal("Projet", store.Find(note.Id)!.Title);
        Assert.Empty(Pass().Planned);
    }

    [Fact]
    public void ASecondMigrationNeverDuplicates()
    {
        var note = store.Create("Projet", "texte");
        Pass();
        store.SetVaultLink(note.Id, null); // as after « Garder mes notes sur ce PC »
        var again = Pass();
        Assert.Equal(1, again.Count(NoteVaultChange.Linked));
        Assert.Single(NoteFiles());
        Assert.Single(store.Notes);
    }

    [Fact]
    public void AnIdenticalFileAlreadyThereIsMatchedInsteadOfCopied()
    {
        vault.Write($"{Folder}/Projet.md", "texte");
        store.Create("Projet", "texte");
        var result = Pass();
        Assert.Equal(1, result.Count(NoteVaultChange.Linked));
        Assert.Single(NoteFiles());
        Assert.Single(store.Notes);
    }

    [Fact]
    public void AChangeHereRewritesTheFileAndKeepsObsidianProperties()
    {
        var note = store.Create("Projet", "v1");
        Pass();
        var path = FilePath(note);
        File.WriteAllText(path, File.ReadAllText(path).Replace("---\nv1", "statut: actif\n---\nv1"));
        Pass(); // takes the file's change (nothing else changed)
        store.Edit(note.Id, "Projet", "v2");
        var result = Pass();
        Assert.Equal(1, result.Count(NoteVaultChange.Updated));
        var text = File.ReadAllText(path);
        Assert.Contains("statut: actif", text);
        Assert.EndsWith("v2", text);
        Assert.Empty(Pass().Actions.OfType<NoteVaultImportAction>());
    }

    [Fact]
    public void AChangeInObsidianComesBackIntoTheNote()
    {
        var note = store.Create("Projet", "v1");
        Pass();
        var path = FilePath(note);
        File.WriteAllText(path, File.ReadAllText(path).Replace("v1", "écrit dans Obsidian").Replace("pley-id:", "favorite: true\npley-id:"));
        var result = Pass();
        Assert.Equal(1, result.Count(NoteVaultChange.Imported));
        Assert.Equal("écrit dans Obsidian", store.Find(note.Id)!.Content);
        Assert.True(store.Find(note.Id)!.Favorite);
        Assert.Empty(Pass().Planned);
    }

    [Fact]
    public void BothSidesChangedKeepsBothVersions()
    {
        var note = store.Create("Projet", "v1");
        Pass();
        var path = FilePath(note);
        File.WriteAllText(path, File.ReadAllText(path).Replace("v1", "version Obsidian"));
        store.Edit(note.Id, "Projet", "version PleyCompanion");
        var result = Pass();
        Assert.Equal(1, result.Count(NoteVaultChange.Conflict));
        Assert.Equal("version Obsidian", store.Find(note.Id)!.Content);
        var copy = store.Notes.Single(candidate => candidate.Title.StartsWith("Projet (conflit du", StringComparison.Ordinal));
        Assert.Equal("version PleyCompanion", copy.Content);
        Assert.NotNull(copy.Vault);
        Assert.Equal(2, NoteFiles().Length);
        Assert.Empty(Pass().Planned);
    }

    [Fact]
    public void AFileRenamedOrMovedInObsidianStaysTheSameNote()
    {
        var note = store.Create("Projet", "texte");
        Pass();
        var target = Path.Combine(vault.Root, "PleyCompanion", "Notes", "Travail");
        Directory.CreateDirectory(target);
        File.Move(FilePath(note), Path.Combine(target, "Projet renommé.md"));
        var result = Pass();
        Assert.Single(store.Notes);
        Assert.Equal("PleyCompanion/Notes/Travail/Projet renommé.md", store.Find(note.Id)!.Vault!.File);
        // The title is the file's name, as in Obsidian.
        Assert.Equal(1, result.Count(NoteVaultChange.Imported));
        Assert.Equal("Projet renommé", store.Find(note.Id)!.Title);
    }

    [Fact]
    public void ATitleChangedHereRenamesTheFile()
    {
        var note = store.Create("Projet", "texte");
        Pass();
        store.Edit(note.Id, "Projet final", "texte");
        Pass();
        Assert.Equal("PleyCompanion/Notes/Projet final.md", store.Find(note.Id)!.Vault!.File);
        Assert.Single(NoteFiles());
    }

    [Fact]
    public void AFileWrittenInObsidianBecomesANoteWithItsIdentity()
    {
        Pass();
        vault.Write($"{Folder}/Liste.md", "écrite dans Obsidian");
        var result = Pass();
        Assert.Equal(1, result.Count(NoteVaultChange.Created));
        var note = Assert.Single(store.Notes);
        Assert.Equal("Liste", note.Title);
        Assert.Contains($"pley-id: {note.Id}", File.ReadAllText(Path.Combine(vault.Root, "PleyCompanion", "Notes", "Liste.md")));
        Assert.Empty(Pass().Planned);
    }

    [Fact]
    public void AFileCopiedInObsidianBecomesANewNote()
    {
        var note = store.Create("Projet", "texte");
        Pass();
        File.Copy(FilePath(note), Path.Combine(vault.Root, "PleyCompanion", "Notes", "Projet copie.md"));
        Pass();
        Assert.Equal(2, store.Notes.Count);
        Assert.Equal(2, store.Notes.Select(candidate => candidate.Id).Distinct().Count());
        Assert.Empty(Pass().Planned);
    }

    [Fact]
    public void AFileDeletedInObsidianSendsItsNoteToTheBin()
    {
        var keep = Enumerable.Range(0, 5).Select(index => store.Create($"Note {index}", "texte")).ToList();
        Pass();
        File.Delete(FilePath(keep[0]));
        Pass();
        Assert.True(store.Find(keep[0].Id)!.IsDeleted);
        Assert.Equal(4, store.Notes.Count);
    }

    [Fact]
    public void ManyNotesVanishingAtOnceAreHeld()
    {
        var notes = Enumerable.Range(0, 4).Select(index => store.Create($"Note {index}", "texte")).ToList();
        Pass();
        foreach (var note in notes.Take(3)) File.Delete(FilePath(note));
        var held = Pass(new NoteVaultPassOptions());
        Assert.Equal(NoteVaultState.Holding, held.Status.State);
        Assert.Equal(3, held.Status.HeldRemovals);
        Assert.Equal(4, store.Notes.Count);
        Pass(new NoteVaultPassOptions { ConfirmRemovals = true });
        Assert.Single(store.Notes);
    }

    [Fact]
    public void AChangedNoteWhoseFileVanishedIsWrittenAgain()
    {
        var note = store.Create("Projet", "v1");
        Pass();
        File.Delete(FilePath(note));
        store.Edit(note.Id, "Projet", "v2");
        Pass();
        Assert.False(store.Find(note.Id)!.IsDeleted);
        Assert.EndsWith("v2", File.ReadAllText(FilePath(note)));
    }

    [Fact]
    public void ANoteInTheBinSendsItsFileToTheVaultBinAndComesBackWithIt()
    {
        var note = store.Create("Projet", "texte");
        Pass();
        var file = FilePath(note);
        store.MoveToBin(note.Id);
        Pass();
        Assert.False(File.Exists(file));
        var trashed = Path.Combine(vault.Root, ".trash", "Projet.md");
        Assert.True(File.Exists(trashed));
        Assert.Null(store.Find(note.Id)!.Vault);

        File.Move(trashed, file);
        var result = Pass();
        Assert.Equal(1, result.Count(NoteVaultChange.Created));
        Assert.False(store.Find(note.Id)!.IsDeleted);
        Assert.Single(store.Notes);
    }

    [Fact]
    public void AVaultOutOfReachChangesNothing()
    {
        var note = store.Create("Projet", "texte");
        Pass();
        var result = NoteVaultReconciler.Run(All, Path.Combine(vault.Root, "absent"), Folder);
        Assert.Equal(NoteVaultState.VaultMissing, result.Status.State);
        Assert.Empty(result.Actions);

        Directory.Move(Path.Combine(vault.Root, "PleyCompanion"), Path.Combine(vault.Root, "Ailleurs"));
        var missing = NoteVaultReconciler.Run(All, vault.Root, Folder);
        Assert.Equal(NoteVaultState.FolderMissing, missing.Status.State);
        Assert.Empty(missing.Actions);
        Assert.False(Directory.Exists(Path.Combine(vault.Root, "PleyCompanion", "Notes")));
        Assert.False(store.Find(note.Id)!.IsDeleted);
    }

    [Fact]
    public void AnImportWaitsWhenTheNoteChangedMeanwhile()
    {
        var note = store.Create("Projet", "v1");
        Pass();
        var path = FilePath(note);
        File.WriteAllText(path, File.ReadAllText(path).Replace("v1", "Obsidian"));
        var result = NoteVaultReconciler.Run(All, vault.Root, Folder);
        store.Edit(note.Id, "Projet", "tapé entre-temps");
        var applied = NoteVaultApply.To(store, result.Actions);
        Assert.Equal(1, applied.Postponed);
        Assert.Equal("tapé entre-temps", store.Find(note.Id)!.Content);
        // The next pass sees both changes and keeps both.
        Assert.Equal(1, Pass().Count(NoteVaultChange.Conflict));
    }

    [Fact]
    public void NotesInTheVaultAreLeftToTheVaultsOwnSynchronisation()
    {
        var category = new NotesDataCategory(store, StoreThreads.Inline);
        Assert.True(category.CanSync);
        Assert.Null(category.SyncedElsewhere);
        store.VaultIsSource = true;
        Assert.False(category.CanSync);
        Assert.Contains("coffre", category.SyncedElsewhere);
    }

    [Fact]
    public void BackupCopiesNotesJsonAndLeaveUnlinksEverything()
    {
        var note = store.Create("Projet", "texte");
        store.SaveNow();
        var copy = NoteVaultMigration.Backup(store.FilePath, DateTimeOffset.Now);
        Assert.NotNull(copy);
        Assert.Contains("Projet", File.ReadAllText(copy!));
        Pass();
        var preferences = Preferences.InMemory();
        NoteVaultMigration.Activate(preferences, Folder, DateTimeOffset.Now);
        Assert.True(NoteVaultSettings.Load(preferences).Enabled);
        NoteVaultMigration.Leave(preferences, store);
        Assert.False(NoteVaultSettings.Load(preferences).Enabled);
        Assert.Null(store.Find(note.Id)!.Vault);
        Assert.True(File.Exists(Path.Combine(vault.Root, "PleyCompanion", "Notes", "Projet.md")));
    }

    [Fact]
    public void FormatRoundTripsAndNamesFilesSafely()
    {
        var note = new PleyNote { Id = "abc", Title = "Plan : été/hiver #1?", Content = "ligne\r\nsuite", IsFavorite = true, Origin = NoteOrigin.Assistant, CreatedAt = DateTimeOffset.Now };
        Assert.Equal("Plan été hiver 1", NoteVaultFormat.StemFor(note));
        var text = NoteVaultFormat.Render(note, null);
        var parsed = NoteVaultFormat.Parse("PleyCompanion/Notes/Plan été hiver 1.md", text);
        Assert.Equal("abc", parsed.Id);
        Assert.True(parsed.Favorite);
        Assert.Equal(NoteOrigin.Assistant, parsed.Origin);
        Assert.Equal("ligne\nsuite", parsed.Content);
        Assert.Equal("CON (note)", NoteVaultFormat.FileStem("CON"));
        Assert.Equal(PleyNote.EmptyTitle, NoteVaultFormat.FileStem("  ..  "));
        Assert.Null(NoteVaultFormat.Parse("a.md", "---\npley-id: ../../x\n---\ntexte").Id);
    }
}
