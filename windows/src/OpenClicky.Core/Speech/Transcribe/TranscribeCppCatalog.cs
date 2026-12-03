// How the transcribe.cpp models plug into the model manager and the dictation of 0.14 (Mission 2), until the dynamic
// catalog (Speech/Catalog, Mission 1) lists them from its signed manifest: each is a LocalSttModel whose engine is
// LocalSttEngine.TranscribeCpp, installed by GgufDownload (one file, resumable) instead of an archive.
//
// Ids follow the dynamic catalog's rule (Handy id in lower case, « -gguf », « -- » and the quantization), and each variant
// has its own folder « transcribe-<id> »: removing a model deletes its folder, so two variants never share one.
//
// The cards carry only published figures (never a made-up score): the 1-to-5 bars stay hidden (0), and the detail line
// gives the published French error rate with its conditions.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;

namespace OpenClicky.Core.Speech.Transcribe;

public static class TranscribeCppCatalog
{
    private static readonly ModelLicense Apache2 = ModelLicense.Apache2;

    public static readonly LocalSttModel VoxtralMiniRealtime = Model(
        new("voxtral-mini-4b-realtime-2602-gguf--q5-k-m", "Voxtral Mini 4B Realtime",
            "Mistral · temps réel · GGUF Q5_K_M · erreurs FLEURS français 6,3 % (publié, Q8_0) · GPU conseillé",
            "13 langues dont le français · détection automatique", "3,3 Go") { License = Apache2 },
        "transcribe-voxtral-mini-4b-realtime-2602-gguf--q5-k-m", TranscribeCppModels.VoxtralMiniQ5, TranscribeCppModels.RealtimeLanguages);

    public static readonly LocalSttModel VoxtralMiniRealtimeLight = Model(
        new("voxtral-mini-4b-realtime-2602-gguf--q4-k-m", "Voxtral Mini 4B Realtime · léger",
            "Mistral · temps réel · GGUF Q4_K_M, 450 Mo de moins · même précision publiée en anglais",
            "13 langues dont le français · détection automatique", "2,8 Go") { License = Apache2 },
        "transcribe-voxtral-mini-4b-realtime-2602-gguf--q4-k-m", TranscribeCppModels.VoxtralMiniQ4, TranscribeCppModels.RealtimeLanguages);

    public static readonly LocalSttModel VoxtralSmall = Model(
        new("voxtral-small-24b-2507-gguf--q4-k-m", "Voxtral Small 24B · expérimental",
            "Mistral · matériel puissant · GGUF Q4_K_M · sans temps réel · erreurs FLEURS français 3,9 % (publié, Q8_0)",
            "8 langues dont le français · détection automatique", "14,3 Go") { License = Apache2 },
        "transcribe-voxtral-small-24b-2507-gguf--q4-k-m", TranscribeCppModels.VoxtralSmallQ4, TranscribeCppModels.Voxtral2507Languages);

    /// <summary>The order the model manager lists them, after the sherpa-onnx models.</summary>
    public static IReadOnlyList<LocalSttModel> All => [VoxtralMiniRealtime, VoxtralMiniRealtimeLight, VoxtralSmall];

    private static LocalSttModel Model(VoiceModelInfo info, string storageFolder, TranscribeCppSpec spec, IReadOnlySet<string> languages)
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
