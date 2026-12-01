using OpenClicky.Core.Launcher;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.Tests.Notes;

public sealed class NotesLauncherTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"pley-notes-launcher-{Guid.NewGuid():N}");
    private readonly PleyNotesStore store;
    private readonly PleyNotesService service;
    private readonly FakeWindows windows = new();
    private readonly List<string> copied = [];
    private readonly NotesLauncherProvider provider;

    public NotesLauncherTests()
    {
        store = new PleyNotesStore(Path.Combine(directory, "notes.json"), saveDelay: TimeSpan.FromHours(1));
        service = new PleyNotesService(store, windows);
        provider = new NotesLauncherProvider(service, copied.Add);
    }

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
    }

    private sealed class FakeWindows : INoteWindows
    {
        public List<(string Id, bool Activate)> Opened { get; } = [];
        public void Open(string noteId, bool activate) => Opened.Add((noteId, activate));
        public void Close(string noteId) { }
    }

    private static readonly LauncherInvocation Invocation = new(0, new LauncherQuery(""));

    [Fact]
    public void QuickCaptureCreatesAndOpensTheNote()
    {
        var first = provider.Search(new LauncherQuery("note acheter du pain")).First();
        Assert.Equal("Nouvelle note : acheter du pain", first.Title);
        Assert.Equal(100, first.Score);
        first.Primary.Run(Invocation);
        var note = Assert.Single(store.Notes);
        Assert.Equal("acheter du pain", note.Content);
        Assert.Equal("acheter du pain", note.DisplayTitle);
        Assert.Equal((note.Id, true), Assert.Single(windows.Opened));

        // Ctrl + Entrée: created without opening.
        provider.Search(new LauncherQuery("n rappeler Julie")).First().Secondary!.Run(Invocation);
        Assert.Equal(2, store.Notes.Count);
        Assert.Single(windows.Opened);
    }

    [Fact]
    public void FindsNotesByTitleAndTextIgnoringAccents()
    {
        var courses = store.Create("Courses", "pain, œufs, crème fraîche");
        store.Create("Réunion", "budget");
        var byTitle = provider.Search(new LauncherQuery("cour")).First(item => item.Id == $"notes:{courses.Id}");
        Assert.True(byTitle.Score >= 85);
        Assert.Contains(provider.Search(new LauncherQuery("creme")), item => item.Id == $"notes:{courses.Id}");
        Assert.Contains(provider.Search(new LauncherQuery("reunion")), item => item.Title == "Réunion");

        byTitle.Secondary!.Run(Invocation);
        Assert.Equal("pain, œufs, crème fraîche", Assert.Single(copied));
        byTitle.Primary.Run(Invocation);
        Assert.Equal(courses.Id, Assert.Single(windows.Opened).Id);
    }

    [Fact]
    public void AnythingTypedCanBecomeANoteBelowRealMatches()
    {
        var items = provider.Search(new LauncherQuery("zzz introuvable")).ToList();
        var capture = Assert.Single(items);
        Assert.Equal("Nouvelle note : zzz introuvable", capture.Title);
        Assert.True(capture.Score < 60);
    }

    [Fact]
    public void TheBinListsDeletedNotesToRestore()
    {
        var note = store.Create("Vieille idée", "x");
        store.MoveToBin(note.Id);
        Assert.DoesNotContain(provider.Search(new LauncherQuery("vieille")), item => item.Id == $"notes:{note.Id}");
        var restore = Assert.Single(provider.Search(new LauncherQuery("corbeille")), item => item.Id == $"notes:bin:{note.Id}");
        restore.Primary.Run(Invocation);
        Assert.Single(store.Notes);
    }

    [Fact]
    public void TheEmptyQueryOffersANewNoteAndRecentNotes()
    {
        store.Create("A", "");
        var items = provider.Search(new LauncherQuery("")).ToList();
        Assert.Equal("Nouvelle note", items[0].Title);
        Assert.Contains(items, item => item.Title == "A");
    }

    [Fact]
    public void LongAnswersReplaceTheTemporaryNoteUntilKept()
    {
        var first = service.ShowAnswer("Comment marche Velopack ?", "Une longue réponse");
        Assert.False(first.IsKept);
        Assert.Equal(NoteOrigin.Assistant, first.Origin);
        Assert.Equal((first.Id, false), Assert.Single(windows.Opened));

        var second = service.ShowAnswer("Et les deltas ?", "Une autre réponse");
        Assert.Equal(first.Id, second.Id);
        Assert.Equal("Une autre réponse", store.Find(first.Id)!.Content);
        Assert.Single(store.Notes);

        store.Keep(first.Id);
        var third = service.ShowAnswer("Troisième ?", "Encore");
        Assert.NotEqual(first.Id, third.Id);
        Assert.Equal("Une autre réponse", store.Find(first.Id)!.Content);

        // Closing a temporary answer sends it to the bin; a kept one stays.
        service.WindowClosed(third.Id);
        service.WindowClosed(first.Id);
        Assert.Equal(first.Id, Assert.Single(store.Notes).Id);
    }

    [Fact]
    public void SpokenCommandsCompleteNotesWithoutReplacingThem()
    {
        var courses = store.Create("Courses", "pain");
        var outcome = service.Execute(new NoteVoiceCommand.Append("courses", "Des œufs"), null);
        Assert.True(outcome.Succeeded);
        Assert.Equal("pain\n\nDes œufs", store.Find(courses.Id)!.Content);

        var missing = service.Execute(new NoteVoiceCommand.Append("vacances", "x"), null);
        Assert.False(missing.Succeeded);
        Assert.Contains("Rien n’a été modifié", missing.Sentence);

        Assert.False(service.Execute(new NoteVoiceCommand.KeepLastAnswer(), null).Succeeded);
        Assert.True(service.Execute(new NoteVoiceCommand.KeepLastAnswer(), ("Q ?", "La réponse")).Succeeded);
        Assert.Contains(store.Notes, note => note.Content == "La réponse" && note.IsKept);
    }

    [Fact]
    public void LongAnswersAreRecognised()
    {
        Assert.False(AnswerDisplayPolicy.IsLong("Oui, c’est en haut à droite."));
        Assert.True(AnswerDisplayPolicy.IsLong(new string('a', AnswerDisplayPolicy.LongAnswerCharacters)));
        Assert.True(AnswerDisplayPolicy.IsLong("1. un\n2. deux\n3. trois\n4. quatre"));
    }
}
