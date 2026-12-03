// The voice model catalog: every recognition (STT) and synthesis (TTS) model PleyCompanion can show, in one form.
// Entries come from the models built into the app (windows/catalog/voice-models.json, embedded) and from public
// catalogs read at start-up (Handy's @handy-computer/models, sherpa-onnx's releases), converted to this form.
// An entry is DATA only: it names an inference engine the app already contains (InferenceEngineRegistry), never a
// script, an executable or a new engine. Contract and rules: windows/docs/voice-catalog.md.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenClicky.Core.Speech.Catalog;

/// <summary>The whole catalog file (schema 1).</summary>
public sealed record VoiceCatalogManifest
{
    /// <summary>The newest schema this app reads. A manifest with a higher schema is refused (the cached or embedded one stays).</summary>
    public const int SupportedSchemaVersion = 1;

    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; init; }

    /// <summary>Strictly increasing (yyyyMMddNN). The app never replaces its catalog with an older or equal one (rollback protection).</summary>
    [JsonPropertyName("catalogVersion")] public long CatalogVersion { get; init; }

    /// <summary>When the catalog was produced (UTC).</summary>
    [JsonPropertyName("published")] public DateTimeOffset Published { get; init; }

    /// <summary>The oldest PleyCompanion that may read this catalog (e.g. "0.14.0"); older apps keep their cached one.</summary>
    [JsonPropertyName("minAppVersion")] public string? MinAppVersion { get; init; }

    [JsonPropertyName("models")] public IReadOnlyList<VoiceCatalogModel> Models { get; init; } = [];
}

/// <summary>Recognition (speech to text) or synthesis (text to speech).</summary>
public enum VoiceModelKind
{
    Stt,
    Tts,
}

/// <summary>Where the model manager shows a model.</summary>
public enum VoiceModelTier
{
    /// <summary>In the five or six recommendations for French (only with a licence that allows professional use).</summary>
    Recommended,
    /// <summary>In the full catalog (search and filters).</summary>
    Catalog,
    /// <summary>"Expérimental / Matériel puissant": never downloaded automatically, shown with its hardware warning.</summary>
    Experimental,
    /// <summary>Non-commercial or unclear licence: listed apart, never recommended.</summary>
    Restricted,
    /// <summary>Found by the watch workflow, not verified: never installable, never shown to people.</summary>
    Candidate,
}

/// <summary>How a model delivers its result while it works.</summary>
public enum VoiceStreaming
{
    /// <summary>The whole result at the end (offline recognisers, a voice that writes its whole WAV first).</summary>
    None,
    /// <summary>Played or shown while still being produced by an offline engine (Estelle's WAV read while it is written).</summary>
    Progressive,
    /// <summary>A real streaming model (partial transcripts while one speaks; audio chunks as they are generated).</summary>
    Native,
}

/// <summary>Whether the licence lets people use the model at work.</summary>
public enum CommercialUse
{
    Allowed,
    Forbidden,
    Unclear,
}

public sealed record VoiceCatalogModel
{
    /// <summary>Stable id ([a-z0-9-], 3–64). Existing ids are shell.json values (parakeetModel, speechVoice): never renamed.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("kind")] public VoiceModelKind Kind { get; init; }
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    /// <summary>One line under the name ("NVIDIA Parakeet TDT 0.6B · ONNX int8").</summary>
    [JsonPropertyName("detail")] public string Detail { get; init; } = "";
    [JsonPropertyName("publisher")] public string? Publisher { get; init; }

    /// <summary>An engine id from InferenceEngineRegistry (sherpa-onnx-transducer, sherpa-onnx-vits, pocket-tts, transcribe-cpp…).</summary>
    [JsonPropertyName("engine")] public string Engine { get; init; } = "";
    /// <summary>The oldest engine build that runs it ("1.13.8"); a newer model waits for an app update.</summary>
    [JsonPropertyName("minEngineVersion")] public string? MinEngineVersion { get; init; }
    [JsonPropertyName("minAppVersion")] public string? MinAppVersion { get; init; }

    [JsonPropertyName("tier")] public VoiceModelTier Tier { get; init; } = VoiceModelTier.Catalog;
    /// <summary>Order inside the recommendations (1 first); ignored outside them.</summary>
    [JsonPropertyName("rank")] public int? Rank { get; init; }
    /// <summary>The default choice of its kind for a new profile (at most one per kind).</summary>
    [JsonPropertyName("default")] public bool IsDefault { get; init; }

    /// <summary>ISO 639-1 codes heard or spoken; null: any language the engine detects.</summary>
    [JsonPropertyName("languages")] public IReadOnlyList<string>? Languages { get; init; }
    /// <summary>The languages as people read them ("25 langues européennes · détection automatique").</summary>
    [JsonPropertyName("languagesLabel")] public string LanguagesLabel { get; init; } = "";

