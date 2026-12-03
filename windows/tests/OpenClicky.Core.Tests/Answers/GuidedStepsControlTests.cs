// The person stays in charge of a guide (0.14): no click without their go-ahead, a step indicator in
// French, and « c'est fait », « répète », « arrête le guide » recognized on this PC (GuidedStepsControl.cs).

using OpenClicky.Core.Answers;

namespace OpenClicky.Core.Tests.Answers;

public class GuidedStepsControlTests
{
    // MARK: - Click policy

    [Fact]
    public void TheGuidesOwnWhatsNextIsNeverOfferedTheClickTool()
    {
        Assert.False(GuidedStepClickPolicy.OffersClickTool(isGuidedStepContinuation: true, guideUnderWay: true, personAskedToClick: false));
        // OpenClicky's own question never carries the person's go-ahead, whatever it says.
        Assert.False(GuidedStepClickPolicy.OffersClickTool(isGuidedStepContinuation: true, guideUnderWay: true, personAskedToClick: true));
        Assert.False(GuidedStepClickPolicy.OffersClickTool(isGuidedStepContinuation: true, guideUnderWay: false, personAskedToClick: false));
    }

    [Fact]
    public void DuringAGuideTheClickToolNeedsThePersonsExplicitRequest()
    {
        Assert.False(GuidedStepClickPolicy.OffersClickTool(isGuidedStepContinuation: false, guideUnderWay: true, personAskedToClick: false));
        Assert.True(GuidedStepClickPolicy.OffersClickTool(isGuidedStepContinuation: false, guideUnderWay: true, personAskedToClick: true));
    }

    [Fact]
    public void OutsideAGuideTheClickToolIsOfferedAsBefore()
    {
        Assert.True(GuidedStepClickPolicy.OffersClickTool(isGuidedStepContinuation: false, guideUnderWay: false, personAskedToClick: false));
        Assert.True(GuidedStepClickPolicy.OffersClickTool(isGuidedStepContinuation: false, guideUnderWay: false, personAskedToClick: true));
    }

    [Theory]
    [InlineData("clique pour moi")]
    [InlineData("Clique pour moi !")]
    [InlineData("CLIQUE À MA PLACE")]
    [InlineData("Fais-le pour moi")]
    [InlineData("fais le pour moi stp")]
    [InlineData("faites-le à ma place s'il vous plaît")]
    [InlineData("vas-y clique")]
    [InlineData("Vas-y, clique !")]
    [InlineData("allez-y appuyez")]
    [InlineData("tu peux cliquer dessus ?")]
    [InlineData("peux-tu le faire ?")]
    [InlineData("Pourriez-vous cliquer sur envoyer")]
    [InlineData("clique toi-même")]
    [InlineData("appuie sur le bouton pour moi")]
    [InlineData("ouvre-le pour moi")]
    [InlineData("click it for me")]
    [InlineData("Click It For Me.")]
    [InlineData("do it for me")]
    [InlineData("press that button for me please")]
    [InlineData("can you click it?")]
    [InlineData("could you please press it")]
    [InlineData("go ahead and click")]
    [InlineData("just click it yourself")]
    public void ARequestToActForThemIsRecognized(string request)
    {
        Assert.True(GuidedStepClickPolicy.AsksToActForThem(request));
    }

    [Theory]
    [InlineData("")]
    [InlineData("comment je clique sur envoyer ?")]
    [InlineData("où est-ce que je clique ?")]
    [InlineData("je clique où ?")]
    [InlineData("comment on fait pour joindre un fichier")]
    [InlineData("c'est fait")]
    [InlineData("ne clique pas pour moi")]
    [InlineData("Ne le fais pas à ma place, je veux apprendre")]
    [InlineData("don't click it for me")]
    [InlineData("ne coche pas pour moi")]
    [InlineData("ne sélectionne jamais à ma place")]
    [InlineData("N'ouvre pas ça pour moi")]
    [InlineData("clique pas pour moi")]
    [InlineData("Clique pas à ma place, je veux apprendre")]
    [InlineData("fais-le pas pour moi")]
    [InlineData("coche rien pour moi")]
    [InlineData("tu peux ne pas cliquer pour moi ?")]
    [InlineData("ne plus cliquer à ma place")]
    [InlineData("never select it for me")]
    [InlineData("don't open it for me")]
    [InlineData("do not click for me, just show me")]
    [InlineData("tu peux m'expliquer comment faire ?")]
    [InlineData("tu peux faire une capture d'écran ?")]
    [InlineData("where do i click")]
    [InlineData("what does this button do")]
    public void AnythingElseIsNotARequestToActForThem(string request)
    {
        Assert.False(GuidedStepClickPolicy.AsksToActForThem(request));
    }

