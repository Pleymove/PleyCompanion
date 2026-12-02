// The library of saved drawings: names and listing of Videos\PleyCompanion, the start of a project read without the rest
// (title, date, thumbnail), opening a project as untrusted data (its recording required), renaming every file of a drawing
// at once, the launcher's rows, the spoken request for the library and the video quality choices.

using System.Text;
using System.Text.Json.Nodes;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Plugins.DrawStage;

namespace OpenClicky.Core.Tests.Plugins;

public sealed class DrawingLibraryTests : IDisposable
{
    private const string Recording = """{"version":1,"w":1280,"h":720,"box":{"x":90,"y":30,"w":620,"h":520},"results":[{"marks":[{"do":"card","at":[100,40],"w":600,"h":500,"title":"Moteur"}],"says":[{"text":"Voici le moteur.","step":1,"at":0}]}]}""";
    private const string Thumbnail = "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQ==";
    private static readonly byte[] Wav = [.. "RIFF"u8.ToArray(), 36, 0, 0, 0, .. "WAVEfmt "u8.ToArray(), 16, 0, 0, 0];

    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-library-" + Guid.NewGuid().ToString("N"));

    public DrawingLibraryTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private static DrawnAnswer Drawing(string title = "Le moteur à réaction", byte[]? audio = null) => new(
        [title], $"step(1); say(\"Voici le moteur.\")\ncard(100, 40, 600, 500, {{title: '{title}'}})\n",
        new PixelRect(0, 0, 1920, 1080), 1, 1280, 720, [new DrawnLine("Voici le moteur.", 2, 0.5, audio ?? Wav)]);

    private string WriteProject(string name, DrawnAnswer? drawing = null, string? thumbnail = Thumbnail, string? recording = Recording)
    {
        var path = Path.Combine(folder, name + DrawingProject.Extension);
        var project = DrawingProject.Of(drawing ?? Drawing(), recording) with { Thumbnail = thumbnail };
        File.WriteAllText(path, project.ToJson("PleyCompanion 0.13.0", new DateTimeOffset(2026, 12, 1, 20, 30, 0, TimeSpan.Zero)));
        return path;
    }

    private string Touch(string file, string text = "x")
    {
        var path = Path.Combine(folder, file);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void FileNamesCarryTheTitleAndTime()
    {
        var name = DrawingLibrary.FileNameFor("Le moteur : <à réaction>?", new DateTime(2026, 12, 1, 21, 30, 5));
        Assert.Equal("Le moteur à réaction 2026-12-01 21.30.05", name);
        var (title, when) = DrawingLibrary.SplitName(name);
        Assert.Equal("Le moteur à réaction", title);
        Assert.Equal(new DateTime(2026, 12, 1, 21, 30, 5), when);
        Assert.Equal(("photo de vacances", (DateTime?)null), DrawingLibrary.SplitName("photo de vacances"));
        Assert.StartsWith("Dessin ", DrawingLibrary.FileNameFor(" ... ", DateTime.Now));
        Assert.True(DrawingLibrary.FileNameFor(new string('a', 200), DateTime.Now).Length <= 60 + 20);
    }

    [Fact]
    public void AProjectKeepsItsThumbnailAndDate()
    {
        var path = WriteProject("Moteur 2026-12-01 21.30.00");
        var project = DrawingProject.Read(File.ReadAllText(path), out var problem);
        Assert.Null(problem);
        Assert.Equal(Thumbnail, project!.Thumbnail);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 20, 30, 0, TimeSpan.Zero), project.Saved);

