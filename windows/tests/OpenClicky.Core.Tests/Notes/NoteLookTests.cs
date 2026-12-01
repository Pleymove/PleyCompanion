using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Tests.Notes;

/// <summary>0.13.0-beta.4: new notes above other applications, the outline, the text colour and the look saved for new notes.</summary>
public sealed class NoteLookTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"pley-note-look-tests-{Guid.NewGuid():N}");

    private string JsonPath => Path.Combine(directory, "Notes", "notes.json");

    private PleyNotesStore Open() => new(JsonPath, null, TimeSpan.FromMilliseconds(20));

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void NewNotesStayAboveOtherApplicationsByDefault()
    {
        var service = new PleyNotesService(Open());
        var note = service.Create("acheter du pain", open: false);
        Assert.True(note.Window.IsPinned);
        Assert.True(note.Window.ShowBorder);
        Assert.Equal(NoteColors.DefaultId, note.Window.TextColor);
        var answer = service.ShowAnswer("Pourquoi ?", new string('x', 400));
        Assert.True(answer.Window.IsPinned);
        Assert.False(answer.IsKept);
    }

    [Fact]
    public void UnpinningOneNoteIsKeptForThatNoteOnly()
    {
        var store = Open();
        var service = new PleyNotesService(store);
        var first = service.Create("un", open: false);
        var second = service.Create("deux", open: false);
        store.SetWindow(first.Id, first.Window with { IsPinned = false });
        store.SaveNow();
        var reopened = Open();
        Assert.False(reopened.Find(first.Id)!.Window.IsPinned);
        Assert.True(reopened.Find(second.Id)!.Window.IsPinned);
    }

    [Fact]
    public void TheSavedLookIsUsedForNewNotesAndSurvivesARestart()
    {
        var store = Open();
        var look = new NoteLook(IsPinned: false, Background: NoteBackground.Transparent, ShowBorder: false, Font: "code", FontSize: 20, TextColor: "jaune");
        store.SetNewNoteLook(look);
        store.SaveNow();
        var reopened = Open();
        Assert.Equal(look, reopened.NewNoteLook);
        var note = new PleyNotesService(reopened).Create("texte", open: false);
        Assert.Equal(look, note.Window.Look);
    }

    [Fact]
    public void ALookWithUnknownValuesIsSanitized()
    {
        var store = Open();
        store.SetNewNoteLook(new NoteLook(Font: "inconnue", FontSize: 300, TextColor: "turquoise"));
        Assert.Equal(NoteFonts.DefaultId, store.NewNoteLook.Font);
        Assert.Equal(NoteWindowState.MaximumFontSize, store.NewNoteLook.FontSize);
        Assert.Equal(NoteColors.DefaultId, store.NewNoteLook.TextColor);
    }

    [Fact]
    public void NotesFromBeta3KeepTheirLookAndGetAnOutlineAndTheThemeColour()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(JsonPath)!);
        File.WriteAllText(JsonPath, """
            {"version":1,"notes":[{"id":"a","title":"Ancienne","content":"texte","origin":"Personal","isKept":true,
            "window":{"width":380,"height":320,"isOpen":true,"isPinned":false,"background":"Translucent","font":"classique","fontSize":16}}]}
            """);
        var note = Open().Find("a")!;
        Assert.False(note.Window.IsPinned);
        Assert.Equal(NoteBackground.Translucent, note.Window.Background);
        Assert.True(note.Window.ShowBorder);
        Assert.Equal(NoteColors.DefaultId, note.Window.TextColor);
        Assert.Equal(NoteLook.Default, Open().NewNoteLook);
    }

    [Fact]
    public void TheDefaultLookIsNotWrittenSoOlderBetasReadTheFileAsBefore()
    {
        var store = Open();
        new PleyNotesService(store).Create("texte", open: false);
        store.SaveNow();
        Assert.DoesNotContain("newNoteLook", File.ReadAllText(JsonPath));
    }

    [Theory]
    [InlineData("#FFFFFF", 1.0)]
    [InlineData("#000000", 0.0)]
    public void LuminanceSpansZeroToOne(string hex, double expected) => Assert.Equal(expected, NoteColors.Luminance(hex), 3);

    [Fact]
    public void EveryColourHasAHexExceptAutomatic()
    {
        Assert.Null(NoteColors.Find(NoteColors.DefaultId).Hex);
        Assert.All(NoteColors.Choices.Skip(1), choice => Assert.Matches("^#[0-9A-F]{6}$", choice.Hex!));
        Assert.Equal(NoteColors.DefaultId, NoteColors.Find("inconnue").Id);
    }
}

/// <summary>Codex review of PR #21: « garde ta réponse » keeps the last answer, not an older one still on screen.</summary>
public sealed class KeepLastAnswerTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"pley-keep-answer-tests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void AShortAnswerAfterALongOneIsTheOneKept()
    {
        var service = new PleyNotesService(new PleyNotesStore(Path.Combine(directory, "notes.json"), null, TimeSpan.FromMilliseconds(20)));
        var longAnswer = new string('a', 400);
        var shown = service.ShowAnswer("Longue question", longAnswer);
        var outcome = service.Execute(new NoteVoiceCommand.KeepLastAnswer(), ("Courte question", "Réponse courte."));
        Assert.True(outcome.Succeeded);
        Assert.False(service.Store.Find(shown.Id)!.IsKept);
        Assert.Contains(service.Store.Notes, note => note.Content == "Réponse courte." && note.IsKept);
    }

    [Fact]
    public void TheLongAnswerOnScreenIsKeptInPlaceWhenItIsTheLastOne()
    {
        var service = new PleyNotesService(new PleyNotesStore(Path.Combine(directory, "notes.json"), null, TimeSpan.FromMilliseconds(20)));
        var longAnswer = new string('b', 400);
        var shown = service.ShowAnswer("Longue question", longAnswer);
        service.Execute(new NoteVoiceCommand.KeepLastAnswer(), ("Longue question", longAnswer));
        Assert.True(service.Store.Find(shown.Id)!.IsKept);
        Assert.Single(service.Store.Notes);
    }
}
