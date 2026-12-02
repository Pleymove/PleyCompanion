//
//  DrawingRequestGuard.cs
//  PleyCompanion (Windows; no Swift twin)
//
//  Correctif P1 de la bêta 7 (régression Draw & Explain). Depuis les réponses écrites (bêta 6, outil
//  show_written_answer), une demande de dessin ou d'animation qui n'arrivait pas jusqu'à la scène de dessin
//  (formulation que les listes de mots ne connaissaient pas, programme du modèle écrit en HTML au lieu du langage
//  de dessin, historique qui contenait déjà une page HTML) finissait dans la voie des questions, où le seul moyen
//  « visuel » offert au modèle était la fenêtre de réponse écrite : il y écrivait une page HTML d'animation, affichée
//  comme du code brut. Ce fichier rassemble les règles pures qui l'empêchent :
//
//  - la voie des questions propose au modèle l'outil draw_on_stage (distinct de l’outil draw_on_screen du tableau du Teacher) quand la scène de dessin est active : l'appeler
//    confie la question à la scène (le dessin se trace et s'anime pendant que la voix l'explique) ;
//  - une réponse écrite qui n'est qu'une page web de dessin ou d'animation (HTML, SVG, canvas, script), alors que la
//    personne n'a pas demandé de code, n'est jamais affichée : la scène dessine la question à la place ;
//  - l'historique envoyé au modèle de dessin ne contient pas les réponses écrites (leur code ne doit pas servir
//    d'exemple au programme) ;
//  - une réponse du modèle de dessin écrite en HTML est redemandée une fois dans le langage de dessin.
//
//  L'export HTML reste un export : le bouton « Animation » de la scène écrit un vrai fichier .html autonome
//  (DrawingAnimationExport), il ne remplace jamais le dessin à l'écran. Tests : DrawingRequestGuardTests.
//

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.Plugins.DrawStage;

public static partial class DrawingRequestGuard
{
    /// <summary>L'outil que la voie des questions propose au modèle quand la scène de dessin est active.</summary>
    public const string DrawToolName = "draw_on_stage";

    public static JsonObject AnthropicToolDefinition() => new()
    {
        ["name"] = DrawToolName,
        ["description"] =
            "Draw and animate the answer on the user's screen with PleyCompanion's drawing stage: a hand-drawn diagram, a schema, "
            + "an animation or a 3D model that builds up step by step while its own voice explains it, and that the user can turn, "
            + "click and ask about. Call it whenever they ask for a drawing, a diagram, a schema, an animation, a simulation or a "
            + "3D model, or when a picture explains the answer best. It takes no input: the stage reads their question itself.",
        ["input_schema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject(),
        },
    };

    /// <summary>Ajouté au prompt de la voie des questions quand la scène de dessin est active.</summary>
    public const string PromptInstruction =
        "drawings: PleyCompanion draws on the user's screen with its drawing stage. when they ask for a drawing, a diagram, a schema, "
        + "an animation, a simulation or a 3D model, or a picture would explain the answer best, call " + DrawToolName + " and say nothing "
        + "else: the drawing appears and its own voice explains it. never write HTML, SVG, canvas or JavaScript code to show a drawing "
        + "or an animation, and never put such code in show_written_answer, unless they asked for the code itself.";

    /// <summary>La phrase ajoutée à la demande au modèle de dessin quand sa première réponse était une page web.</summary>
    public const string NotAWebPageCorrection =
        "Your reply was a web page (HTML, SVG or CSS). The stage does not run web pages: answer again as one ```js program "
        + "in the drawing language described above (step(), say(), the drawing calls), with no HTML at all.";

    /// <summary>
    /// The drawing's reply writer, asked once more when its reply is a web page instead of a program: <paramref name="ask"/>
    /// gets null the first time, then <see cref="NotAWebPageCorrection"/> to add to the question. A reply with a program, or
    /// one that isn't a web page (NONE, prose), is kept as it is.
    /// </summary>
    public static Func<Action<string>, CancellationToken, Task<string>> AskingAgainForAProgram(
        Func<string?, Action<string>, CancellationToken, Task<string>> ask, Action<string> log) => async (onReplySoFar, token) =>
    {
        var reply = await ask(null, onReplySoFar, token).ConfigureAwait(false);
        if (DrawStageLesson.ProgramIn(reply).Trim().Length > 0 || !LooksLikeWebPage(reply)) return reply;
        log("the reply was a web page, not a program; asking again for the drawing's program");
        return await ask(NotAWebPageCorrection, onReplySoFar, token).ConfigureAwait(false);
    };

