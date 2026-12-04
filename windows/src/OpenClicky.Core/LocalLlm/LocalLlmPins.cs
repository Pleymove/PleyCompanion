// Pley Local : les modèles proposés, chacun épinglé à un commit Hugging Face avec sa taille, son SHA-256 et les mesures
// du banc Pley Local. La liste reste vide tant que le banc n’a pas mesuré les candidats : aucun modèle n’est proposé
// sur la foi des chiffres de son éditeur (docs/etudes/pley-local.md).

namespace OpenClicky.Core.LocalLlm;

internal static class LocalLlmPins
{
    public static IReadOnlyList<LocalLlmModel> Models { get; } = [];
}
