// Ce que montre l’étape « Parlez au lieu de taper » de l’accueil (0.14, mission D), selon l’état du PC.
//
// - Un modèle de dictée local qui comprend le français est déjà prêt : pas de téléchargement, l’essai est proposé tout
//   de suite. Si ce n’est pas Voxtral, Voxtral reste proposé en option, jamais imposé.
// - Sinon Voxtral Mini 4B Realtime (le modèle recommandé) est proposé, avec sa taille, la place nécessaire et l’avis
//   sur le matériel. Si le PC ne peut pas le faire tourner, l’étape l’explique et propose un modèle plus léger, sans
//   rien changer en silence : la personne choisit.
// - L’essai n’est proposé que lorsqu’un modèle est prêt (jamais d’exercice dont les prérequis manquent).
// - Tout reste facultatif : l’accueil continue sans modèle vocal.

namespace OpenClicky.Core.Onboarding.Voice;

/// <summary>La dictée telle qu’elle est réglée maintenant.</summary>
/// <param name="IsReady">Un modèle local installé, ou un service configuré, que la dictée peut utiliser tout de suite.</param>
/// <param name="HearsFrench">Le modèle comprend le français (Moonshine, livré avec l’application, n’entend que l’anglais).</param>
/// <param name="IsStreaming">Les mots arrivent pendant la dictée (Voxtral Realtime), pas seulement au relâchement.</param>
public sealed record CurrentDictation(string? ModelId, string Name, bool IsLocal, bool IsReady, bool HearsFrench, bool IsStreaming)
{
    public bool CanPractice => IsReady && HearsFrench;
}

public enum VoiceHardwareVerdict
{
    Comfortable,
    Tight,
    Insufficient,
    Unknown,
}

/// <summary>L’avis sur le matériel pour le modèle recommandé (mémoire, carte graphique, disque).</summary>
public sealed record VoiceHardwareAdvice(VoiceHardwareVerdict Verdict, bool DiskIsEnough, string Summary);

public enum VoiceStepStage
{
    /// <summary>Un modèle est prêt : l’essai est proposé.</summary>
    Ready,
    /// <summary>Le modèle recommandé est proposé au téléchargement.</summary>
    Offer,
    /// <summary>Un modèle se télécharge.</summary>
    Downloading,
    /// <summary>Téléchargé : vérification et installation.</summary>
    Installing,
    /// <summary>Le téléchargement a échoué (il peut reprendre).</summary>
    Failed,
    /// <summary>Le PC ne peut pas faire tourner le modèle recommandé : une alternative plus légère est proposée.</summary>
    TooWeak,
}

/// <param name="Model">Le modèle dont la carte est montrée (téléchargement, progression), null quand rien n’est à télécharger.</param>
/// <param name="Alternative">Le modèle plus léger proposé à côté, null s’il n’y a pas lieu.</param>
/// <param name="CanDownload">Faux quand la place manque : le bouton Télécharger est grisé et le détail dit pourquoi.</param>
/// <param name="SuggestRecommended">Voxtral peut être proposé en option (un autre modèle est déjà prêt).</param>
public sealed record VoiceStepPlan(
    VoiceStepStage Stage,
    string Headline,
    string Detail,
    OnboardingVoiceModel? Model,
    OnboardingVoiceModel? Alternative,
    bool CanDownload,
    bool CanPractice,
    bool SuggestRecommended);

