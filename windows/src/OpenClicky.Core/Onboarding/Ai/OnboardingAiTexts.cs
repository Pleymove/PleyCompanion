// Étape 5 de l’accueil, « Une IA qui vous accompagne » : ses textes, en français et au vouvoiement.
// La phrase dite reste courte ; le détail est à l’écran. Les touches suivent la touche de dictée choisie.

using OpenClicky.Core.Companion;
using OpenClicky.Core.Shortcuts;

namespace OpenClicky.Core.Onboarding.Ai;

public static class OnboardingAiTexts
{
    public const string Title = "Une IA qui vous accompagne";

    public const string DiscoverHeading = "Ce que l’IA permet";
    public const string ConnectHeading = "Connecter un fournisseur IA";
    public const string TryHeading = "Essayez votre assistant";
    public const string AdvancedHeading = "Fournisseurs avancés";
    public const string AdvancedDetail = "Ollama, LM Studio ou votre propre serveur compatible OpenAI. Pour les personnes qui font tourner leurs modèles elles-mêmes.";

    public const string WhyProvider =
        "Ces fonctions ont besoin d’un fournisseur IA : c’est lui qui comprend vos questions et rédige les réponses. PleyCompanion n’en impose aucun et ne prend aucune commission. Le launcher, la dictée, les notes, les liens rapides, les extraits et le presse-papiers fonctionnent sans.";

    public const string PrivacyNote =
        "Votre question, et une capture de l’écran seulement quand la question en a besoin, sont envoyées au fournisseur choisi, et à lui seul. Rien n’est envoyé sans que vous posiez une question.";

    public const string SkipNote =
        "Vous pouvez passer cette étape : les fonctions IA seront disponibles dès que vous aurez connecté un fournisseur, dans Paramètres › Fournisseurs IA. Vous pourrez aussi relancer cette visite à tout moment.";

    public const string KeyHelp = "Collez la clé créée sur le site du fournisseur. Elle est testée par une vraie question avant d’être enregistrée sur ce PC, dans %LOCALAPPDATA%\\PleyCompanion.";

    public const string ChatGptPrivacy =
        "Connexion officielle d’OpenAI dans votre navigateur : Codex garde la connexion, PleyCompanion ne voit ni votre mot de passe ni vos jetons.";

    /// <summary>Les touches pour écrire à l’assistant : Ctrl deux fois, côté opposé à la touche de dictée.</summary>
    public static string WriteKeysName(DictationHotkey dictationKey) => dictationKey switch
    {
        DictationHotkey.RightControl => "Ctrl gauche deux fois",
        DictationHotkey.LeftControl => "Ctrl droit deux fois",
        _ => OnboardingAiTrialPlanner.WriteKeys,
    };

    /// <summary>Le titre, l’introduction et la phrase dite de l’étape, selon qu’un fournisseur est déjà vérifié.</summary>
    public static OnboardingPage Page(bool verified, DictationHotkey dictationKey)
    {
        var talk = IslandTexts.TalkKeysName(dictationKey);
        var write = WriteKeysName(dictationKey);
        return verified
            ? new(Title,
                "Votre fournisseur IA est connecté et vérifié. Découvrez ce que votre assistant sait faire, puis essayez-le pour de vrai.",
                [],
                [new(talk, "Parler à l’assistant"), new(write, "Écrire à l’assistant")],
                "Votre fournisseur IA est prêt. Essayez votre assistant.")
            : new(Title,
                "Posez une question à voix haute ou par écrit, faites-vous expliquer ce qui est à l’écran, laissez le curseur vous montrer où cliquer. Voici, en quelques secondes, ce que l’IA ajoute à PleyCompanion.",
                [],
                [new(talk, "Parler à l’assistant"), new(write, "Écrire à l’assistant")],
                "Voici ce que l’IA ajoute à PleyCompanion. Pour l’utiliser, connectez un fournisseur : votre abonnement ChatGPT, ou une clé d’API.");
    }
}
