using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Tests.Notes;

/// <summary>Written answers in notes (Mission 1 of 1 December 2026): Inter by default, Markdown rendering per note.</summary>
public sealed class AnswerNoteTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"pley-answer-note-tests-{Guid.NewGuid():N}");

    private string JsonPath => Path.Combine(directory, "Notes", "notes.json");

    private PleyNotesStore Open() => new(JsonPath, null, TimeSpan.FromMilliseconds(20));

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void AnswersUseInterWhileNoLookWasSavedAndPersonalNotesKeepTheDefault()
    {
        var service = new PleyNotesService(Open());
        Assert.Equal(NoteFonts.AnswerDefaultId, service.ShowAnswer("Question", "## Réponse\n- un\n- deux").Window.Font);
        Assert.Equal(NoteFonts.AnswerDefaultId, service.Keep("Gardée", "texte", open: false).Window.Font);
        Assert.Equal(NoteFonts.DefaultId, service.Create("perso", open: false).Window.Font);
    }

    [Fact]
    public void ASavedLookForNewNotesIsFollowedByAnswers()
    {
        var store = Open();
        store.SetNewNoteLook(NoteLook.Default with { Font = "classique", FontSize = 16 });
        var service = new PleyNotesService(store);
        var answer = service.ShowAnswer("Question", new string('x', 400));
        Assert.Equal("classique", answer.Window.Font);
        Assert.Equal(16, answer.Window.FontSize);
    }

    [Fact]
    public void InterIsAChoiceAndAnUnknownFontStillFallsBack()
    {
        Assert.Contains(NoteFonts.Choices, choice => choice.Id == NoteFonts.AnswerDefaultId && choice.Families.StartsWith("Inter,", StringComparison.Ordinal));
        Assert.Equal(NoteFonts.DefaultId, NoteFonts.Find("inconnue").Id);
    }

    [Fact]
    public void RenderMarkdownIsAbsentByDefaultAndKeptWhenChosen()
    {
        var store = Open();
        var note = store.Create("", "# Titre", NoteOrigin.Personal);
        Assert.Null(note.Window.RenderMarkdown);
        store.SetWindow(note.Id, note.Window with { RenderMarkdown = true });
        store.SaveNow();
        Assert.DoesNotContain("renderMarkdown\": null", File.ReadAllText(JsonPath));
        var reopened = Open();
        Assert.True(reopened.Find(note.Id)!.Window.RenderMarkdown);
    }

    [Fact]
    public void AFileWithoutTheFieldReadsAsBefore()
    {
        var store = Open();
        var note = store.Create("Courses", "- [ ] pain", NoteOrigin.Personal);
        store.SaveNow();
        Assert.DoesNotContain("renderMarkdown", File.ReadAllText(JsonPath));
        Assert.Null(Open().Find(note.Id)!.Window.RenderMarkdown);
    }
}