    // MARK: - Step indicator

    [Fact]
    public void TheStepIndicatorSaysWhereTheGuideIsInFrench()
    {
        Assert.Equal("Étape 2 · à vous de jouer · Échap pour arrêter", GuidedStepStatus.Waiting(2));
        Assert.Equal("Étape 2 faite · je regarde l’écran…", GuidedStepStatus.Looking(2));
        Assert.Equal("Étape 3 · je regarde à nouveau…", GuidedStepStatus.LookingAgain(3));
    }

    [Fact]
    public void TheStepNumberNeverGoesBelowOne()
    {
        Assert.Equal(GuidedStepStatus.Waiting(1), GuidedStepStatus.Waiting(0));
        Assert.Equal(GuidedStepStatus.Looking(1), GuidedStepStatus.Looking(-3));
    }

    [Fact]
    public void TheEndOfAGuideSaysWhy()
    {
        Assert.Equal("Guide terminé", GuidedStepStatus.Ended(GuidedStepEndReason.Finished));
        Assert.Equal("Guide arrêté", GuidedStepStatus.Ended(GuidedStepEndReason.Stopped));
        Assert.Equal("Guide arrêté · rien fait depuis 2 min", GuidedStepStatus.Ended(GuidedStepEndReason.GaveUp));
        Assert.Equal($"Guide arrêté · {GuidedStepRules.MaximumSteps} étapes au maximum", GuidedStepStatus.Ended(GuidedStepEndReason.StepLimit));
    }

    [Fact]
    public void TheWaitingIndicatorOutlastsTheWatchersOwnGiveUp()
    {
        // The watcher gives up first and replaces the indicator with « Guide arrêté »; the hold is only a safety net.
        Assert.True(GuidedStepStatus.WaitingHoldSeconds > GuidedStepRules.IdleSecondsBeforeGivingUp);
        Assert.True(GuidedStepStatus.LookingHoldSeconds > 0);
        Assert.True(GuidedStepStatus.EndedHoldSeconds > 0);
    }

    // MARK: - Commands while a step waits

    [Theory]
    [InlineData("c'est fait")]
    [InlineData("C’est fait.")]
    [InlineData("C'EST FAIT !")]
    [InlineData("fait")]
    [InlineData("Fait.")]
    [InlineData("suivant")]
    [InlineData("Suivant !")]
    [InlineData("étape suivante")]
    [InlineData("Etape suivante")]
    [InlineData("ok c'est bon")]
    [InlineData("OK, c’est bon.")]
    [InlineData("c'est bon")]
    [InlineData("voilà")]
    [InlineData("et voilà, c'est fait")]
    [InlineData("euh c'est fait merci")]
    [InlineData("ça y est")]
    [InlineData("et après ?")]
    [InlineData("done")]
    [InlineData("Done!")]
    [InlineData("next")]
    [InlineData("okay next")]
    [InlineData("next step please")]
    public void DoneIsRecognized(string transcript)
    {
        Assert.Equal(GuidedStepCommand.Done, GuidedStepVoiceCommand.Parse(transcript));
    }

    [Theory]
    [InlineData("arrête le guide")]
    [InlineData("Arrête le guide !")]
    [InlineData("arrete le guide")]
    [InlineData("stop")]
    [InlineData("STOP.")]
    [InlineData("on arrête")]
    [InlineData("On arrête là")]
    [InlineData("laisse tomber")]
    [InlineData("ok stop merci")]
    [InlineData("stop the guide")]
    [InlineData("cancel")]
    public void StopIsRecognized(string transcript)
    {
        Assert.Equal(GuidedStepCommand.Stop, GuidedStepVoiceCommand.Parse(transcript));
    }

