// Supertonic 3 through sherpa-onnx (already bundled, 1.13.8): the catalog engine "sherpa-onnx-supertonic".
// The archive's files are fixed (SupertonicVoice.Files); an entry only chooses which presets it describes.

namespace OpenClicky.Core.Speech.Catalog;

public static class SupertonicEngine
{
    /// <summary>The engine id catalog entries name. Never renamed.</summary>
    public const string Id = "sherpa-onnx-supertonic";

    public static readonly InferenceEngine Engine = new(Id, VoiceModelKind.Tts, InferenceEngineRegistry.SherpaOnnxVersion,
        new HashSet<string>(StringComparer.Ordinal) { VoiceModelDownload.TarBz2 })
    {
        Label = "sherpa-onnx · Supertonic",
        Validate = Validate,
        RequiredFiles = _ => SupertonicVoice.Files,
        // The one model this engine runs is built in (SupertonicVoice.Model): an entry binds to it by id only.
        BindTts = model => model.Id == SupertonicVoice.Id ? SupertonicVoice.Model : null,
        IsAvailable = () => KokoroVoice.EngineIsAvailable(),
    };

    /// <summary>Null when the entry describes presets the model has, each in a language it speaks; else the reason.</summary>
    public static string? Validate(VoiceCatalogModel model)
    {
        if (model.Voices is not { Count: > 0 } voices) return "Aucune voix décrite.";
        foreach (var voice in voices)
        {
            if (SupertonicVoice.Presets.All(preset => preset.Speaker != voice.Speaker))
                return "Voix Supertonic inconnue.";
            var language = voice.Language.Split('-')[0];
            if (!SupertonicVoice.LanguageCodes.Contains(language)) return "Langue non prise en charge par Supertonic.";
        }
        return null;
    }
}
