// The recognition model PleyCompanion recommends (0.14, décision de Pierre du 4 décembre 2026) : Voxtral Mini 4B Realtime
// Q4_K_M (environ 2,83 Go), en temps réel par transcribe.cpp. C'est le modèle présenté en premier dans le catalogue, à
// l'accueil, et choisi tout seul pour la dictée et l'écoute de l'assistant d'un profil qui n'a encore rien choisi, dès qu'il
// est installé. Le modèle d'un profil existant n'est jamais remplacé.
//
// Un PC qui ne peut pas le faire tourner confortablement reçoit une explication et une alternative plus légère (Parakeet
// Ultra, 465 Mio, plus rapide que le temps réel sur le processeur), jamais un changement silencieux.
//
// L'accueil (mission D) et la page des modèles lisent ces valeurs : une seule source.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech.Catalog;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Speech;

/// <summary>Ce que l'avis sur le matériel conseille.</summary>
public enum DictationModelAdvice
{
    /// <summary>Le modèle recommandé tourne bien ici (sur le GPU, avec de la marge).</summary>
    Recommended,
    /// <summary>Il tourne, mais juste (GPU sans marge, ou processeur seul) : l'alternative plus légère est proposée à côté.</summary>
    RecommendedWithLighterAlternative,
    /// <summary>Il ne tient pas en mémoire : l'alternative plus légère est conseillée à sa place.</summary>
    Lighter,
    /// <summary>Le matériel n'est pas encore connu (le moteur n'a pas répondu) : rien n'est affirmé.</summary>
    Unknown,
}

/// <param name="Explanation">Une ou deux phrases en français, à afficher telles quelles.</param>
/// <param name="ModelId">Le modèle conseillé pour ce PC (le recommandé, ou l'alternative plus légère).</param>
public sealed record DictationModelAssessment(DictationModelAdvice Advice, string ModelId, string Explanation, HardwareAssessment? Hardware);

public static class RecommendedDictation
{
    /// <summary>La variante exécutable recommandée (id du catalogue, écrit tel quel dans shell.json « parakeetModel »).</summary>
    public const string ModelId = TranscribeCppCatalog.VoxtralMiniRealtimeLightId;

    /// <summary>L'entrée Handy de Voxtral Mini 4B Realtime (toutes ses quantifications).</summary>
    public const string CatalogEntryId = "voxtral-mini-4b-realtime-2602-gguf";

    /// <summary>La quantification recommandée de cette entrée.</summary>
    public const string Quantization = "Q4_K_M";

    public const string DisplayName = "Voxtral Mini 4B Realtime";

    /// <summary>La taille annoncée (2 830 493 984 octets, chiffre décimal de Hugging Face comme sur les autres cartes).</summary>
    public const string SizeText = "2,83 Go";

    /// <summary>L'alternative plus légère, rapide sur n'importe quel processeur.</summary>
    public const string LighterModelId = "parakeet-ultra";

    public const string LighterDisplayName = "Parakeet Ultra";

    /// <summary>
    /// Ce que le catalogue de Handy dit de Voxtral Realtime, ajusté à la recommandation de PleyCompanion : premier des
    /// recommandés, et la quantification Q4_K_M proposée au téléchargement (Handy propose Q5_K_M au-delà de 2,5 Go). Les
    /// autres entrées passent sans changement. Une licence qui n'autorise pas l'usage professionnel n'est jamais promue.
    /// </summary>
    public static VoiceCatalogModel Promote(VoiceCatalogModel entry)
    {
        if (entry.Id != CatalogEntryId || entry.Kind != VoiceModelKind.Stt || entry.License.CommercialUse != CommercialUse.Allowed) return entry;
        var promoted = entry with { Tier = VoiceModelTier.Recommended, Rank = 0 };
        if (entry.Download is not { } download || entry.Variants?.FirstOrDefault(variant => variant.Name == Quantization) is not { } recommended)
            return promoted;
        var options = new Dictionary<string, string>(entry.EngineOptions ?? new Dictionary<string, string>(), StringComparer.Ordinal) { ["quant"] = Quantization };
        return promoted with
        {
            Download = download with { Files = [recommended.File], StorageFolder = HandyCatalog.StorageFolder(HandyCatalog.VariantId(entry.Id, Quantization)) },
            EngineOptions = options,
        };
    }

