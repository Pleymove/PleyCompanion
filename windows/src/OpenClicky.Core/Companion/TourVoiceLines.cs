//
//  TourVoiceLines.cs
//  PleyCompanion
//
//  What the welcome tour and the Settings tour say out loud in French (0.14, « tout en français »).
//  The recordings shipped with RecordedVoice are in English; when the app does not speak English,
//  RecordedVoice says these sentences with the local voice instead (spokenInstead). Each one follows
//  the card or bubble shown at the same moment (FirstRunTourCards, SettingsTourStep.All). The notices
//  have no sentence here: once their text is French, RecordedVoice.LineFor no longer finds them.
//

using OpenClicky.Core.Shortcuts;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Companion;

public static class TourVoiceLines
{
    /// <summary>The tour lines, in the order they are heard.</summary>
    public static IReadOnlyList<RecordedVoice.Line> TourLines { get; } =
    [
        RecordedVoice.Line.TourHello,
        RecordedVoice.Line.TourDictate,
        RecordedVoice.Line.TourDictateDone,
        RecordedVoice.Line.TourTalk,
        RecordedVoice.Line.TourTalkDone,
        RecordedVoice.Line.TourAct,
        RecordedVoice.Line.TourActDone,
        RecordedVoice.Line.TourAccount,
        RecordedVoice.Line.TourDone,
        RecordedVoice.Line.SettingsTourIntro,
        RecordedVoice.Line.SettingsTourDictation,
        RecordedVoice.Line.SettingsTourLanguage,
        RecordedVoice.Line.SettingsTourWords,
        RecordedVoice.Line.SettingsTourVoice,
        RecordedVoice.Line.SettingsTourShortcuts,
        RecordedVoice.Line.SettingsTourPointer,
        RecordedVoice.Line.SettingsTourKeys,
        RecordedVoice.Line.SettingsTourDone,
    ];

    /// <summary>The line in French, naming the person's keys as they are said aloud; null for a line that is not part of a tour.</summary>
    public static string? French(RecordedVoice.Line line, DictationHotkey dictationKey)
    {
        var talkKeys = TalkKeysSpoken(dictationKey);
        return line switch
        {
            RecordedVoice.Line.TourHello => $"Bonjour ! Je suis {IslandTexts.ProductName}. Je vais vous montrer trois choses, rapidement.",
            RecordedVoice.Line.TourDictate =>
                $"Maintenez {DictateKeySpoken(dictationKey)}, dites une phrase, puis relâchez. Vos mots s’écrivent là où se trouve votre curseur.",
            RecordedVoice.Line.TourDictateDone => "Parfait, c’est ça, la dictée.",
            RecordedVoice.Line.TourTalk => $"À vous. Maintenez {talkKeys}, et posez-moi une question sur ce qui est à l’écran.",
            RecordedVoice.Line.TourTalkDone => "Bravo. Je peux aussi vous montrer des éléments à l’écran.",
            RecordedVoice.Line.TourAct => $"Maintenant, confiez-moi une tâche : maintenez {talkKeys}, et dites-moi quoi faire.",
            RecordedVoice.Line.TourActDone => "C’est parti. Les résultats s’affichent dans l’encoche.",
            RecordedVoice.Line.TourAccount => "Si vous avez déjà une clé d’IA, ajoutez-la dans les paramètres pour l’utiliser ici.",
            RecordedVoice.Line.TourDone => "Tout est prêt. Survolez l’encoche en haut de l’écran à tout moment.",
            RecordedVoice.Line.SettingsTourIntro =>
                "Voici une visite des paramètres, en une minute. Tout se trouve dans ces pages, et la recherche trouve n’importe quel réglage.",
            RecordedVoice.Line.SettingsTourDictation => "Ici, c’est la touche à maintenir, n’importe où, pour écrire avec votre voix.",
            RecordedVoice.Line.SettingsTourLanguage =>
                "Ici, vous choisissez la langue que vous parlez, et un peu plus bas, si l’IA met vos mots au propre.",
            RecordedVoice.Line.SettingsTourWords => "Ici, je garde tout ce que vous avez dicté, pour que vous puissiez toujours le retrouver.",
            RecordedVoice.Line.SettingsTourVoice => "Ici, vous choisissez ma voix. Une voix gratuite fonctionne sans aucune clé.",
            RecordedVoice.Line.SettingsTourShortcuts =>
                $"Maintenez {talkKeys} pour me parler. Les raccourcis moins courants se trouvent en bas de chaque page.",
            RecordedVoice.Line.SettingsTourPointer =>
                "Ici, vous choisissez quand je suis votre souris. Si je me cache, secouez la souris et je reviens.",
            RecordedVoice.Line.SettingsTourKeys =>
                "Si vous avez votre propre clé d’IA, ou un abonnement Claude ou ChatGPT, ajoutez-le ici. Ce n’est pas nécessaire pour commencer.",
            RecordedVoice.Line.SettingsTourDone => "Et voilà ! Vous pouvez revoir cette visite ici, à tout moment.",
            _ => null,
        };
    }

    /// <summary>The dictation key as the dictate line says it: with the default, right Alt too, which the tour also takes.</summary>
    public static string DictateKeySpoken(DictationHotkey dictationKey) => dictationKey switch
    {
        DictationHotkey.RightControl => "Contrôle droit ou Alt droit",
        DictationHotkey.LeftControl => "Contrôle gauche",
        DictationHotkey.RightAlt => "Alt droit",
        DictationHotkey.RightShift => "Majuscule droite",
        DictationHotkey.CapsLock => "Verrouillage majuscule",
        _ => "Contrôle droit ou Alt droit",
    };

    /// <summary>Talk's keys as the voice says them.</summary>
    public static string TalkKeysSpoken(DictationHotkey dictationKey) => dictationKey switch
    {
        DictationHotkey.RightControl => "Contrôle droit et la touche Windows",
        DictationHotkey.LeftControl => "Contrôle gauche et la touche Windows",
        _ => "Contrôle et la touche Windows",
    };
}