    [JsonPropertyName("streaming")] public VoiceStreaming Streaming { get; init; } = VoiceStreaming.None;
    [JsonPropertyName("hardware")] public VoiceModelHardware Hardware { get; init; } = new();
    [JsonPropertyName("license")] public VoiceModelLicense License { get; init; } = new();
    /// <summary>The model card or official page.</summary>
    [JsonPropertyName("homepage")] public string? Homepage { get; init; }

    [JsonPropertyName("download")] public VoiceModelDownload? Download { get; init; }

    /// <summary>Engine-specific settings, validated by the engine (e.g. filePrefix for Whisper, modelFile for Piper).
    /// Plain strings only: never a command, a path outside the model folder or a URL.</summary>
    [JsonPropertyName("engineOptions")] public IReadOnlyDictionary<string, string>? EngineOptions { get; init; }

    /// <summary>The voices of a synthesis model (one Piper voice; Kokoro's many speakers).</summary>
    [JsonPropertyName("voices")] public IReadOnlyList<VoiceCatalogVoice>? Voices { get; init; }

    /// <summary>A short recorded sample to listen to before downloading (WAV or OGG, verified like a model file).</summary>
    [JsonPropertyName("sample")] public VoiceModelSample? Sample { get; init; }

    /// <summary>Sourced measurements. Missing: the app shows « Non évalué ». Never an invented score.</summary>
    [JsonPropertyName("benchmarks")] public IReadOnlyList<VoiceModelBenchmark> Benchmarks { get; init; } = [];

    /// <summary>A short warning shown on the card (experimental models, heavy hardware).</summary>
    [JsonPropertyName("notice")] public string? Notice { get; init; }

    /// <summary>Other files of the same model (quantizations Q4_K_M, Q5_K_M, Q8_0…); Download.Files holds the default one.</summary>
    [JsonPropertyName("variants")] public IReadOnlyList<VoiceModelVariant>? Variants { get; init; }

    /// <summary>Where the entry comes from: "builtin" (this app), "handy" (@handy-computer/models), "sherpa-onnx" (its releases).</summary>
    [JsonPropertyName("origin")] public string Origin { get; init; } = Origins.BuiltIn;

    /// <summary>Chosen by the source's editors (Handy's curated list): shown first in the full catalog.</summary>
    [JsonPropertyName("curated")] public bool Curated { get; init; }

    /// <summary>Why it cannot be downloaded even with a known engine (no published checksum…); null when nothing stops it.</summary>
    [JsonPropertyName("blocked")] public string? Blocked { get; init; }

    public static class Origins
    {
        public const string BuiltIn = "builtin";
        public const string Handy = "handy";
        public const string SherpaOnnx = "sherpa-onnx";
    }
}

/// <summary>One downloadable file of a model, by quantization.</summary>
public sealed record VoiceModelVariant
{
    /// <summary>"Q5_K_M", "Q8_0", "F16"…</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("file")] public VoiceModelFile File { get; init; } = new();
}

public sealed record VoiceModelHardware
{
    [JsonPropertyName("cpu")] public bool Cpu { get; init; } = true;
    [JsonPropertyName("avx2Required")] public bool Avx2Required { get; init; }
    /// <summary>GPU back-ends the engine can use for it: "cuda", "vulkan", "directml".</summary>
    [JsonPropertyName("gpu")] public IReadOnlyList<string> Gpu { get; init; } = [];
    /// <summary>Faster than real time on: "cpu", "gpu", or null when not measured.</summary>
    [JsonPropertyName("realtime")] public string? Realtime { get; init; }
    /// <summary>Recommended free RAM and VRAM in MB (null: not given).</summary>
    [JsonPropertyName("ramMb")] public int? RamMb { get; init; }
    [JsonPropertyName("vramMb")] public int? VramMb { get; init; }
}

public sealed record VoiceModelLicense
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("commercialUse")] public CommercialUse CommercialUse { get; init; } = CommercialUse.Unclear;
    [JsonPropertyName("note")] public string? Note { get; init; }
    [JsonPropertyName("url")] public string? Url { get; init; }
}

