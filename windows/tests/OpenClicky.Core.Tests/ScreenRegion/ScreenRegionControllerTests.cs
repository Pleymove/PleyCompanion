using OpenClicky.Core.Companion;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenRegion;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Tests.ScreenRegion;

public sealed class RegionTextTests
{
    private static RecognizedTextLine Line(string text, double x, double y, double width = 200, double height = 20) =>
        new(text, new DoubleRect(x, y, width, height), [new RecognizedTextWord(text, new DoubleRect(x, y, width, height))]);

    [Fact]
    public void LinesComeBackInReadingOrderWithParagraphs()
    {
        var text = RegionText.Compose(
        [
            Line("Deuxième ligne", 10, 32),
            Line("Première ligne", 10, 10),
            Line("Nouveau paragraphe", 10, 90),
        ]);
        Assert.Equal("Première ligne\nDeuxième ligne\n\nNouveau paragraphe", text);
    }

    [Fact]
    public void CellsOfOneRowStayOnOneLineLeftToRight()
    {
        var text = RegionText.Compose([Line("42 €", 300, 11), Line("Total", 10, 10), Line("Taxes", 10, 33), Line("8 €", 300, 32)]);
        Assert.Equal("Total    42 €\nTaxes    8 €", text);
    }

    [Fact]
    public void AWordCutAtTheEndOfALineIsJoinedAgain()
    {
        Assert.Equal("un exemple simple", RegionText.Compose([Line("un exem-", 10, 10), Line("ple simple", 10, 32)]));
        // A dash before a capital or a number is a real dash.
        Assert.Equal("Paris -\nLyon", RegionText.Compose([Line("Paris -", 10, 10), Line("Lyon", 10, 32)]));
        Assert.Equal("Saint-\nÉtienne", RegionText.Compose([Line("Saint-", 10, 10), Line("Étienne", 10, 32)]));
    }

    [Fact]
    public void NothingReadIsEmpty()
    {
        Assert.Equal("", RegionText.Compose([]));
        Assert.Equal("", RegionText.Compose([Line("   ", 0, 0)]));
    }

    [Fact]
    public void SmallZonesAreReadLarger()
    {
        Assert.Equal(3, RegionText.OcrUpscale(200, 40));
        Assert.Equal(2, RegionText.OcrUpscale(1200, 600));
        Assert.Equal(1.5, RegionText.OcrUpscale(3840, 2160));
    }

    [Fact]
    public void NoteTitleIsTheFirstLineCutAtAWord()
    {
        var now = new DateTimeOffset(2026, 12, 2, 7, 12, 0, TimeSpan.FromHours(1));
        Assert.Equal("Compte rendu", RegionText.NoteTitle("\n  Compte rendu  \nsuite", now));
        var title = RegionText.NoteTitle("Une très longue première ligne qui dépasse largement soixante caractères au total", now);
        Assert.EndsWith("…", title);
        Assert.True(title.Length <= 61);
        Assert.StartsWith("Zone de l'écran · 2 déc", RegionText.NoteTitle("", now));
    }

    [Fact]
    public void CopiedSentenceCountsLines()
    {
        Assert.Equal("Texte copié.", RegionText.CopiedSentence("un mot"));
        Assert.Equal("3 lignes copiées.", RegionText.CopiedSentence("a\nb\n\nc"));
    }

    [Fact]
    public void CaptureNamesNeverOverwriteAFile()
    {
        var now = new DateTimeOffset(2026, 12, 2, 7, 12, 45, TimeSpan.Zero);
        Assert.Equal("Capture 2026-12-02 à 07.12.45.png", RegionCaptureFiles.FileName(now, _ => false));
        var taken = new HashSet<string> { "Capture 2026-12-02 à 07.12.45.png", "Capture 2026-12-02 à 07.12.45 (2).png" };
        Assert.Equal("Capture 2026-12-02 à 07.12.45 (3).png", RegionCaptureFiles.FileName(now, taken.Contains));
        var invalid = new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
        Assert.DoesNotContain(RegionCaptureFiles.FileName(now, _ => false), invalid.Contains);
    }

