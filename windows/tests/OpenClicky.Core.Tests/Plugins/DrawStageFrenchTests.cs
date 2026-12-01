// The drawing stage in French (PleyCompanion's language): which spoken questions get a drawing, which stay with pointing,
// which may be follow-ups to the drawing on the screen, and the spoken commands that save or close it.

using OpenClicky.Core.Plugins.DrawStage;
using OpenClicky.Core.Plugins.Teacher;

namespace OpenClicky.Core.Tests.Plugins;

public class DrawStageFrenchTests
{
    [Theory]
    [InlineData("Comment fonctionne un moteur à réaction ?")]
    [InlineData("comment marche une fusée")]
    [InlineData("Comment les oiseaux volent-ils ?")]
    [InlineData("Dessine-moi un volcan.")]
    [InlineData("Fais un schéma du cycle de l'eau")]
    [InlineData("Montre-moi le cœur en 3D")]
    [InlineData("Explique-moi la photosynthèse")]
    [InlineData("Pourquoi le ciel est bleu ?")]
    [InlineData("Qu'est-ce qui se passe quand la glace fond ?")]
    [InlineData("C'est quoi une cellule ?")]
    [InlineData("Qu’est-ce que la mitose ?")]
    [InlineData("De quoi est faite l'aspirine ?")]
    [InlineData("À quoi ressemble une molécule de caféine ?")]
    [InlineData("Comment ça marche ?")]
    [InlineData("Qu'y a-t-il dedans ?")]
    [InlineData("Alors, comment fonctionne mon cœur ?")]
    [InlineData("l'histoire de l'aviation")]
    [InlineData("Un graphique de la population mondiale au fil du temps")]
    [InlineData("Apprends-moi le théorème de Pythagore")]
    public void QuestionsAPictureAnswersGetADrawing(string question) => Assert.True(DrawStageLesson.WantsADrawing(question));

    [Theory]
    [InlineData("Où est le bouton Exporter ?")]
    [InlineData("Comment je fais pour exporter en PDF ?")]
    [InlineData("Comment changer le fond d'écran ?")]
    [InlineData("Comment installer une imprimante ?")]
    [InlineData("Clique sur Enregistrer")]
    [InlineData("Ouvre les paramètres")]
    [InlineData("Montre-moi où se trouve le menu Fichier")]
    [InlineData("Aide-moi à remplir ce formulaire")]
    [InlineData("Quel bouton dois-je utiliser ?")]
    [InlineData("Pourquoi mon code plante ?")]
    [InlineData("Explique cette erreur")]
    [InlineData("Pourquoi tu ne réponds pas ?")]
    [InlineData("Bonjour")]
    [InlineData("Merci beaucoup")]
    [InlineData("Écris un mail à Paul")]
    public void PointingWorkAndSmallTalkDoNot(string question) => Assert.False(DrawStageLesson.WantsADrawing(question));

    [Theory]
    [InlineData("Où est le bouton Exporter ?")]
    [InlineData("comment je fais pour partager ce fichier")]
    [InlineData("Clique sur le bouton bleu")]
    [InlineData("Comment activer le mode sombre ?")]
    public void DoingSomethingOnScreenIsPointing(string question) => Assert.True(DrawStageFrench.AsksToDoSomethingOnScreen(question));

    [Theory]
    [InlineData("Comment fonctionne un moteur à réaction ?")]
    [InlineData("Aide-moi à comprendre la gravité")]
    [InlineData("Dessine-moi un volcan")]
    public void LearningIsNotPointing(string question) => Assert.False(DrawStageFrench.AsksToDoSomethingOnScreen(question));

    [Theory]
    [InlineData("Montre-le en 3D")]
    [InlineData("Zoome sur la tuyère")]
    [InlineData("À quoi sert la turbine ?")]
    [InlineData("Et le compresseur ?")]
    [InlineData("Ajoute plus de détails")]
    [InlineData("Fais-le plus simple")]
    [InlineData("Pourquoi ça tourne ?")]
    [InlineData("Qu'est-ce que c'est, cette partie ?")]
    public void QuestionsAboutTheDrawingMayBeFollowUps(string question) => Assert.True(DrawStageLesson.MayBeAFollowUp(question));

