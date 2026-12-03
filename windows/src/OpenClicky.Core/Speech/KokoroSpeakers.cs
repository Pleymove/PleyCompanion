// The static half of KokoroVoice.swift: Kokoro's speakers and language hints. The rest (download,
// helper, speaking) is in KokoroVoice.cs.

namespace OpenClicky.Core.Speech;

public sealed partial class KokoroVoice
{
    /// <summary>One of Kokoro's voices offered in Settings.</summary>
    /// <param name="Id">The speaker's index in the model's voice table.</param>
    public sealed record Speaker(int Id, string Name, string LanguageCode, string Accent)
    {
        public string Label => $"{Name}, {Accent}";
    }

    /// <summary>The speakers offered in Settings: the model has 54, these are the clearest per language.</summary>
    public static IReadOnlyList<Speaker> Speakers { get; } =
    [
        new(3, "Heart", "en", "américain"),
        new(2, "Bella", "en", "américain"),
        new(6, "Nicole", "en", "américain"),
        new(9, "Sarah", "en", "américain"),
        new(16, "Michael", "en", "américain"),
        new(11, "Adam", "en", "américain"),
        new(21, "Emma", "en", "britannique"),
        new(26, "George", "en", "britannique"),
        new(31, "Alpha", "hi", "hindi"),
        new(33, "Omega", "hi", "hindi"),
        new(28, "Dora", "es", "espagnol"),
        new(30, "Siwis", "fr", "français"),
        new(35, "Sara", "it", "italien"),
        new(37, "Alpha", "ja", "japonais"),
        new(42, "Dora", "pt", "portugais"),
        new(45, "Xiaobei", "zh", "mandarin"),
    ];

    /// <summary>The speaker for the reply language: the one picked if it speaks it, else the language's
    /// first; null when Kokoro doesn't speak the language.</summary>
    public static Speaker? SpeakerFor(string languageCode, int? picked)
    {
        var forLanguage = Speakers.Where(speaker => speaker.LanguageCode == languageCode).ToList();
        return forLanguage.FirstOrDefault(speaker => speaker.Id == picked) ?? forLanguage.FirstOrDefault();
    }

    /// <summary>Kokoro's language hint for espeak (sherpa-onnx's `lang`); English and Mandarin use the
    /// model's own lexicons instead.</summary>
    public static string LanguageHint(string languageCode) => languageCode switch
    {
        "en" => "en-us",
        "zh" => "zh",
        "pt" => "pt-br",
        _ => languageCode,
    };
}