/// <summary>
/// What to fetch. Either one archive (format tar.bz2, unpacked with bsdtar after its entries are checked) or a list of
/// files (format files, e.g. GGUF weights from Hugging Face at an immutable revision). Every byte is checked against its
/// SHA-256 and size before the model counts as installed.
/// </summary>
public sealed record VoiceModelDownload
{
    [JsonPropertyName("format")] public string Format { get; init; } = "";
    /// <summary>The folder under the models directory (existing names kept: "Parakeet", "ParakeetUltra", "PocketEstelle"…).</summary>
    [JsonPropertyName("storageFolder")] public string StorageFolder { get; init; } = "";
    /// <summary>The folder the archive unpacks to, inside storageFolder (empty for format files).</summary>
    [JsonPropertyName("archiveFolder")] public string ArchiveFolder { get; init; } = "";
    [JsonPropertyName("archive")] public VoiceModelFile? Archive { get; init; }
    /// <summary>For tar.bz2: only these archive entries are unpacked (null: all, after checking).</summary>
    [JsonPropertyName("members")] public IReadOnlyList<string>? Members { get; init; }
    /// <summary>For files: each file, saved under storageFolder/archiveFolder/path.</summary>
    [JsonPropertyName("files")] public IReadOnlyList<VoiceModelFile>? Files { get; init; }
    /// <summary>Space taken once installed, in bytes (the download size when absent).</summary>
    [JsonPropertyName("installedBytes")] public long? InstalledBytes { get; init; }

    public const string TarBz2 = "tar.bz2";
    public const string PlainFiles = "files";
}

public sealed record VoiceModelFile
{
    /// <summary>For format files: the relative path inside the model folder (no "..", no root, no drive).</summary>
    [JsonPropertyName("path")] public string? Path { get; init; }
    [JsonPropertyName("url")] public string Url { get; init; } = "";
    [JsonPropertyName("sha256")] public string Sha256 { get; init; } = "";
    [JsonPropertyName("bytes")] public long Bytes { get; init; }
}

public sealed record VoiceCatalogVoice
{
    /// <summary>The voice's id; for the existing voices, shell.json's speechVoice value (pocket-estelle, piper-tom…).</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    /// <summary>BCP 47 ("fr-FR").</summary>
    [JsonPropertyName("language")] public string Language { get; init; } = "";
    /// <summary>The engine's speaker index (Kokoro, multi-speaker Piper); 0 for a single voice.</summary>
    [JsonPropertyName("speaker")] public int Speaker { get; init; }
    [JsonPropertyName("gender")] public string? Gender { get; init; }
    /// <summary>The voice's own licence when it differs from the model's (Piper and Kokoro voices).</summary>
    [JsonPropertyName("license")] public VoiceModelLicense? License { get; init; }
    [JsonPropertyName("sample")] public VoiceModelSample? Sample { get; init; }
}

public sealed record VoiceModelSample
{
    [JsonPropertyName("url")] public string Url { get; init; } = "";
    [JsonPropertyName("sha256")] public string Sha256 { get; init; } = "";
    [JsonPropertyName("bytes")] public long Bytes { get; init; }
    /// <summary>What the sample says.</summary>
    [JsonPropertyName("text")] public string? Text { get; init; }
}

/// <summary>
/// One sourced measurement. metric: "wer" or "cer" (% , lower is better, needs dataset), "mos" (1–5, naturalness),
/// "rtf" (real-time factor, lower is faster), "firstAudioMs" (TTS, time to first sound), "latencyMs" (STT, end of
/// speech to final text), "ramMb", "vramMb". Always with its source, hardware and conditions.
/// </summary>
public sealed record VoiceModelBenchmark
{
    [JsonPropertyName("metric")] public string Metric { get; init; } = "";
    [JsonPropertyName("value")] public double Value { get; init; }
    /// <summary>ISO 639-1 of the speech measured ("fr").</summary>
    [JsonPropertyName("language")] public string? Language { get; init; }
    [JsonPropertyName("dataset")] public string? Dataset { get; init; }
    [JsonPropertyName("hardware")] public string? Hardware { get; init; }
    [JsonPropertyName("conditions")] public string? Conditions { get; init; }
    /// <summary>The page, paper or CI run the value comes from (https).</summary>
    [JsonPropertyName("source")] public string Source { get; init; } = "";
    [JsonPropertyName("date")] public string? Date { get; init; }

    public static class Metrics
    {
        public const string Wer = "wer";
        public const string Cer = "cer";
        public const string Mos = "mos";
        public const string Rtf = "rtf";
        public const string FirstAudioMs = "firstAudioMs";
        public const string LatencyMs = "latencyMs";
        public const string RamMb = "ramMb";
        public const string VramMb = "vramMb";
        /// <summary>TTS intelligibility: a voice's sentences re-transcribed by a recogniser, WER in % (lower is better). Not naturalness.</summary>
        public const string RoundTripWer = "roundTripWer";
    }
}

public static class VoiceCatalogJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        MaxDepth = 16,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}
