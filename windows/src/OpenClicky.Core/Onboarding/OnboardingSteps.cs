// L’accueil de PleyCompanion (0.14, refonte du 4 décembre 2026) : ses étapes, ses visites, et l’ordre du parcours.
//
// Sept étapes, toujours dans cet ordre :
//   1. Bienvenue                       (Welcome)  – cadre de l’accueil
//   2. Trouvez tout instantanément      (Launcher) – défi « Découvrir Pley » dans Alt + Espace
//   3. Parlez au lieu de taper          (Voice)    – modèle vocal et essai de dictée (mission D)
//   4. Gardez vos idées à portée de main (Notes)   – une vraie note Pley Notes
//   5. Une IA qui vous accompagne       (Ai)       – fournisseur IA et essai réel (mission E)
//   6. Donnez une mémoire à votre assistant (Memory) – Obsidian et mini-accueil dédié (mission F)
//   7. Vous êtes prêt                  (Finish)   – récapitulatif
//
// Quatre visites peuvent être relancées une à une (paramètres, suggestions) : la présentation générale (tout), la visite
// IA (étape 5 seule), la visite Obsidian (étape 6 seule) et la visite de la dictée (étape 3 seule).
//
// Les identifiants (RawValue) sont écrits dans les préférences : ne jamais les renommer. Les identifiants de l’accueil
// précédent (13 étapes, 0.14.0-beta.5 et beta.6) se lisent encore : StepFromRaw les ramène à l’étape qui les remplace,
// pour qu’un accueil interrompu reprenne au bon endroit après la mise à jour.

namespace OpenClicky.Core.Onboarding;

/// <summary>Les étapes de l’accueil, dans l’ordre où elles se présentent.</summary>
public enum OnboardingStep
{
    Welcome,
    Launcher,
    Voice,
    Notes,
    Ai,
    Memory,
    Finish,
}

/// <summary>Les visites que la personne peut relancer une à une.</summary>
public enum OnboardingTour
{
    /// <summary>La présentation générale : toutes les étapes.</summary>
    General,
    /// <summary>La visite IA : l’étape « Une IA qui vous accompagne » seule.</summary>
    Ai,
    /// <summary>La visite Obsidian : l’étape « Donnez une mémoire à votre assistant » seule.</summary>
    Obsidian,
    /// <summary>La visite de la dictée : l’étape « Parlez au lieu de taper » seule (après l’installation d’un modèle vocal).</summary>
    Voice,
}

public static class OnboardingSteps
{
    /// <summary>Toutes les étapes de la présentation générale.</summary>
    public static IReadOnlyList<OnboardingStep> All { get; } = Enum.GetValues<OnboardingStep>();

    /// <summary>Les étapes qu’on peut passer : toutes sauf la bienvenue et la fin.</summary>
    public static bool IsOptional(OnboardingStep step) => step is not (OnboardingStep.Welcome or OnboardingStep.Finish);

    /// <summary>Les étapes d’une visite, dans l’ordre.</summary>
    public static IReadOnlyList<OnboardingStep> Plan(OnboardingTour tour) => tour switch
    {
        OnboardingTour.Ai => [OnboardingStep.Ai],
        OnboardingTour.Obsidian => [OnboardingStep.Memory],
        OnboardingTour.Voice => [OnboardingStep.Voice],
        _ => All,
    };

    /// <summary>Le nom court de l’étape, pour l’indicateur de progression et le récapitulatif.</summary>
    public static string ShortName(OnboardingStep step) => step switch
    {
        OnboardingStep.Welcome => "Bienvenue",
        OnboardingStep.Launcher => "Launcher",
        OnboardingStep.Voice => "Dictée",
        OnboardingStep.Notes => "Notes",
        OnboardingStep.Ai => "IA",
        OnboardingStep.Memory => "Mémoire",
        _ => "Terminé",
    };

    public static string RawValue(OnboardingStep step) => step switch
    {
        OnboardingStep.Welcome => "welcome",
        OnboardingStep.Launcher => "launcher",
        OnboardingStep.Voice => "voice",
        OnboardingStep.Notes => "notes",
        OnboardingStep.Ai => "ai",
        OnboardingStep.Memory => "memory",
        _ => "finish",
    };

    /// <summary>L’étape enregistrée ; les identifiants de l’accueil précédent sont ramenés à l’étape qui les remplace.</summary>
    public static OnboardingStep? StepFromRaw(string? raw) => raw switch
    {
        "welcome" => OnboardingStep.Welcome,
        "launcher" or "raycastImport" => OnboardingStep.Launcher,
        "voice" or "hardware" or "voiceModels" or "microphone" => OnboardingStep.Voice,
        "notes" => OnboardingStep.Notes,
        "ai" or "provider" or "assistant" or "cursor" => OnboardingStep.Ai,
        "memory" or "obsidian" or "sync" => OnboardingStep.Memory,
        "finish" or "privacy" => OnboardingStep.Finish,
        _ => null,
    };

    public static string RawValue(OnboardingTour tour) => tour switch
    {
        OnboardingTour.Ai => "ai",
        OnboardingTour.Obsidian => "obsidian",
        OnboardingTour.Voice => "voice",
        _ => "general",
    };

    /// <summary>La visite enregistrée ; absente ou inconnue (accueil précédent) : la présentation générale.</summary>
    public static OnboardingTour TourFromRaw(string? raw) => raw switch
    {
        "ai" => OnboardingTour.Ai,
        "obsidian" => OnboardingTour.Obsidian,
        "voice" => OnboardingTour.Voice,
        _ => OnboardingTour.General,
    };
}
