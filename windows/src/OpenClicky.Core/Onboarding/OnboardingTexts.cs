// Les textes de l’accueil, tous en français et au vouvoiement : titre, introduction, points clés et la phrase dite par
// la voix (Estelle ou une voix française du PC). La phrase dite reste courte : le détail est à l’écran.
// Les raccourcis suivent la touche de dictée choisie par la personne.

using OpenClicky.Core.Companion;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Core.Onboarding;

/// <summary>Un raccourci présenté dans l’accueil : les touches, et ce qu’elles font.</summary>
public sealed record OnboardingShortcut(string Keys, string Action);

public sealed record OnboardingPage(
    string Title,
    string Lead,
    IReadOnlyList<string> Points,
    IReadOnlyList<OnboardingShortcut> Shortcuts,
    string Spoken);

public static class OnboardingTexts
{
    public const string WindowTitle = "Bienvenue dans PleyCompanion";
    public const string ContinueLabel = "Continuer";
    public const string FinishLabel = "Terminer";
    public const string BackLabel = "Retour";
    public const string SkipStepLabel = "Passer cette étape";
    public const string LaterLabel = "Plus tard";
    public const string DismissLabel = "Ignorer la visite";
    public const string VoiceOnLabel = "Lire à voix haute";
    public const string ResumedNote = "Vous reprenez la visite là où vous l’aviez laissée.";
    public const string ReplayNote = "Visite relancée : vos réglages actuels sont conservés, rien n’est réinitialisé.";

