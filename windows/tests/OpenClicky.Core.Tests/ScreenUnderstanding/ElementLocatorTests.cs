using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Tests.ScreenUnderstanding;

/// <summary>The shared locator chain (0.13.2 L1): order, confidence and rectangles per source, and never more precision
/// than was measured.</summary>
public class ElementLocatorTests
{
    // A 2560×1440 monitor at (1920, 0) captured at 1280×720: one screenshot pixel is two physical pixels.
    private static CompanionScreenCapture Capture() =>
        new([1], "image/jpeg", "user's screen (cursor is here)", true, 1280, 720, new PixelRect(1920, 0, 2560, 1440), 2.0, "DISPLAY2", 1280, 720);

    private static ScreenTextLine Line(string text, double x, double y, double width, double height = 14) =>
        new(text, new ScreenRect(x, y, width, height));

    private static AccessibleElementCandidate Control(string role, string title, double x, double y, double width, double height, params string[] containers) =>
        new(role, title, containers, new ScreenPoint(x + width / 2, y + height / 2), new ScreenRect(x, y, width, height));

    private static Task<FoundElement?> Locate(ElementQuery query, IReadOnlyList<ScreenTextLine>? lines = null,
                                              IReadOnlyList<AccessibleElementCandidate>? controls = null, ElementLocatorServices? services = null) =>
        ElementLocator.LocateAsync(query, ScreenElementsSnapshot.Of(Capture(), lines ?? [], controls ?? []), services);

    [Fact]
    public async Task AnOcrMatchIsAnElementWithTheTextsRectangle()
    {
        var found = await Locate(new ElementQuery("Nouveau", Near: new ScreenPoint(380, 120)), [Line("Nouveau", 400, 80, 60)]);

        Assert.NotNull(found);
        Assert.Equal(ElementSource.Ocr, found.Source);
        Assert.Equal(PointingConfidence.High, found.Confidence);
        Assert.Equal(new ScreenRect(400, 80, 60, 14), found.BoundsInScreenshot);
        Assert.Equal(new ScreenPoint(430, 87), found.PointInScreenshot);
        // Global physical pixels: ×2 and offset by the monitor's left edge.
        Assert.Equal(new ScreenPoint(1920 + 860, 174), found.Target.Location);
        Assert.Equal(new ScreenRect(1920 + 800, 160, 120, 28), found.Target.Bounds);
        Assert.Equal(PointingPrecision.Element, found.Target.Precision);
        Assert.StartsWith("snapped to \"Nouveau\" (430, 87, ", found.Resolution);
    }

    [Fact]
    public async Task TextInsideAControlIsFramedWithTheWholeControl()
    {
        var controls = new[] { Control("Button", "Nouveau", 390, 72, 80, 30), Control("Pane", "Barre de commandes", 0, 60, 1280, 50) };
        var found = await Locate(new ElementQuery("Nouveau", Near: new ScreenPoint(380, 120)), [Line("Nouveau", 400, 80, 60)], controls);

        Assert.Equal(ElementSource.Ocr, found!.Source);
        Assert.Equal(new ScreenRect(390, 72, 80, 30), found.BoundsInScreenshot);
        // The point stays on the text that was read.
        Assert.Equal(new ScreenPoint(430, 87), found.PointInScreenshot);
    }

    [Fact]
    public async Task AMatchOnOneWordOfTheHintIsOnlyMedium()
    {
        var found = await Locate(new ElementQuery("Joindre un fichier", Near: new ScreenPoint(600, 100)), [Line("Joindre", 590, 90, 50)]);

        Assert.Equal(ElementSource.Ocr, found!.Source);
        Assert.Equal(PointingConfidence.Medium, found.Confidence);
    }

    [Fact]
    public async Task UiAutomationGivesTheControlsRectangleWhenTheOcrHasNothing()
    {
        var controls = new[] { Control("Button", "Paramètres", 1200, 10, 32, 32) };
        var found = await Locate(new ElementQuery("", Near: new ScreenPoint(1150, 60), Label: "Paramètres"), [], controls);

        Assert.Equal(ElementSource.Accessibility, found!.Source);
        Assert.Equal(PointingConfidence.High, found.Confidence);
        Assert.Equal(new ScreenRect(1200, 10, 32, 32), found.BoundsInScreenshot);
        Assert.Equal(PointingPrecision.Element, found.Target.Precision);
    }

    [Fact]
    public async Task TheOcrComesBeforeUiAutomation()
    {
        var controls = new[] { Control("Button", "Enregistrer", 100, 100, 80, 24) };
        var found = await Locate(new ElementQuery("Enregistrer", Near: new ScreenPoint(150, 300)), [Line("Enregistrer", 120, 290, 70)], controls);
        Assert.Equal(ElementSource.Ocr, found!.Source);
    }

