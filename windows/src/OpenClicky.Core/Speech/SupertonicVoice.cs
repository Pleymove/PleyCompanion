// Supertonic 3 (Supertone), through sherpa-onnx's offline synthesizer (org.k2fsa.sherpa.onnx 1.13.8 already embeds it).
// One archive, ten preset voices (F1 to F5, M1 to M5) that all speak the 31 languages of the model, French included.
// The voice runs in its own helper process, like each Piper voice; the language goes with each request
// (sherpa-onnx's GenerationConfig.Extra["lang"]), so one loaded model speaks every language without reloading.
// Study and measurements: docs/etudes/synthese-vocale.md.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Speech;

public static class SupertonicVoice
{
    /// <summary>The catalog id and shell.json's `speechVoice` value. Never renamed.</summary>
    public const string Id = "supertonic-3";

    public const string StorageFolder = "Supertonic3";
    public const string ArchiveFolder = "sherpa-onnx-supertonic-3-tts-int8-2026-05-11";
    public const string ArchiveUrl = "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/" + ArchiveFolder + ".tar.bz2";
    public const string ArchiveSha256 = "82fa96f91c4ef8abaae3a14a3f4153facf88bed821d1f7331cec2700f432c427";
    public const long ArchiveBytes = 128_774_318;

    /// <summary>The files sherpa-onnx reads, in the order of OfflineTtsSupertonicModelConfig.</summary>
    public static IReadOnlyList<string> Files { get; } =
    [
        "duration_predictor.int8.onnx",
        "text_encoder.int8.onnx",
        "vector_estimator.int8.onnx",
        "vocoder.int8.onnx",
        "tts.json",
        "unicode_indexer.bin",
        "voice.bin",
    ];

    /// <summary>The languages the model speaks (its README's table), ISO 639-1.</summary>
    public static IReadOnlySet<string> LanguageCodes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "en", "ko", "ja", "ar", "bg", "cs", "da", "de", "el", "es", "et", "fi", "fr", "hi", "hr", "hu",
        "id", "it", "lt", "lv", "nl", "pl", "pt", "ro", "ru", "sk", "sl", "sv", "tr", "uk", "vi",
    };

    /// <summary>One preset voice: its index in voice.bin, the name PleyCompanion shows, Supertone's own label, its gender.</summary>
    public sealed record Preset(int Speaker, string Name, string Style, string Gender);

    /// <summary>
    /// The ten presets. Speakers 0 to 4 are the female styles F1 to F5, 5 to 9 the male styles M1 to M5 (median pitch of
    /// the same French sentence: 176 to 217 Hz, then 93 to 135 Hz). The French names are PleyCompanion's display names.
    /// </summary>
    public static IReadOnlyList<Preset> Presets { get; } =
    [
        new(0, "Aurore", "F1", "female"),
        new(1, "Brune", "F2", "female"),
        new(2, "Céleste", "F3", "female"),
        new(3, "Dalia", "F4", "female"),
        new(4, "Elsa", "F5", "female"),
        new(5, "Arno", "M1", "male"),
        new(6, "Bastien", "M2", "male"),
        new(7, "Côme", "M3", "male"),
        new(8, "Denis", "M4", "male"),
        new(9, "Émile", "M5", "male"),
    ];

    /// <summary>The voice used when none is picked (absent `supertonicSpeaker`): Aurore (F1).</summary>
    public const int DefaultSpeaker = 0;

    public static ModelLicense License { get; } = new("OpenRAIL-M", ModelCommercialUse.Allowed);

    public static bool IsInstalledIn(string folder) =>
        KokoroVoice.EngineIsAvailable() && Files.All(name => File.Exists(Path.Combine(folder, name)));

    /// <summary>The preset for a stored speaker; an unknown or absent one is the default (never an error).</summary>
    public static Preset PresetFor(int? speaker) =>
        Presets.FirstOrDefault(preset => preset.Speaker == speaker) ?? Presets[DefaultSpeaker];

    /// <summary>
    /// The speaker for <paramref name="languageCode"/>: <paramref name="picked"/>, else shell.json's `supertonicSpeaker`,
    /// else Aurore. Null when the model does not speak the language.
    /// </summary>
    public static KokoroVoice.Speaker? SpeakerFor(string languageCode, int? picked)
    {
        if (string.IsNullOrEmpty(languageCode) || !LanguageCodes.Contains(languageCode)) return null;
        var preset = PresetFor(picked ?? OpenClickyConfiguration.Settings.SupertonicSpeaker);
        return new KokoroVoice.Speaker(preset.Speaker, preset.Name, languageCode, preset.Style);
    }

    /// <summary>The language handed to the model with each request ("fr"); English for a language it does not speak.</summary>
    public static string LanguageHint(string languageCode) =>
        !string.IsNullOrEmpty(languageCode) && LanguageCodes.Contains(languageCode) ? languageCode : "en";

    /// <summary>Picks one of the presets (the voice manager's choice); an unknown speaker is ignored.</summary>
    public static void SelectSpeaker(int speaker)
    {
        if (Presets.All(preset => preset.Speaker != speaker)) return;
        OpenClickyConfiguration.Update(shell => shell.SupertonicSpeaker = speaker);
    }

    public static readonly LocalTtsModel Model = new(
        new(Id, "Supertonic 3", "Supertone · ONNX int8 · 10 voix · 44,1 kHz", "Français et 30 autres langues", "129 Mo")
        {
            // The manager's indicative bars, like the other models' until the catalog's sourced measures replace them:
            // speed between Kokoro (4) and Piper (5) by the measured RTF (0.154 against 0.371 and 0.046 to 0.100, same CPU);
            // naturalness has no French MOS, so the bar matches Kokoro's and the catalog shows « Non évalué ».
            Quality = 4,
            Speed = 4,
            License = License,
        },
        new VoiceModelPackage(StorageFolder, ArchiveFolder, new ModelDownload(new Uri(ArchiveUrl), ArchiveSha256, ArchiveBytes)
        {
            // Only the files the engine reads (the archive also holds the sample code's MIT LICENSE and a README).
            Members = Files.Select(file => $"{ArchiveFolder}/{file}").ToList(),
        }, IsInstalledIn),
        $"--pley-{Id}-helper", SpeechVoiceChoice.Supertonic, SpeakerFor, LanguageHint);
}
