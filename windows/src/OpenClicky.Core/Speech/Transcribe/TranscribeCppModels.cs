// The GGUF recognition models PleyCompanion runs with transcribe.cpp (0.14, Mission 2). Each is one file from the
// handy-computer GGUF ports on Hugging Face (numerically checked against the reference implementation by transcribe.cpp),
// pinned to an immutable commit, its size and its SHA-256 (the Git LFS object id Hugging Face publishes), read on
// 3 December 2026 (CI run 47076914687; the windows-voxtral workflow re-reads them on every change).
//
// Scores are only the published ones, with their conditions: never an estimate presented as a measure.

namespace OpenClicky.Core.Speech.Transcribe;

/// <summary>One GGUF file, at a fixed Hugging Face commit.</summary>
/// <param name="RemoteFolder">The sub-folder of the repository that holds the file (« UD-Q4_K_M » for some split LLM
/// weights), null when it sits at the root. The file is always installed under <see cref="FileName"/> alone.</param>
/// <param name="Mirror">A second official copy of the very same file (same size, same SHA-256) on ModelScope, tried only
/// when Hugging Face refuses or cannot be reached; null for a file Hugging Face alone publishes.</param>
public sealed record GgufFile(string Repository, string Revision, string FileName, string Sha256, long Bytes, string Quantization, string? RemoteFolder = null,
    GgufMirror? Mirror = null)
{
    private string PathInRepository => RemoteFolder is null ? FileName : $"{RemoteFolder}/{FileName}";

    /// <summary>The download address: the pinned commit, never a moving branch.</summary>
    public Uri Url => new($"https://huggingface.co/{Repository}/resolve/{Revision}/{PathInRepository}");

    /// <summary>The ModelScope address of the same file at its pinned commit, null without a mirror.</summary>
    public Uri? MirrorUrl => Mirror is null ? null : new($"https://{GgufMirror.Host}/models/{Mirror.Repository}/resolve/{Mirror.Revision}/{PathInRepository}");
}

/// <summary>
/// The same repository published by its author on ModelScope (the official second home of the Qwen models), at an immutable
/// commit. The file it serves is checked exactly like the Hugging Face one (size and SHA-256): a mirror is never trusted more.
/// </summary>
public sealed record GgufMirror(string Repository, string Revision)
{
    public const string Host = "modelscope.cn";
}

/// <summary>How a transcribe.cpp model hears a take.</summary>
public enum TranscribeCppMode
{
    /// <summary>A streaming model: audio goes in while the person speaks and the words come back as they are heard.</summary>
    Streaming,
    /// <summary>An offline model: the take is read once the person stops speaking.</summary>
    Offline,
}

/// <summary>A published score: the metric, its value and the conditions it was measured in.</summary>
public sealed record PublishedScore(string Metric, double Value, string Dataset, string Conditions, string Source);

/// <summary>What a transcribe.cpp model needs and offers, beside its catalog card.</summary>
/// <param name="Mode">Streaming (Voxtral Realtime) or offline (Voxtral 2507).</param>
/// <param name="ContextTokens">Caps an offline audio LLM's decoder context (memory), 0: the model's own.</param>
/// <param name="WorkingBytes">Memory the engine needs beyond the weights (decoder cache, buffers), estimated from the architecture.</param>
public sealed record TranscribeCppSpec(GgufFile File, TranscribeCppMode Mode, bool IsExperimental, long WorkingBytes,
    IReadOnlyList<PublishedScore> Scores, int ContextTokens = 0)
{
    /// <summary>The memory the model needs to run where it is loaded (GPU memory on a GPU, RAM on the processor).</summary>
    public long RunningBytes => File.Bytes + WorkingBytes;
}

public static class TranscribeCppModels
{
    private const string MiniRepository = "handy-computer/Voxtral-Mini-4B-Realtime-2602-gguf";
    private const string MiniRevision = "7fd3d424fc558edca2c53808578b0541ef52a81a";
    private const string SmallRepository = "handy-computer/Voxtral-Small-24B-2507-gguf";
    private const string SmallRevision = "a90f97f24e3d4252647d79f6046ef19d04ad1c5d";

    private const string TranscribeCppDocs = "https://github.com/handy-computer/transcribe.cpp/blob/v0.5.2/docs/models/";

    /// <summary>The 13 languages of Voxtral Realtime (model card), ISO 639-1.</summary>
    public static readonly IReadOnlySet<string> RealtimeLanguages = new HashSet<string>(StringComparer.Ordinal)
    {
        "en", "fr", "es", "de", "ru", "zh", "ja", "it", "pt", "nl", "ar", "hi", "ko",
    };

    /// <summary>The 8 languages of Voxtral 2507 (model card), ISO 639-1.</summary>
    public static readonly IReadOnlySet<string> Voxtral2507Languages = new HashSet<string>(StringComparer.Ordinal)
    {
        "en", "fr", "de", "es", "it", "pt", "nl", "hi",
    };

    // Voxtral Realtime: 26-layer Ministral decoder, 8 KV heads of 128, sliding window 8192 tokens, f16 cache:
    // 8192 × 26 × 8 × 128 × 2 (K, V) × 2 bytes ≈ 0.87 GB, plus the encoder's 750-frame cache and compute buffers.
    private const long RealtimeWorkingBytes = 1_400_000_000;

    // Voxtral Small: 40-layer decoder, 8 KV heads of 128, f16 cache capped at 8192 tokens (about 8 minutes of speech):
    // 8192 × 40 × 8 × 128 × 2 × 2 bytes ≈ 1.34 GB, plus the Whisper-large encoder's activations and buffers.
    private const long SmallWorkingBytes = 2_300_000_000;
    public const int SmallContextTokens = 8192;

