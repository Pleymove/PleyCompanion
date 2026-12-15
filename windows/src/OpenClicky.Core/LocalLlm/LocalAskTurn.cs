// Pley Local : la question telle qu’un petit modèle sur ce PC la reçoit. Le banc Pley Local (docs/etudes/pley-local.md,
// section 4) a montré trois choses, d’où les trois règles de ce fichier :
// - le prompt complet de l’application (9,6 ko) fait échouer la plupart des petits modèles sur les actions rapides,
//   alors que le prompt compact ci-dessous les réussit (Qwen3.5 9B : 3/10 contre 10/10) ;
// - aucun petit modèle ne donne de bonnes coordonnées à partir de la seule image (0 à 1 élément sur 9), alors qu’avec la
//   liste des éléments lus par l’accessibilité de Windows et l’OCR, ils en montrent jusqu’à 9 sur 9 ;
// - le prompt système et les outils coûtent de 20 s à plus de 2 min à lire sur un processeur : il reste identique d’une
//   question à l’autre (le serveur le garde en cache), et ce qui change (souvenirs, texte à réécrire, écran masqué) va dans
//   la question.

using OpenClicky.Core.Answers;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.LocalLlm;

public static class LocalAskTurn
{
    /// <summary>Le prompt système mesuré par le banc, mot pour mot (COMPACT_PROMPT de banc.py).</summary>
    public const string BenchPrompt =
        "Tu es Pley, l'assistant vocal de PleyCompanion sur ce PC Windows. Réponds toujours en français, en une ou deux phrases courtes "
        + "faites pour être lues à voix haute : pas de liste, pas de Markdown, pas d'emoji.\n"
        + "Si la question concerne l'écran, regarde la capture. Pour montrer un élément, commence ta réponse par "
        + "[POINT:x,y:nom court|texte exact affiché] où x et y sont les coordonnées en pixels du centre de l'élément dans la capture "
        + "(origine en haut à gauche). Si montrer n'aide pas, commence par [POINT:none].\n"
        + "Quand on te demande d'ouvrir une application, un site ou un dossier, de chercher sur le web ou un fichier, de régler le volume, "
        + "de contrôler la musique ou de faire défiler, appelle l'outil correspondant au lieu d'expliquer.";

    /// <summary>
    /// Ajouté après le test de Pierre sur la beta.12 (15 décembre 2026) : le banc mesurait des questions isolées, et le
    /// modèle répondait bien à une question mais sans suite dans les idées et toujours très court. L’historique (10 derniers
    /// échanges) était bien transmis : c’est la consigne « une ou deux phrases courtes » qui l’emportait sur la conversation.
    /// Ces lignes ne touchent ni au pointage ni aux outils mesurés par le banc, et restent fixes (cache du serveur).
    /// </summary>
    public const string ConversationLines =
        "\nLes messages précédents sont la suite de cette conversation : appuie-toi dessus (« et pour… », « continue », « pourquoi ? ») "
        + "sans redemander ce qui a déjà été dit. Les phrases courtes valent pour une question simple ; quand on te demande d'expliquer, "
        + "de détailler ou de continuer, développe en plusieurs phrases.";

    /// <summary>Le prompt système de l’assistant local : celui du banc, puis la suite de la conversation.</summary>
    public const string SystemPrompt = BenchPrompt + ConversationLines;

    /// <summary>Consigne de la question quand la réponse s’affiche à l’écran au lieu d’être lue (mode écrit).</summary>
    public const string WrittenAnswerInstruction =
        "Cette réponse s'affiche à l'écran au lieu d'être lue à voix haute : développe autant que la question le demande, "
        + "le Markdown et une courte liste sont permis.";

    /// <summary>Au plus autant d’éléments dans la liste : au-delà, la lecture coûte plus qu’elle n’aide.</summary>
    public const int MaximumElements = 80;

    /// <summary>Un nom d’élément est coupé à cette longueur (comme dans le banc).</summary>
    public const int MaximumNameLength = 60;

    /// <summary>Le temps laissé à l’accessibilité et à l’OCR avant d’envoyer la question sans la liste.</summary>
    public static readonly TimeSpan ElementsBudget = TimeSpan.FromSeconds(2.5);

    /// <summary>Vrai quand c’est l’assistant local qui répond à cette question.</summary>
    public static bool AnswersLocally(AnswerSource? answeringSource) => answeringSource == AnswerSource.PleyLocal;

    /// <summary>
    /// Les écrans auxquels se rapportent les coordonnées de la réponse locale. Le modèle local ne voit qu’une capture (la
    /// zone marquée, sinon l’écran du pointeur) et son prompt ne parle pas de numéro d’écran : ses coordonnées sont celles
    /// de cette capture, même si le pointeur est passé sur un autre écran depuis (revue Codex, PR #92). Sans capture
    /// envoyée, les écrans habituels.
    /// </summary>
    public static IReadOnlyList<Platform.CompanionScreenCapture> AnswerCaptures(IReadOnlyList<Platform.CompanionScreenCapture> screenCaptures,
                                                                                Platform.CompanionScreenCapture? sentCapture, bool sentAnImage) =>
        sentAnImage && sentCapture is not null ? [sentCapture with { IsCursorScreen = true }] : screenCaptures;