    [Fact]
    public void AiQuestionsAreInFrenchAndAskForNoClick()
    {
        foreach (var action in RegionActions.All.Where(action => action.Locality == RegionActionLocality.RemoteAi))
        {
            var question = RegionPrompts.Question(action.Kind)!;
            Assert.Contains("zone que je viens de sélectionner", question);
        }
        Assert.Contains("show_written_answer", RegionPrompts.Question(RegionActionKind.Translate));
        Assert.Contains("Ne clique sur rien", RegionPrompts.Question(RegionActionKind.Annotate));
    }
}

public sealed class ScreenRegionControllerTests
{
    private sealed class FakeHost : IScreenRegionHost
    {
        public ScreenDecision Decision = new ScreenDecision.Send([new PixelRect(5, 5, 10, 10)]);
        public bool Paused;
        public IReadOnlyList<PixelRect>? MasksAsked;
        public bool CaptureFails;
        public bool AiAvailable { get; set; } = true;
        public readonly List<string> Notices = [];
        public readonly List<(string Title, string Text)> Shown = [];
        public readonly List<(string Title, string Content)> Notes = [];
        public readonly List<(PixelRect Zone, string Question)> Asked = [];
        public readonly List<PixelRect> Crops = [];
        public string? Copied;
        public bool SaveFails;
        public int Saved;

        public Task<RegionPrivacy> DecidePrivacyAsync(CancellationToken cancellationToken) => Task.FromResult(new RegionPrivacy(Paused, Decision));

        public Task<CompanionScreenCapture?> CaptureCursorScreenAsync(IReadOnlyList<PixelRect> masks, CancellationToken cancellationToken)
        {
            MasksAsked = masks;
            return Task.FromResult(CaptureFails ? null : Capture);
        }

        public byte[]? CropPng(byte[] image, PixelRect area)
        {
            Crops.Add(area);
            return [1, 2, 3];
        }

        public bool CopyText(string text)
        {
            Copied = text;
            return true;
        }

        public string? SaveCapture(byte[] png, DateTimeOffset now)
        {
            if (SaveFails) return null;
            Saved++;
            return @"C:\Users\x\Pictures\PleyCompanion\a.png";
        }

        public void ShowNotice(string sentence) => Notices.Add(sentence);
        public void ShowText(string title, string text) => Shown.Add((title, text));
        public void CreateNote(string title, string content) => Notes.Add((title, content));
        public void Ask(PixelRect onScreen, string question) => Asked.Add((onScreen, question));
    }

    private sealed class FakeSurface : IScreenRegionSurface
    {
        public RegionSelectionRequest? Request;
        public Action<RegionSelectionResult?>? Done;
        public bool IsOpen { get; set; }

        public void Begin(RegionSelectionRequest request, Action<RegionSelectionResult?> done)
        {
            Request = request;
            Done = done;
        }
    }

    private sealed class FakeOcr : IScreenTextRecognizer
    {
        public bool Available = true;
        public bool Throws;
        public double? UpscaleAsked;
        public IReadOnlyList<RecognizedTextLine> Lines = [];

        public bool IsAvailable(string? languageTag = null) => Available;

        public Task<IReadOnlyList<RecognizedTextLine>> RecognizeAsync(byte[] image, double upscale = 2, string? languageTag = null, CancellationToken cancellationToken = default)
        {
            UpscaleAsked = upscale;
            if (Throws) throw new ScreenTextRecognizerException("no OCR language is installed on this pc");
            return Task.FromResult(Lines);
        }
    }

    private static readonly CompanionScreenCapture Capture = new([9, 9], "image/png", "screen", true, 1920, 1080,
        new PixelRect(-1920, 0, 1920, 1080), 1, @"\\.\DISPLAY2", 1920, 1080);

