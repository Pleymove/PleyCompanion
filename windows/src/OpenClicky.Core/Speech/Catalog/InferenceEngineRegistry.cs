// The inference engines compiled into PleyCompanion. A catalog entry can only name one of these: the catalog never
// brings an engine, a script or a native library of its own. An engine checks the entries meant for it (format, files,
// options) before the model manager offers them; an entry for an unknown or too old engine is shown as « Nécessite une
// mise à jour de PleyCompanion » and cannot be downloaded.

namespace OpenClicky.Core.Speech.Catalog;

/// <summary>One engine the app contains.</summary>
/// <param name="Id">The id catalog entries use ("sherpa-onnx-whisper", "transcribe-cpp"…).</param>
/// <param name="Kind">What it does.</param>
/// <param name="Version">The build bundled with this app (compared with an entry's minEngineVersion).</param>
/// <param name="Formats">The download formats it accepts (VoiceModelDownload.TarBz2, PlainFiles).</param>
public sealed record InferenceEngine(string Id, VoiceModelKind Kind, string Version, IReadOnlySet<string> Formats)
{
    /// <summary>The French label shown on the card ("sherpa-onnx", "transcribe.cpp").</summary>
    public string Label { get; init; } = Id;

    /// <summary>The engine-specific check of an entry: null when it can run it, else the reason, in French.</summary>
    public Func<VoiceCatalogModel, string?> Validate { get; init; } = _ => null;

    /// <summary>The files that must be in the model folder for the model to count as installed (relative paths).</summary>
    public Func<VoiceCatalogModel, IReadOnlyList<string>> RequiredFiles { get; init; } = model =>
        model.Download?.Files?.Select(file => file.Path ?? "").Where(path => path.Length > 0).ToList() ?? [];

    /// <summary>Whether the engine can load on this PC now (native library present, CPU features).</summary>
    public Func<bool> IsAvailable { get; init; } = () => true;

    /// <summary>
    /// Turns a validated recognition entry into the model the runtime runs (its files, package and engine), for an entry
    /// the code does not already know (VoiceModelCatalog). Null: this engine cannot run new entries yet.
    /// </summary>
    public Func<VoiceCatalogModel, LocalSttModel?>? BindStt { get; init; }

    /// <summary>The same for a synthesis entry (Mission 3 sets it for the engines that can run new voices).</summary>
    public Func<VoiceCatalogModel, LocalTtsModel?>? BindTts { get; init; }

    /// <summary>The model families it loads (engineOptions["family"], a GGUF's general.architecture); null: any.</summary>
    public IReadOnlySet<string>? Families { get; init; }

    /// <summary>The GPU back-ends this build can use ("cuda", "vulkan"); empty: CPU only.</summary>
    public IReadOnlyList<string> GpuBackends { get; init; } = [];

    /// <summary>
    /// The engine's own reading of this PC for a model (« Trop juste pour les 16,0 Go du GPU… »), shown on the model's
    /// card instead of the generic estimate. Called off the interface thread; null: the generic estimate stays.
    /// </summary>
    public Func<VoiceCatalogModel, CancellationToken, Task<string?>>? HardwareSummary { get; init; }
}

/// <summary>Why a catalog entry cannot be offered on this PC.</summary>
public enum EngineSupport
{
    Supported,
    /// <summary>No engine with that id in this app: a newer PleyCompanion is needed.</summary>
    UnknownEngine,
    /// <summary>The engine is older than the entry's minEngineVersion, or the app older than its minAppVersion.</summary>
    EngineTooOld,
    /// <summary>The engine refused the entry (format, files or options it cannot use).</summary>
    Rejected,
    /// <summary>The engine cannot load on this PC (missing native library, CPU without AVX2…).</summary>
    Unavailable,
}

public sealed record EngineSupportResult(EngineSupport Support, string? Reason)
{
    public bool IsSupported => Support == EngineSupport.Supported;
}

