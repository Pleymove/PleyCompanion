// Étape 5 de l’accueil : les démonstrations préenregistrées de ce que l’IA permet, montrées avant toute connexion.
//
// Rien ici n’appelle un modèle : chaque démonstration est une petite scène animée écrite à l’avance (question,
// réponse, gestes du curseur), jouée de la même façon sur tous les PC. Elle est donc toujours montrable, même sans
// fournisseur et hors ligne, et respecte « Réduire les animations » (la scène s’affiche alors à son état final).
//
// Une fois un fournisseur testé pour de vrai (ProviderConnectionTest), chaque démonstration dit si ce fournisseur
// peut la faire : la compréhension de l’écran et le curseur demandent un modèle qui voit les images, les actions
// demandent les outils. Sans test, rien n’est affirmé.

using OpenClicky.Core.Answers;

namespace OpenClicky.Core.Onboarding.Ai;

/// <summary>Ce dont une démonstration a besoin chez le fournisseur.</summary>
public enum OnboardingAiNeed
{
    /// <summary>Du texte : tout fournisseur qui répond.</summary>
    Text,
    /// <summary>Voir une capture d’écran.</summary>
    Vision,
    /// <summary>Utiliser les outils de PleyCompanion (actions rapides).</summary>
    Tools,
}

/// <summary>Le décor de la scène animée, dessiné par l’interface.</summary>
public enum OnboardingAiScene
{
    /// <summary>Une bulle de question, puis la réponse qui s’écrit.</summary>
    Conversation,
    /// <summary>Une onde vocale, puis la réponse dite et sous-titrée.</summary>
    Voice,
    /// <summary>Une fenêtre schématique, un cadre de lecture qui la parcourt, puis la réponse.</summary>
    Screen,
    /// <summary>Le curseur Pley qui vole vers un bouton et l’entoure.</summary>
    Cursor,
    /// <summary>Trois étapes numérotées qui s’allument l’une après l’autre.</summary>
    Steps,
    /// <summary>Un schéma qui se dessine trait par trait.</summary>
    Drawing,
    /// <summary>Un brouillon raturé qui devient un texte propre.</summary>
    Rewrite,
}

/// <summary>Une démonstration : ce qu’elle montre, la scène jouée et ce qu’il faut au fournisseur.</summary>
/// <param name="Question">Ce que la personne demande dans la scène.</param>
/// <param name="Answer">Ce que l’assistant répond dans la scène (écrit à l’avance, jamais généré).</param>
public sealed record OnboardingAiDemo(
    string Id,
    string Title,
    string Explanation,
    OnboardingAiScene Scene,
    OnboardingAiNeed Need,
    string Question,
    string Answer);

/// <summary>Ce que l’accueil dit d’une démonstration pour le fournisseur connecté.</summary>
public enum OnboardingAiDemoReadiness
{
    /// <summary>Aucun fournisseur vérifié : la démonstration montre ce qui sera possible.</summary>
    NeedsProvider,
    /// <summary>Le dernier test réel du fournisseur montre qu’il sait le faire.</summary>
    Ready,
    /// <summary>Le dernier test réel montre que ce modèle ne voit pas les images.</summary>
    NeedsVision,
    /// <summary>Le dernier test réel montre que ce modèle n’utilise pas les outils.</summary>
    NeedsTools,
}

public static class OnboardingAiDemos
{
    /// <summary>Durée d’une scène, en secondes, avant de passer à la suivante en lecture automatique.</summary>
    public const double SceneSeconds = 7;

