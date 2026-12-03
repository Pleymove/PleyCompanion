//
//  DrawStageFrench.cs
//  PleyCompanion (Windows; no Swift twin)
//
//  The drawing stage's word lists were English (and Urdu): a question asked in French, as PleyCompanion is
//  used, never reached the stage, so "comment fonctionne un moteur à réaction ?" was answered in words and the
//  drawings never showed. This file reads the same intents in French: a question a picture answers (a drawing),
//  asking how to do something on the screen (pointing, never a drawing), a follow-up about the drawing on the
//  screen, "enregistre-le" and "ferme le dessin". Pure: unit-tested in DrawStageFrenchTests.
//
//  The words are matched without accents or hyphens ("où est" and "ou est", "dessine-moi" and "dessine moi"),
//  since speech recognition writes them either way.
//

using System.Globalization;
using System.Text;

namespace OpenClicky.Core.Plugins.DrawStage;

public static class DrawStageFrench
{
    /// <summary>The question's words, lowercase, without accents, apostrophes or hyphens, between single spaces with a space
    /// at each end: "Qu’est-ce qu’il y a à l’intérieur ?" → " qu est ce qu il y a a l interieur ".</summary>
    public static string Words(string question)
    {
        var folded = question.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var kept = new StringBuilder(folded.Length + 2).Append(' ');
        foreach (var character in folded)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            kept.Append(character switch
            {
                'œ' => "oe",
                'æ' => "ae",
                _ when char.IsLetterOrDigit(character) => character.ToString(),
                _ => " ",
            });
        }
        kept.Append(' ');
        return " " + string.Join(' ', kept.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)) + " ";
    }

    /// <summary>Whether <paramref name="question"/> reads as French: one word only French uses ("comment", "pourquoi",
    /// "qu'est-ce"), or two of its common small words.</summary>
    public static bool LooksFrench(string question)
    {
        var text = Words(question);
        if (ContainsAny(text, StrongFrench)) return true;
        return CommonFrench.Count(word => text.Contains(word, StringComparison.Ordinal)) >= 2;
    }

    private static readonly string[] StrongFrench =
    [
        " comment ", " pourquoi ", " qu est ce ", " c est ", " quoi ", " dessine ", " dessine moi ", " explique ", " expliquer ",
        " fonctionne ", " fonctionnent ", " enregistre ", " sauvegarde ", " moi ", " ca ", " cela ", " voila ", " merci ",
    ];

    private static readonly string[] CommonFrench =
    [
        " le ", " la ", " les ", " un ", " une ", " des ", " du ", " est ", " sont ", " et ", " je ", " tu ", " vous ", " avec ", " dans ",
        " pour ", " sur ", " ce ", " cette ", " mon ", " ma ", " mes ", " il ", " elle ",
    ];

    // MARK: - Pointing, not drawing

    /// <summary>Doing something on the screen ("comment je fais pour exporter", "où est le bouton", "clique sur
    /// Enregistrer"): pointing and guidance answer it, never a drawing.</summary>
    public static bool AsksToDoSomethingOnScreen(string question) => AsksToDoSomething(Words(question));

    private static bool AsksToDoSomething(string text)
    {
        if (ContainsAny(text, " aide moi a comprendre ", " aidez moi a comprendre ")) return false;
        if (ContainsAny(text,
                " comment je ", " comment j ", " comment on fait ", " comment faire ", " comment puis je ", " comment est ce que je ",
                " comment est ce qu on ", " comment dois je ", " comment je peux ", " comment tu fais pour ", " ou est ", " ou sont ",
                " ou se trouve ", " ou se trouvent ", " ou je ", " ou trouver ", " ou puis je ", " clique sur ", " cliquer sur ",
                " cliques sur ", " appuie sur ", " appuyer sur ", " aide moi a ", " aidez moi a ", " montre moi ou ", " montrez moi ou ",
                " guide moi ", " guidez moi ", " quel bouton ", " quelle touche ", " quel menu ", " quelle option ", " quel raccourci "))
        {
            return true;
        }
        // An order to the screen: "ouvre les paramètres", "clique ici", "ferme la fenêtre".
        if (StartsAny(text, " ouvre ", " ouvrez ", " ferme ", " fermez ", " clique ", " cliquez ", " appuie ", " appuyez ", " lance ",
                " lancez ", " va dans ", " allez dans ", " selectionne ", " copie ", " colle ")) return true;
        // "Comment changer le fond d'écran", "comment installer…": steps on the PC, a verb in the infinitive after "comment".
        return HowToVerbAfterComment(text);
    }

    /// <summary>"comment" followed by a verb in the infinitive ("comment changer", "comment faire", "comment mettre"): how
    /// to do something, which steps and pointing answer.</summary>
    private static bool HowToVerbAfterComment(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < words.Length; i++)
        {
            if (words[i] != "comment") continue;
            var next = words[i + 1];
            if (next is "faire" or "mettre" or "ouvrir" or "obtenir" or "ecrire" or "prendre" or "remplir" or "reduire" or "inscrire"
                or "joindre" or "conduire" or "lire" or "dire") return true;
            if (next.Length > 4 && next.EndsWith("er", StringComparison.Ordinal)) return true;
        }
        return false;
    }

    // MARK: - Which questions get a drawing

    /// <summary>Whether <paramref name="question"/>, in French, is best answered with a drawing: how or why the world works,
    /// what a thing is made of or looks like, a part of life, numbers over time, or a drawing asked for outright.</summary>
    public static bool WantsADrawing(string question)
    {
        var text = Words(question);
        if (WordCount(text) < 2) return false;
        // Asked for outright: "dessine-moi un volcan", "schématise-le", "montre-le en 3D".
        if (ContainsAny(text, DrawVerbs)) return true;
        if (AsksToDoSomething(text)) return false;
        // A drawing named: "fais un schéma du cycle de l'eau", "un diagramme des saisons".
        if (ContainsAny(text, AskedForADrawing)) return true;
        // An animation asked for: "fais-moi une animation du système solaire", "anime le fonctionnement d'un piston". Not one
        // in their slides or their work ("ajoute une animation à ma diapo").
        if (ContainsAny(text, AskedForAnAnimation) && !ContainsAny(text, AboutTheirWork) && !ContainsAny(text, Theirs)
            && !ContainsAny(text, InTheirSlides)) return true;
        // Their own work and trouble ("pourquoi mon code plante", "explique cette erreur"): words answer those.
        if (ContainsAny(text, AboutTheirWork)) return false;
        // "Explique-moi comment…", "apprends-moi…", "explique la photosynthèse".
        if (ContainsAny(text, Teach)) return !ContainsAny(text, Theirs);
        // How or why the world works: "comment fonctionne un moteur", "comment les oiseaux volent-ils", "pourquoi le ciel est bleu".
        if (ContainsAny(text, " comment ") && ContainsAny(text, HowItWorks)) return true;
        if (StartsAny(text, " pourquoi ", " qu est ce qui se passe ", " que se passe t il ", " qu est ce qui fait ", " qu est ce qui cause ")
            && !StartsAny(text, " pourquoi pas ", " pourquoi tu ", " pourquoi vous ", " pourquoi t ") && !ContainsAny(text, Theirs)) return true;
        if (ContainsAny(text, InsideOrMadeOf)) return true;
        // Numbers over time and history: a graph or a timeline.
        if (ContainsAny(text, OverTime)) return true;
        // What a part of life or a chemical is: "c'est quoi une cellule", "qu'est-ce que la mitose", "parle-moi de la caféine".
        if (ContainsAny(text, WhatIs) && ContainsAny(text, LifeScienceAndChemistry) && !ContainsAny(text, NotLifeScience)
            && !ContainsAny(text, Theirs)) return true;
        // About the thing on the screen, answered by a picture: "comment ça marche ?", "qu'y a-t-il dedans ?".
        return ContainsAny(text, AboutTheThingOnScreen);
    }

    private static readonly string[] DrawVerbs =
    [
        " dessine ", " dessines ", " dessinez ", " dessiner ", " dessine moi ", " fais un dessin ", " fais moi un dessin ", " schematise ",
        " schematiser ", " illustre ", " illustrer ", " visualise ", " visualiser ", " represente ", " en 3d ", " en 2d ", " en 3 d ",
        " en trois dimensions ", " modele 3d ", " modele en 3d ", " vue en coupe ", " en coupe ", " maquette 3d ",
    ];

    private static readonly string[] AskedForADrawing =
    [
        " un dessin ", " schema ", " schemas ", " croquis ", " diagramme ", " ecorche ",
    ];

    /// <summary>An animation asked for outright (the drawing stage animates its drawings and 3D models).</summary>
    private static readonly string[] AskedForAnAnimation =
    [
        " animation ", " animations ", " anime moi ", " animez moi ", " anime le ", " anime la ", " anime les ", " anime l ", " anime un ",
        " anime une ", " animer ", " schema anime ", " dessin anime du ", " dessin anime de ", " simulation ", " simule ", " simuler ",
        " modele 3d ", " en 3d ", " en mouvement ",
    ];

    /// <summary>Animations in their own slides or documents: steps on the PC, not a drawing.</summary>
    private static readonly string[] InTheirSlides =
    [
        " powerpoint ", " diapo ", " diapos ", " diapositive ", " diapositives ", " diaporama ", " slide ", " slides ", " keynote ",
        " canva ", " gif ", " css ", " transition ", " transitions ",
    ];

    private static readonly string[] AboutTheirWork =
    [
        " erreur ", " erreurs ", " bug ", " bugs ", " plante ", " crash ", " marche pas ",
        " fonctionne pas ", " marche plus ", " fonctionne plus ", " fichier ", " fichiers ", " code ", " application ", " appli ", " logiciel ",
        " site ", " page ", " onglet ", " fenetre ", " bouton ", " menu ", " parametre ", " parametres ", " reglage ", " reglages ", " mail ",
        " email ", " message ", " tableur ", " excel ", " navigateur ", " document ",
    ];

    /// <summary>The person's own things ("pourquoi mon PC rame", "explique ma facture"): words answer those, not a drawing
    /// of how the world works. Not used against "comment fonctionne mon cœur", which a drawing answers.</summary>
    private static readonly string[] Theirs = [" mon ", " ma ", " mes ", " notre ", " nos ", " ton ", " ta ", " tes "];

    private static readonly string[] Teach =
    [
        " explique ", " expliques ", " expliquez ", " expliquer ", " apprends moi ", " apprenez moi ", " enseigne moi ", " enseignez moi ",
        " fais moi comprendre ", " faites moi comprendre ", " aide moi a comprendre ", " aidez moi a comprendre ",
    ];

    private static readonly string[] HowItWorks =
    [
        " fonctionne ", " fonctionnent ", " fonctionner ", " marche ", " marchent ", " se forme ", " se forment ", " se fabrique ",
        " fabrique ", " fabriques ", " fabriquee ", " fabriquees ", " est fait ", " sont faits ", " est faite ", " sont faites ", " vole ",
        " volent ", " respire ", " respirent ", " pousse ", " poussent ", " se produit ", " se produisent ", " nait ", " naissent ",
        " se deplace ", " se deplacent ", " tourne ", " tournent ", " circule ", " circulent ", " se reproduit ", " se reproduisent ",
        " digere ", " bat ", " voit ", " entend ", " flotte ", " flottent ", " brule ", " explose ", " fond ", " gele ",
    ];

    private static readonly string[] InsideOrMadeOf =
    [
        " de quoi est fait ", " de quoi est faite ", " de quoi sont faits ", " de quoi est compose ", " de quoi est composee ",
        " de quoi sont composes ", " a quoi ressemble ", " a quoi ressemblent ", " qu y a t il dans ", " qu y a t il a l interieur ",
        " qu est ce qu il y a dans ", " qu est ce qu il y a a l interieur ", " quelles sont les parties ", " quelles sont les etapes ",
        " structure de ", " molecule de ", " molecule d ", " formule de ", " formule chimique ",
    ];

    private static readonly string[] OverTime =
    [
        " graphique ", " courbe ", " chronologie ", " frise ", " histoire de ", " histoire du ", " histoire des ", " historique de ",
        " au fil du temps ", " au fil des ans ", " au fil des annees ", " au cours des ", " a travers l histoire ", " evolution de ",
        " evolution du ", " evolution des ",
    ];

    private static readonly string[] WhatIs =
    [
        " c est quoi ", " qu est ce que ", " qu est ce qu ", " qu est ce qu une ", " qu est ce qu un ", " parle moi ", " parlez moi ",
        " decris ", " decrivez ", " definis ", " montre moi ", " montrez moi ",
    ];

    private static readonly string[] LifeScienceAndChemistry =
    [
        " cellule ", " cellules ", " mitose ", " meiose ", " division cellulaire ", " chromosome ", " chromosomes ", " chromatide ",
        " chromatides ", " mitochondrie ", " mitochondries ", " chloroplaste ", " chloroplastes ", " bacterie ", " bacteries ", " gene ",
        " genes ", " adn ", " arn ", " double helice ", " circulation sanguine ", " systeme circulatoire ", " coeur ", " poumon ",
        " poumons ", " neurone ", " neurones ", " photosynthese ", " atome ", " atomes ", " molecule ", " molecules ", " aspirine ",
        " cafeine ", " dopamine ", " serotonine ", " adrenaline ", " melatonine ", " ocytocine ", " cortisol ", " glucose ", " nicotine ",
        " paracetamol ", " ibuprofene ", " penicilline ", " ethanol ", " methane ", " ammoniac ", " ozone ", " benzene ",
        " dioxyde de carbone ", " monoxyde de carbone ", " eau oxygenee ", " acide sulfurique ", " acide acetique ", " cholesterol ",
        " vitamine c ", " chlorophylle ", " capsaicine ",
    ];

    private static readonly string[] NotLifeScience =
    [
        " telephone ", " telephones ", " portable ", " batterie ", " batteries ", " tableur ", " tableau ", " excel ", " prison ",
        " solaire ", " photovoltaique ",
    ];

    private static readonly string[] AboutTheThingOnScreen =
    [
        " comment ca marche ", " comment ca fonctionne ", " comment cela fonctionne ", " comment cela marche ", " comment c est fait ",
        " comment c est fabrique ", " qu y a t il dedans ", " qu est ce qu il y a dedans ", " c est fait comment ", " ca marche comment ",
        " ca fonctionne comment ", " montre moi comment ", " montrez moi comment ",
    ];

    // MARK: - Follow-ups, saving, closing

    /// <summary>Whether <paramref name="question"/>, in French and asked while a drawing is up, may be about it ("montre-le en
    /// 3D", "zoome sur la tuyère", "à quoi sert la turbine ?"). The model has the last word (NONE).</summary>
    public static bool MayBeAFollowUp(string question)
    {
        if (WantsADrawing(question)) return true;
        var text = Words(question);
        if (WordCount(text) < 2 || SaveRequestKind(question) is not null || IsCloseRequest(question)) return false;
        if (AsksToDoSomething(text) || ContainsAny(text, " reduis ", " tape ", " ecris ")
            || StartsAny(text, " merci ", " ca va ", " salut ", " bonjour ", " d accord ", " ok merci ")) return false;
        return ContainsAny(text,
            " 3d ", " 2d ", " zoom ", " zoome ", " zoomer ", " agrandis ", " plus gros ", " plus grand ", " plus petit ", " plus pres ",
            " de plus pres ", " tourne ", " fais tourner ", " pivote ", " interieur ", " dedans ", " coupe ", " etiquette ", " partie ",
            " parties ", " piece ", " pieces ", " et le ", " et la ", " et les ", " et l ", " montre ", " ajoute ", " plus de ", " detail ",
            " details ", " encore ", " a nouveau ", " explique ", " ca ", " ceci ", " cela ", " celui ", " celle ", " sert ", " que fait ",
            " qu est ce que ", " quel ", " quelle ", " quels ", " quelles ", " pourquoi ", " comment ", " plus simple ", " plus lentement ",
            " suivant ", " ensuite ", " et apres ");
    }

    /// <summary>What <paramref name="request"/> asks to save of the drawing up: a picture ("enregistre l'image"), a video
    /// ("télécharge la vidéo"), both ("enregistre-le") or its animation, a page that plays it in a browser ("exporte
    /// l'animation", "enregistre-le en HTML"); null when it isn't asking to save it.</summary>
    public static DrawingSaveKind? SaveRequestKind(string request)
    {
        var text = Words(request);
        var count = WordCount(text);
        if (count is 0 or > 10 || StartsAny(text, " comment ", " pourquoi ", " qu ", " ou ", " quand ", " quel ", " quelle ")) return null;
        if (!ContainsAny(text, " enregistre ", " enregistrer ", " enregistrez ", " sauvegarde ", " sauvegarder ", " sauvegardez ", " garde ",
                " gardez ", " telecharge ", " telecharger ", " exporte ", " exporter ", " exportez ")) return null;
        var picture = ContainsAny(text, " image ", " photo ", " capture ", " png ", " illustration ");
        var video = ContainsAny(text, " video ", " mp4 ", " film ", " clip ");
        var animation = ContainsAny(text, " animation ", " html ", " page web ", " projet ", " navigateur ");
        var aboutTheDrawing = count <= 3 || picture || video || animation
            || ContainsAny(text, " dessin ", " schema ", " modele ", " lecon ", " copie ", " le ", " la ", " ca ", " ce ", " cela ");
        if (!aboutTheDrawing) return null;
        if (animation && !picture && !video) return DrawingSaveKind.Animation;
        return picture == video ? DrawingSaveKind.Both : picture ? DrawingSaveKind.Picture : DrawingSaveKind.Video;
    }

    /// <summary>Whether <paramref name="request"/> asks to take the drawing away ("ferme le dessin", "efface le schéma", "close
    /// the drawing"): a short request that names the drawing.</summary>
    public static bool IsCloseRequest(string request)
    {
        var text = Words(request);
        if (WordCount(text) > 7) return false;
        var closes = ContainsAny(text, " ferme ", " fermer ", " fermez ", " efface ", " effacer ", " effacez ", " enleve ", " enlever ",
            " enlevez ", " retire ", " retirer ", " retirez ", " cache ", " cacher ", " masque ", " close ", " clear ", " remove ", " hide ");
        var theDrawing = ContainsAny(text, " dessin ", " dessins ", " schema ", " croquis ", " modele ", " drawing ", " diagram ", " tableau ",
            " annotation ", " annotations ", " trait ", " traits ", " soulignement ", " soulignements ", " marques ", " marks ");
        // « Efface », « efface tout », « enlève ça » : le dessin ou les annotations affichés (l'appelant vérifie qu'il y en a).
        var shortly = WordCount(text) == 1 || (WordCount(text) <= 3 && ContainsAny(text, " tout ", " ca ", " everything ", " it "));
        return closes && (theDrawing || shortly);
    }

    /// <summary>Whether <paramref name="request"/> asks for the library of saved drawings (« ouvre mes dessins », « montre la
    /// bibliothèque des dessins », "open my drawings"): a short request with a verb that shows and the saved drawings.</summary>
    public static bool IsLibraryRequest(string request)
    {
        var text = Words(request);
        if (WordCount(text) > 8) return false;
        var shows = ContainsAny(text, " ouvre ", " ouvrir ", " ouvrez ", " montre ", " montrer ", " montrez ", " affiche ", " afficher ",
            " affichez ", " voir ", " open ", " show ", " see ");
        var library = ContainsAny(text, " bibliotheque ", " galerie ", " library ", " gallery ")
            && ContainsAny(text, " dessin ", " dessins ", " animations ", " drawing ", " drawings ");
        var mine = ContainsAny(text, " mes dessins ", " mes animations ", " dessins enregistres ", " animations enregistrees ",
            " my drawings ", " my animations ", " saved drawings ");
        return shows && (library || mine);
    }

    // MARK: - The Teacher's own words

    /// <summary>The Teacher's teaching questions, in French ("explique-moi le théorème de Pythagore", "comment fonctionne un
    /// arc-en-ciel", "résous cette équation").</summary>
    public static bool IsTeachingQuestion(string question)
    {
        var text = Words(question);
        if (WordCount(text) < 3) return false;
        if (IsProblemToSolve(question)) return true;
        if (AsksToDoSomething(text)) return false;
        if (ContainsAny(text, Teach)) return !ContainsAny(text, AboutTheirWork) && !ContainsAny(text, Theirs);
        if (ContainsAny(text, " ce ", " cette ", " ces ", " ceci ", " cela ", " ici ", " ecran ")) return false;
        if (ContainsAny(text, " comment ") && ContainsAny(text, HowItWorks)) return !ContainsAny(text, AboutTheirWork);
        return ContainsAny(text, " difference entre ", " comparaison ", " compare ", " versus ", " par rapport a ");
    }

    /// <summary>Asks for a worked solution: "résous", "calcule", "étape par étape".</summary>
    public static bool IsProblemToSolve(string question) =>
        ContainsAny(Words(question), " resous ", " resoudre ", " resolvez ", " etape par etape ", " montre moi les etapes ",
            " montre le calcul ", " detaille le calcul ", " fais le calcul ");

    /// <summary>The question is about something on the screen, so the writer needs the screenshot.</summary>
    public static bool NeedsTheScreen(string question) =>
        IsProblemToSolve(question)
        || ContainsAny(Words(question), " ce ", " cette ", " ces ", " ceci ", " cela ", " ca ", " ici ", " ecran ", " ci dessus ", " ci dessous ");

    private static int WordCount(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static bool ContainsAny(string text, params string[] phrases) => phrases.Any(phrase => text.Contains(phrase, StringComparison.Ordinal));

    /// <summary>Whether the words begin with one of the phrases, after a filler ("alors", "dis", "et", "ok").</summary>
    private static bool StartsAny(string text, params string[] phrases)
    {
        var start = text;
        var trimmed = true;
        while (trimmed)
        {
            trimmed = false;
            foreach (var filler in new[] { " alors ", " dis ", " dis moi ", " et ", " ok ", " bon ", " euh ", " mais ", " au fait ", " hey ", " tiens " })
            {
                if (start.StartsWith(filler, StringComparison.Ordinal) && start.Length > filler.Length)
                {
                    start = start[(filler.Length - 1)..];
                    trimmed = true;
                }
            }
        }
        return phrases.Any(phrase => start.StartsWith(phrase, StringComparison.Ordinal));
    }
}