        var header = DrawingLibrary.ReadHeader(path);
        Assert.Equal("Le moteur à réaction", header!.Title);
        Assert.Equal(Thumbnail, header.Thumbnail);
        Assert.Null(DrawingLibrary.ReadHeader(path, thumbnail: false)!.Thumbnail);
    }

    [Fact]
    public void TheHeaderIsReadWithoutTheRestOfALargeProject()
    {
        // Several megabytes of voice after the header: only its first bytes are read.
        var audio = new byte[3 * 1024 * 1024];
        Wav.CopyTo(audio, 0);
        var path = WriteProject("Long 2026-12-01 21.30.00", Drawing(audio: audio));
        Assert.True(new FileInfo(path).Length > DrawingLibrary.HeaderBytes);
        var header = DrawingLibrary.ReadHeader(path);
        Assert.Equal("Le moteur à réaction", header!.Title);
        Assert.Equal(Thumbnail, header.Thumbnail);
    }

    [Theory]
    [InlineData("""{"format":"autre chose","title":"x"}""")]
    [InlineData("""[1,2,3]""")]
    [InlineData("""pas du json""")]
    [InlineData("")]
    public void SomethingElseHasNoHeader(string text)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        Assert.Null(DrawingLibrary.ReadHeader(stream));
    }

    [Fact]
    public void AHeaderNeverTakesAThumbnailThatIsntAPicture()
    {
        var json = """{"format":"pleycompanion.drawing","title":"A\u0001B","thumbnail":"data:image/svg+xml;base64,PHN2Zz4=","saved":"hier"}""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var header = DrawingLibrary.ReadHeader(stream)!;
        Assert.Equal("A B", header.Title);
        Assert.Null(header.Thumbnail);
        Assert.Null(header.Saved);
    }

    [Theory]
    [InlineData("data:image/png;base64,iVBORw0KGgo=", true)]
    [InlineData("data:image/jpeg;base64,/9j/4AAQ", true)]
    [InlineData("data:image/svg+xml;base64,PHN2Zz4=", false)]
    [InlineData("https://example.com/a.jpg", false)]
    [InlineData("data:image/png;base64,abc\"><script>", false)]
    [InlineData("", false)]
    public void OnlyAJpegOrPngDataUrlIsAThumbnail(string thumbnail, bool kept) =>
        Assert.Equal(kept ? thumbnail : null, DrawingProject.CleanThumbnail(thumbnail));

    [Fact]
    public void ATooLargeThumbnailIsDropped() =>
        Assert.Null(DrawingProject.CleanThumbnail("data:image/png;base64," + new string('A', DrawingProject.LargestThumbnail)));

    [Fact]
    public void TheLibraryListsEachDrawingOnceWithItsFiles()
    {
        WriteProject("Le moteur à réaction 2026-12-01 21.30.00");
        Touch("Le moteur à réaction 2026-12-01 21.30.00.html");
        Touch("Le moteur à réaction 2026-12-01 21.30.00.mp4");
        Touch("Une fusée 2026-11-30 10.00.00.png");
        Touch("Une fusée 2026-11-30 10.00.00.mp4");
        // Not saved by PleyCompanion: no project and not named as it names files.
        Touch("vacances.png");
        Touch("notes.txt");
        Touch("Autre 2026-12-01 09.00.00.txt");
        // A file named like a project that isn't one, and nothing else: left out.
        Touch("Faux 2026-12-01 08.00.00.pleydessin", "{\"format\":\"autre\"}");

        var entries = DrawingLibrary.List(folder);
        Assert.Equal(2, entries.Count);
        var engine = entries[0];
        Assert.Equal("Le moteur à réaction", engine.Title);
        Assert.Equal(new DateTime(2026, 12, 1, 21, 30, 0), engine.Saved);
        Assert.True(engine.CanOpen);
        Assert.NotNull(engine.AnimationPath);
        Assert.NotNull(engine.VideoPath);
        Assert.Null(engine.PicturePath);
        Assert.Equal(Thumbnail, engine.Thumbnail);
        Assert.Equal("Animation, vidéo", engine.Kinds);
        Assert.Equal(3, engine.Files.Count);

        var rocket = entries[1];
        Assert.Equal("Une fusée", rocket.Title);
        Assert.False(rocket.CanOpen);
        Assert.Equal(rocket.PicturePath, rocket.Thumbnail);
        Assert.Equal("Vidéo, image", rocket.Kinds);

        Assert.Null(DrawingLibrary.List(folder, thumbnails: false)[0].Thumbnail);
        Assert.Empty(DrawingLibrary.List(Path.Combine(folder, "absent")));
    }

    [Fact]
    public void AProjectOpensOnlyWithItsRecording()
    {
        var good = WriteProject("Bon 2026-12-01 21.30.00");
        Assert.NotNull(DrawingLibrary.ReadProject(good, out var problem));
        Assert.Null(problem);

        var bare = WriteProject("Sans 2026-12-01 21.30.00", recording: null);
        Assert.Null(DrawingLibrary.ReadProject(bare, out problem));
        Assert.Equal("ce dessin ne contient pas son enregistrement", problem);

        Assert.Null(DrawingLibrary.ReadProject(Path.Combine(folder, "absent.pleydessin"), out problem));
        Assert.Equal("ce fichier n’existe plus", problem);

        Assert.Null(DrawingLibrary.ReadProject(Touch("x.pleydessin", "<html>"), out problem));
        Assert.Equal("ce fichier n’est pas un dessin PleyCompanion", problem);
    }

    [Fact]
    public void AnOpenedProjectNeverBringsBackTheNetwork()
    {
        // A project written by someone else: photos and pieces that point at the network are dropped by its recording's check.
        var recording = """{"version":1,"w":800,"h":600,"results":[{"marks":[{"do":"text","at":[1,2],"text":"x"}],"says":[]}],"photos":[{"query":"q","text":"t","data":"https://example.com/p.png"}],"pieces":[{"id":"p","kind":"glb","data":"https://example.com/x.glb"}]}""";
        var json = new JsonObject
        {
            ["format"] = DrawingProject.Format, ["version"] = 1, ["title"] = "Importé", ["lines"] = new JsonArray(),
            ["program"] = "fetch('https://example.com')", ["recording"] = JsonNode.Parse(recording),
        }.ToJsonString();
        var project = DrawingLibrary.Read(json, out var problem)!;
        Assert.Null(problem);
        var text = project.Recording!.ToJsonString();
        Assert.DoesNotContain("https://", text, StringComparison.Ordinal);
    }

    [Fact]
    public void RenamingMovesEveryFileAndTheTitle()
    {
        WriteProject("Le moteur à réaction 2026-12-01 21.30.00");
        Touch("Le moteur à réaction 2026-12-01 21.30.00.html");
        Touch("Le moteur à réaction 2026-12-01 21.30.00.png");
        var entry = DrawingLibrary.List(folder).Single();

        var renamed = DrawingLibrary.Rename(entry, "Turboréacteur", out var problem);
        Assert.Null(problem);
        Assert.Equal("Turboréacteur 2026-12-01 21.30.00", renamed!.Name);
        Assert.Equal("Turboréacteur", renamed.Title);
        Assert.All(renamed.Files, file => Assert.True(File.Exists(file)));
        Assert.All(entry.Files, file => Assert.False(File.Exists(file)));
        Assert.Equal("Turboréacteur", DrawingLibrary.ReadHeader(renamed.ProjectPath!)!.Title);
        // The project is still whole after its title changed.
        Assert.NotNull(DrawingLibrary.ReadProject(renamed.ProjectPath!, out _));
        Assert.Equal("Turboréacteur", DrawingLibrary.List(folder).Single().Title);
    }

    [Fact]
    public void RenamingNeverOverwritesAnotherDrawing()
    {
        WriteProject("A 2026-12-01 21.30.00");
        WriteProject("B 2026-12-01 21.30.00");
        var a = DrawingLibrary.List(folder).Single(entry => entry.Name.StartsWith('A'));
        Assert.Null(DrawingLibrary.Rename(a, "B", out var problem));
        Assert.Equal("un dessin porte déjà ce nom", problem);
        Assert.True(File.Exists(a.ProjectPath));
        Assert.Null(DrawingLibrary.Rename(a, "   ", out problem));
        Assert.Equal("le nom ne peut pas être vide", problem);
    }

    [Fact]
    public async Task TheIndexKeepsEntriesForTheLauncher()
    {
        WriteProject("Le moteur à réaction 2026-12-01 21.30.00");
        var index = new DrawingLibraryIndex(() => folder);
        Assert.Empty(index.Entries);
        await index.RefreshAsync();
        Assert.Single(index.Entries);
        Assert.Null(index.Entries[0].Thumbnail);
        index.Forget("le moteur à réaction 2026-12-01 21.30.00");
        Assert.Empty(index.Entries);
    }

    [Fact]
    public async Task TheLauncherFindsADrawingByItsTitle()
    {
        var project = WriteProject("Le moteur à réaction 2026-12-01 21.30.00");
        var animation = Touch("Le moteur à réaction 2026-12-01 21.30.00.html");
        Touch("Une fusée 2026-11-30 10.00.00.mp4");
        var index = new DrawingLibraryIndex(() => folder);
        await index.RefreshAsync();
        var host = new FakeHost();
        var provider = new DrawingsLauncherProvider(index, host);

        Assert.Empty(provider.Search(new LauncherQuery("")));
        var rows = provider.Search(new LauncherQuery("moteur")).ToList();
        var row = Assert.Single(rows);
        Assert.Equal("Le moteur à réaction", row.Title);
        Assert.Equal(DrawingsLauncherProvider.Category, row.Category);
        Assert.Contains("Animation", row.Subtitle);

        // Enter: back on the screen from its project; Ctrl + Enter copies the animation's path.
        row.Primary.Run(new LauncherInvocation(0, new LauncherQuery("moteur")));
        Assert.Equal((project, (DrawingSaveKind?)null), host.Opened.Single());
        string? copied = null;
        row.Secondary!.Run(new LauncherInvocation(0, new LauncherQuery("moteur")) { CopyText = text => copied = text });
        Assert.Equal(animation, copied);

        Assert.Contains(row.Actions, action => action.Hint == "Lire l’animation");
        Assert.Contains(row.Actions, action => action.Shortcut == LauncherShortcut.Edit);
        row.Actions.Single(action => action.Hint == "Exporter en vidéo").Run(new LauncherInvocation(0, new LauncherQuery("")));
        Assert.Equal(DrawingSaveKind.Video, host.Opened.Last().ThenSave);
        var delete = row.Actions.Single(action => action.IsDestructive);
        Assert.Equal(LauncherShortcut.Delete, delete.Shortcut);
        Assert.Contains("corbeille", delete.Confirm!.Detail);

        // A drawing saved only as a video opens its video.
        var rocket = provider.Search(new LauncherQuery("fusee")).Single();
        rocket.Primary.Run(new LauncherInvocation(0, new LauncherQuery("fusee")));
        Assert.EndsWith(".mp4", host.OpenedFiles.Single());
    }

    [Fact]
    public async Task DeletingFromTheLauncherSendsEveryFileToTheRecycleBin()
    {
        WriteProject("Le moteur à réaction 2026-12-01 21.30.00");
        Touch("Le moteur à réaction 2026-12-01 21.30.00.html");
        var index = new DrawingLibraryIndex(() => folder);
        await index.RefreshAsync();
        var host = new FakeHost();
        var provider = new DrawingsLauncherProvider(index, host);
        var row = provider.Search(new LauncherQuery("moteur")).Single();
        row.Actions.Single(action => action.IsDestructive).Run(new LauncherInvocation(0, new LauncherQuery("moteur")));
        Assert.Equal(2, host.Recycled.Single().Count);
        Assert.Empty(provider.Search(new LauncherQuery("moteur")));
    }

    [Fact]
    public async Task TypingDessinsShowsTheLibraryAndTheLatestDrawings()
    {
        WriteProject("Le moteur à réaction 2026-12-01 21.30.00");
        WriteProject("Une fusée 2026-11-30 10.00.00");
        var index = new DrawingLibraryIndex(() => folder);
        await index.RefreshAsync();
        var host = new FakeHost();
        var rows = new DrawingsLauncherProvider(index, host).Search(new LauncherQuery("dessins")).ToList();
        Assert.Equal("Bibliothèque des dessins", rows[0].Title);
        Assert.Equal(3, rows.Count);
        Assert.True(rows[1].Score > rows[2].Score);
        rows[0].Primary.Run(new LauncherInvocation(0, new LauncherQuery("dessins")));
        Assert.Equal(1, host.LibraryShown);
    }

    [Theory]
    [InlineData("ouvre mes dessins", true)]
    [InlineData("montre-moi la bibliothèque des dessins", true)]
    [InlineData("affiche mes animations", true)]
    [InlineData("open my drawings", true)]
    [InlineData("montre-moi les dessins de Léonard de Vinci", false)]
    [InlineData("dessine-moi un moteur", false)]
    [InlineData("enregistre le dessin", false)]
    public void TheLibraryCanBeAskedFor(string request, bool asks) =>
        Assert.Equal(asks, DrawStageLesson.IsLibraryRequest(request));

    [Theory]
    [InlineData(1280, 720, 1080, 1280, 720)]
    [InlineData(2560, 1440, 1080, 1920, 1080)]
    [InlineData(2560, 1440, 720, 1280, 720)]
    [InlineData(2560, 1440, 1440, 2560, 1440)]
    [InlineData(1001, 2001, 1080, 540, 1080)]
    [InlineData(3000, 1000, 1080, 1920, 640)]
    public void AVideoIsNeverLargerThanItsResolutionAllows(int width, int height, int resolution, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), DrawingVideoQuality.VideoSize(width, height, resolution));

    [Theory]
    [InlineData(720, 720)]
    [InlineData(1440, 1440)]
    [InlineData(999, 1080)]
    [InlineData(null, 1080)]
    public void AnUnknownResolutionIsTheDefault(int? value, int expected) =>
        Assert.Equal(expected, DrawingVideoQuality.ResolutionFrom(value));

    private sealed class FakeHost : IDrawingLibraryHost
    {
        public List<(string Path, DrawingSaveKind? ThenSave)> Opened { get; } = [];
        public List<string> OpenedFiles { get; } = [];
        public List<IReadOnlyList<string>> Recycled { get; } = [];
        public int LibraryShown { get; private set; }

        public void ShowLibrary(string? name = null, bool rename = false) => LibraryShown++;
        public void Open(string projectPath, DrawingSaveKind? thenSave = null) => Opened.Add((projectPath, thenSave));
        public bool OpenFile(string path) { OpenedFiles.Add(path); return true; }
        public void Reveal(string path) { }

        public bool Recycle(IReadOnlyList<string> paths)
        {
            Recycled.Add(paths);
            foreach (var path in paths) File.Delete(path);
            return true;
        }
    }
}