    private static (ScreenRegionController Controller, FakeHost Host, FakeSurface Surface, FakeOcr Ocr) Make()
    {
        var host = new FakeHost();
        var surface = new FakeSurface();
        var ocr = new FakeOcr { Lines = [new RecognizedTextLine("Bonjour", new DoubleRect(0, 0, 80, 20), [])] };
        var logs = new List<string>();
        return (new ScreenRegionController(host, surface, ocr, logs.Add, () => new DateTimeOffset(2026, 12, 2, 7, 0, 0, TimeSpan.Zero)), host, surface, ocr);
    }

    [Fact]
    public async Task OpeningCapturesWithThePrivacyMasksAndOffersTheMenu()
    {
        var (controller, host, surface, _) = Make();
        await controller.StartAsync();
        Assert.Equal([new PixelRect(5, 5, 10, 10)], host.MasksAsked);
        Assert.NotNull(surface.Request);
        Assert.Same(Capture, surface.Request!.Capture);
        Assert.All(surface.Request.Menu, entry => Assert.True(entry.IsEnabled));
        Assert.Null(surface.Request.PresetAction);
    }

    [Fact]
    public async Task AnExcludedAppInFrontRefusesTheSelectionBeforeAnyCapture()
    {
        var (controller, host, surface, _) = Make();
        host.Decision = new ScreenDecision.Withhold(ScreenWithheldReason.ExcludedApp);
        await controller.StartAsync();
        Assert.Null(host.MasksAsked);
        Assert.Null(surface.Request);
        Assert.Equal([RegionActions.RefusedSentence], host.Notices);
    }

    [Fact]
    public async Task APausedScreenOpensWithOnlyLocalActionsAndKeepsTheMasks()
    {
        var (controller, host, surface, _) = Make();
        host.Paused = true;
        await controller.StartAsync();
        Assert.Equal([new PixelRect(5, 5, 10, 10)], host.MasksAsked);
        Assert.All(surface.Request!.Menu, entry => Assert.Equal(entry.Action.Locality == RegionActionLocality.Local, entry.IsEnabled));
    }

    [Theory]
    [InlineData(ScreenWithheldReason.ExcludedApp)]
    [InlineData(ScreenWithheldReason.PrivateBrowsing)]
    public async Task APauseNeverLiftsTheRefusalOfAProtectedWindow(ScreenWithheldReason reason)
    {
        var (controller, host, surface, _) = Make();
        host.Paused = true;
        host.Decision = new ScreenDecision.Withhold(reason);
        await controller.StartAsync(RegionActionKind.SaveCapture);
        Assert.Null(host.MasksAsked);
        Assert.Null(surface.Request);
        Assert.Equal([RegionActions.RefusedSentence], host.Notices);
    }

    [Fact]
    public async Task APresetAiActionWhilePausedIsRefusedWithItsReason()
    {
        var (controller, host, surface, _) = Make();
        host.Paused = true;
        await controller.StartAsync(RegionActionKind.Translate);
        Assert.Null(surface.Request);
        Assert.Equal([RegionActions.PausedReason], host.Notices);
    }

    [Fact]
    public async Task ASecondPressWhileOpenDoesNothing()
    {
        var (controller, host, surface, _) = Make();
        surface.IsOpen = true;
        await controller.StartAsync();
        Assert.Null(host.MasksAsked);
    }

    [Fact]
    public async Task AFailedCaptureIsSaid()
    {
        var (controller, host, surface, _) = Make();
        host.CaptureFails = true;
        await controller.StartAsync();
        Assert.Null(surface.Request);
        Assert.Single(host.Notices);
    }

