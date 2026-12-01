using System.Text.Json.Nodes;
using OpenClicky.Core.Annotations;
using OpenClicky.Core.Plugins.DrawStage;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;
using Xunit;

namespace OpenClicky.Core.Tests.Annotations;

public sealed class ScreenTextMatchingTests
{
    private static RecognizedTextLine Line(params (string Text, double X)[] words)
    {
        var list = words.Select(word => new RecognizedTextWord(word.Text, new DoubleRect(word.X, 100, word.Text.Length * 10, 20))).ToList();
        var right = list.Max(word => word.Box.Right);
        return new RecognizedTextLine(string.Join(" ", words.Select(word => word.Text)), new DoubleRect(list[0].Box.X, 100, right - list[0].Box.X, 20), list);
    }

    private static RecognizedTextLine LineAt(double y, params (string Text, double X)[] words)
    {
        var line = Line(words);
        var moved = line.Words.Select(word => word with { Box = word.Box with { Y = y } }).ToList();
        return line with { Box = line.Box with { Y = y }, Words = moved };
    }

    [Fact]
    public void FoldIgnoresCaseAccentsSpacesAndPunctuation()
    {
        Assert.Equal(ScreenTextMatching.Fold("Chiffre d’affaires"), ScreenTextMatching.Fold("chiffre d'affaires"));
        Assert.Equal(ScreenTextMatching.Fold("-12 %"), ScreenTextMatching.Fold("-12%"));
        Assert.Equal("evolution", ScreenTextMatching.Fold("Évolution :"));
    }

    [Fact]
    public void FindsConsecutiveWordsExactly()
    {
        var lines = new[] { Line(("Ventes", 10), ("du", 80), ("trimestre", 110)) };
        var match = Assert.Single(ScreenTextMatching.Matches("ventes du trimestre", lines));
        Assert.True(match.Exact);
        Assert.Equal(10, match.Bounds.X);
        Assert.Equal(200, match.Bounds.X + match.Bounds.Width);
    }

    [Fact]
    public void AcceptsAWordReadWithAStrayCharacterAsApproximate()
    {
        var lines = new[] { Line(("Totals", 10)) };
        var match = Assert.Single(ScreenTextMatching.Matches("Total", lines));
        Assert.False(match.Exact);
    }

    [Fact]
    public void ExactMatchWinsOverApproximateAtTheSamePlace()
    {
        var lines = new[] { Line(("Total", 10), ("s", 60)) };
        var matches = ScreenTextMatching.Matches("Total", lines);
        Assert.All(matches, match => Assert.True(match.Exact));
    }

    [Fact]
    public void ChoosesTheMatchNearestToClaudesPoint()
    {
        var lines = new[] { LineAt(100, ("Total", 10)), LineAt(400, ("Total", 10)) };
        var matches = ScreenTextMatching.Matches("Total", lines);
        Assert.Equal(2, matches.Count);
        Assert.Equal(400, ScreenTextMatching.Choose(matches, new ScreenPoint(30, 390))!.Bounds.Y);
        Assert.Equal(100, ScreenTextMatching.Choose(matches, near: null, nth: 0)!.Bounds.Y);
        Assert.Equal(400, ScreenTextMatching.Choose(matches, near: null, nth: 1)!.Bounds.Y);
    }

    [Fact]
    public void WithinKeepsOnlyMatchesInsideTheZone()
    {
        var lines = new[] { LineAt(100, ("Total", 10)), LineAt(400, ("Total", 10)) };
        var match = Assert.Single(ScreenTextMatching.Matches("Total", lines, new ScreenRect(0, 380, 200, 60)));
        Assert.Equal(400, match.Bounds.Y);
    }

    [Fact]
    public void NothingMatchesAnEmptyOrMissingText()
    {
        var lines = new[] { Line(("Ventes", 10)) };
        Assert.Empty(ScreenTextMatching.Matches("  ", lines));
        Assert.Empty(ScreenTextMatching.Matches("Rentabilité", lines));
        Assert.Null(ScreenTextMatching.Choose([], new ScreenPoint(0, 0)));
    }
}