    /// <summary>Said when the stage was asked to draw an answer and could not (no program, a page that did not load).</summary>
    public static string StageFailedSentence(string languageCode) => languageCode == "fr"
        ? "Je n’ai pas réussi à dessiner cette réponse. Redemandez-moi dans un instant."
        : "I couldn't draw that answer. Please ask me again in a moment.";

    /// <summary>Whether <paramref name="text"/> is (or holds) a web page or drawing code: an HTML document, a ```html, ```svg
    /// or ```css block, an &lt;svg&gt;, &lt;canvas&gt; or &lt;script&gt; element.</summary>
    public static bool LooksLikeWebPage(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return WebFence().IsMatch(text) || WebElement().IsMatch(text);
    }

    /// <summary>Whether the person asked for code (« écris le code HTML de… », "the HTML for…") rather than a drawing: then a
    /// web page in the written answer is what they wanted.</summary>
    public static bool AsksForCode(string question)
    {
        var text = DrawStageFrench.Words(question);
        return ContainsAny(text, " code ", " html ", " css ", " svg ", " javascript ", " js ", " script ", " page web ", " site web ",
            " webpage ", " web page ", " fichier html ", " balise ", " balises ", " tag ", " tags ", " canvas ", " p5 ", " three js ",
            " threejs ", " react ", " programmer ", " coder ");
    }

    /// <summary>
    /// Whether the ask lane's answer must go to the drawing stage instead of being shown: the model called
    /// <see cref="DrawToolName"/>, or it wrote a web page of a drawing or an animation (in its written answer or in its spoken
    /// text) although the person did not ask for code. Only when the stage can draw.
    /// </summary>
    public static bool ShouldDrawInstead(bool stageCanDraw, bool calledDrawTool, string question, string? writtenMarkdown, string spokenText)
    {
        if (!stageCanDraw) return false;
        if (calledDrawTool) return true;
        if (AsksForCode(question)) return false;
        return LooksLikeWebPage(writtenMarkdown) || LooksLikeWebPage(spokenText);
    }

    /// <summary>
    /// Whether a written answer may be shown: never a web page of a drawing or an animation that the person did not ask for
    /// as code (it would show raw HTML in the answer window). The drawing stage draws such a question instead; when it can't,
    /// the spoken answer stays.
    /// </summary>
    public static bool MayShowWritten(string question, string? writtenMarkdown) =>
        writtenMarkdown is null || AsksForCode(question) || !LooksLikeWebPage(writtenMarkdown);

    /// <summary>What the drawing model reads of an earlier answer: only what was said. A written answer (its Markdown, its code)
    /// is left out, so a page of HTML shown earlier is never taken as the way to answer.</summary>
    public static string SpokenPartForDrawing(string assistantResponse)
    {
        var marker = assistantResponse.IndexOf(Answers.WrittenAnswer.HistoryMarker, StringComparison.Ordinal);
        return marker < 0 ? assistantResponse : assistantResponse[..marker].TrimEnd();
    }

    /// <summary>The conversation as the drawing model reads it (<see cref="SpokenPartForDrawing"/>).</summary>
    public static IReadOnlyList<(string UserTranscript, string AssistantResponse)> HistoryForDrawing(
        IEnumerable<(string UserTranscript, string AssistantResponse)> history) =>
        history.Select(entry => (entry.UserTranscript, SpokenPartForDrawing(entry.AssistantResponse))).ToList();

    private static bool ContainsAny(string text, params string[] words) => words.Any(word => text.Contains(word, StringComparison.Ordinal));

    [GeneratedRegex(@"```[ \t]*(html|htm|xhtml|svg|css|xml)\b", RegexOptions.IgnoreCase)]
    private static partial Regex WebFence();

    [GeneratedRegex(@"<!doctype\s+html|<html[\s>]|<svg[\s>]|<canvas[\s>]|<script[\s>]|<style[\s>]|<body[\s>]", RegexOptions.IgnoreCase)]
    private static partial Regex WebElement();
}