    [Fact]
    public async Task AWindowControlOrTabComesFirst()
    {
        var services = new ElementLocatorServices
        {
            LocateWindowControlOrTab = (_, _, _, _) => Task.FromResult<FixedElement?>(new FixedElement(new ScreenPoint(1260, 12), "close button of Bloc-notes", ElementSource.WindowControl)),
        };
        var found = await Locate(new ElementQuery("Fermer", Near: new ScreenPoint(1200, 40), Label: "close button"), [Line("Fermer", 1190, 30, 40)], [], services);

        Assert.Equal(ElementSource.WindowControl, found!.Source);
        Assert.Equal(PointingConfidence.High, found.Confidence);
        // No rectangle was measured: the cursor touches the point, it does not frame anything.
        Assert.Null(found.BoundsInScreenshot);
        Assert.Equal(PointingPrecision.Point, found.Target.Precision);
    }

    [Fact]
    public async Task NothingFoundWithAnEstimateIsAZoneThatIsNotLocated()
    {
        var found = await Locate(new ElementQuery("Introuvable", Near: new ScreenPoint(500, 500)), [Line("Autre chose", 10, 10, 80)]);

        Assert.NotNull(found);
        Assert.False(found.IsLocated);
        Assert.Equal(ElementSource.ModelGuess, found.Source);
        Assert.Equal(PointingConfidence.Low, found.Confidence);
        Assert.Null(found.Target.Bounds);
        Assert.Equal(PointingPrecision.Zone, found.Target.Precision);
        Assert.Equal("using the guess", found.Resolution);
    }

    [Fact]
    public async Task NothingFoundWithoutAnEstimateIsNull()
    {
        Assert.Null(await Locate(new ElementQuery("Introuvable"), [Line("Autre chose", 10, 10, 80)]));
    }

    [Fact]
    public async Task WithoutAnEstimateOnlyAUniqueOccurrenceIsTrusted()
    {
        var once = await Locate(new ElementQuery("Exporter"), [Line("Exporter", 300, 40, 60), Line("Fichier", 10, 40, 50)]);
        Assert.Equal(new ScreenPoint(330, 47), once!.PointInScreenshot);

        Assert.Null(await Locate(new ElementQuery("Modifier"), [Line("Modifier", 300, 40, 60), Line("Modifier", 300, 90, 60)]));
    }

    [Fact]
    public async Task NthCountsInReadingOrder()
    {
        var lines = new[] { Line("Modifier", 300, 140, 60), Line("Modifier", 300, 40, 60), Line("Modifier", 300, 90, 60) };
        var second = await Locate(new ElementQuery("Modifier", Nth: 2), lines);
        Assert.Equal(new ScreenRect(300, 90, 60, 14), second!.BoundsInScreenshot);
        Assert.Null(await Locate(new ElementQuery("Modifier", Nth: 4), lines));
    }

    [Fact]
    public async Task RoleAndContainerTellTwoIdenticalControlsApart()
    {
        var controls = new[]
        {
            Control("Text", "Total", 100, 100, 40, 16, "Résumé"),
            Control("HeaderItem", "Total", 900, 210, 60, 20, "Ventes du trimestre"),
            Control("Button", "Total", 500, 600, 60, 20, "Barre d'outils"),
        };
        var header = await Locate(new ElementQuery("Total", Role: "header"), [], controls);
        Assert.Equal(new ScreenRect(900, 210, 60, 20), header!.BoundsInScreenshot);

        var inToolbar = await Locate(new ElementQuery("Total", Within: "barre d'outils"), [], controls);
        Assert.Equal("Button", controls.Single(c => c.Bounds == inToolbar!.BoundsInScreenshot).Role);
    }

    [Fact]
    public async Task AnUnknownRoleIsOnlyAHint()
    {
        var controls = new[] { Control("Button", "Exporter", 100, 100, 80, 24) };
        var found = await Locate(new ElementQuery("Exporter", Role: "image"), [], controls);
        Assert.Equal(ElementSource.Accessibility, found!.Source);
    }

    [Fact]
    public async Task APictureIsNeverItsCaption()
    {
        var found = await Locate(new ElementQuery("Ma vidéo", Near: new ScreenPoint(200, 200), TargetsPicture: true),
                                 [Line("Ma vidéo", 180, 300, 80)], [Control("Hyperlink", "Ma vidéo", 180, 300, 80, 14)]);
        Assert.False(found!.IsLocated);
    }

    [Fact]
    public async Task GroundingRunsOnlyWhenAllowed()
    {
        var calls = 0;
        var services = new ElementLocatorServices
        {
            GroundWithClaude = (_, _, _, _) =>
            {
                calls++;
                return Task.FromResult<ScreenElementGrounder.Located?>(new ScreenElementGrounder.Located(new ScreenPoint(640, 360), null));
            },
        };
        var notAllowed = await Locate(new ElementQuery("Icône", Near: new ScreenPoint(600, 300)), [], [], services);
        Assert.Equal(0, calls);
        Assert.False(notAllowed!.IsLocated);

        var allowed = await Locate(new ElementQuery("Icône", Near: new ScreenPoint(600, 300), AllowGrounding: true), [], [], services);
        Assert.Equal(1, calls);
        Assert.Equal(ElementSource.Grounding, allowed!.Source);
        Assert.Equal(PointingConfidence.Medium, allowed.Confidence);
        // Claude's point has no measured rectangle: a point, never a frame.
        Assert.Equal(PointingPrecision.Point, allowed.Target.Precision);
    }

