// The engines PleyCompanion contains since 0.12 (sherpa-onnx through the helper process, Pocket TTS's official runtime).
// transcribe.cpp (GGUF: Voxtral) is described by Speech/Transcribe/TranscribeCppCatalog and listed here with them.

using OpenClicky.Core.Dictation;

namespace OpenClicky.Core.Speech.Catalog;

public static class BuiltInEngines
{
    private static readonly IReadOnlySet<string> Archive = new HashSet<string>(StringComparer.Ordinal) { VoiceModelDownload.TarBz2 };
    /// <summary>Pocket TTS: the app installs its pinned runtime and files itself (PocketModelFiles); the entry carries no URL.</summary>
    public const string AppManagedFormat = "app-managed";

    /// <summary>A directory a model needs, written with a trailing slash in RequiredFiles ("espeak-ng-data/").</summary>
    public static bool IsDirectoryRequirement(string path) => path.EndsWith('/');

    public static readonly InferenceEngine SherpaTransducer = new(InferenceEngineRegistry.SherpaTransducer, VoiceModelKind.Stt,
        InferenceEngineRegistry.SherpaOnnxVersion, Archive)
    {
        Label = "sherpa-onnx",
        RequiredFiles = _ => ParakeetFacts.ModelFileNames,
        BindStt = model => CatalogBindings.Stt(model, LocalSttEngine.NemoTransducer),
        IsAvailable = () => KokoroVoice.EngineIsAvailable(),
    };

    public static readonly InferenceEngine SherpaWhisper = new(InferenceEngineRegistry.SherpaWhisper, VoiceModelKind.Stt,
        InferenceEngineRegistry.SherpaOnnxVersion, Archive)
    {
        Label = "sherpa-onnx",
        Validate = model => SafeName(Option(model, "filePrefix")) ? null : "Préfixe de fichiers Whisper absent ou invalide.",
        RequiredFiles = model => LocalSttFiles.For(LocalSttEngine.Whisper, Option(model, "filePrefix") ?? ""),
        BindStt = model => CatalogBindings.Stt(model, LocalSttEngine.Whisper),
        IsAvailable = () => KokoroVoice.EngineIsAvailable(),
    };

    public static readonly InferenceEngine SherpaCanary = new(InferenceEngineRegistry.SherpaCanary, VoiceModelKind.Stt,
        InferenceEngineRegistry.SherpaOnnxVersion, Archive)
    {
        Label = "sherpa-onnx",
        Validate = model => model.Languages is { Count: > 0 } ? null : "Canary doit connaître ses langues.",
        RequiredFiles = _ => LocalSttFiles.For(LocalSttEngine.Canary),
        BindStt = model => CatalogBindings.Stt(model, LocalSttEngine.Canary),
        IsAvailable = () => KokoroVoice.EngineIsAvailable(),
    };

    public static readonly InferenceEngine SherpaMoonshine = new(InferenceEngineRegistry.SherpaMoonshine, VoiceModelKind.Stt,
        InferenceEngineRegistry.SherpaOnnxVersion, Archive)
    {
        Label = "sherpa-onnx",
        RequiredFiles = _ => LocalSttFiles.For(LocalSttEngine.Moonshine),
        BindStt = model => CatalogBindings.Stt(model, LocalSttEngine.Moonshine),
        IsAvailable = () => KokoroVoice.EngineIsAvailable(),
    };

    /// <summary>Piper voices (VITS): one .onnx file, tokens.txt and espeak-ng-data; one helper process per voice.</summary>
    public static readonly InferenceEngine SherpaVits = new(InferenceEngineRegistry.SherpaVits, VoiceModelKind.Tts,
        InferenceEngineRegistry.SherpaOnnxVersion, Archive)
    {
        Label = "sherpa-onnx · Piper",
        Validate = model => Option(model, "modelFile") is { } file && SafeName(file) && file.EndsWith(".onnx", StringComparison.Ordinal)
            ? model.Voices is { Count: > 0 } ? null : "Aucune voix décrite."
            : "Fichier de voix Piper absent ou invalide.",
        RequiredFiles = model => [Option(model, "modelFile") ?? "", "tokens.txt", "espeak-ng-data/"],
        IsAvailable = () => KokoroVoice.EngineIsAvailable(),
    };

    public static readonly InferenceEngine SherpaKokoro = new(InferenceEngineRegistry.SherpaKokoro, VoiceModelKind.Tts,
        InferenceEngineRegistry.SherpaOnnxVersion, Archive)
    {
        Label = "sherpa-onnx · Kokoro",
        Validate = model => model.Voices is { Count: > 0 } ? null : "Aucune voix décrite.",
        RequiredFiles = _ => ["model.onnx", "voices.bin", "tokens.txt", "espeak-ng-data/"],
        IsAvailable = () => KokoroVoice.EngineIsAvailable(),
    };

    /// <summary>Kyutai's official Windows runtime, pinned in PocketModelFiles (the catalog cannot change what it downloads).</summary>
    public static readonly InferenceEngine Pocket = new(InferenceEngineRegistry.PocketTts, VoiceModelKind.Tts, "3.3.0",
        new HashSet<string>(StringComparer.Ordinal) { AppManagedFormat })
    {
        Label = "Pocket TTS (Kyutai)",
        Validate = model => model.Id == "pocket-estelle" ? null : "Seule la voix Estelle est prise en charge.",
        RequiredFiles = _ => ["pocket-tts.exe", "model.safetensors", "tokenizer.json", "estelle.safetensors", "french.yaml", "verified-v1"],
        IsAvailable = () => PocketModelFiles.CpuSupported,
    };

    public static IReadOnlyList<InferenceEngine> All { get; } =
        [SherpaTransducer, SherpaWhisper, SherpaCanary, SherpaMoonshine, SherpaVits, SherpaKokoro, Pocket, SupertonicEngine.Engine,
            Transcribe.TranscribeCppCatalog.Engine];

    public static string? Option(VoiceCatalogModel model, string key) =>
        model.EngineOptions is { } options && options.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>A plain file name or prefix: letters, digits, '.', '_' and '-', no path, no "..".</summary>
    public static bool SafeName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= 128 && !name.Contains("..", StringComparison.Ordinal)
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
}