    [Theory]
    [InlineData("répète")]
    [InlineData("Répète, s'il te plaît")]
    [InlineData("repete stp")]
    [InlineData("tu peux répéter ?")]
    [InlineData("je ne trouve pas")]
    [InlineData("Je trouve pas…")]
    [InlineData("je ne vois pas")]
    [InlineData("où ça ?")]
    [InlineData("Où ?")]
    [InlineData("c'est où ?")]
    [InlineData("euh, où ça exactement ?")]
    [InlineData("remontre-moi")]
    [InlineData("repeat")]
    [InlineData("say that again")]
    [InlineData("I can't find it")]
    [InlineData("where is it?")]
    public void RepeatIsRecognized(string transcript)
    {
        Assert.Equal(GuidedStepCommand.Repeat, GuidedStepVoiceCommand.Parse(transcript));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("?!")]
    [InlineData("c'est fait comment un tableur ?")]
    [InlineData("c'est fait pour quoi ce bouton")]
    [InlineData("suivant quel critère on trie ?")]
    [InlineData("stop motion c'est quoi")]
    [InlineData("où est le bouton envoyer dans outlook ?")]
    [InlineData("je ne trouve pas le menu fichier dans word")]
    [InlineData("répète ce que tu as dit sur les macros")]
    [InlineData("comment arrêter le guide de démarrage de windows")]
    [InlineData("next to the save button what is that")]
    [InlineData("done with this, how do i print it?")]
    [InlineData("ok")]
    [InlineData("d'accord")]
    [InlineData("merci")]
    [InlineData("clique pour moi")]
    public void AnythingElseIsNotACommand(string transcript)
    {
        Assert.Null(GuidedStepVoiceCommand.Parse(transcript));
    }

    [Fact]
    public void CommandsApplyOnlyWhileAStepWaits()
    {
        Assert.True(GuidedStepVoiceCommand.GuideIsWaiting(watcherIsOn: true, secondsSinceTheWaitWasInterrupted: null));
        // A press or a typed request stopped the watcher to listen: its words still reach the guide.
        Assert.True(GuidedStepVoiceCommand.GuideIsWaiting(watcherIsOn: false, secondsSinceTheWaitWasInterrupted: 3));
        Assert.True(GuidedStepVoiceCommand.GuideIsWaiting(watcherIsOn: false, secondsSinceTheWaitWasInterrupted: 0));
        // No guide, or one stopped longer ago than the watcher would have waited.
        Assert.False(GuidedStepVoiceCommand.GuideIsWaiting(watcherIsOn: false, secondsSinceTheWaitWasInterrupted: null));
        Assert.False(GuidedStepVoiceCommand.GuideIsWaiting(watcherIsOn: false, secondsSinceTheWaitWasInterrupted: GuidedStepRules.IdleSecondsBeforeGivingUp));
        Assert.False(GuidedStepVoiceCommand.GuideIsWaiting(watcherIsOn: false, secondsSinceTheWaitWasInterrupted: -1));
    }

    // MARK: - The relance and the prompt

    [Fact]
    public void RepeatAsksForTheSameStepWithTheGoal()
    {
        var request = GuidedStepRules.RepeatStepRequest("comment joindre un fichier");
        Assert.StartsWith(GuidedStepRules.RepeatStepRequestOpening, request);
        Assert.Contains("comment joindre un fichier", request);
        Assert.EndsWith(")", request);
        Assert.False(request.StartsWith(GuidedStepRules.NextStepRequestOpening, StringComparison.Ordinal));
    }

    [Fact]
    public void ThePromptExplainsTheRepeatRelanceAndForbidsActingDuringAGuide()
    {
        var prompt = AskLanePrompts.CompanionVoiceResponseSystemPrompt;
        Assert.Contains(GuidedStepRules.RepeatStepRequestOpening, prompt);
        Assert.Contains("during a guide, never click", prompt);
    }
}
