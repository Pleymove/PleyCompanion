using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Speech;

public sealed record VoiceModelPackage(string StorageFolder, string ArchiveFolder, ModelDownload Download,
    Func<string, bool> HasRequiredFiles)
{
    public Func<string, Action<double>, CancellationToken, Task>? InstallOverride { get; init; }

    /// <summary>
    /// When several models share one folder (the quantizations of a GGUF model), the files this one owns, relative to
    /// ModelFolder: removing it deletes only them (and their ".partial"), and the folder once empty. Null: the whole folder.
    /// </summary>
    public IReadOnlyList<string>? OwnedFiles { get; init; }
    public string Folder => Path.Combine(OpenClickyPaths.ModelsDirectory, StorageFolder);
    public string ModelFolder => Path.Combine(Folder, ArchiveFolder);
    public bool IsInstalled => HasRequiredFiles(ModelFolder);
}

public sealed record VoiceModelInfo(string Id, string Name, string Detail, string Languages, string Size)
{
    /// <summary>Indicative accuracy (recognition) or naturalness (voices), 1 to 5, for the model manager's bars.</summary>
    public int Quality { get; init; }

    /// <summary>Indicative speed on a typical x64 CPU, 1 to 5.</summary>
    public int Speed { get; init; }

    /// <summary>The model PleyCompanion recommends for French on Windows (the preferred setup).</summary>
    public bool IsRecommended { get; init; }

    /// <summary>The licence of the weights (or of the recordings they were trained on), shown on the model's card.</summary>
    public ModelLicense? License { get; init; }
}

/// <summary>Whether a model's licence lets people use it in a commercial setting.</summary>
public enum ModelCommercialUse
{
    /// <summary>Commercial use allowed (MIT, Apache 2.0, CC BY, CC0, AGPL…).</summary>
    Allowed,
    /// <summary>The licence forbids commercial use (CC BY-NC, research-only).</summary>
    NonCommercial,
    /// <summary>The model's own licence allows it, but it was fine-tuned from a voice whose licence forbids it or is not given.</summary>
    Unclear,
}

/// <summary>A model's licence: its short name, what it allows, and why when that is not obvious.</summary>
public sealed record ModelLicense(string Name, ModelCommercialUse CommercialUse, string? Note = null)
{
    public static readonly ModelLicense Mit = new("MIT", ModelCommercialUse.Allowed);
    public static readonly ModelLicense Apache2 = new("Apache 2.0", ModelCommercialUse.Allowed);
    public static readonly ModelLicense CcBy4 = new("CC BY 4.0", ModelCommercialUse.Allowed);
}

/// <summary>How sherpa-onnx's offline recognizer runs a local recognition model.</summary>
public enum LocalSttEngine
{
    /// <summary>NVIDIA NeMo transducer (Parakeet TDT): encoder, decoder, joiner, tokens.</summary>
    NemoTransducer,
    /// <summary>OpenAI Whisper: encoder, decoder, tokens; detects the language itself when none is given.</summary>
    Whisper,
    /// <summary>NVIDIA Canary: encoder, decoder, tokens; must be told the language it hears.</summary>
    Canary,
    /// <summary>Useful Sensors Moonshine: preprocessor, encoder, uncached and cached decoders, tokens.</summary>
    Moonshine,
    /// <summary>transcribe.cpp (not sherpa-onnx): one GGUF file, run by its own helper (Speech/Transcribe, Voxtral).</summary>
    TranscribeCpp,
}

/// <summary>The files each engine reads, in the order the helper hands them to sherpa-onnx.</summary>
public static class LocalSttFiles
{
    public static IReadOnlyList<string> For(LocalSttEngine engine, string prefix = "") => engine switch
    {
        LocalSttEngine.Whisper => [$"{prefix}-encoder.int8.onnx", $"{prefix}-decoder.int8.onnx", $"{prefix}-tokens.txt"],
        LocalSttEngine.Canary => ["encoder.int8.onnx", "decoder.int8.onnx", "tokens.txt"],
        LocalSttEngine.Moonshine => ["preprocess.onnx", "encode.int8.onnx", "uncached_decode.int8.onnx", "cached_decode.int8.onnx", "tokens.txt"],
        _ => ParakeetFacts.ModelFileNames,
    };