public sealed class AnnotationMessagesTests
{
    // A 2560 × 1440 screen at 200 %, captured at 1280 × 720: one capture pixel is two screen pixels.
    private static readonly CompanionScreenCapture Capture = new([], "image/jpeg", "screen", true, 1280, 720,
        new PixelRect(0, 0, 2560, 1440), 2, "DISPLAY1", 1280, 720);

    private static AnchorRequest Request(string text = "Total", ScreenPoint? near = null, ScreenRect? zone = null) =>
        new("a1", new ElementQuery(text, Near: near), zone);

    [Fact]
    public void AKnownBoxIsDrawnAsAnElement()
    {
        var found = new FoundElement(new PointingTarget(new ScreenPoint(200, 220), new ScreenRect(0, 0, 2560, 1440), "Total",
            new ScreenRect(180, 200, 40, 40), PointingConfidence.High), new ScreenRect(90, 100, 20, 20), "ocr");
        var reply = AnnotationMessages.Decide(Request(), found, Capture);
        Assert.Equal(AnchorPrecision.Element, reply.Precision);
        Assert.Equal(new ScreenRect(90, 100, 20, 20), reply.Rect);
    }

    [Fact]
    public void AnElementWithoutABoxStaysAPoint()
    {
        var found = new FoundElement(new PointingTarget(new ScreenPoint(200, 220), new ScreenRect(0, 0, 2560, 1440)), null, "uia");
        var reply = AnnotationMessages.Decide(Request(), found, Capture);
        Assert.Equal(AnchorPrecision.Point, reply.Precision);
        Assert.Equal(100, reply.Rect!.Value.X + reply.Rect.Value.Width / 2, 3);
        Assert.Equal(110, reply.Rect.Value.Y + reply.Rect.Value.Height / 2, 3);
    }

    [Fact]
    public void NothingFoundNearClaudesPointIsAnApproximateZone()
    {
        var reply = AnnotationMessages.Decide(Request(near: new ScreenPoint(300, 200)), null, Capture);
        Assert.Equal(AnchorPrecision.Zone, reply.Precision);
        Assert.Equal(PointingConfidence.Low, reply.Confidence);
        Assert.Equal("estimate", reply.Source);
    }

    [Fact]
    public void NothingFoundAndNoPointIsLost()
    {
        var reply = AnnotationMessages.Decide(Request(), null, Capture);
        Assert.Equal(AnchorPrecision.Lost, reply.Precision);
        Assert.Null(reply.Rect);
        Assert.DoesNotContain("\"x\"", reply.ToJson());
    }

    [Fact]
    public void AnAreaIsAlwaysAZone()
    {
        var reply = AnnotationMessages.Decide(Request("", zone: new ScreenRect(10, 20, 30, 40)), null, Capture);
        Assert.Equal(AnchorPrecision.Zone, reply.Precision);
        Assert.Equal("area", reply.Source);
    }

    [Fact]
    public void TheReplyIsTheMessageThePageReads()
    {
        var json = JsonNode.Parse(new AnchorReply("a3", AnchorPrecision.Element, new ScreenRect(1.234, 2, 3, 4), PointingConfidence.High, "ocr").ToJson())!.AsObject();
        Assert.Equal("anchor", (string?)json["type"]);
        Assert.Equal("a3", (string?)json["id"]);
        Assert.Equal("element", (string?)json["precision"]);
        Assert.Equal("high", (string?)json["confidence"]);
        Assert.Equal(1.2, (double)json["x"]!);
    }

