using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Tests.Notes;

/// <summary>Favourites, labels, search, export and arranging open notes (night mission of 1 December 2026).</summary>
public sealed class NotesOrganisationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"pley-notes-organisation-{Guid.NewGuid():N}");

    private string JsonPath => Path.Combine(directory, "Notes", "notes.json");

    private PleyNotesStore Open() => new(JsonPath, null, TimeSpan.FromMilliseconds(20));

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static PleyNote Note(string title, string content, bool favorite = false) =>
        new() { Id = Guid.NewGuid().ToString("N"), Title = title, Content = content, IsFavorite = favorite ? true : null };

    [Fact]
    public void LabelsAreHashWordsButNotHeadingsColoursNumbersOrCode()
    {
        var text = "# Titre\n## Sous-titre\nAcheter du pain #Courses #maison, (#Été) #1 #FFD966 #cafe\n`#pas-ici` mot#non\n```\n#code\n```\n- [ ] #urgent/demain";
        Assert.Equal(["courses", "maison", "ete", "cafe", "urgent/demain"], NoteTags.Of(text));
        var all = NoteTags.All([Note("a", "#courses"), Note("b", "#courses #maison")]);
        Assert.Equal(("courses", 2), all[0]);
    }

    [Fact]
    public void SearchFindsEveryWordInAnyOrderLabelsAndFavouritesFirst()
    {
        var courses = Note("Courses", "pain\nlait\ncrème #maison");
        var other = Note("Réunion lundi", "parler du pain avec Julie");
        var favourite = Note("Pain maison", "recette", favorite: true);
        Assert.True(NoteSearch.Score(courses, "lait pain") >= 50);
        Assert.Equal(0, NoteSearch.Score(courses, "lait julie"));
        Assert.True(NoteSearch.Score(courses, "#maison") >= 90);
        Assert.True(NoteSearch.Score(courses, "#mai") >= 70);
        Assert.Equal(0, NoteSearch.Score(other, "#maison"));
        Assert.True(NoteSearch.Score(courses, "#maison creme") > 0);
        Assert.Equal(0, NoteSearch.Score(courses, "#maison julie"));
        Assert.True(NoteSearch.Score(courses, "maison") > 0); // a label without its #
        var hits = NoteSearch.Find([other, courses, favourite], "pain");
        Assert.Equal(favourite.Id, hits[0].Note.Id);
        Assert.Equal(100, Math.Max(100, hits[0].Score));
    }

    [Fact]
    public void TheMatchedLineShowsWhyANoteWasFound()
    {
        var note = Note("Courses", "pain\nlait demi-écrémé bio\ncrème");
        Assert.Equal("lait demi-écrémé bio", NoteSearch.MatchedLine(note, "ecreme"));
        Assert.Null(NoteSearch.MatchedLine(note, "cour"));
        var long_ = Note("Long", new string('a', 200) + " cible " + new string('b', 200));
        var line = NoteSearch.MatchedLine(long_, "cible")!;
        Assert.Contains("cible", line);
        Assert.StartsWith("…", line);
        Assert.EndsWith("…", line);
    }

    [Fact]
    public void FavouritesAreSavedOnlyWhenSet()
    {
        var store = Open();
        var note = store.Create("Idées", "texte");
        var updated = store.Find(note.Id)!.UpdatedAt;
        store.SaveNow();
        Assert.DoesNotContain("isFavorite", File.ReadAllText(JsonPath));
        Assert.True(store.SetFavorite(note.Id, true));
        Assert.Equal(updated, store.Find(note.Id)!.UpdatedAt);
        store.SaveNow();
        Assert.True(Open().Find(note.Id)!.Favorite);
        store.SetFavorite(note.Id, false);
        store.SaveNow();
        Assert.DoesNotContain("isFavorite", File.ReadAllText(JsonPath));
        Assert.False(store.SetFavorite("absente", true));
    }

    [Fact]
    public void TheLookForNewNotesCarriesTheMarkdownChoiceButAnswersStayRendered()
    {
        var store = Open();
        store.SetNewNoteLook(NoteLook.Default with { RenderMarkdown = true });
        var service = new PleyNotesService(store);
        Assert.True(service.Create("perso", open: false).Window.RenderMarkdown);
        var answer = service.ShowAnswer("Question", "## Réponse\n- un\n- deux");
        Assert.Null(answer.Window.RenderMarkdown);
        Assert.Equal(NoteFonts.AnswerDefaultId, answer.Window.Font);
        store.SetNewNoteLook(NoteLook.Default with { RenderMarkdown = false });
        Assert.Null(service.Keep("Gardée", "texte", open: false).Window.RenderMarkdown);
        store.SaveNow();
        Assert.False(Open().NewNoteLook.RenderMarkdown);
    }

    [Fact]
    public void ExportWritesTheTitleOnceAndPlainTextWithoutSigns()
    {
        var note = Note("Courses", "- [ ] **pain**\n- [x] lait");
        Assert.Equal("# Courses\n\n- [ ] **pain**\n- [x] lait\n", NoteExport.Content(note, NoteExportFormat.Markdown));
        Assert.Equal("Courses\n\n☐ pain\n☑ lait\n", NoteExport.Content(note, NoteExportFormat.Text));
        var titled = Note("Réunion", "## Réunion\nordre du jour");
        Assert.StartsWith("## Réunion", NoteExport.Content(titled, NoteExportFormat.Markdown));
        Assert.Equal("Courses.md", NoteExport.FileName(note, NoteExportFormat.Markdown));
        Assert.Equal("a b c.txt", NoteExport.FileName(Note("a/b:c?", ""), NoteExportFormat.Text));
        Assert.Equal("Note.txt", NoteExport.FileName(Note("CON", ""), NoteExportFormat.Text));
    }

    [Fact]
    public void OpenNotesAreArrangedInColumnsFromTheRight()
    {
        var area = new NoteArea(0, 0, 1920, 1040);
        var placed = NoteArrangement.Arrange([("a", 380, 320), ("b", 380, 320), ("c", 380, 320), ("d", 300, 200)], area);
        Assert.Equal(("a", 1920 - 16 - 380.0, 16.0), placed[0]);
        Assert.Equal(16 + 320 + 12, placed[1].Top);
        Assert.Equal(16 + 2 * (320 + 12), placed[2].Top);
        // The fourth does not fit under the third: a new column to the left.
        Assert.Equal(16, placed[3].Top);
        Assert.Equal(1920 - 16 - 380 - 12 - 300.0, placed[3].Left);
        // Too many for the width: they cascade but stay on the screen.
        var many = NoteArrangement.Arrange(Enumerable.Range(0, 40).Select(i => ($"n{i}", 380.0, 500.0)).ToList(), area);
        Assert.All(many, spot => Assert.InRange(spot.Left, 0, 1920 - 380));
    }
}
