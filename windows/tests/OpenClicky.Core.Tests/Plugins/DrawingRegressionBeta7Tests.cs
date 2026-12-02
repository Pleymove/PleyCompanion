// Correctif P1 de la bêta 7 : une demande de dessin ou d'animation ne doit jamais finir en page HTML brute dans une
// fenêtre de réponse écrite. Ces tests couvrent les huit scénarios demandés par Pierre côté Core (routage, programme
// lu dans la réponse, réponse écrite, historique, export) ; le rendu réel est vérifié par la sonde de la scène
// (windows/scripts/drawstage-probe.mjs) et par la CI Windows (drawstage-video).

using OpenClicky.Core.Answers;
using OpenClicky.Core.Plugins.DrawStage;

namespace OpenClicky.Core.Tests.Plugins;

public partial class DrawingAnswerTests
{
    // MARK: - Les huit scénarios : qui répond

    [Theory]
    [InlineData("Comment fonctionne un moteur à réaction ?")]
    [InlineData("Dessine-moi le cycle de l'eau.")]
    [InlineData("Dessine-moi le cycle de l’eau.")]
    [InlineData("Explique-moi le fonctionnement d'un moteur électrique avec une animation.")]
    [InlineData("Explique-moi le fonctionnement d’un moteur électrique avec une animation.")]
    [InlineData("Montre-moi un modèle 3D d'un moteur à réaction.")]
    [InlineData("Fais-moi un modèle 3D du cœur.")]
    public void TheScenariosOfTheRegressionGoToTheStage(string question) => Assert.True(DrawStageLesson.WantsADrawing(question));

    [Theory]
    [InlineData("Fais-moi une animation du système solaire.")]
    [InlineData("Anime le fonctionnement d'un piston.")]
    [InlineData("Fais une animation qui montre comment pousse une fleur.")]
    [InlineData("Simule la chute d'une balle.")]
    [InlineData("Montre-moi en mouvement comment tourne une éolienne.")]
    public void AnAnimationAskedForGoesToTheStage(string question) => Assert.True(DrawStageLesson.WantsADrawing(question));

    [Theory]
    [InlineData("Comment j'ajoute une animation dans PowerPoint ?")]
    [InlineData("Ajoute une animation à ma diapo.")]
    [InlineData("Mets une transition animée entre les diapos.")]
    [InlineData("Pourquoi l'animation de mon site ne marche plus ?")]
    public void AnimationsInTheirOwnWorkStayOut(string question) => Assert.False(DrawStageLesson.WantsADrawing(question));

    [Fact]
    public void AFollowUpOnTheDrawingStaysWithIt()
    {
        Assert.True(DrawStageLesson.MayBeAFollowUp("Et à quoi sert la turbine ?"));
        Assert.True(DrawStageLesson.MayBeAFollowUp("Montre-le en 3D."));
    }

    [Fact]
    public void TheExportsAreStillAskedFor()
    {
        Assert.Equal(DrawingSaveKind.Animation, DrawStageLesson.SaveRequestKind("Exporte l'animation en HTML"));
        Assert.Equal(DrawingSaveKind.Video, DrawStageLesson.SaveRequestKind("Enregistre la vidéo"));
        Assert.Equal(DrawingSaveKind.Picture, DrawStageLesson.SaveRequestKind("Enregistre l'image"));
        Assert.Equal(DrawingSaveKind.Both, DrawStageLesson.SaveRequestKind("Enregistre-le"));
    }

    [Theory]
    [InlineData("Donne-moi les étapes pour installer Python sur Windows.")]
    [InlineData("Écris-moi une liste de courses pour une raclette.")]
    [InlineData("Écris-moi un e-mail pour décaler la réunion de demain.")]
    public void AClassicWrittenAnswerIsNotADrawing(string question) => Assert.False(DrawStageLesson.WantsADrawing(question));

    // MARK: - Le programme lu dans la réponse

    private const string WebPage = "```html\n<!DOCTYPE html>\n<html><body><canvas id=\"c\"></canvas><script>/* rotor */</script></body></html>\n```";