    [Fact]
    public void ParsesAnAnchorRequestAndBoundsWhatTheModelSends()
    {
        var message = AnnotationMessages.Parse("""{"type":"anchorWanted","id":"a1","text":"Total","role":"HEADER","near":[10,20],"within":[0,0,100,50],"nth":999}""")!;
        var request = AnnotationMessages.ParseAnchorRequest(message)!;
        Assert.Equal("Total", request.Query.Text);
        Assert.Equal("header", request.Query.Role);
        Assert.Equal(new ScreenPoint(10, 20), request.Query.Near);
        Assert.Equal(new ScreenRect(0, 0, 100, 50), request.Query.Within);
        Assert.Equal(50, request.Query.Nth);

        var longText = AnnotationMessages.ParseAnchorRequest(AnnotationMessages.Parse($$"""{"id":"a2","text":"{{new string('x', 500)}}"}""")!)!;
        Assert.Equal(ScreenTextMatching.LongestQuery, longText.Query.Text.Length);
        Assert.Null(AnnotationMessages.ParseAnchorRequest(AnnotationMessages.Parse("""{"id":"a3","text":"  "}""")!));
        Assert.Null(AnnotationMessages.ParseAnchorRequest(AnnotationMessages.Parse($$"""{"id":"{{new string('i', 40)}}","text":"x"}""")!));
        Assert.Null(AnnotationMessages.ParseAnchorRequest(AnnotationMessages.Parse("""{"id":7,"text":"x"}""")!));
        Assert.NotNull(AnnotationMessages.ParseAnchorRequest(AnnotationMessages.Parse("""{"id":"a4","zone":[1,2,3,4]}""")!)!.Zone);
    }

    [Fact]
    public void ParsesCursorAndNoteMessages()
    {
        var cursor = AnnotationMessages.ParseCursorTo(AnnotationMessages.Parse($$"""{"at":[5,6],"label":"{{new string('m', 50)}}"}""")!)!.Value;
        Assert.Equal(new ScreenPoint(5, 6), cursor.Point);
        Assert.Equal(32, cursor.Label!.Length);
        Assert.Null(AnnotationMessages.ParseCursorTo(AnnotationMessages.Parse("""{"at":["a",6]}""")!));

        var items = AnnotationMessages.ParseSaveNote(AnnotationMessages.Parse(
            """{"items":[{"text":"Total","kind":"circle"},{"text":"","kind":"note"},{"kind":"x"},5,{"text":"-12 %","kind":"underline"}]}""")!);
        Assert.Equal(["Total", "-12 %"], items.Select(item => item.Text));
        Assert.Null(AnnotationMessages.Parse("not json"));
    }
}

public sealed class AnnotationIntentTests
{
    [Theory]
    [InlineData("Explique-moi ce tableau")]
    [InlineData("Peux-tu commenter cette page ?")]
    [InlineData("Que veut dire ce message à l'écran ?")]
    [InlineData("Résume ce qui est affiché")]
    [InlineData("Explain this chart to me")]
    public void ExplainingWhatIsOnTheScreenIsAnnotated(string question) => Assert.True(AnnotationIntent.AsksToExplainTheScreen(question));

    [Theory]
    [InlineData("Comment fonctionne un moteur à réaction ?")]
    [InlineData("Dessine-moi le cycle de l'eau")]
    [InlineData("Explique-moi la photosynthèse")]
    [InlineData("Explique cette erreur")]
    [InlineData("Ferme le dessin")]
    [InlineData("Explique")]
    public void OtherQuestionsAreNot(string question) => Assert.False(AnnotationIntent.AsksToExplainTheScreen(question));

    [Fact]
    public void AMarkedAreaNeedsNoScreenWord() =>
        Assert.True(AnnotationIntent.AsksToExplainTheScreen("Explique-moi la partie entourée", aboutAMarkedArea: true));
}