    /// <summary>The sherpa-onnx engine can be loaded and every file is in <paramref name="folder"/>.</summary>
    public static bool AreIn(string folder, IReadOnlyList<string> files) =>
        KokoroVoice.EngineIsAvailable() && files.All(name => File.Exists(Path.Combine(folder, name)));
}

public sealed record LocalSttModel(VoiceModelInfo Info, VoiceModelPackage Package)
{
    public LocalSttEngine Engine { get; init; } = LocalSttEngine.NemoTransducer;

    /// <summary>The model's files, in the order <see cref="LocalSttFiles.For"/> gives them.</summary>
    public IReadOnlyList<string> Files { get; init; } = ParakeetFacts.ModelFileNames;

    /// <summary>The languages it hears (ISO 639-1); null: any.</summary>
    public IReadOnlySet<string>? LanguageCodes { get; init; } = ParakeetFacts.LanguageCodes;

    /// <summary>The GGUF file and needs of a transcribe.cpp model (<see cref="LocalSttEngine.TranscribeCpp"/>); null otherwise.</summary>
    public TranscribeCppSpec? Gguf { get; init; }

    /// <summary>Whether it hears <paramref name="bareLanguageCode"/> (null: auto-detect, which every model accepts).</summary>
    public bool Hears(string? bareLanguageCode) =>
        string.IsNullOrEmpty(bareLanguageCode) || LanguageCodes is null || LanguageCodes.Contains(bareLanguageCode);

    /// <summary>
    /// The language handed to the engine. Whisper detects it when given none (auto-detect); Canary must be told, so an
    /// auto-detected take uses <paramref name="fallback"/> (the assistant's language) when it hears it, else English.
    /// The transducers and Moonshine ignore it (null).
    /// </summary>
    public string? LanguageHint(string? requested, string? fallback) => Engine switch
    {
        LocalSttEngine.Whisper => !string.IsNullOrEmpty(requested) && Hears(requested) ? requested : null,
        LocalSttEngine.Canary => !string.IsNullOrEmpty(requested) && Hears(requested) ? requested
            : !string.IsNullOrEmpty(fallback) && Hears(fallback) ? fallback : "en",
        // Voxtral 2507 takes a hint (it detects the language without one); Voxtral Realtime ignores it.
        LocalSttEngine.TranscribeCpp => !string.IsNullOrEmpty(requested) && Hears(requested) ? requested : null,
        _ => null,
    };
}

public sealed record LocalTtsModel(VoiceModelInfo Info, VoiceModelPackage Package, string HelperFlag,
    SpeechVoiceChoice Choice, Func<string, int?, KokoroVoice.Speaker?> SpeakerFor, Func<string, string> LanguageHint)
{
    /// <summary>A Piper (VITS) voice: its .onnx file, beside tokens.txt and espeak-ng-data. Null for Kokoro and Pocket.</summary>
    public string? VitsModelFile { get; init; }
}

/// <summary>The packaged CPU models and their on-disk contracts. Keep legacy storage names stable.</summary>
public static class VoiceModelCatalog
{
    // Declared first: the models below read them while the class initializes (static fields run in this order).
    private const string WhisperLanguages = "Près de 100 langues · détection automatique";