/// <summary>The engines this app contains. Engines register once at start-up, before the catalog is read.</summary>
public static class InferenceEngineRegistry
{
    // Engine ids used by the catalog. Never rename one: catalog entries name them.
    public const string SherpaTransducer = "sherpa-onnx-transducer";
    public const string SherpaWhisper = "sherpa-onnx-whisper";
    public const string SherpaCanary = "sherpa-onnx-canary";
    public const string SherpaMoonshine = "sherpa-onnx-moonshine";
    public const string SherpaVits = "sherpa-onnx-vits";
    public const string SherpaKokoro = "sherpa-onnx-kokoro";
    public const string PocketTts = "pocket-tts";
    /// <summary>transcribe.cpp (GGUF: Voxtral…), registered by the Voxtral mission (Speech/Transcribe).</summary>
    public const string TranscribeCpp = "transcribe-cpp";

    /// <summary>The sherpa-onnx build bundled with the app (NuGet org.k2fsa.sherpa.onnx).</summary>
    public const string SherpaOnnxVersion = "1.13.8";

    private static readonly object Gate = new();
    private static readonly Dictionary<string, InferenceEngine> Engines = new(StringComparer.Ordinal);

    static InferenceEngineRegistry()
    {
        foreach (var engine in BuiltInEngines.All) Engines[engine.Id] = engine;
    }

    /// <summary>Adds or replaces an engine (the Windows app registers availability checks; tests register fakes).</summary>
    public static void Register(InferenceEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        lock (Gate) Engines[engine.Id] = engine;
    }

    public static InferenceEngine? Find(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        lock (Gate) return Engines.GetValueOrDefault(id);
    }

    public static IReadOnlyList<InferenceEngine> All
    {
        get { lock (Gate) return Engines.Values.ToList(); }
    }

    /// <summary>Whether this app can download and run <paramref name="model"/>.</summary>
    public static EngineSupportResult Check(VoiceCatalogModel model, string appVersion)
    {
        if (Find(model.Engine) is not { } engine || engine.Kind != model.Kind)
            return new(EngineSupport.UnknownEngine, model.Engine == TranscribeCpp
                ? "Nécessite le moteur transcribe.cpp, pas encore intégré à cette version."
                : "Nécessite une version plus récente de PleyCompanion.");
        if (!VersionText.IsAtLeast(engine.Version, model.MinEngineVersion) || !VersionText.IsAtLeast(appVersion, model.MinAppVersion))
            return new(EngineSupport.EngineTooOld, "Nécessite une version plus récente de PleyCompanion.");
        if (model.Download is { } download && !engine.Formats.Contains(download.Format))
            return new(EngineSupport.Rejected, "Format de téléchargement non pris en charge.");
        if (engine.Families is { } families && !families.Contains(BuiltInEngines.Option(model, "family") ?? ""))
            return new(EngineSupport.Rejected, "Famille de modèle pas encore prise en charge par le moteur intégré.");
        if (engine.Validate(model) is { } reason) return new(EngineSupport.Rejected, reason);
        if (!engine.IsAvailable()) return new(EngineSupport.Unavailable, "Le moteur de ce modèle ne peut pas démarrer sur ce PC.");
        return new(EngineSupport.Supported, null);
    }
}

/// <summary>Dotted numeric versions ("1.13.8", "0.14.0-beta.2" compares as 0.14.0).</summary>
public static class VersionText
{
    /// <summary>True when <paramref name="have"/> ≥ <paramref name="need"/>; a missing or unreadable need is always met.</summary>
    public static bool IsAtLeast(string? have, string? need)
    {
        if (string.IsNullOrWhiteSpace(need) || Parse(need) is not { } required) return true;
        return Parse(have) is { } actual && actual >= required;
    }

    public static Version? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var core = text.Trim().TrimStart('v', 'V');
        var cut = core.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0) core = core[..cut];
        var parts = core.Split('.');
        if (parts.Length is < 1 or > 4 || parts.Any(part => part.Length == 0 || !part.All(char.IsAsciiDigit))) return null;
        var numbers = parts.Select(part => int.TryParse(part, out var value) ? value : -1).ToList();
        if (numbers.Any(number => number < 0)) return null;
        while (numbers.Count < 3) numbers.Add(0);
        return numbers.Count == 3 ? new Version(numbers[0], numbers[1], numbers[2]) : new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
    }
}
