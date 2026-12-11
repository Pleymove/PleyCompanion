// L’avis sur le matériel que l’étape vocale de l’accueil donne pour Voxtral (0.14, mission D). Il reprend l’estimation
// des cartes de modèles (Speech/Transcribe/HardwareFit : où tourne le modèle, avec quelle marge, et la place sur le
// disque) et la dit en phrases courtes, sans rien promettre : ce sont des estimations.

using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Onboarding.Voice;

public static class VoiceHardware
{
    /// <param name="engineKnown">
    /// Le moteur a décrit ses cartes graphiques. Sans cette description, seule la mémoire vive est connue : l’avis ne dit
    /// alors « trop juste » que si la mémoire vive elle-même ne suffit pas.
    /// </param>
    public static VoiceHardwareAdvice Advise(TranscribeCppSpec model, HardwareSnapshot pc, long alreadyDownloadedBytes, bool engineKnown)
    {
        var fit = HardwareFit.Assess(model, pc, alreadyDownloadedBytes);
        var verdict = fit.Verdict switch
        {
            HardwareVerdict.Comfortable => VoiceHardwareVerdict.Comfortable,
            HardwareVerdict.Tight => VoiceHardwareVerdict.Tight,
            HardwareVerdict.Insufficient => VoiceHardwareVerdict.Insufficient,
            _ => VoiceHardwareVerdict.Unknown,
        };
        if (!engineKnown && verdict == VoiceHardwareVerdict.Tight) return new(VoiceHardwareVerdict.Unknown, fit.DiskIsEnough,
            $"Mémoire nécessaire : environ {HardwareFit.Gigabytes(model.RunningBytes)} (estimation). La carte graphique sera vérifiée au premier essai.");
        var summary = (verdict, fit.Placement) switch
        {
            (VoiceHardwareVerdict.Comfortable, HardwarePlacement.Gpu) => $"Votre PC convient : {fit.Summary}",
            _ => fit.Summary,
        };
        return new(verdict, fit.DiskIsEnough, summary);
    }
}