public sealed class AnnotationNoteTests
{
    [Fact]
    public void TheNoteHasTheQuestionTheLinesAndTheAnnotatedThings()
    {
        var text = AnnotationNote.Text("Explique-moi ce tableau", ["Ce tableau résume les ventes.", " "],
            [new AnnotatedItem("Total", "circle"), new AnnotatedItem("Total", "circle"), new AnnotatedItem("-12 %", "zone")],
            new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        Assert.StartsWith("Question : Explique-moi ce tableau\n", text);
        Assert.Contains("Ce tableau résume les ventes.\n", text);
        Assert.Contains("1. « Total » (entouré)", text);
        Assert.Contains("2. « -12 % » (zone approximative)", text);
        Assert.DoesNotContain("3.", text);
    }

    [Fact]
    public void TheTitleIsTheShortenedQuestion()
    {
        Assert.Equal("Explique-moi ce tableau", AnnotationNote.Title("explique-moi ce tableau ?"));
        Assert.Equal(AnnotationNote.LongestTitle, AnnotationNote.Title(new string('a', 200)).Length);
        Assert.Equal("Explication annotée", AnnotationNote.Title(" ? "));
    }

    [Theory]
    [InlineData("Enregistre l'explication", true)]
    [InlineData("Garde ça dans mes notes", true)]
    [InlineData("Ajoute-le à Pley Notes", true)]
    [InlineData("Enregistre le dessin en vidéo", false)]
    [InlineData("Note ça dans mes notes", true)]
    [InlineData("Qu'est-ce qu'une note de bas de page ?", false)]
    public void RecognisesAskingToSaveTheExplanation(string request, bool expected) =>
        Assert.Equal(expected, AnnotationNote.IsNoteRequest(request));
}

public sealed class AnnotationCloseWordsTests
{
    [Theory]
    [InlineData("Efface les annotations", true)]
    [InlineData("Efface tout", true)]
    [InlineData("Efface", true)]
    [InlineData("Efface le paragraphe dans mon document", false)]
    public void ErasingTheAnnotationsClosesThem(string request, bool expected) =>
        Assert.Equal(expected, DrawStageLesson.IsCloseRequest(request));
}

public sealed class ScreenElementsAdapterTests
{
    private static readonly CompanionScreenCapture Capture = new([], "image/jpeg", "screen", true, 1280, 720,
        new PixelRect(0, 0, 2560, 1440), 2, "DISPLAY1", 1280, 720);

    [Fact]
    public void TranslatesTheQueryWithoutEverAskingClaude()
    {
        var translated = ScreenElementsAdapter.Translate(new ElementQuery("Total", "header", Within: new ScreenRect(100, 100, 200, 40), Nth: 1));
        Assert.Equal("Total", translated.Text);
        Assert.Equal("header", translated.Role);
        Assert.Equal(new ScreenPoint(200, 120), translated.Near);
        Assert.Equal(2, translated.Nth);
        Assert.False(translated.AllowGrounding);
        Assert.Equal(0, ScreenElementsAdapter.Translate(new ElementQuery("Total")).Nth);
    }

    [Fact]
    public void AMeasuredElementKeepsItsBoxAndSource()
    {
        var found = OpenClicky.Core.ScreenUnderstanding.FoundElement.Make(Capture, new ScreenPoint(110, 110), new ScreenRect(100, 100, 20, 20),
            OpenClicky.Core.ScreenUnderstanding.ElementSource.Accessibility, PointingConfidence.High, "uia");
        var accepted = ScreenElementsAdapter.Accept(new ElementQuery("Total"), found)!;
        Assert.Equal("uia", accepted.Source);
        Assert.Equal(new ScreenRect(100, 100, 20, 20), accepted.BoundsInScreenshot);
        Assert.Equal(AnchorPrecision.Element, AnnotationMessages.Decide(new AnchorRequest("a1", new ElementQuery("Total"), null), accepted, Capture).Precision);
    }

    [Fact]
    public void AnEstimateOrAMatchOutsideTheZoneIsNotTaken()
    {
        var guess = OpenClicky.Core.ScreenUnderstanding.FoundElement.Estimate(Capture, new ScreenPoint(50, 50));
        Assert.Null(ScreenElementsAdapter.Accept(new ElementQuery("Total", Near: new ScreenPoint(50, 50)), guess));
        var far = OpenClicky.Core.ScreenUnderstanding.FoundElement.Make(Capture, new ScreenPoint(600, 600), new ScreenRect(590, 590, 20, 20),
            OpenClicky.Core.ScreenUnderstanding.ElementSource.Ocr, PointingConfidence.High, "ocr");
        Assert.Null(ScreenElementsAdapter.Accept(new ElementQuery("Total", Within: new ScreenRect(0, 0, 100, 100)), far));
        Assert.Null(ScreenElementsAdapter.Accept(new ElementQuery("Total"), null));
    }
}
