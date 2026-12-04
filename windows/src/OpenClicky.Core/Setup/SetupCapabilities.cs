// Ce que PleyCompanion sait faire sur ce PC, tel que les suggestions de configuration et l’audit de cohérence le lisent
// (Mission G, 4 décembre 2026). Quatre capacités facultatives : un fournisseur IA qui répond, un modèle de reconnaissance
// vocale installé sur le PC, un coffre Obsidian relié, Pley Sync configuré. Tout le reste (launcher, dictée brute, notes
// locales, liens rapides, extraits, presse-papiers) fonctionne sans aucune d’elles.
//
// Rien n’est envoyé pour le savoir : le fournisseur est celui qui répondrait maintenant (sans requête), le modèle vocal est
// lu sur le disque, Obsidian et Pley Sync dans les préférences. Les quatre lectures sont injectées, pour que les tests et
// l’application fournissent chacun les leurs (LiveSetupCapabilities assemble celles de l’application).

namespace OpenClicky.Core.Setup;

/// <summary>Une capacité facultative, dans l’ordre où les suggestions la proposent. Les valeurs brutes sont écrites dans
/// les préférences (<see cref="SetupFeatures.RawValue"/>) : ne jamais les renommer.</summary>
public enum SetupFeature
{
    /// <summary>Un fournisseur IA qui répond : clé API, abonnement ChatGPT, endpoint compatible.</summary>
    AiProvider,
    /// <summary>Un modèle de reconnaissance vocale installé sur le PC (Voxtral, Parakeet…).</summary>
    SpeechRecognition,
    /// <summary>Un coffre Obsidian relié à PleyCompanion.</summary>
    Obsidian,
    /// <summary>Pley Sync configuré.</summary>
    Sync,
}

public static class SetupFeatures
{
    public static IReadOnlyList<SetupFeature> All { get; } = Enum.GetValues<SetupFeature>();

    public static string RawValue(SetupFeature feature) => feature switch
    {
        SetupFeature.AiProvider => "aiProvider",
        SetupFeature.SpeechRecognition => "speechRecognition",
        SetupFeature.Obsidian => "obsidian",
        _ => "sync",
    };

    public static SetupFeature? FromRaw(string? raw) =>
        All.Cast<SetupFeature?>().FirstOrDefault(feature => RawValue(feature!.Value) == raw);
}

/// <summary>Un instantané des capacités.</summary>
public sealed record SetupCapabilities(bool HasAiProvider, bool HasSpeechRecognition, bool HasObsidian, bool HasSync)
{
    /// <summary>Rien de configuré : une installation neuve.</summary>
    public static SetupCapabilities None { get; } = new(false, false, false, false);

    /// <summary>Tout est configuré.</summary>
    public static SetupCapabilities All { get; } = new(true, true, true, true);

    public bool Has(SetupFeature feature) => feature switch
    {
        SetupFeature.AiProvider => HasAiProvider,
        SetupFeature.SpeechRecognition => HasSpeechRecognition,
        SetupFeature.Obsidian => HasObsidian,
        _ => HasSync,
    };

    public SetupCapabilities With(SetupFeature feature, bool value) => feature switch
    {
        SetupFeature.AiProvider => this with { HasAiProvider = value },
        SetupFeature.SpeechRecognition => this with { HasSpeechRecognition = value },
        SetupFeature.Obsidian => this with { HasObsidian = value },
        _ => this with { HasSync = value },
    };

    public IReadOnlyList<SetupFeature> Missing => SetupFeatures.All.Where(feature => !Has(feature)).ToList();
}

/// <summary>Où lire les capacités. Chaque lecture est rapide (aucun réseau) mais touche le disque : hors des boucles de rendu.</summary>
public interface ISetupCapabilitiesSource
{
    SetupCapabilities Read();
}

/// <summary>Les quatre lectures, fournies par l’application (AppComposition) ou par un test.</summary>
public sealed class DelegateSetupCapabilities(Func<bool> hasAiProvider, Func<bool> hasSpeechRecognition, Func<bool> hasObsidian, Func<bool> hasSync)
    : ISetupCapabilitiesSource
{
    public SetupCapabilities Read() => new(Safe(hasAiProvider), Safe(hasSpeechRecognition), Safe(hasObsidian), Safe(hasSync));

    /// <summary>Une lecture qui échoue compte comme « pas configuré » : une suggestion de trop vaut mieux qu’un plantage.</summary>
    private static bool Safe(Func<bool> read)
    {
        try
        {
            return read();
        }
        catch (Exception error)
        {
            Configuration.AppLog.Write($"setup: a capability could not be read ({error.GetType().Name})");
            return false;
        }
    }
}