    [Fact]
    public async Task CopyTextReadsTheZoneLocallyAndCopiesIt()
    {
        var (controller, host, surface, ocr) = Make();
        await controller.StartAsync();
        surface.Done!(new RegionSelectionResult(new PixelRect(100, 100, 200, 40), RegionActionKind.CopyText));
        await controller.LastRun;
        Assert.Equal("Bonjour", host.Copied);
        Assert.Equal([new PixelRect(100, 100, 200, 40)], host.Crops);
        Assert.Equal(3, ocr.UpscaleAsked);
        Assert.Equal(["Texte copié."], host.Notices);
        Assert.Empty(host.Asked);
    }

    [Fact]
    public async Task ExtractTextShowsItAndToNoteCreatesANote()
    {
        var (controller, host, _, _) = Make();
        await controller.RunAsync(Capture, new RegionSelectionResult(new PixelRect(0, 0, 500, 500), RegionActionKind.ExtractText), RegionAccess.Full);
        Assert.Equal([(RegionText.ExtractedTitle, "Bonjour")], host.Shown);
        await controller.RunAsync(Capture, new RegionSelectionResult(new PixelRect(0, 0, 500, 500), RegionActionKind.ToNote), RegionAccess.Full);
        Assert.Equal([("Bonjour", "Bonjour")], host.Notes);
    }

    [Fact]
    public async Task AZoneWithoutTextSaysSoAndCopiesNothing()
    {
        var (controller, host, _, ocr) = Make();
        ocr.Lines = [];
        await controller.RunAsync(Capture, new RegionSelectionResult(new PixelRect(0, 0, 50, 50), RegionActionKind.CopyText), RegionAccess.Full);
        Assert.Null(host.Copied);
        Assert.Equal([RegionText.NoTextSentence], host.Notices);
    }

    [Fact]
    public async Task AMissingOcrLanguageIsSaidPlainly()
    {
        var (controller, host, _, ocr) = Make();
        ocr.Throws = true;
        await controller.RunAsync(Capture, new RegionSelectionResult(new PixelRect(0, 0, 50, 50), RegionActionKind.ExtractText), RegionAccess.Full);
        Assert.Equal([RegionActions.NoOcrReason], host.Notices);
        Assert.Empty(host.Shown);
    }

    [Fact]
    public async Task SaveCaptureCropsAndSavesOnlyWhenAsked()
    {
        var (controller, host, _, _) = Make();
        await controller.RunAsync(Capture, new RegionSelectionResult(new PixelRect(10, 10, 50, 50), RegionActionKind.SaveCapture), RegionAccess.LocalOnly);
        Assert.Equal(1, host.Saved);
        Assert.Equal([RegionCaptureFiles.SavedSentence], host.Notices);
        host.SaveFails = true;
        await controller.RunAsync(Capture, new RegionSelectionResult(new PixelRect(10, 10, 50, 50), RegionActionKind.SaveCapture), RegionAccess.Full);
        Assert.Equal(RegionCaptureFiles.FailedSentence, host.Notices[^1]);
    }

    [Fact]
    public async Task AiActionsAskAboutTheZoneOnTheScreen()
    {
        var (controller, host, _, _) = Make();
        await controller.RunAsync(Capture, new RegionSelectionResult(new PixelRect(100, 50, 300, 200), RegionActionKind.Translate), RegionAccess.Full);
        var (zone, question) = Assert.Single(host.Asked);
        // The capture is of a monitor left of the primary one.
        Assert.Equal(new PixelRect(-1820, 50, 300, 200), zone);
        Assert.Equal(RegionPrompts.Question(RegionActionKind.Translate), question);
    }

    [Fact]
    public async Task AnAiActionIsNeverSentWhileThePrivacyAllowsOnlyLocalOnes()
    {
        var (controller, host, _, _) = Make();
        await controller.RunAsync(Capture, new RegionSelectionResult(new PixelRect(0, 0, 100, 100), RegionActionKind.Explain), RegionAccess.LocalOnly);
        Assert.Empty(host.Asked);
        Assert.Equal([RegionActions.PausedReason], host.Notices);
    }