    [Fact]
    public void AWebPageIsNotTheDrawingsProgram()
    {
        Assert.Equal("", DrawStageLesson.ProgramIn(WebPage));
        Assert.Equal("", DrawStageLesson.ProgramIn("Voici l’animation :\n" + WebPage));
        Assert.Equal("", DrawStageLesson.ProgramIn("```svg\n<svg></svg>\n```"));
        Assert.Equal("", DrawStageLesson.ProgramIn("```css\n.a { color: red }\n```"));
    }

    [Fact]
    public void AWebPageStillBeingWrittenIsNotFedToTheStage() =>
        Assert.Equal("", DrawStageLesson.ProgramIn("```html\n<!DOCTYPE html>\n<html><body><canvas"));

    [Fact]
    public void TheProgramAfterAWebPageIsRead()
    {
        var reply = WebPage + "\nEt en dessin :\n```js\nstep(1); say(\"Le rotor tourne.\")\ndot(1, 1)\n```";
        Assert.Equal("step(1); say(\"Le rotor tourne.\")\ndot(1, 1)\n", DrawStageLesson.ProgramIn(reply));
    }

    [Theory]
    [InlineData("```js\nstep(1)\n```")]
    [InlineData("```javascript\nstep(1)\n```")]
    [InlineData("```\nstep(1)\n```")]
    [InlineData("```JS\nstep(1)\n```")]
    public void AJavaScriptFenceIsTheProgram(string reply) => Assert.Equal("step(1)\n", DrawStageLesson.ProgramIn(reply));

    [Fact]
    public async Task AWebPageReplyIsNotDrawnAndNothingIsFedToTheStage()
    {
        var (result, page, played) = await DrawAsync(Streams(WebPage));
        Assert.False(result.Drew);
        Assert.Empty(played);
        Assert.DoesNotContain("feed", page.Received);
    }

    [Fact]
    public async Task AWebPageReplyIsAskedAgainOnceAndThenDrawn()
    {
        var corrections = new List<string?>();
        var log = new List<string>();
        var writer = DrawingRequestGuard.AskingAgainForAProgram(async (correction, onReplySoFar, token) =>
        {
            corrections.Add(correction);
            var reply = correction is null ? WebPage : TwoBeats;
            onReplySoFar(reply);
            await Task.Yield();
            return reply;
        }, log.Add);
        var (result, page, played) = await DrawAsync(writer);
        Assert.True(result.Drew);
        Assert.Equal(["One.", "Two."], played);
        Assert.Equal(new string?[] { null, DrawingRequestGuard.NotAWebPageCorrection }, corrections);
        Assert.Single(log);
        Assert.Contains("feed", page.Received);
    }

    [Theory]
    [InlineData("NONE")]
    [InlineData(TwoBeats)]
    [InlineData("Je préfère l’expliquer avec des mots.")]
    public async Task AReplyThatIsNotAWebPageIsNotAskedAgain(string first)
    {
        var asked = 0;
        var writer = DrawingRequestGuard.AskingAgainForAProgram((_, _, _) => { asked++; return Task.FromResult(first); }, _ => { });
        Assert.Equal(first, await writer(_ => { }, CancellationToken.None));
        Assert.Equal(1, asked);
    }

    // MARK: - La voie des questions et les réponses écrites

    [Fact]
    public void TheDrawToolHandsTheQuestionToTheStage()
    {
        Assert.True(DrawingRequestGuard.ShouldDrawInstead(true, calledDrawTool: true, "Fais-moi une animation du système solaire", null, ""));
        // Without the stage (switched off, screen withheld), the ask lane answers as before.
        Assert.False(DrawingRequestGuard.ShouldDrawInstead(false, calledDrawTool: true, "Fais-moi une animation du système solaire", null, ""));
        Assert.Equal(DrawingRequestGuard.DrawToolName, (string)DrawingRequestGuard.AnthropicToolDefinition()["name"]!);
    }

