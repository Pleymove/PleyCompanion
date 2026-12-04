// Le récapitulatif de la dernière étape : ce qui fonctionne déjà, et ce qui peut encore être configuré, chaque ligne
// avec son bouton. Il se calcule à partir de ce qui est réellement installé ou configuré (OnboardingCapabilities),
// jamais à partir de ce que la personne a seulement regardé. Rien n’y est obligatoire : la fin de l’accueil n’attend
// aucune configuration.

namespace OpenClicky.Core.Onboarding;

/// <summary>Ce qui est réellement prêt sur ce PC au moment du récapitulatif.</summary>
public sealed record OnboardingCapabilities(
    bool HasVoiceModel,
    bool HasProvider,
    bool HasObsidianVault,
    bool HasSync,
    bool HasNotes);

/// <summary>Ce que le bouton d’une ligne ouvre.</summary>
public enum OnboardingRecapAction
{
    None,
    OpenLauncher,
    OpenNotes,
    SetUpVoice,
    SetUpProvider,
    SetUpObsidian,
    SetUpSync,
}

/// <param name="Ready">True : « Prêt » ; false : « À configurer », avec le bouton.</param>
/// <param name="Achieved">L’exercice de l’accueil a réussi pour cette fonction (une petite coche en plus).</param>
public sealed record OnboardingRecapItem(
    string Title,
    string Detail,
    bool Ready,
    bool Achieved,
    string ActionLabel,
    OnboardingRecapAction Action);

public static class OnboardingRecap
{
    public static IReadOnlyList<OnboardingRecapItem> Build(OnboardingCapabilities capabilities, Func<OnboardingStep, bool> achieved) =>
    [
        new("Launcher", "Alt + Espace : applications, fichiers, calculatrice, liens rapides, extraits et presse-papiers.",
            true, achieved(OnboardingStep.Launcher), "Ouvrir", OnboardingRecapAction.OpenLauncher),
        new("Pley Notes", capabilities.HasNotes ? "Vos notes flottantes, sur ce PC." : "Des notes flottantes, sur ce PC, sans compte.",
            true, achieved(OnboardingStep.Notes), capabilities.HasNotes ? "Mes notes" : "Créer une note", OnboardingRecapAction.OpenNotes),
        capabilities.HasVoiceModel
            ? new("Dictée locale", "Un modèle vocal est installé : maintenez la touche de dictée et parlez.",
                true, achieved(OnboardingStep.Voice), "", OnboardingRecapAction.None)
            : new("Dictée locale", "Téléchargez un modèle vocal pour dicter dans toutes vos applications, sans rien envoyer.",
                false, false, "Télécharger un modèle", OnboardingRecapAction.SetUpVoice),
        capabilities.HasProvider
            ? new("Assistant IA", "Un fournisseur est configuré : questions, écran, curseur, dessins et rédaction.",
                true, achieved(OnboardingStep.Ai), "", OnboardingRecapAction.None)
            : new("Assistant IA", "Connectez un fournisseur IA : les fonctions de l’assistant seront disponibles aussitôt.",
                false, false, "Connecter un fournisseur", OnboardingRecapAction.SetUpProvider),
        capabilities.HasObsidianVault
            ? new("Obsidian", "Votre coffre est connecté : notes, tâches et mémoire en Markdown.",
                true, achieved(OnboardingStep.Memory), "", OnboardingRecapAction.None)
            : new("Obsidian", "Facultatif : donnez une mémoire à votre assistant et rangez notes et tâches dans un coffre.",
                false, false, "Configurer Obsidian", OnboardingRecapAction.SetUpObsidian),
        capabilities.HasSync
            ? new("Pley Sync", "Vos données se synchronisent entre vos PC, chiffrées.",
                true, false, "", OnboardingRecapAction.None)
            : new("Pley Sync", "Facultatif : synchronisez vos données entre vos PC, chiffrées, sans compte.",
                false, false, "Configurer Pley Sync", OnboardingRecapAction.SetUpSync),
    ];
}