    private static readonly PublishedScore RealtimeFrench = new("WER", 6.29, "FLEURS français (676 phrases)",
        "Q8_0, retard 480 ms, lot de 8 ; matériel non précisé par transcribe.cpp", TranscribeCppDocs + "voxtral-realtime.md");
    private static readonly PublishedScore RealtimeEnglish = new("WER", 2.08, "LibriSpeech test-clean (anglais)",
        "Q4_K_M et Q5_K_M, NVIDIA L40S, retard 480 ms", TranscribeCppDocs + "voxtral-realtime.md");
    private static readonly PublishedScore SmallFrench = new("WER", 3.86, "FLEURS français",
        "Q8_0 ; matériel non précisé par transcribe.cpp", TranscribeCppDocs + "voxtral-small-24b-2507.md");

    public static readonly TranscribeCppSpec VoxtralMiniQ5 = new(
        new(MiniRepository, MiniRevision, "Voxtral-Mini-4B-Realtime-2602-Q5_K_M.gguf",
            "e20a7582c5cf8159454c909b7f57b184b287cb3d7c3ec85744727a2cec51b08f", 3_281_439_008, "Q5_K_M"),
        TranscribeCppMode.Streaming, IsExperimental: false, RealtimeWorkingBytes, [RealtimeFrench, RealtimeEnglish]);

    public static readonly TranscribeCppSpec VoxtralMiniQ4 = new(
        new(MiniRepository, MiniRevision, "Voxtral-Mini-4B-Realtime-2602-Q4_K_M.gguf",
            "39dc1f65539373a406edea7490505822d77c12edff521744678717eef4da4723", 2_830_493_984, "Q4_K_M"),
        TranscribeCppMode.Streaming, IsExperimental: false, RealtimeWorkingBytes, [RealtimeFrench, RealtimeEnglish]);

    public static readonly TranscribeCppSpec VoxtralSmallQ4 = new(
        new(SmallRepository, SmallRevision, "Voxtral-Small-24B-2507-Q4_K_M.gguf",
            "0da1b866c0eb2ce805678c18a7fb1e413320e4ad3ccbef7160707b65bae937a3", 14_302_261_728, "Q4_K_M"),
        TranscribeCppMode.Offline, IsExperimental: true, SmallWorkingBytes, [SmallFrench], SmallContextTokens);

    public static IReadOnlyList<TranscribeCppSpec> All => [VoxtralMiniQ5, VoxtralMiniQ4, VoxtralSmallQ4];

    /// <summary>
    /// The spec of a GGUF file from the dynamic catalog: a pinned one above when it is the same file, otherwise an
    /// estimate from its family and size (decoder cache and buffers, about 15 % of the weights, at least 0.5 GB).
    /// </summary>
    /// <param name="family">The GGUF family (general.architecture), e.g. voxtral_realtime.</param>
    /// <param name="streaming">Whether the catalog says the model streams.</param>
    public static TranscribeCppSpec SpecFor(string family, GgufFile file, bool streaming)
    {
        foreach (var pinned in All)
            if (string.Equals(pinned.File.Sha256, file.Sha256, StringComparison.OrdinalIgnoreCase) && pinned.File.Bytes == file.Bytes)
                return pinned with { File = file };
        var working = family switch
        {
            "voxtral_realtime" => RealtimeWorkingBytes,
            _ => Math.Max(500_000_000, file.Bytes * 15 / 100),
        };
        // Voxtral 2507 has a hard-capped context: capping it bounds its cache (TranscribeCppRequest.ContextTokens).
        var context = family == "voxtral" ? SmallContextTokens : 0;
        return new TranscribeCppSpec(file, streaming ? TranscribeCppMode.Streaming : TranscribeCppMode.Offline,
            IsExperimental: file.Bytes > 10_000_000_000, working, [], context);
    }
}

/// <summary>The engine bundled with the app (windows/src/OpenClicky.Windows/TranscribeNative.targets).</summary>
public static class TranscribeCppEngineFacts
{
    /// <summary>The id catalog entries use (Speech/Catalog InferenceEngineRegistry.TranscribeCpp).</summary>
    public const string EngineId = "transcribe-cpp";

    /// <summary>The transcribe.cpp release whose Windows build is bundled; the helper refuses any other.</summary>
    public const string Version = "0.5.2";

    /// <summary>The public-ABI digest of that release (include/transcribe.abihash), stamped in the bundle's contract.json.</summary>
    public const string HeaderHash = "d550d6960224e260";

    /// <summary>The bundle's folder beside PleyCompanion.exe.</summary>
    public const string FolderName = "transcribe";

    public const string LibraryFileName = "transcribe.dll";

    public static readonly IReadOnlyList<string> GpuBackends = ["vulkan"];

    /// <summary>
    /// The GGUF families (general.architecture) PleyCompanion has checked with this engine, for the dynamic catalog
    /// (InferenceEngine.Families). transcribe.cpp loads more of them; each one joins this list after its own CI test.
    /// </summary>
    public static readonly IReadOnlySet<string> Families = new HashSet<string>(StringComparer.Ordinal) { "voxtral_realtime", "voxtral" };

    public const string HelperFlag = "--pley-transcribe-helper";

    /// <summary>The bundle folder for an app in <paramref name="appDirectory"/>.</summary>
    public static string FolderIn(string appDirectory) => Path.Combine(appDirectory, FolderName);

    /// <summary>Whether the engine's library is in the app's folder (absent from a build without the bundle).</summary>
    public static bool IsBundledIn(string appDirectory) => File.Exists(Path.Combine(FolderIn(appDirectory), LibraryFileName));
}