    /// <summary>
    /// Un profil qui n'a encore choisi aucun moteur de dictée ni aucun modèle local : une installation neuve. Seul un tel
    /// profil reçoit le modèle recommandé tout seul ; un choix enregistré, quel qu'il soit, est gardé.
    /// </summary>
    public static bool IsUndecidedProfile(bool engineStored, string? storedParakeetModel, string? storedTranscriptionProvider) =>
        !engineStored && string.IsNullOrEmpty(storedParakeetModel) && string.IsNullOrEmpty(storedTranscriptionProvider);

    /// <summary>Le même avis, lu dans les préférences et shell.json de ce PC.</summary>
    public static bool IsUndecidedProfile(Preferences preferences, OpenClickyShellSettings shell) =>
        IsUndecidedProfile(preferences.Contains(DictationSettings.Keys.Engine), shell.ParakeetModel, shell.TranscriptionProvider);

    /// <summary>
    /// Un téléchargement vient de finir. Quand c'est le modèle recommandé et que le profil n'a rien choisi, il devient le
    /// modèle de la dictée et de l'écoute de l'assistant (sur le thread principal). Sinon rien ne change.
    /// </summary>
    public static void OnModelInstalled(string modelId, IMainThread? mainThread)
    {
        if (modelId != ModelId) return;
        void Adopt()
        {
            try
            {
                if (!IsUndecidedProfile(Preferences.Shared, OpenClickyConfiguration.Settings)) return;
                if (VoiceModelRuntime.Shared is not { } runtime || CatalogModels.FindStt(ModelId) is not { } model) return;
                runtime.SelectRecognizer(model, DictationSettings.Shared);
                AppLog.Write($"dictation: new profile, the recommended model {ModelId} is now in use");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                AppLog.Write($"dictation: the recommended model was not selected ({error.GetType().Name})");
            }
        }
        if (mainThread is null || mainThread.IsMainThread) Adopt();
        else mainThread.Post(Adopt);
    }

    /// <summary>
    /// L'avis sur ce PC, d'après l'estimation de mémoire de transcribe.cpp (HardwareFit) : le recommandé, le recommandé
    /// avec l'alternative à côté, ou l'alternative à sa place. Jamais un changement : l'interface le montre, la personne choisit.
    /// </summary>
    public static DictationModelAssessment Assess(HardwareSnapshot pc, TranscribeCppSpec? spec = null)
    {
        spec ??= TranscribeCppModels.All.FirstOrDefault(model => model.File.FileName.Contains(Quantization, StringComparison.Ordinal)
                                                                && model.Mode == TranscribeCppMode.Streaming);
        if (spec is null)
            return new(DictationModelAdvice.Unknown, ModelId, $"{DisplayName} est le modèle recommandé pour la dictée en temps réel.", null);
        var fit = HardwareFit.Assess(spec, pc);
        var lighter = $"{LighterDisplayName} (465 Mio) est plus léger et reste rapide sur le processeur.";
        return fit.Verdict switch
        {
            HardwareVerdict.Comfortable => new(DictationModelAdvice.Recommended, ModelId,
                $"{DisplayName} convient à ce PC. {fit.Summary}", fit),
            HardwareVerdict.Tight when fit.Placement == HardwarePlacement.Cpu => new(DictationModelAdvice.RecommendedWithLighterAlternative, ModelId,
                $"Aucune carte graphique compatible n’a été trouvée : {DisplayName} tournerait sur le processeur, et les mots pourraient arriver avec du retard. {lighter}", fit),
            HardwareVerdict.Tight => new(DictationModelAdvice.RecommendedWithLighterAlternative, ModelId,
                $"{DisplayName} tient sur ce PC, avec peu de marge. {fit.Summary} {lighter}", fit),
            HardwareVerdict.Insufficient => new(DictationModelAdvice.Lighter, LighterModelId,
                $"{DisplayName} demande plus de mémoire que ce PC n’en a de libre. {fit.Summary} {lighter}", fit),
            _ => new(DictationModelAdvice.Unknown, ModelId,
                $"{DisplayName} est le modèle recommandé pour la dictée en temps réel. La mémoire de ce PC n’est pas encore connue. {fit.Summary}", fit),
        };
    }
}