    [Fact]
    public async Task ClaudesPointIsSnappedToTheTextItNamed()
    {
        var services = new ElementLocatorServices
        {
            GroundWithClaude = (_, _, _, _) =>
                Task.FromResult<ScreenElementGrounder.Located?>(new ScreenElementGrounder.Located(new ScreenPoint(640, 360), "Partager")),
        };
        var lines = new[] { Line("Partager", 700, 380, 60) };
        // The model named another caption, so the first OCR pass finds nothing; Claude names "Partager".
        var found = await Locate(new ElementQuery("Share", Near: new ScreenPoint(600, 300), AllowGrounding: true), lines, [], services);

        Assert.Equal(ElementSource.GroundingSnappedToOcr, found!.Source);
        Assert.Equal(PointingConfidence.Medium, found.Confidence);
        Assert.Equal(new ScreenRect(700, 380, 60, 14), found.BoundsInScreenshot);
        Assert.Contains("px from Claude's", found.Resolution);
    }

    [Fact]
    public async Task AFailedGroundingSaysSoAndKeepsTheGuess()
    {
        var services = new ElementLocatorServices { GroundWithClaude = (_, _, _, _) => Task.FromResult<ScreenElementGrounder.Located?>(null) };
        var found = await Locate(new ElementQuery("Icône", Near: new ScreenPoint(600, 300), AllowGrounding: true), [], [], services);
        Assert.Equal("Claude could not locate it; using the guess", found!.Resolution);
        Assert.Equal(PointingPrecision.Zone, found.Target.Precision);
    }

    [Fact]
    public async Task AFailingReadingCountsAsNothingRead()
    {
        var snapshot = new ScreenElementsSnapshot(Capture(), () => throw new InvalidOperationException("no OCR"),
                                                  () => Task.FromException<IReadOnlyList<AccessibleElementCandidate>>(new TimeoutException()));
        var found = await ElementLocator.LocateAsync(new ElementQuery("Nouveau", Near: new ScreenPoint(10, 10)), snapshot);
        Assert.False(found!.IsLocated);
    }

    [Fact]
    public async Task TheFinderReadsTheScreenOnceForEveryQuery()
    {
        var recognizer = new CountingRecognizer();
        var reader = new CountingReader();
        var finder = new ScreenElementFinder(recognizer, reader);
        using var session = finder.Begin(Capture());

        var first = await session.FindAsync(new ElementQuery("Fichier"));
        var second = await session.FindAsync(new ElementQuery("Paramètres"));

        Assert.Equal(ElementSource.Ocr, first!.Source);
        Assert.Equal(ElementSource.Accessibility, second!.Source);
        // Physical bounds (3000, 100, 64, 64) on the monitor at x = 1920 → screenshot (540, 50, 32, 32).
        Assert.Equal(new ScreenRect(540, 50, 32, 32), second.BoundsInScreenshot);
        Assert.Equal(1, recognizer.Calls);
        Assert.Equal(1, reader.Calls);

        session.Dispose();
        Assert.Null(await session.FindAsync(new ElementQuery("Fichier")));
    }

    [Fact]
    public void RolesMapToUiAutomationControlTypes()
    {
        Assert.Contains("Hyperlink", ElementRoles.ControlTypesFor("link")!);
        Assert.Contains("TabItem", ElementRoles.ControlTypesFor("Tab")!);
        Assert.Contains("ListItem", ElementRoles.ControlTypesFor("ListItem")!);
        Assert.Null(ElementRoles.ControlTypesFor(" "));
    }

    private sealed class CountingRecognizer : IScreenTextRecognizer
    {
        public int Calls;
        public bool IsAvailable(string? languageTag = null) => true;

        public Task<IReadOnlyList<RecognizedTextLine>> RecognizeAsync(byte[] image, double upscale = 2, string? languageTag = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            IReadOnlyList<RecognizedTextLine> lines = [new("Fichier", new DoubleRect(10, 10, 50, 14), [new RecognizedTextWord("Fichier", new DoubleRect(10, 10, 50, 14))])];
            return Task.FromResult(lines);
        }
    }

    private sealed class CountingReader : IFocusedElementReader
    {
        public int Calls;

        public Task<IReadOnlyList<AccessibleControl>> CaptionedControlsInForegroundWindowAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            IReadOnlyList<AccessibleControl> controls = [new("Button", "Paramètres", [], new PixelRect(3000, 100, 64, 64))];
            return Task.FromResult(controls);
        }

        public Task<FocusedFieldSnapshot> SnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult(FocusedFieldSnapshot.Unknown);
        public Task<FocusedTextTarget?> FocusedTextTargetAsync(CancellationToken cancellationToken = default) => Task.FromResult<FocusedTextTarget?>(null);
        public Task<bool> StillHasFocusAsync(FocusedTextTarget target, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<IReadOnlyList<string>> NearbyTermsAsync(int limit = 40, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> SelectedTextAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> FocusedBoxTextAsync(int maximumCharacters = 6000, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
