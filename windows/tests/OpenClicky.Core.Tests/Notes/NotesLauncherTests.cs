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

    [Fact]
    public void ALauncherFavouriteFindsTheNoteAgainAfterARename()
    {
        var note = store.Create("Courses", "pain #maison");
        var id = $"notes:{note.Id}";
        store.Edit(note.Id, "Courses du samedi", "pain #maison");
        var found = provider.Find(id);
        Assert.NotNull(found);
        Assert.Equal(id, found!.Id);
        Assert.Equal("Courses du samedi", found.Title);
        Assert.False(found.IsPrivate);
        Assert.Null(provider.Find("notes:new"));
        Assert.Null(provider.Find("notes:arrange"));
        Assert.Null(provider.Find($"notes:bin:{note.Id}"));
        Assert.Null(provider.Find($"snippets:{note.Id}"));
        store.MoveToBin(note.Id);
        Assert.Null(provider.Find(id));
    }

    [Fact]
    public void TheNewNoteRowWithTypedTextIsNeverRemembered()
    {
        var typed = provider.Search(new LauncherQuery("note acheter du pain")).First(item => item.Id == "notes:new");
        Assert.True(typed.IsPrivate);
        var empty = provider.Search(new LauncherQuery("")).First(item => item.Id == "notes:new");
        Assert.False(empty.IsPrivate);
    }

    [Fact]
    public async Task TheSelectedNoteShowsItsTextAndFactsInThePreview()
    {
        var note = store.Create("Courses", "- [ ] pain #maison #Été");
        store.SetFavorite(note.Id, true);
        var row = provider.Search(new LauncherQuery("courses")).First(item => item.Id == $"notes:{note.Id}");
        Assert.NotNull(row.LoadPreview);
        var preview = await row.LoadPreview!(CancellationToken.None);
        Assert.NotNull(preview);
        Assert.Equal("- [ ] pain #maison #Été", preview!.Text);
        Assert.Equal("Courses", preview.Title);
        Assert.Equal(["Modifiée", "Étiquettes", "Favori"], preview.Facts.Select(fact => fact.Label));
        Assert.Equal("#maison #ete", preview.Facts[1].Value);
    }

    private sealed class FakeWindows : INoteWindows
    {
        public List<(string Id, bool Activate)> Opened { get; } = [];
        public List<(string Id, NoteExportFormat Format)> Exported { get; } = [];
        public int Arranged { get; private set; }
        public int ClosedAll { get; private set; }
        public int Count { get; set; }
        public void Open(string noteId, bool activate) => Opened.Add((noteId, activate));
        public void Close(string noteId) { }
        public int OpenCount => Count;
        public void ArrangeOpen() => Arranged++;
        public void CloseAll() => ClosedAll++;
        public void Export(string noteId, NoteExportFormat format) => Exported.Add((noteId, format));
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
    public void TheActionMenuOpensPinsAndBinsTheNoteThenRestoresIt()
    {
        var courses = store.Create("Courses", "pain");
        LauncherItem Find() => provider.Search(new LauncherQuery("courses")).First(item => item.Id == $"notes:{courses.Id}");
        // The pin action reads the note's real state (new notes may start pinned).
        var startsPinned = store.Find(courses.Id)!.Window.IsPinned;
        string PinTitle(bool pinned) => pinned ? "Ne plus épingler" : "Épingler au premier plan";
        var menu = LauncherActions.Menu(Find());
        Assert.Equal(["Ouvrir", "Copier le texte", "Modifier", PinTitle(startsPinned), "Ajouter aux favoris",
            "Exporter en Markdown (.md)…", "Exporter en texte (.txt)…", "Mettre à la corbeille"], menu.Select(entry => entry.Title));

        LauncherActions.Find(menu, LauncherShortcut.Edit)!.Action.Run(Invocation);
        Assert.Equal((courses.Id, true), Assert.Single(windows.Opened));

        LauncherActions.Find(menu, LauncherShortcut.Pin)!.Action.Run(Invocation);
        Assert.Equal(!startsPinned, store.Find(courses.Id)!.Window.IsPinned);
        var back = LauncherActions.Find(LauncherActions.Menu(Find()), LauncherShortcut.Pin)!;
        Assert.Equal(PinTitle(!startsPinned), back.Title);
        back.Action.Run(Invocation);
        Assert.Equal(startsPinned, store.Find(courses.Id)!.Window.IsPinned);

        var bin = LauncherActions.Find(LauncherActions.Menu(Find()), LauncherShortcut.Delete)!;
        Assert.True(bin.IsDestructive);
        Assert.Equal("Mettre à la corbeille", bin.Confirm!.Accept);
        Assert.Contains("30 jours", bin.Confirm.Detail);
        bin.Action.Run(Invocation);
        Assert.True(store.Find(courses.Id)!.IsDeleted);

        var binned = Assert.Single(provider.Search(new LauncherQuery("corbeille")), item => item.Id == $"notes:bin:{courses.Id}");
        LauncherActions.Menu(binned).Single(entry => entry.Title == "Restaurer sans ouvrir").Action.Run(Invocation);
        Assert.False(store.Find(courses.Id)!.IsDeleted);
        Assert.Single(windows.Opened);
    }

    [Fact]
    public void LongAnswersAreRecognised()
    {
        Assert.False(AnswerDisplayPolicy.IsLong("Oui, c’est en haut à droite."));
        Assert.True(AnswerDisplayPolicy.IsLong(new string('a', AnswerDisplayPolicy.LongAnswerCharacters)));
        Assert.True(AnswerDisplayPolicy.IsLong("1. un\n2. deux\n3. trois\n4. quatre"));
    }

    [Fact]
    public void FavouritesComeFirstAndCtrlDTogglesThem()
    {
        var old = service.Create("Ancienne idée", open: false);
        service.Create("Récente", open: false);
        service.Create("Plus récente", open: false);
        service.Create("La plus récente", open: false);
        Assert.DoesNotContain(provider.Search(new LauncherQuery("")), item => item.Id == $"notes:{old.Id}");
        var row = provider.Search(new LauncherQuery("ancienne")).First(item => item.Id == $"notes:{old.Id}");
        var favourite = LauncherActions.Find(LauncherActions.Menu(row), LauncherShortcut.Favorite)!;
        Assert.Equal("Ajouter aux favoris", favourite.Title);
        favourite.Action.Run(Invocation);
        Assert.True(store.Find(old.Id)!.Favorite);
        var empty = provider.Search(new LauncherQuery("")).ToList();
        Assert.Equal($"notes:{old.Id}", empty[1].Id);
        Assert.StartsWith("★ ", empty[1].Subtitle);
        Assert.Equal($"notes:{old.Id}", Assert.Single(provider.Search(new LauncherQuery("favoris"))).Id);
    }

    [Fact]
    public void LabelsAndMatchedLinesFindNotes()
    {
        var courses = service.Create("Courses\npain\nlait demi-écrémé #maison", open: false);
        var row = Assert.Single(provider.Search(new LauncherQuery("#maison")), item => item.Id.StartsWith("notes:", StringComparison.Ordinal) && item.Id != "notes:new");
        Assert.Equal($"notes:{courses.Id}", row.Id);
        var byText = provider.Search(new LauncherQuery("ecreme")).First(item => item.Id == $"notes:{courses.Id}");
        Assert.Contains("lait demi-écrémé", byText.Subtitle);
    }

    [Fact]
    public void NotesExportAndOpenNotesCanBeArranged()
    {
        var note = service.Create("À exporter", open: false);
        var row = provider.Search(new LauncherQuery("exporter")).First(item => item.Id == $"notes:{note.Id}");
        LauncherActions.Menu(row).Single(entry => entry.Title == "Exporter en Markdown (.md)…").Action.Run(Invocation);
        LauncherActions.Menu(row).Single(entry => entry.Title == "Exporter en texte (.txt)…").Action.Run(Invocation);
        Assert.Equal([(note.Id, NoteExportFormat.Markdown), (note.Id, NoteExportFormat.Text)], windows.Exported);

        Assert.DoesNotContain(provider.Search(new LauncherQuery("ranger")), item => item.Id == "notes:arrange");
        windows.Count = 3;
        provider.Search(new LauncherQuery("ranger")).Single(item => item.Id == "notes:arrange").Primary.Run(Invocation);
        Assert.Equal(1, windows.Arranged);
        Assert.Contains(provider.Search(new LauncherQuery("notes")), item => item.Id == "notes:close-all");
        provider.Search(new LauncherQuery("fermer toutes")).Single(item => item.Id == "notes:close-all").Primary.Run(Invocation);
        Assert.Equal(1, windows.ClosedAll);
    }
}