    public static IReadOnlyList<OnboardingAiDemo> All { get; } =
    [
        new("questions", "Questions et réponses",
            "Posez une question comme à une personne : définition, conseil, calcul, idée. La réponse arrive en quelques secondes, en français, dans une bulle discrète au-dessus de vos fenêtres.",
            OnboardingAiScene.Conversation, OnboardingAiNeed.Text,
            "Comment dire « à votre convenance » plus simplement ?",
            "Vous pouvez écrire « quand vous voulez » ou « comme cela vous arrange »."),
        new("voice", "Assistant vocal et écrit",
            "Maintenez Ctrl + Windows et parlez : l’assistant vous répond à voix haute. Préférez écrire ? Appuyez deux fois sur Ctrl, tapez votre question, et la réponse s’affiche.",
            OnboardingAiScene.Voice, OnboardingAiNeed.Text,
            "Rappelle-moi la différence entre « a » et « à ».",
            "« a » vient du verbe avoir : remplacez-le par « avait ». Si la phrase garde son sens, c’est « a »."),
        new("screen", "Compréhension de l’écran",
            "L’assistant peut regarder ce qui est affiché quand vous lui posez la question, et seulement à ce moment-là : un message d’erreur, un tableau, une page que vous ne comprenez pas.",
            OnboardingAiScene.Screen, OnboardingAiNeed.Vision,
            "Que veut dire ce message d’erreur ?",
            "Le fichier est ouvert dans un autre programme. Fermez Excel, puis réessayez l’enregistrement."),
        new("cursor", "Curseur et annotations",
            "Plutôt qu’une longue explication, le curseur Pley se déplace jusqu’au bon bouton et l’entoure. Des annotations peuvent souligner une zone pendant que l’assistant parle.",
            OnboardingAiScene.Cursor, OnboardingAiNeed.Vision,
            "Où est le bouton pour partager ce document ?",
            "Ici, en haut à droite : le bouton « Partager »."),
        new("guide", "Accompagnement pas à pas",
            "Pour une tâche en plusieurs étapes, l’assistant vous guide une étape à la fois et attend que vous ayez cliqué avant de montrer la suivante. Vous gardez la main à chaque instant.",
            OnboardingAiScene.Steps, OnboardingAiNeed.Vision,
            "Aide-moi à ajouter une signature à mes e-mails.",
            "Étape 1 : ouvrez les paramètres. Étape 2 : choisissez « Signatures ». Étape 3 : écrivez la vôtre."),
        new("drawing", "Dessins et explications animées",
            "Demandez « explique-moi en dessin » : un schéma se trace à l’écran pendant l’explication, et vous pouvez le garder ou l’exporter en vidéo.",
            OnboardingAiScene.Drawing, OnboardingAiNeed.Tools,
            "Explique-moi le cycle de l’eau en dessin.",
            "L’eau s’évapore, forme des nuages, retombe en pluie, puis rejoint les rivières et la mer."),
        new("rewrite", "Reformulation et rédaction",
            "Sélectionnez un texte et demandez de le corriger, de le raccourcir ou de changer de ton. La dictée intelligente peut aussi remettre en forme ce que vous dictez.",
            OnboardingAiScene.Rewrite, OnboardingAiNeed.Text,
            "Rends ce message plus poli.",
            "Bonjour, pourriez-vous m’envoyer le document dès que possible ? Merci beaucoup."),
    ];

    public static OnboardingAiDemo? Find(string id) => All.FirstOrDefault(demo => demo.Id == id);

    /// <summary>
    /// Ce que le fournisseur vérifié peut faire de cette démonstration, d’après son dernier test réel. Un test absent,
    /// raté ou d’une autre clé (<paramref name="verified"/> null) n’affirme rien. Une capacité non mesurée (null) n’est
    /// pas un refus : seul un « non » mesuré change le message.
    /// </summary>
    public static OnboardingAiDemoReadiness Readiness(OnboardingAiDemo demo, ProviderCheck? verified)
    {
        if (verified is not { Works: true }) return OnboardingAiDemoReadiness.NeedsProvider;
        return demo.Need switch
        {
            OnboardingAiNeed.Vision when verified.Vision == false => OnboardingAiDemoReadiness.NeedsVision,
            OnboardingAiNeed.Tools when verified.Tools == false => OnboardingAiDemoReadiness.NeedsTools,
            _ => OnboardingAiDemoReadiness.Ready,
        };
    }

    /// <summary>La petite étiquette sous la démonstration.</summary>
    public static string ReadinessLabel(OnboardingAiDemoReadiness readiness) => readiness switch
    {
        OnboardingAiDemoReadiness.Ready => "Disponible avec votre fournisseur",
        OnboardingAiDemoReadiness.NeedsVision => "Demande un modèle qui voit l’écran",
        OnboardingAiDemoReadiness.NeedsTools => "Demande un modèle qui utilise les outils",
        _ => "Disponible dès qu’un fournisseur IA est connecté",
    };
}