    [Fact]
    public async Task AZoneOutsideTheImageIsEmpty()
    {
        var (controller, host, _, _) = Make();
        await controller.RunAsync(Capture, new RegionSelectionResult(new PixelRect(5000, 5000, 10, 10), RegionActionKind.CopyText), RegionAccess.Full);
        Assert.Empty(host.Crops);
        Assert.Single(host.Notices);
        Assert.Equal(new PixelRect(1900, 1000, 20, 80), ScreenRegionController.Clip(new PixelRect(1900, 1000, 500, 500), 1920, 1080));
    }

    [Fact]
    public async Task GivingUpRunsNothing()
    {
        var (controller, host, surface, _) = Make();
        await controller.StartAsync();
        surface.Done!(null);
        await controller.LastRun;
        Assert.Empty(host.Notices);
        Assert.Empty(host.Crops);
    }
}

public sealed class ScreenRegionLauncherProviderTests
{
    [Fact]
    public void TypingZoneShowsTheSelectionAndEveryAction()
    {
        var started = new List<RegionActionKind?>();
        var provider = new ScreenRegionLauncherProvider(started.Add, () => "Alt + Maj + S");
        var rows = provider.Search(new LauncherQuery("zone")).ToList();
        Assert.Equal(ScreenRegionLauncherProvider.SelectId, rows.OrderByDescending(row => row.Score).First().Id);
        Assert.Equal(RegionActions.All.Count + 1, rows.Count);
        Assert.Contains("Alt + Maj + S", rows.First(row => row.Id == ScreenRegionLauncherProvider.SelectId).Subtitle);
        rows.First(row => row.Id == RegionActions.Info(RegionActionKind.Translate).Id).Primary.Run(null!);
        rows.First(row => row.Id == ScreenRegionLauncherProvider.SelectId).Primary.Run(null!);
        Assert.Equal([RegionActionKind.Translate, null], started);
    }

    [Theory]
    [InlineData("ocr", RegionActionKind.ExtractText)]
    [InlineData("traduire", RegionActionKind.Translate)]
    [InlineData("capture", RegionActionKind.SaveCapture)]
    public void AWordFindsItsAction(string typed, RegionActionKind expected)
    {
        var provider = new ScreenRegionLauncherProvider(_ => { });
        Assert.Contains(provider.Search(new LauncherQuery(typed)), row => row.Id == RegionActions.Info(expected).Id);
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("calc")]
    [InlineData("e")]
    [InlineData("")]
    public void OtherSearchesAreLeftAlone(string typed)
    {
        var provider = new ScreenRegionLauncherProvider(_ => { });
        Assert.Empty(provider.Search(new LauncherQuery(typed)));
    }

    [Fact]
    public void RowsAreFoundAgainByIdForFavouritesAndShortcuts()
    {
        var provider = new ScreenRegionLauncherProvider(_ => { });
        Assert.NotNull(provider.Find(ScreenRegionLauncherProvider.SelectId));
        foreach (var action in RegionActions.All) Assert.Equal(ScreenRegionLauncherProvider.RowTitle(action), provider.Find(action.Id)!.Title);
        Assert.Null(provider.Find("screen-region:unknown"));
    }
}

public sealed class ScreenMarkerRegionTests
{
    [Fact]
    public void AZoneChosenBySelectionBecomesTheMarkWithoutTheCaption()
    {
        var marker = new ScreenMarker();
        var marked = 0;
        marker.Marked += _ => marked++;
        var at = DateTimeOffset.Now;
        marker.SetWithoutDrawing(new PixelRect(10, 20, 300, 200), at);
        Assert.Equal(new PixelRect(10, 20, 300, 200), marker.ForQuestion(at)!.Bounds);
        Assert.Equal(0, marked);
        marker.SetWithoutDrawing(new PixelRect(0, 0, 0, 0), at);
        Assert.Null(marker.Current);
    }
}
