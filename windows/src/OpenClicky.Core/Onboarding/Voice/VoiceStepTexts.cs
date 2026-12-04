// Les textes de l’étape « Parlez au lieu de taper » (0.14, mission D) : en français, au vouvoiement, avec la vraie
// touche de dictée de la personne (Ctrl droit par défaut).

using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Core.Onboarding.Voice;

public static class VoiceStepTexts
{
    public const string Title = "Parlez au lieu de taper";

    /// <summary>Une phrase d’exemple d’une vingtaine de mots, à dire pendant l’essai.</summary>
    public const string ExampleSentence =
        "Bonjour, j’essaie la dictée de PleyCompanion. Mes mots s’écrivent pendant que je parle, sans toucher au clavier.";

    public const string PracticeFieldName = "Champ d’essai de la dictée";

    public const string Optional =
        "Cette étape est facultative : vous pouvez continuer sans modèle vocal et en installer un plus tard dans Paramètres › Modèles vocaux.";

    public static OnboardingPage Page(DictationHotkey key) => new(
        Title,
        $"Maintenez {key.KeycapLabel()}, parlez, et vos mots s’écrivent dans l’application où vous êtes : un mail, un document, une conversation. La dictée tourne sur votre PC, sans abonnement.",
        [
            "Les mots apparaissent pendant que vous parlez, directement dans le champ où vous écrivez : rien n’est perdu si vous vous arrêtez.",
            "Locale : votre voix reste sur votre PC, même sans Internet.",
            "Le même modèle vous permettra ensuite de parler à l’assistant IA (Ctrl + Windows), dès qu’un fournisseur IA sera connecté.",
        ],
        [new(key.KeycapLabel(), "Maintenir pour dicter")],
        $"Parlez au lieu de taper. Maintenez {key.KeycapLabel()} et vos mots s’écrivent pendant que vous parlez.");

    /// <summary>Les consignes de l’essai, dans l’ordre.</summary>
    public static IReadOnlyList<string> Instructions(DictationHotkey key) =>
    [
        "Cliquez dans le champ ci-dessous.",
        $"Maintenez {key.KeycapLabel()}.",
        $"Prononcez quelques phrases, par exemple : « {ExampleSentence} »",
        $"Relâchez {key.KeycapLabel()}.",
    ];

    public static string Goal(int dictatedWords) =>
        $"Mots dictés : {dictatedWords} · objectif indicatif {DictationPractice.GoalMinWords} à {DictationPractice.GoalMaxWords}";

    public const string Listening = "J’écoute… les mots s’écrivent au fur et à mesure. Relâchez la touche quand vous avez fini.";
    public const string ListeningFinalOnly = "J’écoute… le texte s’écrira au relâchement de la touche avec ce modèle.";
    public const string Progressive = "Insertion progressive : vos mots se sont écrits pendant que vous parliez.";
    public const string Validated = "Essai validé";
    public const string Celebration = "Bravo, votre première dictée est réussie !";

    public static string ModelReady(string modelName) => $"{modelName} est prêt : essayez la dictée ci-dessous.";

    /// <summary>La prise est finie sans qu’aucun mot n’arrive dans le champ : on dit pourquoi, sans accuser.</summary>
    public static string NothingArrived(DictationCheckResult heard, string microphoneName) => heard switch
    {
        DictationCheckResult.NotHeard => $"Je ne vous entends pas avec {microphoneName}. Choisissez le microphone que vous utilisez, puis réessayez.",
        _ => "Le texte n’est pas arrivé dans le champ : cliquez d’abord dans le champ, puis maintenez la touche en parlant.",
    };

    public static string SpaceNeeded(OnboardingVoiceModel model, long alreadyDownloadedBytes)
    {
        var total = model.DownloadBytes ?? 0;
        var left = Math.Max(0, total - alreadyDownloadedBytes);
        var text = $"Taille : {DownloadMeter.Size(total)} · espace nécessaire : environ {DownloadMeter.Size(left + 1_000_000_000)} (avec une marge)";
        return alreadyDownloadedBytes > 0 ? text + $" · {DownloadMeter.Size(alreadyDownloadedBytes)} déjà reçus" : text;
    }
}