    /// <summary>The languages Whisper knows (its tokenizer's list, ISO 639-1 where there is one).</summary>
    public static readonly IReadOnlySet<string> WhisperLanguageCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        "en", "zh", "de", "es", "ru", "ko", "fr", "ja", "pt", "tr", "pl", "ca", "nl", "ar", "sv", "it", "id", "hi", "fi", "vi",
        "he", "uk", "el", "ms", "cs", "ro", "da", "hu", "ta", "no", "th", "ur", "hr", "bg", "lt", "la", "mi", "ml", "cy", "sk",
        "te", "fa", "lv", "bn", "sr", "az", "sl", "kn", "et", "mk", "br", "eu", "is", "hy", "ne", "mn", "bs", "kk", "sq", "sw",
        "gl", "mr", "pa", "si", "km", "sn", "yo", "so", "af", "oc", "ka", "be", "tg", "sd", "gu", "am", "yi", "lo", "uz", "fo",
        "ht", "ps", "tk", "nn", "mt", "sa", "lb", "my", "bo", "tl", "mg", "as", "tt", "haw", "ln", "ha", "ba", "jw", "su", "yue",
    };
    private static readonly IReadOnlySet<string> EnglishOnly = new HashSet<string>(StringComparer.Ordinal) { "en" };
    private const string SherpaReleases = "https://github.com/k2-fsa/sherpa-onnx/releases/download/";

    // Licences, from each archive's model card (Piper) or README (sherpa-onnx), checked on 2 December 2026.
    // Declared before the models that use them (static fields initialise in order).
    private const string FromLessac = "affinée à partir de la voix anglaise Lessac, dont les enregistrements sont réservés à la recherche";
    private static readonly ModelLicense SiwisLicense = new("CC BY 4.0 (enregistrements)", ModelCommercialUse.Unclear, FromLessac);
    private static readonly ModelLicense TomLicense = new("AGPL v3", ModelCommercialUse.Allowed);
    private static readonly ModelLicense GillesLicense = new("CC0 (enregistrements)", ModelCommercialUse.Unclear,
        "affinée à partir de la voix anglaise Ryan, dont la fiche ne donne pas la licence");
    private static readonly ModelLicense MiroLicense = new("CC BY-NC-SA 4.0", ModelCommercialUse.NonCommercial);
    private static readonly ModelLicense UpmcLicense = new("CC BY-SA 4.0 (enregistrements)", ModelCommercialUse.Unclear, FromLessac);
    private static readonly ModelLicense LessacLicense = new("Blizzard 2013 (recherche)", ModelCommercialUse.NonCommercial,
        "enregistrements réservés à la recherche");
    private static readonly ModelLicense PocketLicense = new("CC BY 4.0 · voix CC0", ModelCommercialUse.Allowed);

    public static readonly LocalSttModel ParakeetV3 = new(
        new("parakeet-v3", "Parakeet V3", "NVIDIA Parakeet TDT 0.6B · ONNX int8", "25 langues européennes · détection automatique", "465 Mio") { Quality = 4, Speed = 4, License = ModelLicense.CcBy4 },
        new("Parakeet", ParakeetFacts.ModelFolderName,
            new(new Uri("https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8.tar.bz2"),
                "1495e91b59d7fc53ddca91f3431758ec99f8fa253fdb0e1e851be0f72b14b0f9", 487_211_443),
            ParakeetFacts.IsInstalledIn));

    public static readonly LocalSttModel ParakeetUltra = new(
        new("parakeet-ultra", "Parakeet Ultra", "Parakeet V3 affiné par Moondream · ONNX int8", "25 langues européennes · détection automatique", "465 Mio") { Quality = 5, Speed = 4, IsRecommended = false, License = ModelLicense.CcBy4 },
        new("ParakeetUltra", "sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8",
            new(new Uri("https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8.tar.bz2"),
                "d216b71d7f628b3f2f2a20ee7ead39ff0b075984959eb4bf6ddf8dc8da737c09", 487_134_290),
            ParakeetFacts.IsInstalledIn));

    public static readonly VoiceModelInfo Moonshine = new("moonshine", "Moonshine Tiny",
        "Useful Sensors · ONNX int8", "Anglais", "Inclus dans l’installateur") { Quality = 2, Speed = 5, License = ModelLicense.Mit };

    public static readonly LocalTtsModel Kokoro = new(
        new("kokoro", "Kokoro v1.0", "82 millions de paramètres · ONNX · plusieurs voix", "Français, anglais, espagnol, italien, portugais, hindi, japonais, mandarin", "350 Mo") { Quality = 4, Speed = 4, License = ModelLicense.Apache2 },
        new("Kokoro", "kokoro-multi-lang-v1_0",
            new(new Uri("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kokoro-multi-lang-v1_0.tar.bz2"),
                "60703707bc05ccd48d60e1eb723f38b07d6e474795a0b6a588d7220400e0f7a4", 349_886_476),
            KokoroVoice.IsInstalledIn),
        KokoroVoice.HelperFlag, SpeechVoiceChoice.Kokoro, KokoroVoice.SpeakerFor, KokoroVoice.LanguageHint);

    public static readonly LocalTtsModel Piper = new(
        new("piper-siwis", "Piper · Siwis", "VITS · voix Siwis · 22,05 kHz", "Français (France)", "67 Mo") { Quality = 3, Speed = 5, License = SiwisLicense },
        new("PiperSiwis", "vits-piper-fr_FR-siwis-medium",
            new(new Uri("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/vits-piper-fr_FR-siwis-medium.tar.bz2"),
                "375909aa30842b3a4efa10b1beb1d761af792960ae6873b4d53889f96c66195b", 67_207_459),
            folder => KokoroVoice.EngineIsAvailable()
                && File.Exists(Path.Combine(folder, "fr_FR-siwis-medium.onnx"))
                && File.Exists(Path.Combine(folder, "tokens.txt"))
                && Directory.Exists(Path.Combine(folder, "espeak-ng-data"))),
        "--pley-piper-helper", SpeechVoiceChoice.Piper,
        (language, _) => language == "fr" ? new KokoroVoice.Speaker(0, "Siwis", "fr", "France") : null,
        _ => "fr-fr") { VitsModelFile = "fr_FR-siwis-medium.onnx" };

    // MARK: More recognition models (0.14). sherpa-onnx's asr-models release; only the int8 files are unpacked.

    public static readonly LocalSttModel Canary = Recognizer(
        new("canary-180m-flash", "Canary 180M Flash", "NVIDIA Canary · 180 M de paramètres · ONNX int8 · ponctuation",
            "Français, anglais, allemand, espagnol", "147 Mio") { Quality = 4, Speed = 4, License = ModelLicense.CcBy4 },
        "Canary180mFlash", "sherpa-onnx-nemo-canary-180m-flash-en-es-de-fr-int8",
        "7a38ed8b13f014ad632b09ff8d22e0c6f1359dd046af9235d281dfae841b9ab9", 153_692_328,
        LocalSttEngine.Canary, "", new HashSet<string>(StringComparer.Ordinal) { "en", "es", "de", "fr" });

    public static readonly LocalSttModel WhisperTurbo = Recognizer(
        new("whisper-turbo", "Whisper Turbo", "OpenAI Whisper large-v3-turbo · 809 M de paramètres · ONNX int8",
            WhisperLanguages, "538 Mio") { Quality = 4, Speed = 2, License = ModelLicense.Mit },
        "WhisperTurbo", "sherpa-onnx-whisper-turbo",
        "b11acbbcd660b44a8e0df33724feb5aaa709cf65668f2823d59f656312544f22", 563_790_207,
        LocalSttEngine.Whisper, "turbo", WhisperLanguageCodes);

    public static readonly LocalSttModel WhisperSmall = Recognizer(
        new("whisper-small", "Whisper Small", "OpenAI Whisper · 244 M de paramètres · ONNX int8",
            WhisperLanguages, "610 Mio") { Quality = 3, Speed = 3, License = ModelLicense.Mit },
        "WhisperSmall", "sherpa-onnx-whisper-small",
        "486a46afbb7ba798507190ffe02fea2dd726049af212e774537efac6afb210a6", 639_387_718,
        LocalSttEngine.Whisper, "small", WhisperLanguageCodes);

    public static readonly LocalSttModel WhisperBase = Recognizer(
        new("whisper-base", "Whisper Base", "OpenAI Whisper · 74 M de paramètres · ONNX int8",
            WhisperLanguages, "198 Mio") { Quality = 2, Speed = 4, License = ModelLicense.Mit },
        "WhisperBase", "sherpa-onnx-whisper-base",
        "911b2083efd7c0dca2ac3b358b75222660dc09fb716d64fbfc417ba6c99ff3de", 207_557_382,
        LocalSttEngine.Whisper, "base", WhisperLanguageCodes);

    public static readonly LocalSttModel WhisperTiny = Recognizer(
        new("whisper-tiny", "Whisper Tiny", "OpenAI Whisper · 39 M de paramètres · ONNX int8",
            WhisperLanguages, "111 Mio") { Quality = 1, Speed = 5, License = ModelLicense.Mit },
        "WhisperTiny", "sherpa-onnx-whisper-tiny",
        "c46116994e539aa165266d96b325252728429c12535eb9d8b6a2b10f129e66b1", 116_204_861,
        LocalSttEngine.Whisper, "tiny", WhisperLanguageCodes);

    public static readonly LocalSttModel ParakeetV2English = Recognizer(
        new("parakeet-v2-en", "Parakeet V2 · anglais", "NVIDIA Parakeet TDT 0.6B v2 · ONNX int8",
            "Anglais", "460 Mio") { Quality = 5, Speed = 4, License = ModelLicense.CcBy4 },
        "ParakeetV2English", "sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8",
        "6fc4426b54aa549a0019b8a75b8dea59164e71790a37ac56a045ad57f915f714", 482_440_461,
        LocalSttEngine.NemoTransducer, "", EnglishOnly);

    public static readonly LocalSttModel MoonshineBase = Recognizer(
        new("moonshine-base-en", "Moonshine Base", "Useful Sensors · 61 M de paramètres · ONNX int8",
            "Anglais", "239 Mio") { Quality = 3, Speed = 5, License = ModelLicense.Mit },
        "MoonshineBase", "sherpa-onnx-moonshine-base-en-int8",
        "21870cecaa2e44e4e2bf63e02d1072bed183ccd10284871353bd9d24dad14e5e", 250_807_309,
        LocalSttEngine.Moonshine, "", EnglishOnly);

    // MARK: More Piper voices (0.14). sherpa-onnx's tts-models release.

    public static readonly LocalTtsModel PiperTom = PiperVoice("piper-tom", "Tom", "VITS · voix Tom · 44,1 kHz", 3, 5,
        "fr_FR-tom-medium", "3d8258ef8466b5d5f2cc46c06e1415d3d01c9cbaeed8b6d5b3d152073672472c", 67_202_955, "67 Mo",
        SpeechVoiceChoice.PiperTom, TomLicense);

    public static readonly LocalTtsModel PiperGilles = PiperVoice("piper-gilles", "Gilles", "VITS · voix Gilles · 16 kHz, plus légère", 2, 5,
        "fr_FR-gilles-low", "9f4fdd2650f52638e5d890d330b4ee3a30fc6bb91d6ae6f37e639d0f474bc521", 67_094_350, "67 Mo",
        SpeechVoiceChoice.PiperGilles, GillesLicense);

    public static readonly LocalTtsModel PiperMiro = PiperVoice("piper-miro", "Miro", "VITS · voix Miro · 22,05 kHz", 3, 5,
        "fr_FR-miro-high", "f65818287e55abd16d48b0a42ba9975ad8e0e3c02c40055fe65a75a46c183245", 67_162_880, "67 Mo",
        SpeechVoiceChoice.PiperMiro, MiroLicense);

    public static readonly LocalTtsModel PiperUpmc = PiperVoice("piper-upmc", "UPMC", "VITS · voix UPMC · 22,05 kHz", 3, 5,
        "fr_FR-upmc-medium", "e9830a331a16f6cc5ef3116a287065e015d3495c3f56b974889a266da7f89a7f", 80_422_639, "80 Mo",
        SpeechVoiceChoice.PiperUpmc, UpmcLicense);

    public static readonly LocalTtsModel PiperLessac = PiperVoice("piper-lessac", "Lessac", "VITS · voix Lessac · 22,05 kHz", 3, 5,
        "en_US-lessac-medium", "9e3febfacf0abf4270172d2958bcec246032b7e88efc2720840cc80c93de334e", 67_230_653, "67 Mo",
        SpeechVoiceChoice.PiperLessac, LessacLicense, "en", "Anglais (États-Unis)", "en-us");

    public static readonly LocalTtsModel Pocket = new(
        new("pocket-estelle", "Pocket TTS · Estelle", "Kyutai · CPU AVX2 · voix naturelle · sans clonage", "Français (France)", "Environ 250 Mo") { Quality = 5, Speed = 3, IsRecommended = true, License = PocketLicense },
        new VoiceModelPackage("PocketEstelle", "french", new(new Uri(PocketModelFiles.BinaryUrl), PocketModelFiles.BinaryHash, 7_914_990),
            PocketModelFiles.IsInstalledIn) { InstallOverride = PocketModelFiles.InstallAsync },
        "--pley-pocket-helper", SpeechVoiceChoice.Pocket,
        (language, _) => language == "fr" ? new KokoroVoice.Speaker(0, "Estelle", "fr", "France") : null, _ => "fr");

    /// <summary>Supertonic 3 (0.15): ten presets, French and 30 other languages (SupertonicVoice).</summary>
    public static LocalTtsModel Supertonic => SupertonicVoice.Model;

    /// <summary>The order the model manager lists them: the Parakeet models first (V3 is the default), then by fit for French.</summary>
    public static readonly IReadOnlyList<LocalSttModel> Recognition =
        [ParakeetV3, ParakeetUltra, Canary, WhisperTurbo, WhisperSmall, WhisperBase, WhisperTiny, ParakeetV2English, MoonshineBase];

    public static readonly IReadOnlyList<LocalTtsModel> Synthesis =
        [Kokoro, Piper, PiperTom, PiperGilles, PiperMiro, PiperUpmc, PiperLessac, Pocket, Supertonic];

    /// <summary>The recognition model shell.json's parakeetModel names: built-in, or one the downloaded catalog added
    /// (Catalog/CatalogModels); Parakeet V3 when none fits.</summary>
    public static LocalSttModel SelectedParakeet(string? id) =>
        Recognition.FirstOrDefault(model => model.Info.Id == id) ?? Catalog.CatalogModels.FindStt(id) ?? ParakeetV3;

    /// <summary>Whether the code itself knows this recognition model (the helper needs no engine or files for it).</summary>
    public static bool IsBuiltIn(LocalSttModel model) => Recognition.Any(known => known.Info.Id == model.Info.Id);

    public static LocalTtsModel? FindVoice(SpeechVoiceChoice choice) =>
        Synthesis.FirstOrDefault(model => model.Choice == choice);


    /// <summary>A recognition model from sherpa-onnx's asr-models release, unpacking only the files its engine reads.</summary>
    private static LocalSttModel Recognizer(VoiceModelInfo info, string storageFolder, string archiveFolder, string sha256, long bytes,
        LocalSttEngine engine, string filePrefix, IReadOnlySet<string>? languages)
    {
        var files = LocalSttFiles.For(engine, filePrefix);
        var download = new ModelDownload(new Uri($"{SherpaReleases}asr-models/{archiveFolder}.tar.bz2"), sha256, bytes)
        {
            Members = files.Select(file => $"{archiveFolder}/{file}").ToList(),
        };
        return new LocalSttModel(info, new VoiceModelPackage(storageFolder, archiveFolder, download, folder => LocalSttFiles.AreIn(folder, files)))
        {
            Engine = engine,
            Files = files,
            LanguageCodes = languages,
        };
    }

    /// <summary>A Piper (VITS) voice from sherpa-onnx's tts-models release; one speaker, one language.</summary>
    private static LocalTtsModel PiperVoice(string id, string speakerName, string detail, int quality, int speed,
        string voice, string sha256, long bytes, string size, SpeechVoiceChoice choice, ModelLicense license,
        string languageCode = "fr", string languageLabel = "Français (France)", string languageHint = "fr-fr")
    {
        var archiveFolder = $"vits-piper-{voice}";
        var modelFile = $"{voice}.onnx";
        var accent = languageCode == "fr" ? "France" : "American";
        return new LocalTtsModel(
            new(id, $"Piper · {speakerName}", detail, languageLabel, size) { Quality = quality, Speed = speed, License = license },
            new VoiceModelPackage($"Piper{speakerName}", archiveFolder,
                new ModelDownload(new Uri($"{SherpaReleases}tts-models/{archiveFolder}.tar.bz2"), sha256, bytes),
                folder => KokoroVoice.EngineIsAvailable()
                    && File.Exists(Path.Combine(folder, modelFile))
                    && File.Exists(Path.Combine(folder, "tokens.txt"))
                    && Directory.Exists(Path.Combine(folder, "espeak-ng-data"))),
            $"--pley-{id}-helper", choice,
            (language, _) => language == languageCode ? new KokoroVoice.Speaker(0, speakerName, languageCode, accent) : null,
            _ => languageHint) { VitsModelFile = modelFile };
    }
}
