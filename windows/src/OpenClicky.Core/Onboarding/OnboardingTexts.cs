// Les textes de l’accueil, tous en français et au vouvoiement : titre, introduction, points clés et la phrase dite par
// la voix (Estelle ou une voix française du PC). La phrase dite reste courte : le détail est à l’écran.
// Les raccourcis suivent la touche de dictée choisie par la personne.
//
// Les étapes 3 (voix), 5 (IA) et 6 (mémoire) ont ici un texte par défaut ; la page de leur mission peut le remplacer
// (IOnboardingStepPage.Texts, OpenClicky.Windows/Onboarding/OnboardingStepPage.cs).

using OpenClicky.Core.Companion;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Core.Onboarding;

/// <summary>Un raccourci présenté dans l’accueil : les touches, et ce qu’elles font.</summary>
public sealed record OnboardingShortcut(string Keys, string Action);

/// <summary>Une étape telle qu’elle s’affiche : un sur-titre (« Étape 2 · Launcher »), un titre, un texte, des points et ce que dit la voix.</summary>
public sealed record OnboardingPage(
    string Title,
    string Lead,
    IReadOnlyList<string> Points,
    IReadOnlyList<OnboardingShortcut> Shortcuts,
    string Spoken);

public static class OnboardingTexts
{
    public const string WindowTitle = "Bienvenue dans PleyCompanion";
    public const string Tagline = "Moins de clics, moins de saisie, plus de temps pour ce qui compte.";
    public const string StartLabel = "Commencer";
    public const string NextLabel = "Suivant";
    public const string BackLabel = "Précédent";
    public const string SkipStepLabel = "Passer";
    public const string ReviewLabel = "Revoir la présentation";
    public const string FinishLabel = "Terminer la présentation";
    public const string CloseTourLabel = "Terminer la visite";
    public const string LaterLabel = "Plus tard";
    public const string DismissLabel = "Ignorer la visite";
    public const string VoiceOnLabel = "Lire à voix haute";
    public const string ResumedNote = "Vous reprenez la présentation là où vous l’aviez laissée.";
    public const string ReplayNote = "Présentation relancée : vos réglages actuels sont conservés, rien n’est réinitialisé.";

    // Étape 2 : le défi du launcher.
    public const string LauncherChallengeTitle = "Votre défi";
    public static IReadOnlyList<string> LauncherChallenge { get; } =
    [
        "Appuyez sur Alt + Espace.",
        "Tapez « Découvrir Pley ».",
        "Sélectionnez le résultat avec Entrée.",
    ];
    public const string LauncherChallengeHint = "Cette commande de démonstration n’ouvre rien : elle vérifie seulement que vous avez trouvé le launcher.";
    public const string LauncherSucceeded = "Bravo ! Vous avez trouvé le launcher.";
    public const string LauncherAlreadyDone = "Défi réussi. Alt + Espace vous attend partout dans Windows.";

    // Étape 4 : la première note.
    public const string DemoNoteTitle = "Ma première note";
    public const string DemoNoteContent = "Ceci est votre première note. Vous pouvez y conserver vos idées, vos rappels et toutes les informations importantes de votre quotidien.";
    public const string NotesSucceeded = "Votre première note est prête !";

    /// <summary>Le sur-titre d’une étape : « Étape 2 sur 7 · Launcher », ou le nom seul dans une visite d’une étape.</summary>
    public static string Eyebrow(int index, int count, OnboardingStep step) =>
        count <= 1 ? OnboardingSteps.ShortName(step).ToUpperInvariant()
            : $"ÉTAPE {index + 1} SUR {count} · {OnboardingSteps.ShortName(step).ToUpperInvariant()}";

