// Annotation contextuelle : reconnaître, sur le PC et avant d'appeler Claude, une demande d'explication de ce qui est à
// l'écran (« explique-moi ce tableau », « que veut dire cette page ? », « commente ce graphique ») : elle reçoit des tracés
// posés sur les éléments réels, au rythme de la voix. Une notion à illustrer reste un dessin pédagogique (« comment
// fonctionne un moteur ? »), un geste à faire reste un guidage (« où est le bouton Exporter ? »). Pur et testé.

using OpenClicky.Core.Plugins.DrawStage;

namespace OpenClicky.Core.Annotations;

public static class AnnotationIntent
{
    /// <summary>La préférence qui active les annotations à l'écran (activée par défaut).</summary>
    public const string PreferenceKey = "annotations.onScreen";

    /// <summary>La préférence qui fait suivre aux tracés leurs éléments (défilement, déplacement), activée par défaut.</summary>
    public const string FollowPreferenceKey = "annotations.follow";

    /// <summary>La préférence de l'option B du suivi de secours, désactivée par défaut : une ancre sur une fenêtre sans
    /// élément à suivre relit sa petite zone une fois après une entrée, et ses tracés reviennent si rien n'a changé
    /// (<see cref="ContentFingerprint"/>).</summary>
    public const string FingerprintPreferenceKey = "annotations.fingerprint";

    /// <summary>Le temps pendant lequel une explication annotée reste affichée après sa dernière phrase, sauf si la personne la garde.</summary>
    public const double FadeAfterSeconds = 8;

    /// <summary>Si <paramref name="question"/> demande d'expliquer ce qui est à l'écran. <paramref name="aboutAMarkedArea"/> :
    /// la personne a entouré une partie de l'écran (Ctrl + Alt + M) avant de demander.</summary>
    public static bool AsksToExplainTheScreen(string question, bool aboutAMarkedArea = false)
    {
        var text = DrawStageFrench.Words(question);
        var count = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (count is < 2 or > 30) return false;
        // Un geste à faire, une commande sur un dessin, une erreur à corriger : pas une explication annotée.
        if (DrawStageFrench.AsksToDoSomethingOnScreen(question) || DrawStageLesson.IsCloseRequest(question)
            || DrawStageLesson.SaveRequestKind(question) is not null) return false;
        if (ContainsAny(text, " erreur ", " erreurs ", " bug ", " plante ", " crash ", " error ", " exception ")) return false;
        // Une notion à dessiner reste un dessin pédagogique.
        if (ContainsAny(text, " dessine ", " dessiner ", " schema ", " croquis ", " 3d ", " comment fonctionne ", " comment fonctionnent ",
                " comment marche ", " comment marchent ", " draw ", " diagram ", " how does ", " how do ")) return false;

        var explains = ContainsAny(text,
            " explique ", " expliquer ", " expliquez ", " explique moi ", " commente ", " commenter ", " commentez ", " decris ", " decrire ",
            " decrivez ", " detaille ", " detailler ", " resume ", " resumer ", " resumez ", " analyse ", " analyser ", " decortique ",
            " annote ", " annoter ", " annotez ", " souligne ", " entoure ", " lis moi ", " passe en revue ", " montre moi sur ",
            " montrez moi sur ", " fais moi le tour ", " que veut dire ", " qu est ce que ca veut dire ", " qu est ce que ca signifie ",
            " que signifie ", " que signifient ", " que montre ", " qu est ce que ca montre ", " qu est ce qu on voit ", " que represente ",
            " a quoi correspond ", " a quoi correspondent ", " c est quoi ce ", " c est quoi cette ", " c est quoi ces ", " c est quoi ca ",
            " explain ", " walk me through ", " annotate ", " what does this ", " what am i looking at ", " what is this ", " describe ");
        if (!explains) return false;
        if (aboutAMarkedArea) return true;
        return ContainsAny(text,
            " ce ", " cet ", " cette ", " ces ", " ca ", " ceci ", " cela ", " ici ", " l ecran ", " mon ecran ", " affiche ",
            " this ", " these ", " here ", " screen ", " on screen ");
    }

    private static bool ContainsAny(string text, params string[] parts) => parts.Any(part => text.Contains(part, StringComparison.Ordinal));
}