    /// <summary>
    /// La question envoyée : ce qui a été dit (avec ses lignes de contexte), puis la liste des éléments de l’écran quand elle
    /// a pu être lue, puis les consignes qui changent d’une question à l’autre (souvenirs, texte à réécrire, écran masqué).
    /// </summary>
    public static string UserPrompt(string askUserPrompt, string? elementsBlock, string variableInstructions)
    {
        var parts = new List<string> { askUserPrompt.TrimEnd() };
        if (!string.IsNullOrWhiteSpace(elementsBlock)) parts.Add(elementsBlock.Trim());
        if (!string.IsNullOrWhiteSpace(variableInstructions)) parts.Add("[Consignes pour cette question : " + variableInstructions.Trim() + "]");
        return string.Join("\n\n", parts);
    }

    /// <summary>
    /// La liste des éléments de la capture, dans le format mesuré par le banc : les contrôles de la fenêtre au premier plan
    /// (accessibilité de Windows), puis les lignes de texte lues par l’OCR qui ne sont dans aucun contrôle, dans l’ordre de
    /// lecture. Null quand il n’y a rien à lister.
    /// </summary>
    public static string? ElementsBlock(IReadOnlyList<AccessibleElementCandidate> controls, IReadOnlyList<ScreenTextLine> textLines,
                                        int screenshotWidth, int screenshotHeight)
    {
        var elements = new List<(string Role, string Name, ScreenPoint Center)>();
        var controlBounds = new List<ScreenRect>();
        foreach (var control in controls)
        {
            var name = Clean(control.Title);
            if (name.Length == 0) continue;
            elements.Add((RoleName(control.Role), name, control.Center));
            if (control.Bounds is { IsEmpty: false } bounds) controlBounds.Add(bounds);
        }
        foreach (var line in textLines)
        {
            var name = Clean(line.Text);
            if (name.Length < 2) continue;
            var center = line.Box.Center;
            if (controlBounds.Any(bounds => bounds.Contains(center))) continue;
            elements.Add(("texte", name, center));
        }
        var listed = elements
            .Where(element => element.Center.X >= 0 && element.Center.Y >= 0 && element.Center.X <= screenshotWidth && element.Center.Y <= screenshotHeight)
            .DistinctBy(element => (element.Name.ToLowerInvariant(), (int)Math.Round(element.Center.X / 8), (int)Math.Round(element.Center.Y / 8)))
            .OrderBy(element => Math.Round(element.Center.Y / 12))
            .ThenBy(element => element.Center.X)
            .Take(MaximumElements)
            .ToList();
        if (listed.Count == 0) return null;
        var lines = listed.Select((element, index) =>
            $"{index + 1}. {element.Role} « {element.Name} » centre ({(int)Math.Round(element.Center.X)},{(int)Math.Round(element.Center.Y)})");
        return $"[Éléments de l'écran lus par l'accessibilité Windows et l'OCR, coordonnées en pixels de la capture {screenshotWidth}x{screenshotHeight} :\n"
            + string.Join("\n", lines) + "]";
    }

    /// <summary>
    /// Lit l’accessibilité et l’OCR de la capture en même temps, et rend la liste si elle est prête dans
    /// <see cref="ElementsBudget"/> (ou <paramref name="budget"/>) ; sinon null, et la question part sans elle. Une lecture
    /// qui échoue compte comme vide : la question ne doit jamais attendre ni échouer à cause d’elle.
    /// </summary>
    public static async Task<string?> ReadElementsAsync(
        Func<CancellationToken, Task<IReadOnlyList<AccessibleElementCandidate>>>? readControls,
        Func<CancellationToken, Task<IReadOnlyList<ScreenTextLine>>>? readText,
        int screenshotWidth, int screenshotHeight, TimeSpan? budget = null, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(budget ?? ElementsBudget);
        var controls = Safely(readControls, timeout.Token);
        var text = Safely(readText, timeout.Token);
        var controlsRead = await controls.ConfigureAwait(false);
        var textRead = await text.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return ElementsBlock(controlsRead, textRead, screenshotWidth, screenshotHeight);
    }

    private static async Task<IReadOnlyList<T>> Safely<T>(Func<CancellationToken, Task<IReadOnlyList<T>>>? read, CancellationToken cancellationToken)
    {
        if (read is null) return [];
        try
        {
            var reading = read(cancellationToken);
            var finished = await Task.WhenAny(reading, Task.Delay(Timeout.Infinite, cancellationToken)).ConfigureAwait(false);
            if (finished != reading)
            {
                _ = reading.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
                return [];
            }
            return await reading.ConfigureAwait(false);
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static string Clean(string? text)
    {
        var flat = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        flat = flat.Replace('«', '"').Replace('»', '"');
        return flat.Length <= MaximumNameLength ? flat : flat[..MaximumNameLength];
    }

    /// <summary>Le type de contrôle de l’accessibilité, dit en français court.</summary>
    public static string RoleName(string? role) => (role ?? "").Trim().ToLowerInvariant() switch
    {
        "button" or "splitbutton" or "bouton" => "bouton",
        "hyperlink" or "link" or "lien" => "lien",
        "menuitem" or "menu" => "menu",
        "tabitem" or "tab" => "onglet",
        "edit" or "document" or "field" => "champ",
        "checkbox" => "case à cocher",
        "radiobutton" => "bouton radio",
        "combobox" => "liste déroulante",
        "listitem" or "treeitem" or "dataitem" => "élément de liste",
        "image" => "image",
        "header" or "headeritem" => "en-tête",
        "text" or "texte" => "texte",
        "" => "élément",
        var other => other,
    };
}