    /// <summary>Ce que l’accueil dit et montre à l’étape <paramref name="step"/>.</summary>
    public static OnboardingPage For(OnboardingStep step, DictationHotkey dictationKey)
    {
        var dictate = IslandTexts.KeyName(dictationKey);
        var talk = IslandTexts.TalkKeysName(dictationKey);
        return step switch
        {
            OnboardingStep.Welcome => new(
                "Bienvenue dans PleyCompanion",
                Tagline + " PleyCompanion est un assistant de productivité pour Windows : il trouve, écrit, note et vous guide, à votre rythme.",
                [
                    "Tout fonctionne sans fournisseur IA ni Obsidian : le launcher, la dictée locale, les notes, les liens rapides, les extraits et le presse-papiers.",
                    "Chaque fonction se personnalise, et rien n’est activé dans votre dos.",
                    "La présentation dure quelques minutes. Les étapes facultatives peuvent être passées, et vous pouvez la fermer à tout moment : elle reprendra au même endroit.",
                ],
                [],
                "Bienvenue dans PleyCompanion. Moins de clics, moins de saisie, plus de temps pour ce qui compte."),
            OnboardingStep.Launcher => new(
                "Trouvez tout instantanément",
                "Alt + Espace ouvre le launcher, partout dans Windows. Tapez quelques lettres : il trouve ce que vous cherchez avant que vous ayez fini d’écrire.",
                [
                    "Applications et fichiers, en quelques lettres.",
                    "Calculatrice : tapez « 12 % de 80 » et le résultat s’affiche.",
                    "Liens rapides : un mot-clé ouvre une adresse avec votre recherche.",
                    "Extraits : un mot-clé se remplace par votre texte, où que vous écriviez.",
                    "Presse-papiers et notes, retrouvés en un instant.",
                ],
                [new("Alt + Espace", "ouvrir le launcher"), new("Ctrl + K", "actions de l’élément choisi")],
                "Alt Espace ouvre le launcher. Relevez le défi : trouvez la commande Découvrir Pley."),
            OnboardingStep.Voice => new(
                "Parlez au lieu de taper",
                $"Maintenez {dictate}, parlez, relâchez : vos mots s’écrivent là où se trouve votre curseur, dans n’importe quelle application. La reconnaissance se fait sur votre PC, sans rien envoyer.",
                [
                    "Voxtral Mini 4B Realtime est le modèle recommandé : il écrit pendant que vous parlez.",
                    "Le même modèle vous permettra de parler à l’assistant IA.",
                    "Facultatif : vous pouvez continuer sans modèle vocal.",
                ],
                [new(dictate, "maintenir pour dicter")],
                $"Maintenez {dictate}, parlez, puis relâchez. Vos mots s’écrivent là où vous êtes."),
            OnboardingStep.Notes => new(
                "Gardez vos idées à portée de main",
                "Pley Notes garde vos idées dans de petites notes flottantes, au-dessus de vos fenêtres ou rangées dans le launcher. Créez votre première note : c’est une vraie note, que vous pourrez garder ou supprimer.",
                [
                    "Déplacez-la par sa barre de titre, redimensionnez-la par ses bords.",
                    "Gardez-la au premier plan, ou laissez-la passer derrière vos fenêtres.",
                    "Couleurs, fond opaque, semi-transparent ou transparent, police et mise en forme : à votre goût.",
                    "Retrouvez-la dans Alt + Espace en tapant son titre ou un mot du texte.",
                    "Vos notes fonctionnent déjà sans Obsidian. Plus tard, vous pourrez les ranger dans un coffre Obsidian.",
                ],
                [new("Alt + Espace", "puis « note » pour créer ou retrouver une note")],
                "Créez votre première note, puis donnez-lui le style qui vous plaît."),
            OnboardingStep.Ai => new(
                "Une IA qui vous accompagne",
                $"Avec un fournisseur IA, PleyCompanion répond à vos questions, comprend votre écran, vous montre où cliquer et vous aide à rédiger. Maintenez {talk} pour lui parler.",
                [
                    "Questions et réponses, à l’oral ou à l’écrit.",
                    "Compréhension de l’écran, curseur et annotations, accompagnement pas à pas.",
                    "Dessins et explications animées, reformulation et aide à la rédaction.",
                    "Un fournisseur est nécessaire : abonnement ChatGPT, clé d’API Anthropic, OpenRouter, OpenAI, Gemini, Mistral, Groq, xAI, ou un serveur compatible.",
                ],
                [new(talk, "maintenir pour parler à l’assistant")],
                "Connectez un fournisseur IA pour poser vos questions, à l’oral ou à l’écrit."),
            OnboardingStep.Memory => new(
                "Donnez une mémoire à votre assistant",
                "Obsidian est un second cerveau numérique : vos notes, vos connaissances et vos tâches dans de simples fichiers Markdown, sur votre PC. PleyCompanion peut s’en servir pour mieux vous répondre.",
                [
                    "Vos fichiers restent à vous, lisibles même sans PleyCompanion.",
                    "Seuls les extraits utiles sont transmis au fournisseur IA, et seulement si vous l’autorisez.",
                    "Facultatif : notes et tâches fonctionnent aussi sans Obsidian.",
                ],
                [],
                "Si vous le voulez, Obsidian peut devenir la mémoire de votre assistant."),
            _ => new(
                "Vous êtes prêt",
                "PleyCompanion est prêt à vous faire gagner du temps. Voici ce qui fonctionne déjà, et ce que vous pourrez configurer quand vous le voudrez.",
                [],
                [
                    new("Alt + Espace", "launcher"),
                    new(dictate, "maintenir pour dicter"),
                    new(talk, "maintenir pour parler à l’assistant"),
                ],
                "C’est terminé. Voici ce qui est prêt, et ce que vous pourrez configurer plus tard. Bonne découverte !"),
        };
    }
}
