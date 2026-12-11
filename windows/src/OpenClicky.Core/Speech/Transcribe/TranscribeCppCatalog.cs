// How the transcribe.cpp models plug into the model manager and the dictation of 0.14 (Mission 2). The dynamic catalog
// (Speech/Catalog) lists them from Handy's public catalog: this file registers the engine those entries name
// (« transcribe-cpp ») and turns a checked entry into a LocalSttModel whose engine is LocalSttEngine.TranscribeCpp,
// installed by GgufDownload (one file, resumable) instead of an archive.
//
// The catalog only brings data: a GGUF file pinned to a Hugging Face commit, with its size and SHA-256, run by the engine
// compiled into the app. Ids follow the catalog's rule (Handy id in lower case, « -gguf », « -- » and the quantization),
// and each variant has its own folder « transcribe-<id> »: removing a model deletes its folder, never another's.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Speech.Transcribe;

public static class TranscribeCppCatalog
{
    /// <summary>The runnable ids of the models the CI probe and the documentation name.</summary>
    public const string VoxtralMiniRealtimeId = "voxtral-mini-4b-realtime-2602-gguf--q5-k-m";
    public const string VoxtralMiniRealtimeLightId = "voxtral-mini-4b-realtime-2602-gguf--q4-k-m";
    public const string VoxtralSmallId = "voxtral-small-24b-2507-gguf--q4-k-m";

    private static readonly Lazy<bool> Bundled = new(() => TranscribeCppEngineFacts.IsBundledIn(AppContext.BaseDirectory));

    /// <summary>The engine as the catalog sees it (listed in BuiltInEngines.All, so it is known before any entry is read).</summary>
    public static readonly InferenceEngine Engine = new(TranscribeCppEngineFacts.EngineId, VoiceModelKind.Stt, TranscribeCppEngineFacts.Version,
        new HashSet<string>(StringComparer.Ordinal) { VoiceModelDownload.PlainFiles })
    {
        Label = "transcribe.cpp",
        Families = TranscribeCppEngineFacts.Families,
        GpuBackends = TranscribeCppEngineFacts.GpuBackends,
        Validate = entry => GgufOf(entry) is null ? "Fichier GGUF absent ou d’une source non vérifiable." : null,
        RequiredFiles = entry => GgufOf(entry) is { } file ? [file.FileName] : [],
        BindStt = Bind,
        IsAvailable = () => TranscribeCppEngine.Shared is not null && Bundled.Value,
        HardwareSummary = HardwareSummaryAsync,
    };

    /// <summary>
    /// The one GGUF file of a runnable entry (one variant), when it is a plain file on huggingface.co pinned to a commit
    /// (GgufDownload.Refusal); null otherwise, and the entry is refused.
    /// </summary>
    public static GgufFile? GgufOf(VoiceCatalogModel entry)
    {
        if (entry.Download is not { Format: VoiceModelDownload.PlainFiles, Files: [var file] }) return null;
        if (!Uri.TryCreate(file.Url, UriKind.Absolute, out var url) || url.Host != "huggingface.co" || url.Query.Length > 0) return null;
        // /<organisation>/<repository>/resolve/<commit>/<file>
        var parts = url.AbsolutePath.Trim('/').Split('/');
        if (parts.Length != 5 || parts[2] != "resolve" || (file.Path is { } path && path != parts[4])) return null;
        var gguf = new GgufFile(parts[0] + "/" + parts[1], parts[3], parts[4], file.Sha256.ToLowerInvariant(), file.Bytes,
            BuiltInEngines.Option(entry, "quant") ?? "");
        return GgufDownload.Refusal(gguf) is null && gguf.Url.AbsoluteUri == url.AbsoluteUri ? gguf : null;
    }

    /// <summary>A checked catalog entry (one variant) as the model the dictation runs; null when its data does not fit.</summary>
    public static LocalSttModel? Bind(VoiceCatalogModel entry)
    {
        if (entry.Kind != VoiceModelKind.Stt || GgufOf(entry) is not { } file) return null;
        if (entry.Download?.StorageFolder is not { } folder || !BuiltInEngines.SafeName(folder)) return null;
        var family = BuiltInEngines.Option(entry, "family") ?? "";
        var spec = TranscribeCppModels.SpecFor(family, file, entry.Streaming == VoiceStreaming.Native);
        var languages = entry.Languages is { Count: > 0 } codes ? new HashSet<string>(codes, StringComparer.Ordinal) : null;
        return Model(CatalogBindings.Info(entry), folder, spec, languages);
    }

    private static LocalSttModel Model(VoiceModelInfo info, string storageFolder, TranscribeCppSpec spec, IReadOnlySet<string>? languages)
    {
        var file = spec.File;
        var package = new VoiceModelPackage(storageFolder, "", new ModelDownload(file.Url, file.Sha256, file.Bytes),
            folder => GgufDownload.IsInstalledIn(file, folder))
        {
            InstallOverride = (folder, progress, cancellationToken) => new GgufDownload().InstallAsync(file, folder, progress, cancellationToken),
        };
        return new LocalSttModel(info, package)
        {
            Engine = LocalSttEngine.TranscribeCpp,
            Files = [file.FileName],
            LanguageCodes = languages,
            Gguf = spec,
        };
    }