    [Fact]
    public void TheStagesToolIsNotTheTeachersOwn()
    {
        // Revue Codex : the Teacher's board keeps its own draw tool (offered while the stage is off); the ask lane must never
        // take a call to it for the stage's.
        Assert.DoesNotContain(DrawingRequestGuard.DrawToolName, OpenClicky.Core.Plugins.Teacher.TeacherPlugin.ToolNames);
    }

    [Fact]
    public void AWebPageInTheWrittenAnswerIsDrawnInstead()
    {
        const string question = "Explique-moi le fonctionnement d’un moteur électrique avec une animation.";
        Assert.True(DrawingRequestGuard.ShouldDrawInstead(true, false, question, WebPage, "C’est à l’écran."));
        Assert.False(DrawingRequestGuard.MayShowWritten(question, WebPage));
        // In the spoken text too.
        Assert.True(DrawingRequestGuard.ShouldDrawInstead(true, false, question, null, "<!DOCTYPE html><html>…"));
    }

    [Theory]
    [InlineData("Écris-moi le code HTML d’une page avec une animation CSS.")]
    [InlineData("Donne-moi un exemple de canvas en JavaScript.")]
    [InlineData("Write the HTML for a landing page.")]
    public void WebCodeAskedForIsStillShown(string question)
    {
        Assert.True(DrawingRequestGuard.AsksForCode(question));
        Assert.False(DrawingRequestGuard.ShouldDrawInstead(true, false, question, WebPage, ""));
        Assert.True(DrawingRequestGuard.MayShowWritten(question, WebPage));
    }

    [Fact]
    public void AClassicMarkdownAnswerIsShownAsBefore()
    {
        const string question = "Donne-moi les étapes pour installer Python sur Windows.";
        const string markdown = "## Installer Python\n\n1. Ouvrez **python.org**\n2. Lancez l’installateur\n\n```powershell\npython --version\n```";
        Assert.False(DrawingRequestGuard.LooksLikeWebPage(markdown));
        Assert.True(DrawingRequestGuard.MayShowWritten(question, markdown));
        Assert.False(DrawingRequestGuard.ShouldDrawInstead(true, false, question, markdown, "Voici les étapes, elles sont à l’écran."));
    }

    [Theory]
    [InlineData("<svg viewBox=\"0 0 10 10\"></svg>")]
    [InlineData("<canvas id=c></canvas>")]
    [InlineData("```HTML\n<p>x</p>\n```")]
    [InlineData("<html>\n<body></body></html>")]
    public void WebPagesAreRecognised(string text) => Assert.True(DrawingRequestGuard.LooksLikeWebPage(text));

    [Theory]
    [InlineData("Le moteur électrique transforme l’électricité en mouvement.")]
    [InlineData("Utilisez la balise de titre avec un `h1`.")]
    [InlineData("a < b et c > d")]
    public void OrdinaryTextIsNotAWebPage(string text) => Assert.False(DrawingRequestGuard.LooksLikeWebPage(text));

    [Fact]
    public void TheDrawingModelNeverReadsAWrittenAnswersCode()
    {
        var withPage = WrittenAnswer.ForHistory("L’animation est à l’écran.", new WrittenAnswer("Moteur électrique", WebPage));
        var history = DrawingRequestGuard.HistoryForDrawing([("Fais une animation d’un moteur", withPage), ("Bonjour", "Bonjour !")]);
        Assert.Equal("L’animation est à l’écran.", history[0].AssistantResponse);
        Assert.Equal("Bonjour !", history[1].AssistantResponse);
        Assert.Equal("", DrawingRequestGuard.SpokenPartForDrawing(WrittenAnswer.ForHistory("", new WrittenAnswer("x", "y"))));
    }

    [Fact]
    public void TheWrittenAnswersPromptKeepsDrawingsOnTheScreen()
    {
        Assert.Contains("Never use it to show a drawing", WrittenAnswer.PromptInstruction);
        Assert.Contains(DrawingRequestGuard.DrawToolName, DrawingRequestGuard.PromptInstruction);
    }
}
