// Ports ReplyLanguage.swift: the one language the assistant speaks. Since 0.14 (Mission 5, 3 December 2026)
// PleyCompanion is French only: the assistant, the interface and the welcome tour speak French, and the old
// `language` of %LOCALAPPDATA%\PleyCompanion\shell.json no longer chooses anything (MigrateToFixedLanguage
// writes "fr" there once, so the file says what the app does). Dictation still hears and translates other
// languages: that is DictationSettings.Language, not this.
//
// The Realtime prompt used to say "Speak English unless the user speaks another language", and
// any such freedom gets used: in the sibling app Saathi, clean English audio was answered in
// Italian, Japanese and Portuguese once the model had followed one misheard turn. So there is one
// language, stated in every prompt, and the assistant's transcription is pinned to it too.

using System.Globalization;

namespace OpenClicky.Core.Configuration;

public static class ReplyLanguage
{
    /// <summary>The assistant's language: French, whatever shell.json says (0.14, French only).</summary>
    public const string Fixed = "fr";

    /// <summary>
    /// The assistant's language as an ISO-639-1 code, which is what the transcription models take. Always
    /// <see cref="Fixed"/>: no setting, old value or region changes it, so no option appears or disappears with it.
    /// </summary>
    public static string CurrentCode => Fixed;

    /// <summary>Whether shell.json's <paramref name="configured"/> `language` must be rewritten to the fixed one.</summary>
    public static bool NeedsMigration(string? configured) => !string.Equals(configured, Fixed, StringComparison.Ordinal);

    public static string NormalizedCode(string? configured)
    {
        var trimmed = configured?.Trim() ?? "";
        var first = trimmed.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrEmpty(first) ? "en" : first.ToLowerInvariant();
    }

    /// <summary>The language's name in English, for the prompt: "English", "Hindi".</summary>
    public static string EnglishName(string code)
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(code);
            var name = culture.IsNeutralCulture || culture.Parent == CultureInfo.InvariantCulture
                ? culture.EnglishName
                : culture.Parent.EnglishName;
            // An unknown code comes back as a made-up culture ("Unknown language (xx)" or the code).
            if (string.IsNullOrEmpty(name) || name.StartsWith("Unknown", StringComparison.Ordinal)) return code;
            return name;
        }
        catch (CultureNotFoundException)
        {
            return code;
        }
    }

    /// <summary>The language's name in French, for the Settings sentences: "anglais", "hindi". Falls back to the English name.</summary>
    public static string FrenchName(string code) => NormalizedCode(code) switch
    {
        "en" => "anglais",
        "hi" => "hindi",
        "ta" => "tamoul",
        "te" => "télougou",
        "bn" => "bengali",
        "mr" => "marathi",
        "kn" => "kannada",
        "ml" => "malayalam",
        "ur" => "ourdou",
        "es" => "espagnol",
        "fr" => "français",
        "de" => "allemand",
        "ja" => "japonais",
        "ko" => "coréen",
        "zh" => "chinois",
        "it" => "italien",
        "pt" => "portugais",
        "nl" => "néerlandais",
        _ => EnglishName(code),
    };

    /// <summary>The line a voice preview says, in the language it will speak.</summary>
    public static string PreviewSentence(string code) => code switch
    {
        "fr" => "Bonjour, je suis votre compagnon. Voici comment je sonne.",
        "ur" => "السلام علیکم، میں کلکی ہوں۔ میری آواز ایسی ہے۔",
        _ => "hi, i'm clicky. this is how i sound.",
    };

    /// <summary>Whether this PC's own engines hear the language: Parakeet and Moonshine are English, and Windows has no
    /// recogniser for Urdu. A language they don't hear is sent to a cloud transcriber (Gemini) when there is a key.</summary>
    public static bool IsHeardOnDevice(string code) => code is not "ur";

    /// <summary>How Gemini's voice is asked to say a line in the language (its speech takes a style in words): a native
    /// speaker's accent rather than an English reader's. Null for English, which needs none.</summary>
    public static string? GeminiSpeakingStyle(string code) => code switch
    {
        "en" => null,
        "ur" => "Read this aloud in Urdu as a warm, patient teacher from Pakistan, with a natural Pakistani Urdu accent; say English words the way a Pakistani speaker does:",
        _ => $"Read this aloud in {EnglishName(code)} as a warm, patient teacher, with a natural native accent:",
    };

    /// <summary>A line in the style a transcript should come back in, for a language often mixed with English (Urdu with
    /// English words): the transcriber keeps each word in its own script. Null when none is needed.</summary>
    public static string? TranscriptionHint(string code) => code switch
    {
        "ur" => "Urdu speech, often with English words mixed in; English words stay in English letters: یہ computer کا CPU ہے، اور یہ graphics card ہے۔",
        _ => null,
    };

    /// <summary>Added to every system prompt, Realtime and Claude alike.</summary>
    public static string Instruction(string code)
    {
        var name = EnglishName(code);
        return $"Always speak and write in {name}. Every reply is in {name}: whatever language the user "
            + "seems to use, whatever language the transcript shows, and whatever language any earlier "
            + "reply in this conversation was in. "
            + "If a turn is silent, only noise, or too short to make out, do not invent what was said: "
            + $"say in {name} that you did not catch that and ask them to say it again.";
    }

    /// <summary>
    /// A culture name for the speech recognisers: the configured language in this PC's region where
    /// that pairing exists ("en" on an Indian PC is en-IN), else the language on its own.
    /// </summary>
    public static string RecognitionLocale
    {
        get
        {
            var code = CurrentCode;
            string? region = null;
            try { region = RegionInfo.CurrentRegion.TwoLetterISORegionName; }
            catch (ArgumentException) { }
            return string.IsNullOrEmpty(region) ? code : $"{code}-{region}";
        }
    }
}
