// Advanced voice assistant (Mission 2, 2 December 2026): the choices that shape a spoken conversation, each read from
// one shell.json field. A missing or unknown value always keeps the behaviour from before this mission, except the
// hands-free idle timeout (10 minutes): continuous listening never stays on forever unnoticed.
//
//   "handsFreeIdleMinutes": "5" | "10" | "30" | "60" | "off"       continuous listening stops after this long without a turn
//   "handsFreeEndOfSpeech": "rapide" | "normal" | "patient"        how long a silence ends a turn (0.6, 0.8, 1.2 s)
//   "answerMode": "auto" | "oral" | "ecrit" | "mixte"             how the answer is given
//   "conversationHistory": "on" | "off"                            local conversation history (off by default)
//   "conversationRetentionDays": "7" | "30" | "90" | "365"        how long a saved conversation is kept

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Conversations;

/// <summary>Continuous listening stops by itself after this long without anyone speaking.</summary>
public static class HandsFreeIdleTimeout
{
    public static readonly TimeSpan Default = TimeSpan.FromMinutes(10);
    public const int MinimumMinutes = 1;
    public const int MaximumMinutes = 240;

    public static readonly IReadOnlyList<(string Id, string Title)> Choices =
    [
        ("5", "5 minutes"), ("10", "10 minutes"), ("30", "30 minutes"), ("60", "1 heure"), ("off", "Jamais"),
    ];

    /// <summary>Null never stops; anything unreadable is the default.</summary>
    public static TimeSpan? FromStored(string? stored)
    {
        var value = stored?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(value)) return Default;
        if (value is "off" or "never" or "jamais" or "0") return null;
        if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var minutes) && minutes > 0)
            return TimeSpan.FromMinutes(Math.Clamp(minutes, MinimumMinutes, MaximumMinutes));
        return Default;
    }

    /// <summary>The id of the choice shown in the settings for a stored value.</summary>
    public static string ChoiceId(string? stored) => FromStored(stored) is { } timeout ? ((int)timeout.TotalMinutes).ToString(System.Globalization.CultureInfo.InvariantCulture) : "off";

    public static TimeSpan? Current() => FromStored(OpenClickyConfiguration.Settings.HandsFreeIdleMinutes);
}

/// <summary>How long a silence must last before a spoken turn is over, in 20 ms frames of the utterance detector.</summary>
public static class EndOfSpeechChoice
{
    public const string Fast = "rapide";
    public const string Normal = "normal";
    public const string Patient = "patient";

    public static readonly IReadOnlyList<(string Id, string Title)> Choices =
    [
        (Fast, "Rapide (0,6 s)"), (Normal, "Normale (0,8 s)"), (Patient, "Patiente (1,2 s)"),
    ];

    /// <summary>Normal is the detector's own value, so nothing changes unless chosen.</summary>
    public static int SilenceFrames(string? stored) => Normalized(stored) switch
    {
        Fast => 30,
        Patient => 60,
        _ => OpenClicky.Core.Speech.UtteranceDetector.SilenceFramesToEnd,
    };

    public static string Normalized(string? stored) => stored?.Trim().ToLowerInvariant() switch
    {
        Fast or "fast" => Fast,
        Patient or "slow" or "patiente" => Patient,
        _ => Normal,
    };

    public static int CurrentSilenceFrames() => SilenceFrames(OpenClickyConfiguration.Settings.HandsFreeEndOfSpeech);
}

/// <summary>How an answer is given.</summary>
public enum AnswerMode
{
    /// <summary>As before: spoken, and also written when long or structured.</summary>
    Auto,
    /// <summary>Spoken only, never in a written window unless the model asks for one.</summary>
    Spoken,
    /// <summary>Written only, in the answer window; nothing is said.</summary>
    Written,
    /// <summary>Spoken and always written.</summary>
    Mixed,
}

public static class AnswerModeChoice
{
    public static readonly IReadOnlyList<(string Id, string Title)> Choices =
    [
        ("auto", "Automatique"), ("oral", "Orale"), ("ecrit", "Écrite"), ("mixte", "Orale et écrite"),
    ];

    public static AnswerMode FromStored(string? stored) => stored?.Trim().ToLowerInvariant() switch
    {
        "oral" or "spoken" => AnswerMode.Spoken,
        "ecrit" or "écrit" or "written" => AnswerMode.Written,
        "mixte" or "mixed" => AnswerMode.Mixed,
        _ => AnswerMode.Auto,
    };

    /// <summary>What shell.json stores; Auto is left out of the file.</summary>
    public static string? ToStored(AnswerMode mode) => mode switch
    {
        AnswerMode.Spoken => "oral",
        AnswerMode.Written => "ecrit",
        AnswerMode.Mixed => "mixte",
        _ => null,
    };

    public static string Id(AnswerMode mode) => ToStored(mode) ?? "auto";

    /// <summary>The sentence shown when the mode changes.</summary>
    public static string Sentence(AnswerMode mode) => mode switch
    {
        AnswerMode.Spoken => "Réponses à l’oral.",
        AnswerMode.Written => "Réponses par écrit, sans la voix.",
        AnswerMode.Mixed => "Réponses à l’oral et par écrit.",
        _ => "Réponses automatiques : à l’oral, et par écrit quand elles sont longues.",
    };

    /// <summary>Whether the answer is spoken at all.</summary>
    public static bool Speaks(AnswerMode mode) => mode != AnswerMode.Written;

    /// <summary>Whether the answer window shows it: always in written and mixed modes, never in spoken mode unless the
    /// model asked for it, and as before otherwise.</summary>
    public static bool ShowsWritten(AnswerMode mode, bool modelAsked, bool wouldShowBefore) => mode switch
    {
        AnswerMode.Written or AnswerMode.Mixed => true,
        AnswerMode.Spoken => modelAsked,
        _ => wouldShowBefore,
    };

    public static AnswerMode Current() => FromStored(OpenClickyConfiguration.Settings.AnswerMode);
}

/// <summary>The local conversation history: off unless chosen, kept 30 days by default.</summary>
public static class ConversationHistoryChoice
{
    public const int DefaultRetentionDays = 30;

    public static readonly IReadOnlyList<(string Id, string Title)> RetentionChoices =
    [
        ("7", "7 jours"), ("30", "30 jours"), ("90", "90 jours"), ("365", "1 an"),
    ];

    public static bool IsOn(string? stored) => string.Equals(stored?.Trim(), "on", StringComparison.OrdinalIgnoreCase);

    public static int RetentionDays(string? stored) =>
        int.TryParse(stored?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var days) && days > 0
            ? Math.Clamp(days, 1, 3650)
            : DefaultRetentionDays;

    public static bool CurrentIsOn() => IsOn(OpenClickyConfiguration.Settings.ConversationHistory);

    public static int CurrentRetentionDays() => RetentionDays(OpenClickyConfiguration.Settings.ConversationRetentionDays);
}