public static class VoiceStepPlanner
{
    public static VoiceStepPlan Decide(OnboardingVoiceModel? recommended, OnboardingVoiceModel? lighter, CurrentDictation current,
        VoiceHardwareAdvice? advice)
    {
        // Un téléchargement en cours (ou qui vient d’échouer) passe avant tout : c’est ce que la personne a demandé.
        foreach (var model in new[] { recommended, lighter })
        {
            if (model is null) continue;
            if (model.Phase == OnboardingModelPhase.Downloading)
                return new(VoiceStepStage.Downloading, $"Téléchargement de {model.Name}…",
                    "Vous pouvez continuer la visite pendant ce temps : le modèle s’installera tout seul, puis deviendra celui de la dictée.",
                    model, null, true, current.CanPractice, false);
            if (model.Phase == OnboardingModelPhase.Unpacking)
                return new(VoiceStepStage.Installing, $"Vérification de {model.Name}…",
                    "Le fichier est contrôlé (taille et empreinte SHA-256) avant d’être installé.",
                    model, null, true, current.CanPractice, false);
            if (model.Phase == OnboardingModelPhase.Failed)
                return new(VoiceStepStage.Failed, "Le téléchargement s’est interrompu",
                    Failure(model.Error) + " Ce qui a déjà été reçu est gardé : le téléchargement reprendra là où il s’est arrêté.",
                    model, null, advice?.DiskIsEnough != false, current.CanPractice, false);
        }

        if (recommended is { IsInstalled: true })
        {
            var inUse = recommended.IsSelected || current.ModelId == recommended.Id;
            return new(VoiceStepStage.Ready, inUse ? $"{recommended.Name} est prêt" : $"{recommended.Name} est installé",
                inUse
                    ? "Le modèle recommandé est installé sur ce PC : rien à télécharger. Essayez-le ci-dessous."
                    : $"Il est déjà sur ce PC, mais la dictée utilise {current.Name}. Vous pouvez passer à {recommended.Name} en un clic, ou garder votre choix.",
                inUse ? null : recommended, null, true, inUse || current.CanPractice, false);
        }

        if (current.CanPractice && current.IsLocal)
        {
            return new(VoiceStepStage.Ready, $"{current.Name} est déjà prêt",
                recommended is null
                    ? "Un modèle de dictée local est installé : rien à télécharger. Essayez-le ci-dessous."
                    : $"Un modèle de dictée local est déjà installé : rien à télécharger. {recommended.Name}, notre modèle recommandé, écrit les mots pendant que vous parlez ; vous pouvez l’ajouter si vous le souhaitez.",
                null, null, true, true, recommended is not null);
        }

        if (current.CanPractice)
        {
            // Un service en ligne configuré : il fonctionne, mais le son quitte le PC. Voxtral reste proposé.
            return new(VoiceStepStage.Ready, $"La dictée utilise {current.Name}",
                "La dictée fonctionne déjà avec ce service en ligne. Pour une dictée entièrement locale, sans envoyer votre voix, vous pouvez ajouter le modèle recommandé.",
                null, null, true, true, recommended is not null);
        }

        if (lighter is { IsInstalled: true })
        {
            // Le modèle léger est déjà sur le PC, mais la dictée ne s’en sert pas (Moonshine, service non configuré) :
            // on propose de l’utiliser, jamais de le retélécharger. Le choix reste explicite.
            var offerRecommended = recommended is not null && advice is not { Verdict: VoiceHardwareVerdict.Insufficient };
            return new(VoiceStepStage.Ready, $"{lighter.Name} est déjà installé",
                $"Il est déjà sur ce PC, mais la dictée utilise {current.Name}. Utilisez-le en un clic, sans rien télécharger."
                + (offerRecommended ? $" {recommended!.Name}, notre modèle recommandé, reste disponible si vous voulez l’ajouter." : ""),
                lighter, null, true, false, offerRecommended);
        }

        if (recommended is null)
        {
            return lighter is null
                ? new(VoiceStepStage.Offer, "Dictée locale indisponible",
                    "Aucun modèle de dictée n’est proposé par cette version. Vous pourrez en choisir un plus tard dans Paramètres › Modèles vocaux.",
                    null, null, false, false, false)
                : new(VoiceStepStage.Offer, $"Téléchargez {lighter.Name}",
                    $"Le modèle recommandé n’est pas disponible sur cette version. {lighter.Name} fonctionne sur le processeur, sans carte graphique.",
                    lighter, null, true, false, false);
        }

        if (advice is { Verdict: VoiceHardwareVerdict.Insufficient })
        {
            return new(VoiceStepStage.TooWeak, "Ce PC risque d’être trop juste pour Voxtral",
                advice.Summary + (lighter is null
                    ? " Vous pouvez tout de même essayer, ou passer cette étape."
                    : $" {lighter.Name} est plus léger ({lighter.SizeLabel}) et fonctionne sur le processeur : nous vous le conseillons. Le choix vous appartient."),
                recommended, lighter, advice.DiskIsEnough, false, false);
        }

        var disk = advice is { DiskIsEnough: false }
            ? $" Espace disque insuffisant : libérez de la place (environ {recommended.SizeLabel} et une marge), ou changez le dossier des modèles dans Paramètres › Modèles vocaux."
            : "";
        var hardware = advice switch
        {
            null or { Verdict: VoiceHardwareVerdict.Unknown } => "",
            { Verdict: VoiceHardwareVerdict.Tight } => " " + advice.Summary
                + (lighter is null ? "" : $" Si la dictée vous semble lente, {lighter.Name} est une alternative plus légère."),
            _ => " " + advice.Summary,
        };
        return new(VoiceStepStage.Offer, $"Téléchargez {recommended.Name}",
            $"Un seul téléchargement de {recommended.SizeLabel}, vérifié puis installé automatiquement. Le modèle fonctionne ensuite sans Internet, et votre voix ne quitte pas le PC.{hardware}{disk}",
            recommended, advice is { Verdict: VoiceHardwareVerdict.Tight } ? lighter : null, advice?.DiskIsEnough != false, false, false);
    }

    private static string Failure(string? error) =>
        string.IsNullOrWhiteSpace(error) ? "Vérifiez votre connexion, puis réessayez." : $"{error.Trim().TrimEnd('.')}. Vérifiez votre connexion, puis réessayez.";
}