    [Theory]
    [InlineData("Ouvre Chrome")]
    [InlineData("Où est le bouton Envoyer ?")]
    [InlineData("Merci, ça va")]
    [InlineData("Enregistre-le")]
    [InlineData("Ferme le dessin")]
    public void OtherQuestionsAreNotFollowUps(string question) => Assert.False(DrawStageLesson.MayBeAFollowUp(question));

    [Theory]
    [InlineData("Enregistre-le", DrawingSaveKind.Both)]
    [InlineData("Sauvegarde ce dessin", DrawingSaveKind.Both)]
    [InlineData("Enregistre l'image", DrawingSaveKind.Picture)]
    [InlineData("Garde une capture du schéma", DrawingSaveKind.Picture)]
    [InlineData("Télécharge la vidéo", DrawingSaveKind.Video)]
    [InlineData("Exporte-le en vidéo", DrawingSaveKind.Video)]
    [InlineData("Enregistre", DrawingSaveKind.Both)]
    public void ASaveRequestSaysWhatToSave(string request, DrawingSaveKind what) => Assert.Equal(what, DrawStageLesson.SaveRequestKind(request));

    [Theory]
    [InlineData("Comment enregistrer une vidéo avec OBS ?")]
    [InlineData("Pourquoi faut-il sauvegarder ses fichiers ?")]
    [InlineData("Enregistre mon document Word dans le dossier Projets et envoie-le à toute l'équipe")]
    public void OtherQuestionsAboutSavingAreNotSaveRequests(string request) => Assert.Null(DrawStageLesson.SaveRequestKind(request));

    [Theory]
    [InlineData("Ferme le dessin")]
    [InlineData("Efface le schéma")]
    [InlineData("Enlève ce dessin")]
    [InlineData("close the drawing")]
    public void CloseRequestsTakeTheDrawingAway(string request) => Assert.True(DrawStageLesson.IsCloseRequest(request));

    [Theory]
    [InlineData("Ferme la fenêtre")]
    [InlineData("Efface le texte")]
    [InlineData("Dessine un cercle")]
    public void OtherRequestsDoNotClose(string request) => Assert.False(DrawStageLesson.IsCloseRequest(request));

    [Theory]
    [InlineData("Explique-moi le théorème de Pythagore")]
    [InlineData("Comment fonctionne un arc-en-ciel ?")]
    [InlineData("Résous cette équation étape par étape")]
    [InlineData("Quelle est la différence entre un virus et une bactérie ?")]
    public void FrenchTeachingQuestionsReachTheTeacher(string question) => Assert.True(TeacherQuestion.IsTeachingQuestion(question));

    [Theory]
    [InlineData("Comment je fais pour exporter ?")]
    [InlineData("Où est le menu ?")]
    [InlineData("Explique mon relevé de compte")]
    public void FrenchPointingQuestionsDoNotReachTheTeacher(string question) => Assert.False(TeacherQuestion.IsTeachingQuestion(question));

    [Theory]
    [InlineData("Comment fonctionne un moteur ?", true)]
    [InlineData("Dessine-moi un volcan", true)]
    [InlineData("C'est quoi une cellule ?", true)]
    [InlineData("How does a jet engine work?", false)]
    [InlineData("Draw a volcano", false)]
    public void FrenchIsRecognised(string question, bool french) => Assert.Equal(french, DrawStageFrench.LooksFrench(question));

    [Fact]
    public void TheHoldLineIsInTheQuestionsLanguage()
    {
        Assert.Equal(DrawingAnswer.HoldLineFrench, DrawingAnswer.HoldLineFor("Comment fonctionne un moteur ?", "en"));
        Assert.Equal(DrawingAnswer.HoldLineFrench, DrawingAnswer.HoldLineFor("How does a jet engine work?", "fr"));
        Assert.Equal(DrawingAnswer.HoldLine, DrawingAnswer.HoldLineFor("How does a jet engine work?", "en"));
    }

    [Fact]
    public void TheWordsLoseTheirAccentsAndHyphens() =>
        Assert.Equal(" qu est ce qu il y a a l interieur du coeur ", DrawStageFrench.Words("Qu’est-ce qu’il y a à l’intérieur du cœur ?"));

    [Fact]
    public void EnglishQuestionsStillWork()
    {
        Assert.True(DrawStageLesson.WantsADrawing("how does a jet engine work?"));
        Assert.False(DrawStageLesson.WantsADrawing("how do I export this to PDF?"));
        Assert.Equal(DrawingSaveKind.Video, DrawStageLesson.SaveRequestKind("save the video"));
    }
}
