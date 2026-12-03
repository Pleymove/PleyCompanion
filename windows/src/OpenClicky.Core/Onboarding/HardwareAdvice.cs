// L’étape « Votre PC » de l’accueil : ce que l’application a détecté (mémoire, carte graphique, espace disque,
// processeur) et ce qu’elle en conclut pour les modèles vocaux. Rien n’est inventé : aucune note de qualité ici,
// seulement des faits mesurés sur le PC et la taille annoncée des modèles. La détection elle-même est faite par
// l’application Windows (registre, GlobalMemoryStatusEx) ; ce fichier ne fait que la lire.

using System.Globalization;

namespace OpenClicky.Core.Onboarding;

/// <summary>Le matériel détecté ; null quand une valeur n’a pas pu être lue.</summary>
public sealed record HardwareProfile(
    double? MemoryGB,
    string? GraphicsCardName,
    double? GraphicsMemoryGB,
    double? FreeDiskGB,
    string? ModelsDrive,
    int LogicalProcessors,
    bool HasAvx2);

public enum AdviceLevel
{
    Good,
    Warning,
    Blocking,
}

public sealed record AdviceLine(AdviceLevel Level, string Text);

public static class HardwareAdvice
{
    /// <summary>En dessous, les modèles locaux tournent mais peuvent ralentir le PC.</summary>
    public const double ComfortableMemoryGB = 8;
    /// <summary>Marge laissée libre sur le disque après les téléchargements.</summary>
    public const double DiskMarginGB = 1;
    /// <summary>À partir de là, la carte graphique peut servir aux modèles expérimentaux plus lourds (sans garantie).</summary>
    public const double LargeGraphicsMemoryGB = 8;

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    public static string Gigabytes(double value) =>
        value >= 10 ? $"{Math.Round(value).ToString("0", French)} Go" : $"{value.ToString("0.#", French)} Go";

    /// <summary>Les lignes « détecté » de l’étape, dans l’ordre.</summary>
    public static IReadOnlyList<string> Detected(HardwareProfile profile)
    {
        var lines = new List<string>
        {
            profile.MemoryGB is { } memory ? $"Mémoire vive : {Gigabytes(memory)}" : "Mémoire vive : non détectée",
            profile.GraphicsCardName is { Length: > 0 } card
                ? profile.GraphicsMemoryGB is { } vram ? $"Carte graphique : {card} ({Gigabytes(vram)} de mémoire vidéo)" : $"Carte graphique : {card}"
                : "Carte graphique : non détectée",
            $"Processeur : {profile.LogicalProcessors} cœurs logiques{(profile.HasAvx2 ? ", AVX2" : ", sans AVX2")}",
            profile.FreeDiskGB is { } free
                ? $"Espace libre{(profile.ModelsDrive is { Length: > 0 } drive ? $" sur {drive}" : "")} : {Gigabytes(free)}"
                : "Espace libre : non détecté",
        };
        return lines;
    }

    /// <summary>
    /// Ce que l’accueil conseille pour ces modèles : la place à prévoir, les limites connues (Estelle demande AVX2),
    /// la mémoire. <paramref name="models"/> sont les modèles que l’étape suivante propose de télécharger.
    /// </summary>
    public static IReadOnlyList<AdviceLine> Advise(HardwareProfile profile, IReadOnlyList<OnboardingVoiceModel> models)
    {
        var lines = new List<AdviceLine>();
        var missing = models.Where(model => !model.IsInstalled).ToArray();
        var neededGB = missing.Sum(model => model.DownloadBytes ?? 0) / 1_000_000_000.0;

        if (missing.Length == 0)
        {
            lines.Add(new(AdviceLevel.Good, "Les modèles recommandés sont déjà installés : rien à télécharger."));
        }
        else if (profile.FreeDiskGB is { } free && free < neededGB + DiskMarginGB)
        {
            lines.Add(new(AdviceLevel.Blocking,
                $"Espace disque insuffisant : prévoyez environ {Gigabytes(neededGB + DiskMarginGB)} libres pour les télécharger. Vous pouvez changer le dossier des modèles dans Paramètres › Modèles vocaux."));
        }
        else
        {
            lines.Add(new(AdviceLevel.Good, $"Téléchargement prévu : environ {Gigabytes(Math.Max(neededGB, 0.1))}, une seule fois. Ils fonctionnent ensuite sans Internet."));
        }

        if (!profile.HasAvx2 && models.Any(model => model.NeedsAvx2))
        {
            lines.Add(new(AdviceLevel.Warning,
                "Votre processeur n’a pas les instructions AVX2 dont Estelle a besoin. Une voix Piper française ou la voix de Windows la remplace, dans Paramètres › Modèles vocaux."));
        }

        if (profile.MemoryGB is { } memory && memory < ComfortableMemoryGB)
        {
            lines.Add(new(AdviceLevel.Warning,
                $"Avec {Gigabytes(memory)} de mémoire vive, les modèles locaux fonctionnent mais peuvent ralentir les autres applications."));
        }
        else if (profile.MemoryGB is not null)
        {
            lines.Add(new(AdviceLevel.Good, "Mémoire suffisante pour la dictée et la voix locales."));
        }

        if (profile.GraphicsMemoryGB is { } vram && vram >= LargeGraphicsMemoryGB)
        {
            lines.Add(new(AdviceLevel.Good,
                "Votre carte graphique pourra servir à des modèles expérimentaux plus lourds, à essayer plus tard dans Paramètres › Modèles vocaux. La compatibilité n’y est pas garantie."));
        }

        return lines;
    }

    /// <summary>Les modèles à proposer : ceux qui tournent sur ce PC (Estelle seulement avec AVX2).</summary>
    public static IReadOnlyList<OnboardingVoiceModel> Proposed(HardwareProfile profile, IReadOnlyList<OnboardingVoiceModel> recommended) =>
        recommended.Where(model => profile.HasAvx2 || !model.NeedsAvx2).ToArray();
}