    /// <summary>
    /// The card's reading of this PC (« Sur le GPU … : environ 4,0 Go de mémoire vidéo sur 16,0 Go »): the engine's own
    /// devices (it starts the helper, loads no model), the RAM and the free disk space. Null when the engine is absent.
    /// </summary>
    private static async Task<string?> HardwareSummaryAsync(VoiceCatalogModel entry, CancellationToken cancellationToken)
    {
        if (Bind(entry) is not { Gguf: { } spec } model || TranscribeCppEngine.Shared is not { } engine || !Bundled.Value) return null;
        var info = await engine.InfoAsync(cancellationToken).ConfigureAwait(false);
        long freeDisk = 0;
        try { freeDisk = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(OpenClickyPaths.ModelsDirectory))!).AvailableFreeSpace; }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException) { }
        var pc = HardwareSnapshot.From(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, info.Devices, freeDisk);
        var fit = HardwareFit.Assess(spec, pc, GgufDownload.PartialBytes(spec.File, model.Package.ModelFolder));
        return fit.DiskIsEnough ? fit.Summary : fit.Summary + " Espace disque insuffisant pour le téléchargement.";
    }

    /// <summary>The file the engine loads for <paramref name="model"/>.</summary>
    public static TranscribeCppModelFile FileOf(LocalSttModel model) =>
        new(GgufDownload.TargetPath(model.Gguf!.File, model.Package.ModelFolder), model.Gguf);

    /// <summary>Why <paramref name="model"/> cannot hear a take now (null: it can).</summary>
    public static string? UnavailableReason(LocalSttModel model)
    {
        if (TranscribeCppEngine.Shared is null || !TranscribeCppEngineFacts.IsBundledIn(AppContext.BaseDirectory))
            return "Le moteur transcribe.cpp est absent de cette version ; choisissez un autre modèle";
        return null;
    }

    /// <summary>
    /// The take session for a transcribe.cpp model: real streaming for Voxtral Realtime; for an offline model (Voxtral
    /// Small), the take is read once on release, with no live words (reading a 24B model every second would never keep up).
    /// </summary>
    public static IBuddyStreamingTranscriptionSession StartSession(LocalSttModel model, string? language,
        Action<string> onTranscriptUpdate, Action<string> onFinalTranscriptReady, Action<Exception> onError)
    {
        var engine = TranscribeCppEngine.Shared ?? throw new TranscribeCppException("Le moteur transcribe.cpp n’est pas disponible.");
        var file = FileOf(model);
        if (model.Gguf!.Mode == TranscribeCppMode.Streaming)
            return new TranscribeCppStreamingSession(engine, file, onTranscriptUpdate, onFinalTranscriptReady, onError,
                snapshot => LiveTranscript.Publish(snapshot));
        engine.Prepare(file);
        var hint = model.LanguageHint(language, ReplyLanguage.CurrentCode);
        return new ParakeetTranscriptionSession(onTranscriptUpdate, onFinalTranscriptReady, onError,
            async (pcm16, cancellationToken) => (await engine.RunAsync(file, pcm16, hint, cancellationToken).ConfigureAwait(false)).Text.Trim(),
            liveWords: false, finalTranscriptFallbackDelay: TimeSpan.FromMinutes(3), cancelFinalRead: true);
    }

    /// <summary>Reads a whole take (the microphone test, the probes).</summary>
    public static async Task<string> TranscribeAsync(LocalSttModel model, byte[] pcm16, string? language, CancellationToken cancellationToken)
    {
        var engine = TranscribeCppEngine.Shared ?? throw new TranscribeCppException("Le moteur transcribe.cpp n’est pas disponible.");
        if (pcm16.Length == 0)
        {
            await engine.LoadAsync(FileOf(model), cancellationToken).ConfigureAwait(false);
            return "";
        }
        var reply = await engine.RunAsync(FileOf(model), pcm16, model.LanguageHint(language, ReplyLanguage.CurrentCode), cancellationToken).ConfigureAwait(false);
        return reply.Text.Trim();
    }
}

/// <summary>
/// The words of the streaming take in progress, split into settled and tentative, for a view that shows them apart (the
/// orb shows the whole line through the usual live words). Plain values, no event: a view reads them when it redraws.
/// </summary>
public static class LiveTranscript
{
    private static StreamingTranscript? latest;

    public static StreamingTranscript? Latest => Volatile.Read(ref latest);

    public static void Publish(StreamingTranscript snapshot) => Volatile.Write(ref latest, snapshot);

    public static void Clear() => Volatile.Write(ref latest, null);
}
