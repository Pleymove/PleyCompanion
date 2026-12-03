using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Tests.Notes;

public sealed class PleyNotesStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"pley-notes-tests-{Guid.NewGuid():N}");
    private DateTimeOffset now = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));

    private string JsonPath => Path.Combine(directory, "Notes", "notes.json");
    private string LegacyPath => Path.Combine(directory, "Notes", "notes.txt");

    private PleyNotesStore Open() => new(JsonPath, LegacyPath, TimeSpan.FromMilliseconds(20), clock: () => now);

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void WriteLegacy(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LegacyPath)!);
        File.WriteAllText(LegacyPath, text);
    }

    [Fact]
    public void TheIslandNotepadIsImportedOnceAndItsFileIsLeftUntouched()
    {
        WriteLegacy("lait, œufs\npain");
        var store = Open();
        var scratchpad = Assert.Single(store.Notes);
        Assert.Equal(PleyNotesStore.ScratchpadId, scratchpad.Id);
        Assert.Equal("Bloc-notes", scratchpad.Title);
        Assert.Equal("lait, œufs\npain", scratchpad.Content);
        Assert.Equal(NoteOrigin.Personal, scratchpad.Origin);
        Assert.True(File.Exists(JsonPath));
        Assert.Equal("lait, œufs\npain", File.ReadAllText(LegacyPath));

        // Typed later on the island: the note changes, notes.txt still does not, and no second import happens.
        store.UpdateScratchpad("lait, œufs\npain\nbeurre");
        store.SaveNow();
        WriteLegacy("lait, œufs\npain");
        var reopened = Open();
        Assert.Equal("lait, œufs\npain\nbeurre", Assert.Single(reopened.Notes).Content);
        Assert.Equal("lait, œufs\npain", File.ReadAllText(LegacyPath));
    }

    [Fact]
    public void NothingIsWrittenWithoutNotes()
    {
        WriteLegacy("   \n");
        var store = Open();
        Assert.Empty(store.Notes);
        Assert.False(File.Exists(JsonPath));
    }

    [Fact]
    public async Task NotesAreSavedAfterAPauseAndReadBackWithTheirWindows()
    {
        var store = Open();
        var note = store.Create("Courses", "pain", window: new NoteWindowState { IsOpen = true, Left = 100, Top = 80, IsPinned = true, Background = NoteBackground.Translucent, Font = "code", FontSize = 18 });
        store.Edit(note.Id, "Courses", "pain\nbeurre");
        Assert.True(store.HasPendingSave);
        for (var attempt = 0; attempt < 100 && store.HasPendingSave; attempt++) await Task.Delay(20);
        Assert.False(store.HasPendingSave);

        var reopened = Open();
        var read = Assert.Single(reopened.Notes);
        Assert.Equal("pain\nbeurre", read.Content);
        Assert.True(read.Window.IsOpen);
        Assert.True(read.Window.IsPinned);
        Assert.Equal(NoteBackground.Translucent, read.Window.Background);
        Assert.Equal("code", read.Window.Font);
        Assert.Equal(18, read.Window.FontSize);
        Assert.Equal(100, read.Window.Left);
        Assert.Contains("\"translucent\"", File.ReadAllText(JsonPath), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WindowSizesAndFontsAreKeptWithinLimits()
    {
        var store = Open();
        var note = store.Create("", "x", window: new NoteWindowState { Width = 10, Height = double.NaN, FontSize = 300, Font = "inconnue" });
        Assert.Equal(NoteWindowState.MinimumWidth, note.Window.Width);
        Assert.Equal(NoteWindowState.DefaultHeight, note.Window.Height);
        Assert.Equal(NoteWindowState.MaximumFontSize, note.Window.FontSize);
        Assert.Equal(NoteFonts.DefaultId, note.Window.Font);
    }

    [Fact]
    public void TheAssistantCompletesAPersonalNoteButNeverReplacesIt()
    {
        var store = Open();
        var personal = store.Create("Réunion", "Ordre du jour");
        Assert.Equal(NoteWriteResult.Refused, store.ReplaceContent(personal.Id, "remplacé", NoteOrigin.Assistant));
        Assert.Equal("Ordre du jour", store.Find(personal.Id)!.Content);
        Assert.Equal(NoteWriteResult.Done, store.Append(personal.Id, "  Budget 2027  "));
        Assert.Equal("Ordre du jour\n\nBudget 2027", store.Find(personal.Id)!.Content);
        Assert.Equal(NoteWriteResult.Done, store.ReplaceContent(personal.Id, "réécrit par moi", NoteOrigin.Personal));

        var answer = store.Create("Réponse", "texte", NoteOrigin.Assistant, isKept: false);
        Assert.Equal(NoteWriteResult.Done, store.ReplaceContent(answer.Id, "nouvelle réponse", NoteOrigin.Assistant));
        Assert.Equal(NoteWriteResult.NotFound, store.Append("absente", "x"));
    }

    [Fact]
    public void DeletingMovesToTheBinForThirtyDays()
    {
        var store = Open();
        var note = store.Create("Idées", "une idée", window: new NoteWindowState { IsOpen = true });
        Assert.True(store.MoveToBin(note.Id));
        Assert.Empty(store.Notes);
        var binned = Assert.Single(store.Bin);
        Assert.False(binned.Window.IsOpen);
        store.SaveNow();

        now = now.AddDays(29);
        var store29 = Open();
        Assert.Single(store29.Bin);
        Assert.True(store29.Restore(note.Id));
        Assert.Equal("une idée", Assert.Single(store29.Notes).Content);
        store29.MoveToBin(note.Id);
        store29.SaveNow();

        now = now.AddDays(31);
        Assert.Empty(Open().Bin);
    }

    [Fact]
    public void AnUnreadableFileIsCopiedAsideBeforeAnythingIsWritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(JsonPath)!);
        File.WriteAllText(JsonPath, "{ ceci n'est pas du JSON");
        var store = Open();
        Assert.Empty(store.Notes);
        Assert.NotNull(store.LoadWarning);
        var copy = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(JsonPath)!, "notes.json.illisible-*"));
        Assert.Equal("{ ceci n'est pas du JSON", File.ReadAllText(copy));
    }

    [Fact]
    public void AFileFromANewerVersionIsReadButNeverOverwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(JsonPath)!);
        var future = """{ "version": 99, "notes": [ { "id": "a1", "title": "Futur", "content": "gardé", "unknownField": 3 } ] }""";
        File.WriteAllText(JsonPath, future);
        var store = Open();
        Assert.True(store.IsReadOnly);
        Assert.Equal("gardé", Assert.Single(store.Notes).Content);
        store.Edit("a1", "Futur", "modifié");
        store.SaveNow();
        Assert.Equal(future, File.ReadAllText(JsonPath));
    }

    [Fact]
    public void TheIslandNotepadStartsAgainWhenBloc_notesIsInTheBin()
    {
        WriteLegacy("ancien");
        var store = Open();
        store.MoveToBin(PleyNotesStore.ScratchpadId);
        Assert.Equal("", store.ScratchpadText);
        store.UpdateScratchpad("nouveau");
        Assert.Equal("nouveau", store.ScratchpadText);
        Assert.Equal("ancien", Assert.Single(store.Bin).Content);
    }

    [Fact]
    public void EditingAnAnswerNoteOrPinningItKeepsIt()
    {
        var store = Open();
        var edited = store.Create("Q", "R", NoteOrigin.Assistant, isKept: false);
        store.Edit(edited.Id, "Q", "R modifiée");
        Assert.True(store.Find(edited.Id)!.IsKept);

        var pinned = store.Create("Q", "R", NoteOrigin.Assistant, isKept: false);
        store.SetWindow(pinned.Id, pinned.Window with { Left = 4 });
        Assert.False(store.Find(pinned.Id)!.IsKept);
        store.SetWindow(pinned.Id, pinned.Window with { IsPinned = true });
        Assert.True(store.Find(pinned.Id)!.IsKept);
    }

    [Fact]
    public void TitlesFallBackToTheFirstLine()
    {
        Assert.Equal("Courses", PleyNote.TitleFor("  Courses ", "x"));
        Assert.Equal("acheter du pain", PleyNote.TitleFor("", "acheter du pain\nbeurre"));
        Assert.Equal(PleyNote.EmptyTitle, PleyNote.TitleFor("", "  \n"));
        Assert.EndsWith("…", PleyNote.TitleFor("", new string('a', 80)));
    }
}