    /// <summary>Ce que l’accueil dit et montre à l’étape <paramref name="step"/>.</summary>
    public static OnboardingPage For(OnboardingStep step, DictationHotkey dictationKey)
    {
        var dictate = IslandTexts.KeyName(dictationKey);
        var talk = IslandTexts.TalkKeysName(dictationKey);
        return step switch
        {
            OnboardingStep.Welcome => new(
                "Bienvenue dans PleyCompanion",
                "Votre assistant de bureau gratuit, sans compte : dictée, assistant vocal, curseur qui vous guide et launcher. Choisissez ce que vous voulez découvrir, le reste peut attendre.",
                [
                    "Quelques minutes suffisent. Chaque étape peut être passée.",
                    "Vous pouvez arrêter à tout moment et reprendre plus tard.",
                    "Relancez cette visite quand vous voulez dans Paramètres › Général.",
                ],
                [],
                "Bienvenue dans PleyCompanion. Choisissez ce que vous voulez découvrir, puis continuez."),
            OnboardingStep.Provider => new(
                "Qui répond à vos questions ?",
                "PleyCompanion n’impose aucun fournisseur. Utilisez un abonnement que vous avez déjà, une clé d’API facturée à l’usage, ou un modèle local sur votre PC.",
                [
                    "Modèles locaux : Ollama, LM Studio ou votre propre serveur, sans rien envoyer en dehors de chez vous.",
                    "Clés d’API : Anthropic, OpenAI, OpenRouter, Gemini, Mistral, Groq, xAI.",
                    "Aucun basculement silencieux vers un service payant.",
                ],
                [],
                "Choisissez qui répond à vos questions : un abonnement, une clé d’API, ou un modèle local. Puis testez la connexion."),
            OnboardingStep.Hardware => new(
                "Votre PC",
                "La dictée et la voix fonctionnent sur votre PC. Voici ce que PleyCompanion a détecté, et ce qu’il en conclut.",
                [],
                [],
                "Voici ce que j’ai détecté sur votre PC, et les modèles vocaux que je vous conseille."),
            OnboardingStep.VoiceModels => new(
                "Modèles vocaux recommandés",
                "Parakeet Ultra pour la dictée et Pocket TTS Estelle pour la voix : les deux fonctionnent hors ligne une fois téléchargés. Rien n’est téléchargé sans votre accord.",
                [
                    "Vous pourrez en essayer d’autres dans Paramètres › Modèles vocaux.",
                    "Vos modèles déjà installés sont gardés et ne sont pas téléchargés une deuxième fois.",
                ],
                [],
                "Je vous propose Parakeet Ultra pour la dictée et Estelle pour ma voix. Rien n’est téléchargé sans votre accord."),
            OnboardingStep.Microphone => new(
                "Essayez la dictée",
                $"Cliquez dans la zone ci-dessous, maintenez {dictate}, dites une phrase, puis relâchez. Vos mots s’écrivent là où se trouve le curseur, dans n’importe quelle application.",
                [
                    "Pas de Ctrl droit sur votre clavier ? Alt droit fonctionne aussi pendant cet essai.",
                    "Rien ne s’affiche ? Vérifiez le microphone choisi.",
                ],
                [new(dictate, "maintenir pour dicter")],
                $"Maintenez {dictate}, dites une phrase, puis relâchez."),
            OnboardingStep.Assistant => new(
                "L’assistant vocal",
                $"Maintenez {talk} et parlez : PleyCompanion voit votre écran quand vous lui posez une question, répond à voix haute et peut vous montrer où cliquer.",
                [
                    "Demandez par exemple : « Comment j’exporte ce document en PDF ? »",
                    "Il peut aussi dessiner pour expliquer une notion.",
                    "Vos conversations restent sur votre PC ; seule la question part vers le fournisseur choisi.",
                ],
                [new(talk, "maintenir pour parler à l’assistant")],
                $"Pour me parler, maintenez {talk}, et posez votre question."),
            OnboardingStep.Cursor => new(
                "Le curseur et les annotations",
                "Le curseur animé suit votre souris. Quand vous demandez où se trouve quelque chose, il vole jusqu’au bon endroit et l’entoure. Pour expliquer un tableau ou une page, il annote l’écran au rythme de la voix.",
                [
                    "Secouez la souris pour faire revenir le curseur s’il se cache.",
                    "Son apparence se règle dans Paramètres › Curseur.",
                ],
                [new("Ctrl + Alt + M", "entourer une zone de l’écran pour poser une question dessus")],
                "Quand vous me demandez où cliquer, je vous le montre à l’écran."),
            OnboardingStep.Launcher => new(
                "Le launcher, les liens rapides et les extraits",
                "Alt + Espace ouvre le launcher : applications, fichiers, calculatrice, presse-papiers, notes, commandes système. Ctrl + K y ouvre les actions de l’élément choisi.",
                [
                    "Liens rapides : un mot-clé ouvre une adresse, avec la recherche que vous tapez.",
                    "Extraits : un mot-clé tapé n’importe où se remplace par votre texte.",
                ],
                [new("Alt + Espace", "ouvrir le launcher"), new("Ctrl + K", "actions de l’élément choisi")],
                "Alt Espace ouvre le launcher. Liens rapides et extraits vous font gagner du temps."),
            OnboardingStep.RaycastImport => new(
                "Venir de Raycast",
                "Reprenez vos extraits et vos liens rapides. Dans Raycast, utilisez les commandes « Export Snippets » et « Export Quicklinks » : elles créent des fichiers JSON que PleyCompanion importe.",
                [
                    "L’export complet de Raycast (.rayconfig) est chiffré et ne peut pas être lu.",
                    "Les variables de Raycast sont converties quand PleyCompanion les connaît.",
                ],
                [],
                "Si vous venez de Raycast, importez vos extraits et vos liens rapides ici."),
            OnboardingStep.Memory => new(
                "Pley Memory",
                "PleyCompanion peut se souvenir de ce que vous lui demandez de retenir, pour mieux vous répondre. Les souvenirs restent sur votre PC, et vous pouvez les voir, les modifier ou les effacer.",
                [
                    "Désactivée par défaut : rien n’est gardé sans votre accord.",
                    "Dites « souviens-toi que… » pour ajouter un souvenir.",
                ],
                [],
                "Pley Memory garde vos souvenirs sur ce PC, seulement si vous l’activez."),
            OnboardingStep.Obsidian => new(
                "Obsidian, si vous l’utilisez",
                "Pley Memory peut écrire ses souvenirs dans un coffre Obsidian, et lire vos notes pour répondre. Obsidian est facultatif : un coffre n’est qu’un dossier de notes Markdown.",
                [
                    "L’assistant trouve vos coffres existants ou en crée un.",
                    "Les notes marquées #prive ne sont jamais lues.",
                ],
                [],
                "Si vous utilisez Obsidian, je peux y écrire ma mémoire."),
            OnboardingStep.Sync => new(
                "Pley Sync",
                "Synchronisez vos notes, extraits, liens rapides, mots de dictée et routines entre vos PC, par un dossier que vous synchronisez déjà (OneDrive, Dropbox, un NAS…). Sans compte ni serveur, les données sont chiffrées avec votre phrase secrète.",
                [
                    "Facultatif : rien n’est synchronisé tant que vous ne l’avez pas configuré.",
                ],
                [],
                "Pley Sync garde vos données à jour entre vos PC, chiffrées."),
            _ => new(
                "Confidentialité et raccourcis",
                "Vos données restent sur ce PC. Une capture d’écran ou une question ne part que vers le fournisseur IA que vous avez choisi, au moment où vous posez la question.",
                [
                    "Aucun compte, aucune télémétrie.",
                    "Les champs de mot de passe et les fenêtres protégées ne sont jamais capturés.",
                    "Vos données sont dans le dossier PleyCompanion de votre profil Windows, et la page Mes données les montre toutes.",
                ],
                [
                    new(dictate, "maintenir pour dicter"),
                    new(talk, "maintenir pour parler à l’assistant"),
                    new("Alt + Espace", "launcher"),
                    new("Alt + Maj + S", "sélectionner une zone de l’écran"),
                ],
                "Vos données restent sur votre PC. Voici les raccourcis à retenir. Bonne découverte !"),
        };
    }
}
