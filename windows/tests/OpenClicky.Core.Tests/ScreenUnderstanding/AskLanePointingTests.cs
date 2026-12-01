using OpenClicky.Core.Answers;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.ScreenUnderstanding;

/// <summary>The ask lane's side of 0.13.2: the [POINT:x,y:label|visible text] tag, the prompt that asks for it and the
/// guided step's click check against a measured rectangle.</summary>
public class AskLanePointingTests
{
    [Fact]
    public void TheVisibleTextFollowsTheBar()
    {
        var result = PointTagParser.ParsePointingCoordinates("[POINT:612,88:joindre|Joindre un fichier] clique sur le trombone.");
        Assert.Equal(new ScreenPoint(612, 88), result.Coordinate);
        Assert.Equal("joindre", result.ElementLabel);
        Assert.Equal("Joindre un fichier", result.ElementText);
        Assert.Equal("clique sur le trombone.", result.SpokenText);
        Assert.Null(result.ScreenNumber);
    }

    [Fact]
    public void TheOlderFormatHasNoVisibleText()
    {
        var result = PointTagParser.ParsePointingCoordinates("[POINT:612,88:attach button] click the paperclip.");
        Assert.Equal("attach button", result.ElementLabel);
        Assert.Equal("", result.ElementText);
    }

    [Fact]
    public void AnIconHasAnEmptyText()
    {
        var result = PointTagParser.ParsePointingCoordinates("[POINT:24,170:contrôle de code source|] clique sur l'icône.");
        Assert.Equal("contrôle de code source", result.ElementLabel);
        Assert.Equal("", result.ElementText);
    }

    [Fact]
    public void AScreenNumberStillFollowsTheText()
    {
        var result = PointTagParser.ParsePointingCoordinates("[POINT:400,300:terminal|Terminal:screen2] sur l'autre écran.");
        Assert.Equal("terminal", result.ElementLabel);
        Assert.Equal("Terminal", result.ElementText);
        Assert.Equal(2, result.ScreenNumber);
    }

    [Fact]
    public void AccentsAndSpacesAreKept()
    {
        var result = PointTagParser.ParsePointingCoordinates("[POINT:10,20:paramètres|Paramètres système ] Voilà.");
        Assert.Equal("paramètres", result.ElementLabel);
        Assert.Equal("Paramètres système", result.ElementText);
    }

    [Fact]
    public void ATextWithoutALabelIsAlsoTheLabel()
    {
        var result = PointTagParser.ParsePointingCoordinates("[POINT:10,20:|Nouveau] ici.");
        Assert.Equal("Nouveau", result.ElementLabel);
        Assert.Equal("Nouveau", result.ElementText);
    }

    [Fact]
    public void ATrailingTagCarriesItsTextToo()
    {
        var result = PointTagParser.ParsePointingCoordinates("Le bouton est là. [POINT:10,20:nouveau|Nouveau]");
        Assert.Equal("Nouveau", result.ElementText);
        Assert.Equal("Le bouton est là.", result.SpokenText);
    }

    [Fact]
    public void NoneStaysNone()
    {
        var result = PointTagParser.ParsePointingCoordinates("[POINT:none] le html est un langage.");
        Assert.Null(result.Coordinate);
        Assert.Equal("", result.ElementText);
    }

    [Fact]
    public void ThePromptAsksForTheLabelInTheAnswersLanguageAndTheExactText()
    {
        var prompt = AskLanePrompts.AskSystemPrompt(false, false, "", "fr");
        Assert.Contains("[POINT:x,y:label|visible text]", prompt);
        Assert.Contains("in the language of your answer", prompt);
        Assert.Contains("never translate or paraphrase it", prompt);
        Assert.Contains("[POINT:412,88:nouveau dossier|Nouveau]", prompt);
        // Every example tag reads with the parser, and the guide's example keeps its marker.
        Assert.Contains($"[POINT:612,88:attach button|Attach File] click the paperclip at the top of your message. {GuidedStepMarker.Marker}", prompt);
    }

    [Fact]
    public void AClickInsideTheGrownRectangleIsOnTarget()
    {
        var bounds = new ScreenRect(1000, 500, 80, 30);
        Assert.IsType<GuidedStepClickCheck.Verdict.OnTarget>(GuidedStepClickCheck.Check(new ScreenPoint(1040, 515), bounds, new ScreenPoint(1010, 505)));
        // On the edge of the 12-point margin (at 150 %: 18 px).
        Assert.IsType<GuidedStepClickCheck.Verdict.OnTarget>(GuidedStepClickCheck.Check(new ScreenPoint(1040, 515), bounds, new ScreenPoint(1098, 515), 1.5));
    }

    [Fact]
    public void AClickOutsideTheRectangleIsOffTargetEvenWhenClose()
    {
        var bounds = new ScreenRect(1000, 500, 80, 30);
        // 60 px from the pointed spot: on target by the old distance rule, off target with the measured rectangle.
        var verdict = GuidedStepClickCheck.Check(new ScreenPoint(1040, 515), bounds, new ScreenPoint(1040, 575));
        Assert.Equal(new GuidedStepClickCheck.Verdict.OffTarget(60), verdict);
    }

    [Fact]
    public void WithoutARectangleTheDistanceRuleStays()
    {
        Assert.IsType<GuidedStepClickCheck.Verdict.OnTarget>(GuidedStepClickCheck.Check(new ScreenPoint(1040, 515), null, new ScreenPoint(1040, 575)));
        Assert.IsType<GuidedStepClickCheck.Verdict.Unknown>(GuidedStepClickCheck.Check(new ScreenPoint(1040, 515), new ScreenRect(0, 0, 10, 10), null));
    }
}

public class GroundingCounterTests
{
    [Fact]
    public void TheCountStartsAgainEachDay()
    {
        var time = new DateTimeOffset(2026, 12, 1, 22, 0, 0, TimeSpan.Zero).ToLocalTime();
        var counter = new OpenClicky.Core.ScreenUnderstanding.GroundingCounter(() => time);
        Assert.Equal(1, counter.Record());
        Assert.Equal(2, counter.Record());
        time = time.AddDays(1);
        Assert.Equal(1, counter.Record());
        Assert.Equal("grounding: 1 call today", OpenClicky.Core.ScreenUnderstanding.GroundingCounter.LogLine(1));
        Assert.Equal("grounding: 3 calls today", OpenClicky.Core.ScreenUnderstanding.GroundingCounter.LogLine(3));
    }
}
