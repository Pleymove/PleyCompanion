// Les voix de l’accueil sur ce PC : Estelle (Pocket TTS, quand le modèle est installé) et les voix Windows dont la
// langue est le français. La voix Windows choisie dans les paramètres n’est prise que si elle est française.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Onboarding;

public sealed class LocalOnboardingVoices(ISystemVoice systemVoices, Func<VoiceModelRuntime?>? runtime = null) : IOnboardingVoices
{
    public const string French = "fr";

    private PocketVoice? Estelle => (runtime?.Invoke() ?? VoiceModelRuntime.Shared)?.FindVoice(SpeechVoiceChoice.Pocket) as PocketVoice;

    public bool IsEstelleInstalled => Estelle is { IsModelInstalled: true };

    public bool HasFrenchSystemVoice => FrenchVoice() is not null;

    /// <summary>La voix Windows française à utiliser : celle choisie dans les paramètres si elle est française, sinon la première.</summary>
    public SystemVoiceInfo? FrenchVoice()
    {
        try
        {
            var french = systemVoices.Voices(French);
            if (french.Count == 0) return null;
            var picked = OpenClickyConfiguration.Settings.MacVoiceIdentifier;
            return french.FirstOrDefault(voice => voice.Id == picked) ?? french[0];
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"onboarding: Windows voices unreadable ({error.GetType().Name})");
            return null;
        }
    }

    public Task<byte[]> EstelleAsync(string text, CancellationToken cancellationToken) =>
        Estelle is { IsModelInstalled: true } estelle
            ? estelle.AudioAsync(text, French, cancellationToken)
            : throw new InvalidOperationException("Estelle n’est pas installée.");

    public Task<byte[]> FrenchSystemVoiceAsync(string text, CancellationToken cancellationToken) =>
        FrenchVoice() is { } voice
            ? systemVoices.RenderWavAsync(text, French, voice.Id, cancellationToken: cancellationToken)
            : throw new SystemVoiceException("Aucune voix française sur ce PC.");
}

/// <summary>
/// Le lien entre le compagnon (Core) et la fenêtre d’accueil (Windows), posé par l’application au démarrage :
/// « Relancer la visite guidée » (paramètres, menu de la zone de notification) et l’ouverture automatique.
/// </summary>
public static class OnboardingHub
{
    /// <summary>Ouvre l’accueil : StartFresh ou Resume au lancement, Replay à la demande de la personne.</summary>
    public static Action<OnboardingLaunch>? Present { get; set; }

    /// <summary>
    /// La commande « Découvrir Pley » a été lancée depuis Alt + Espace (DiscoverPleyLauncherProvider). Posé par
    /// l’accueil ; appelé sur le fil de l’interface, après la fermeture du launcher.
    /// </summary>
    public static Action? Discovered { get; set; }

    /// <summary>Nombre de fois où la commande a été lancée depuis le démarrage (pour la sonde).</summary>
    public static int DiscoveredCount { get; private set; }

    public static void NotifyDiscovered()
    {
        DiscoveredCount++;
        Discovered?.Invoke();
    }

    /// <summary>Ouvre une visite relancée par la personne (présentation générale, visite IA, visite Obsidian).</summary>
    public static Action<OnboardingTour>? PresentTour { get; set; }

    /// <summary>Relance volontaire de la présentation générale ; false quand aucune fenêtre d’accueil n’est branchée.</summary>
    public static bool TryReplay() => TryReplay(OnboardingTour.General);

    /// <summary>Relance volontaire d’une visite ; false quand aucune fenêtre d’accueil n’est branchée.</summary>
    public static bool TryReplay(OnboardingTour tour)
    {
        if (PresentTour is { } presentTour)
        {
            presentTour(tour);
            return true;
        }
        if (tour != OnboardingTour.General || Present is not { } present) return false;
        present(OnboardingLaunch.Replay);
        return true;
    }
}
