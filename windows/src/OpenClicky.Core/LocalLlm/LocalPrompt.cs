// Pley Local : ce qui change quand c’est un petit modèle sur ce PC qui répond, et ce qu’on dit honnêtement de ses limites.
// Les choix ici suivent les mesures du banc Pley Local (docs/etudes/pley-local.md), pas des intuitions.

using OpenClicky.Core.Answers;

namespace OpenClicky.Core.LocalLlm;

public static class LocalPrompt
{
    /// <summary>
    /// La demande telle qu’envoyée au modèle local. Dans le fil des questions, le prompt, la capture et la liste des éléments
    /// de l’écran ont déjà été choisis pour un petit modèle (LocalAskTurn) ; ici, seule la longueur de la réponse est bornée,
    /// pour toutes les demandes : un petit modèle qui s’emballe sur le processeur ne doit pas bloquer la conversation.
    /// Un serveur démarré sans projecteur d’images (modèle sans vision) refuserait une demande avec image : les captures
    /// sont alors retirées, et le modèle répond avec le texte de la question, dont la liste des éléments de l’écran.
    /// </summary>
    public static AnswerRequest Adapt(AnswerRequest request, bool seesImages = true)
    {
        var adapted = request.Copy();
        adapted.MaxTokens = Math.Min(request.MaxTokens, MaximumAnswerTokens);
        if (!seesImages) adapted.Images = [];
        return adapted;
    }

    /// <summary>
    /// Plafond d’une réponse locale (une réponse parlée en fait rarement plus de 150). Relevé de 768 à 1 536 avec la suite de
    /// conversation et le mode écrit (15 décembre 2026) : une explication développée tenait mal en 768 jetons.
    /// </summary>
    public const int MaximumAnswerTokens = 1536;

    /// <summary>Ce que l’assistant local fait moins bien, montré sur la page Fournisseurs IA et à l’accueil.</summary>
    public static IReadOnlyList<string> Limits(LocalLlmModel? model) =>
    [
        "Les réponses sont plus courtes et moins sûres qu’avec Claude ou GPT : vérifiez les informations importantes.",
        "Sur le processeur, une question sur l’écran peut prendre plusieurs secondes de plus qu’une question simple.",
        model?.SeesImages == false
            ? "Ce modèle ne voit pas les images : il lit seulement le texte de l’écran (OCR et accessibilité de Windows)."
            : "Le pointage s’appuie sur le texte visible de l’écran : il est moins précis sur une icône sans texte.",
        "Les dessins explicatifs, la rédaction longue et les tâches en plusieurs étapes dépassent souvent un petit modèle local.",
        "Aucun service payant ne prend le relais en cas d’échec, sauf le secours que vous avez vous-même choisi.",
    ];
}
