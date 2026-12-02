// Mission 2 (advanced voice assistant): search, export, spoken commands, answer mode, end of speech, self-echo guard,
// idle timeout, latency and the launcher rows.

using OpenClicky.Core.Conversations;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Conversations;

public class ConversationFeaturesTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 2, 7, 45, 0, TimeSpan.Zero);

    private static Conversation Make(string id, DateTimeOffset updated, params (string Question, string Answer)[] exchanges) =>
        new(id, updated, updated, exchanges.Select(exchange => new ConversationExchange(updated, exchange.Question, exchange.Answer)).ToList());

    // MARK: - Search

    [Fact]
    public void SearchFoldsAccentsAndNeedsEveryWord()
    {
        var recettes = Make("r", At, ("Une recette de crêpes ?", "Farine, œufs, lait."));
        var excel = Make("e", At.AddMinutes(-5), ("Comment figer une ligne dans Excel ?", "Affichage, Figer les volets."));
        var all = new[] { recettes, excel };
        Assert.Equal("r", Assert.Single(ConversationSearch.Find(all, "CREPES")).Conversation.Id);
        Assert.Equal("e", Assert.Single(ConversationSearch.Find(all, "figer volets")).Conversation.Id);
        Assert.Empty(ConversationSearch.Find(all, "crepes excel"));
        Assert.Equal(["r", "e"], ConversationSearch.Find(all, "").Select(match => match.Conversation.Id));
    }

    [Fact]
    public void ATitleMatchRanksAboveAnAnswerMatch()
    {
        var inTitle = Make("t", At.AddDays(-3), ("Parle-moi de Lyon", "C’est une ville."));
        var inAnswer = Make("a", At, ("Une ville en France ?", "Lyon, par exemple."));
        var found = ConversationSearch.Find([inAnswer, inTitle], "lyon");
        Assert.Equal("t", found[0].Conversation.Id);
        Assert.Contains("Lyon", found[1].Snippet);
    }

    [Fact]
    public void MarkdownExportQuotesQuestionsAndKeepsAnswers()
    {
        var conversation = Make("m", At, ("Question un\nsur deux lignes", "Réponse **un**."), ("Deux ?", "- a\n- b"));
        var markdown = ConversationExport.Markdown(conversation);
        Assert.Contains("> Question un\n> sur deux lignes", markdown);
        Assert.Contains("Réponse **un**.", markdown);
        Assert.Contains("- a\n- b", markdown);
        Assert.StartsWith("Conversation du ", ConversationExport.Title(conversation));
        Assert.Equal("à l’instant", ConversationExport.When(At, At.AddSeconds(20)));
        Assert.Equal("il y a 5 min", ConversationExport.When(At, At.AddMinutes(5)));
    }

    // MARK: - Spoken commands

    [Theory]
    [InlineData("Nouvelle conversation", typeof(ConversationVoiceCommand.NewConversation))]
    [InlineData("Pley, commence une nouvelle conversation s’il te plaît.", typeof(ConversationVoiceCommand.NewConversation))]
    [InlineData("Garde cette conversation dans mes notes", typeof(ConversationVoiceCommand.KeepInNotes))]
    [InlineData("enregistre la conversation", typeof(ConversationVoiceCommand.KeepInNotes))]
    [InlineData("Reprends la conversation précédente", typeof(ConversationVoiceCommand.ResumePrevious))]
    [InlineData("Ouvre l’historique des conversations", typeof(ConversationVoiceCommand.ShowHistory))]
    [InlineData("Arrête l’écoute", typeof(ConversationVoiceCommand.StopListening))]
    [InlineData("coupe le micro", typeof(ConversationVoiceCommand.StopListening))]
    public void SpokenCommandsAreRecognised(string transcript, Type expected) =>
        Assert.IsType(expected, ConversationVoiceCommands.Parse(transcript));

    [Theory]
    [InlineData("Réponds par écrit", AnswerMode.Written)]
    [InlineData("réponds-moi seulement par écrit", AnswerMode.Written)]
    [InlineData("Réponds à l’oral", AnswerMode.Spoken)]
    [InlineData("Réponds à l’oral et par écrit", AnswerMode.Mixed)]
    [InlineData("réponds en mode automatique", AnswerMode.Auto)]
    public void AnswerModeCommands(string transcript, AnswerMode mode) =>
        Assert.Equal(mode, Assert.IsType<ConversationVoiceCommand.SetAnswerMode>(ConversationVoiceCommands.Parse(transcript)).Mode);

    [Theory]
    [InlineData("Comment écrire une conversation en anglais ?")]
    [InlineData("Qu’est-ce qu’une nouvelle conversation dans Teams ?")]
    [InlineData("Garde ta réponse en note")]
    [InlineData("Crée une note courses : du pain")]
    [InlineData("Arrête la musique")]
    [InlineData("")]
    public void QuestionsAreNotCommands(string transcript) => Assert.Null(ConversationVoiceCommands.Parse(transcript));

    [Fact]
    public void NoteCommandsStayNoteCommands()
    {
        Assert.Null(NoteVoiceCommands.Parse("Garde cette conversation dans mes notes"));
        Assert.Null(NoteVoiceCommands.Parse("Nouvelle conversation"));
    }

    // MARK: - Choices

    [Fact]
    public void AnswerModeDefaultsToAutomaticAndRoundTrips()
    {
        Assert.Equal(AnswerMode.Auto, AnswerModeChoice.FromStored(null));
        Assert.Equal(AnswerMode.Auto, AnswerModeChoice.FromStored("n’importe quoi"));
        foreach (var mode in Enum.GetValues<AnswerMode>())
            Assert.Equal(mode, AnswerModeChoice.FromStored(AnswerModeChoice.ToStored(mode)));
        Assert.Null(AnswerModeChoice.ToStored(AnswerMode.Auto));
        Assert.False(AnswerModeChoice.Speaks(AnswerMode.Written));
        Assert.True(AnswerModeChoice.Speaks(AnswerMode.Mixed));
        Assert.True(AnswerModeChoice.ShowsWritten(AnswerMode.Mixed, modelAsked: false, wouldShowBefore: false));
        Assert.False(AnswerModeChoice.ShowsWritten(AnswerMode.Spoken, modelAsked: false, wouldShowBefore: true));
        Assert.True(AnswerModeChoice.ShowsWritten(AnswerMode.Auto, modelAsked: false, wouldShowBefore: true));
    }

    [Fact]
    public void IdleTimeoutDefaultsToTenMinutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), HandsFreeIdleTimeout.FromStored(null));
        Assert.Equal(TimeSpan.FromMinutes(10), HandsFreeIdleTimeout.FromStored("abc"));
        Assert.Null(HandsFreeIdleTimeout.FromStored("off"));
        Assert.Equal(TimeSpan.FromMinutes(30), HandsFreeIdleTimeout.FromStored("30"));
        Assert.Equal(TimeSpan.FromMinutes(HandsFreeIdleTimeout.MaximumMinutes), HandsFreeIdleTimeout.FromStored("100000"));
        Assert.Equal("10", HandsFreeIdleTimeout.ChoiceId(null));
        Assert.Equal("off", HandsFreeIdleTimeout.ChoiceId("off"));
    }

    [Fact]
    public void EndOfSpeechNormalIsTheDetectorsOwn()
    {
        Assert.Equal(UtteranceDetector.SilenceFramesToEnd, EndOfSpeechChoice.SilenceFrames(null));
        Assert.Equal(UtteranceDetector.SilenceFramesToEnd, EndOfSpeechChoice.SilenceFrames("inconnu"));
        Assert.Equal(30, EndOfSpeechChoice.SilenceFrames("rapide"));
        Assert.Equal(60, EndOfSpeechChoice.SilenceFrames("patient"));
    }

    [Fact]
    public void HistoryIsOffByDefault()
    {
        Assert.False(ConversationHistoryChoice.IsOn(null));
        Assert.False(ConversationHistoryChoice.IsOn("off"));
        Assert.True(ConversationHistoryChoice.IsOn("on"));
        Assert.Equal(30, ConversationHistoryChoice.RetentionDays(null));
        Assert.Equal(7, ConversationHistoryChoice.RetentionDays("7"));
        Assert.Equal(30, ConversationHistoryChoice.RetentionDays("-2"));
    }

    // MARK: - End of speech in the detector

    private static float[] Frame(float level) => Enumerable.Range(0, UtteranceDetector.FrameLength)
        .Select(index => level * MathF.Sqrt(2) * MathF.Sin(2 * MathF.PI * 200 * index / UtteranceDetector.SampleRate)).ToArray();

    /// <summary>The frame (counted after the speech) on which the turn ended.</summary>
    private static int FramesToEnd(UtteranceDetector detector)
    {
        for (var index = 0; index < 60; index++) detector.Process(Frame(0.001f));
        for (var index = 0; index < 40; index++) detector.Process(Frame(0.1f));
        for (var index = 1; index < 200; index++)
            if (detector.Process(Frame(0.001f)) is UtteranceDetector.Event.Finished) return index;
        return -1;
    }

    [Fact]
    public void TheChosenSilenceEndsTheTurn()
    {
        Assert.Equal(UtteranceDetector.SilenceFramesToEnd, FramesToEnd(new UtteranceDetector()));
        Assert.Equal(30, FramesToEnd(new UtteranceDetector(30)));
        Assert.Equal(60, FramesToEnd(new UtteranceDetector(60)));
    }

    // MARK: - Self-echo guard

    private const string Answer = "Pour figer la première ligne dans Excel, ouvrez l’onglet Affichage puis choisissez Figer les volets.";

    [Fact]
    public void TheAnswerHeardBackIsAnEcho()
    {
        Assert.True(SelfEchoFilter.IsEchoOfAnswer("ouvrez l'onglet affichage puis choisissez figer les volets", Answer, TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData("oui merci")]
    [InlineData("stop")]
    [InlineData("et pour figer une colonne dans Excel ?")]
    [InlineData("comment je choisis un autre onglet dans Word")]
    public void ThePersonsOwnTurnIsNeverAnEcho(string heard) =>
        Assert.False(SelfEchoFilter.IsEchoOfAnswer(heard, Answer, TimeSpan.FromSeconds(1)));

    [Fact]
    public void LongAfterTheAnswerNothingIsAnEcho()
    {
        Assert.False(SelfEchoFilter.IsEchoOfAnswer("ouvrez l'onglet affichage puis choisissez figer les volets", Answer, TimeSpan.FromSeconds(30)));
        Assert.False(SelfEchoFilter.IsEchoOfAnswer("ouvrez l'onglet affichage puis choisissez figer les volets", Answer, null));
        Assert.False(SelfEchoFilter.IsEchoOfAnswer("ouvrez l'onglet affichage puis choisissez figer les volets", null, TimeSpan.Zero));
    }

    // MARK: - Idle timeout

    [Fact]
    public void IdleWatchStopsOnlyAfterTheQuietTime()
    {
        var watch = new HandsFreeIdleWatch(At);
        Assert.False(watch.ShouldStop(At.AddMinutes(9), isBusy: false, TimeSpan.FromMinutes(10)));
        Assert.False(watch.ShouldStop(At.AddMinutes(9.5), isBusy: true, TimeSpan.FromMinutes(10)));
        Assert.False(watch.ShouldStop(At.AddMinutes(15), isBusy: false, TimeSpan.FromMinutes(10)));
        Assert.True(watch.ShouldStop(At.AddMinutes(19.5), isBusy: false, TimeSpan.FromMinutes(10)));
        Assert.False(watch.ShouldStop(At.AddHours(5), isBusy: false, null));
        watch.NoteActivity(At.AddHours(5));
        Assert.False(watch.ShouldStop(At.AddHours(5).AddMinutes(1), isBusy: false, TimeSpan.FromMinutes(10)));
        Assert.Equal("La conversation continue s’est arrêtée après 10 minutes sans parole.", HandsFreeIdleWatch.StoppedSentence(TimeSpan.FromMinutes(10)));
        Assert.Equal("La conversation continue s’est arrêtée après 1 heure sans parole.", HandsFreeIdleWatch.StoppedSentence(TimeSpan.FromMinutes(60)));
    }

    // MARK: - Latency

    [Fact]
    public void LatencySplitsTheTurn()
    {
        var latency = new VoiceTurnLatency();
        VoiceTurnLatencyReport? reported = null;
        latency.Reported += report => reported = report;
        latency.Begin(VoiceTurnMark.SpeechEnded, At);
        latency.Mark(VoiceTurnMark.TranscriptReady, At.AddMilliseconds(300));
        latency.Mark(VoiceTurnMark.RequestSent, At.AddMilliseconds(400));
        latency.Mark(VoiceTurnMark.FirstToken, At.AddMilliseconds(1400));
        latency.Mark(VoiceTurnMark.FirstToken, At.AddMilliseconds(1900));
        latency.Mark(VoiceTurnMark.FirstSound, At.AddMilliseconds(2000));
        latency.Mark(VoiceTurnMark.AnswerComplete, At.AddMilliseconds(3000));
        var report = latency.Finish();
        Assert.NotNull(report);
        Assert.Same(report, reported);
        Assert.Equal(TimeSpan.FromMilliseconds(300), report!.Recognition);
        Assert.Equal(TimeSpan.FromMilliseconds(100), report.Preparation);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), report.ProviderFirstToken);
        Assert.Equal(TimeSpan.FromMilliseconds(2600), report.ProviderComplete);
        Assert.Equal(TimeSpan.FromMilliseconds(600), report.Synthesis);
        Assert.Equal(TimeSpan.FromMilliseconds(2000), report.FirstSound);
        Assert.Equal("Reconnaissance 0,30 s · Préparation 0,10 s · IA 1,00 s (complète 2,60 s) · Synthèse 0,60 s · Premier son 2,00 s", report.FrenchSummary());
        Assert.DoesNotContain("Excel", report.LogLine());
        Assert.Null(latency.Finish());
    }

    [Fact]
    public void MarksWithoutABeginningAndCancelledTurnsAreNotReported()
    {
        var latency = new VoiceTurnLatency();
        latency.Mark(VoiceTurnMark.FirstSound, At);
        Assert.Null(latency.Finish());
        latency.Begin(VoiceTurnMark.SpeechEnded, At);
        latency.Mark(VoiceTurnMark.TranscriptReady, At.AddMilliseconds(200));
        latency.Cancel();
        Assert.Null(latency.Finish());
        Assert.Empty(latency.Reports);
    }

    [Fact]
    public void LatencyKeepsTheLastTurnsAndTheirMedian()
    {
        var latency = new VoiceTurnLatency();
        for (var index = 1; index <= VoiceTurnLatency.MaximumTurns + 5; index++)
        {
            latency.Begin(VoiceTurnMark.TranscriptReady, At);
            latency.Mark(VoiceTurnMark.RequestSent, At);
            latency.Mark(VoiceTurnMark.FirstToken, At.AddMilliseconds(index * 100));
            latency.Finish();
        }
        Assert.Equal(VoiceTurnLatency.MaximumTurns, latency.Reports.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1550), latency.Median()!.ProviderFirstToken);
        Assert.Null(latency.Median()!.Recognition);
    }

    // MARK: - Launcher

    private static (ConversationsLauncherProvider Provider, ConversationStore Store, List<string> Resumed) Launcher(bool on)
    {
        var store = new ConversationStore(new InMemoryConversationStorage(), () => At);
        store.Append("c1", "Recette des crêpes", "Farine, œufs, lait.");
        var resumed = new List<string>();
        var provider = new ConversationsLauncherProvider(store, () => on, resumed.Add, _ => { }, _ => { }, () => At);
        return (provider, store, resumed);
    }

    [Fact]
    public void LauncherRowsOnlyWhenTheHistoryIsOn()
    {
        var (off, _, _) = Launcher(on: false);
        Assert.Empty(off.Search(new LauncherQuery("crêpes")));
        Assert.False(off.ClaimsQuery(new LauncherQuery("conv crêpes")));

        var (provider, _, resumed) = Launcher(on: true);
        var row = Assert.Single(provider.Search(new LauncherQuery("crepes")));
        Assert.Equal("conversations:c1", row.Id);
        Assert.Equal(ConversationsLauncherProvider.Category, row.Category);
        Assert.True(row.IsPrivate);
        row.Primary.Run(new LauncherInvocation(0, new LauncherQuery("crepes")));
        Assert.Equal(["c1"], resumed);
        Assert.True(provider.ClaimsQuery(new LauncherQuery("conv crêpes")));
        Assert.Single(provider.Search(new LauncherQuery("conv")));
        Assert.Empty(provider.Search(new LauncherQuery("cr")));
        Assert.NotNull(provider.Find("conversations:c1"));
        Assert.Null(provider.Find("notes:c1"));
        Assert.Contains(row.Actions, action => action.IsDestructive && action.Confirm is not null);
    }
}
