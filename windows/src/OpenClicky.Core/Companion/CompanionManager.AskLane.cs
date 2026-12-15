//
//  CompanionManager.AskLane.cs
//  OpenClicky (Windows port of CompanionManager.swift: the AI response pipeline)
//
//  Captures the screens, sends them with the question to Claude (or the answer source the router
//  picks), speaks the answer while it is still being written, moves the pointer when the voice
//  starts, runs the quick actions and write_in_place, and waits for a guided step to be done.
//

using OpenClicky.Core.Actions;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Plugins.DrawStage;
using OpenClicky.Core.Plugins.Teacher;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Companion;

public sealed partial class CompanionManager
{
    /// <summary>Conversation history so Claude remembers prior exchanges within a session.</summary>
    private readonly List<(string UserTranscript, string AssistantResponse)> conversationHistory = [];
    /// <summary>Account notices already spoken this session: each is said once, then the lane falls back silently.</summary>
    private readonly HashSet<string> spokenAccountNotices = new(StringComparer.Ordinal);
    /// <summary>The last question sent down the ask lane and when: the same one again soon after means the
    /// answer missed what they meant (RepeatedQuestion).</summary>
    private (string Transcript, DateTimeOffset AskedAt)? lastAskQuestion;
    /// <summary>The part of the screen marked before the question being answered (ScreenMarker); it goes once answered.</summary>
    private MarkedArea? markInQuestion;

    /// <summary>The running response, cancelled when the person speaks again.</summary>
    private CancellationTokenSource? currentResponseCancellation;

    /// <summary>The answer being spoken, kept so a new question stops it outright.</summary>
    private StreamingAnswerSpeaker? activeAnswerSpeaker;
    private CancellationTokenSource? activeAnswerPlayback;

    public IReadOnlyList<(string UserTranscript, string AssistantResponse)> ConversationHistory => conversationHistory;

    /// <summary>The island's stop button: silence whatever Clicky is saying. Agent work keeps going.</summary>
    public void StopSpeaking()
    {
        if (VoiceState != CompanionVoiceState.Responding) return;
        AppLog.Write("ask: stopped speaking from the island");
        InterruptCurrentAnswer(includingAgentWork: false);
        RealtimeVoiceClient.StopSpeaking();
        // A cancelled answer skips its own reset to idle.
        VoiceState = CompanionVoiceState.Idle;
        Overlay.ScheduleTransientHideIfNeeded();
    }

    /// <summary>
    /// Silences everything this manager is saying and abandons the answer in progress.
    /// `includingAgentWork` also ends a running agent turn (a new question replaces it; the stop
    /// button only silences the voice). The Realtime session is left alone.
    /// </summary>
    public void InterruptCurrentAnswer(bool includingAgentWork)
    {
        // A press or a typed request stops a waiting step before its words arrive: « c’est fait » still finds it.
        if (guidedStepWatcher is not null) guidedStepWaitInterruptedAt = DateTimeOffset.Now;
        StopWatchingForGuidedStep();
        host.StopSettingsTour();
        StopActiveAnswer();
        currentResponseCancellation?.Cancel();
        IsAskInFlight = false;
        SetAskIslandStatus(null);
        guidedStepIslandStatus = null;
        if (includingAgentWork) openClickyAgentClient.Cancel();
        answerVoicePlayer.StopPlayback();
        StopSystemVoice();
    }

    /// <summary>Stops the spoken answer, its remaining fetches and its pointer, before the player is stopped.</summary>
    private void StopActiveAnswer()
    {
        activeAnswerSpeaker?.Cancel();
        activeAnswerPlayback?.Cancel();
        activeAnswerSpeaker = null;
        activeAnswerPlayback = null;
    }

    // MARK: - The pipeline

    /// <summary>
    /// Captures the screens, sends them with the transcript to Claude and speaks the answer. The
    /// spinner stays up until the voice begins; a [POINT:x,y:label] tag flies the buddy there.
    /// </summary>
    private void SendTranscriptToClaudeWithScreenshot(string transcript, bool isGuidedStepContinuation = false)
    {
        StopSavingTheDrawing();
        // « C’est fait », « répète », « arrête le guide » while a step waits: handled on this PC, nothing is sent.
        if (!isGuidedStepContinuation && TryGuidedStepCommand(transcript)) return;
        // "Save it" with a drawing up saves the drawing; nothing is asked.
        if (!isGuidedStepContinuation && TrySaveDrawing(transcript))
        {
            IsAskInFlight = false;
            VoiceState = CompanionVoiceState.Idle;
            return;
        }
        // « Nouvelle conversation », « réponds par écrit »…: done on this PC, nothing is sent (CompanionManager.Conversation).
        if (!isGuidedStepContinuation && TryConversationCommand(transcript))
        {
            IsAskInFlight = false;
            VoiceState = CompanionVoiceState.Idle;
            return;
        }
        // « Retiens que… », « oublie que… »: done on this PC, nothing is sent (CompanionManager.Memory, Pley Memory).
        if (!isGuidedStepContinuation && TryMemoryCommand(transcript))
        {
            // The voice state is TryMemoryCommand's: responding while it says the result, idle otherwise.
            IsAskInFlight = false;
            return;
        }
        // « Ajoute une tâche… », « qu’ai-je à faire ? », « termine cette tâche »: done on this PC, nothing is sent (CompanionManager.Tasks, Pley Tasks).
        if (!isGuidedStepContinuation && TryTaskCommand(transcript))
        {
            // The voice state is TryTaskCommand's: processing, then responding while it says the result, idle otherwise.
            IsAskInFlight = false;
            return;
        }
        // « Crée une note… », « ajoute à la note… »: done on this PC, nothing is sent (CompanionManager.Notes).
        if (!isGuidedStepContinuation && TryNoteCommand(transcript))
        {
            IsAskInFlight = false;
            VoiceState = CompanionVoiceState.Idle;
            return;
        }
        // Asked while a guide waited for a step or fetched one: the click tool needs their explicit go-ahead (GuidedStepClickPolicy).
        var askedDuringAGuide = isGuidedStepContinuation || guidedStepWatcher is not null || guidedStepsGivenSoFar > 0;
        InterruptCurrentAnswer(includingAgentWork: false);
        guidedStepWaitInterruptedAt = null;
        // Anything the person asks starts afresh; only OpenClicky's own "what's next?" continues a guide.
        if (!isGuidedStepContinuation)
        {
            guidedStepsGivenSoFar = 0;
            guidedStepGoal = transcript;
            TeacherPlugin.ClearBoardForNewQuestion();
        }
        guidedStepPointedLocation = null;
        var cancellation = new CancellationTokenSource();
        currentResponseCancellation = cancellation;
        IsAskInFlight = true;
        // A guide's own "what's next?" never pauses: the person already let the task go ahead, and
        // a pause after every click would only slow the steps down.
        var pauseSeconds = AskSendPause.Seconds(DictationSettings.PauseBeforeSendingScreen, isGuidedStepContinuation);
        _ = RunAskLaneAsync(transcript, pauseSeconds, isGuidedStepContinuation, askedDuringAGuide, cancellation);
    }

    private async Task RunAskLaneAsync(string transcript, double? pauseSeconds, bool isGuidedStepContinuation, bool askedDuringAGuide,
                                       CancellationTokenSource cancellation)
    {
        var cancellationToken = cancellation.Token;
        VoiceState = CompanionVoiceState.Processing;
        var failed = false;
        try
        {
            await AnswerAsync(transcript, pauseSeconds, isGuidedStepContinuation, askedDuringAGuide, cancellationToken);
            // The marked part has had its answer: the mark goes (one asked about again is marked again).
            ScreenMarker.Shared.ClearIfCurrent(markInQuestion);
        }
        catch (Exception error) when (AskLaneFailures.IsCancellation(error) || cancellationToken.IsCancellationRequested)
        {
            // The person spoke again: the response was interrupted.
            TurnLatency.Cancel();
        }
        catch (Exception error)
        {
            failed = true;
            TurnLatency.Cancel();
            await SayWhyTheQuestionFailedAsync(error);
        }
        // A guide's "what's next?" that left no step waiting: the guide is over.
        if (isGuidedStepContinuation && !cancellationToken.IsCancellationRequested && guidedStepWatcher is null)
        {
            EndGuidedStepStatus(failed ? GuidedStepEndReason.Stopped : GuidedStepEndReason.Finished);
            guidedStepsGivenSoFar = 0;
        }

        // A notice in the system voice is still being said: the turn is over when it ends.
        await WaitForSystemVoiceNoticeToEndAsync();
        if (!cancellationToken.IsCancellationRequested)
        {
            IsAskInFlight = false;
            VoiceState = CompanionVoiceState.Idle;
            Overlay.ScheduleTransientHideIfNeeded();
        }
        if (currentResponseCancellation == cancellation) currentResponseCancellation = null;
    }

    private async Task AnswerAsync(string transcript, double? pauseSeconds, bool isGuidedStepContinuation, bool askedDuringAGuide,
                                   CancellationToken cancellationToken)
    {
        // Mission G : rien ne peut répondre, rien n’est capturé ; la légende dit quoi configurer.
        if (Setup.CapabilityRequirements.AskBlockedSentence(ProviderRouter.Current(ProviderCapability.Claude), OpenClickyConfiguration.HostedAccountsEnabled) is { } blocked)
            throw new ProviderRouteUnavailableException(ProviderCapability.Claude, blocked);
        // Where the mouse was when they let go: what "this" points at.
        var mouseLocationAtRelease = services.Screens.CursorPosition();
        if (pauseSeconds is { } seconds)
        {
            // A moment to call it off before anything leaves the PC. Esc or a click on the island
            // cancels this question, and nothing is captured or sent.
            AppLog.Write($"ask: pausing {seconds} s before sending the screen");
            SetAskIslandStatus(AskSendPause.Caption);
            Overlay.ShowLiveCaption(AskSendPause.Caption);
            if (!await AskSendPause.WaitOutAsync(seconds, cancellationToken)) return;
            SetAskIslandStatus(null);
            ShowAskCaption($"« {transcript} » · je réfléchis…", 30);
        }
        // Nothing can answer yet (no key, no plan, no account): start the free guest the welcome
        // tour would have made, so the question is answered instead of refused. Before the capture,
        // which sends fewer screens on an account.
        await OpenClickyAuthSession.Shared.StartGuestIfNothingCanAnswerAsync();
        cancellationToken.ThrowIfCancellationRequested();

        // Captured after the pause, so what is sent is what is on screen now.
        // Every screen (an account sends at most two), told apart from a backend failure.
        IReadOnlyList<CompanionScreenCapture> allScreenCaptures;
        // Screen privacy (0.13.2): paused, or an excluded app or a private window in front, and nothing is captured.
        ScreenUnderstanding.ScreenWithheldReason? screenWithheld;
        try
        {
            (allScreenCaptures, screenWithheld) = await CaptureScreensPrivatelyAsync("ask", cursorScreenOnly: false, cancellationToken);
        }
        catch (Exception error) when (!AskLaneFailures.IsCancellation(error))
        {
            throw new AskScreenCaptureException(error);
        }
        if (allScreenCaptures.Count == 0 && screenWithheld is null) throw new AskScreenCaptureException(new InvalidOperationException("no screen was captured"));
        var screenCaptures = ScreensForAsk(allScreenCaptures, AccountCapabilities.Current());
        cancellationToken.ThrowIfCancellationRequested();
        // The screen understanding reads the screens (OCR, UI Automation) while Claude writes (0.13.2).
        BeginAskScreenReading(screenCaptures, transcript);
        // A part of the screen marked before asking: a close-up of it rides along and the question says where it is.
        markInQuestion = ScreenMarker.Shared.ForQuestion(DateTimeOffset.Now);
        (byte[] Data, string Label)? markCloseUp = null;
        string? markedAreaLine = null;
        CompanionScreenCapture? markedCapture = null;
        if (markInQuestion?.In(screenCaptures) is { } marked)
        {
            markedCapture = marked.Capture;
            markedAreaLine = MarkedArea.PromptLine(marked.Area, marked.Capture.Label);
            var closeUpArea = MarkedArea.CloseUpRect(marked.Area, marked.Capture.ScreenshotWidthInPixels, marked.Capture.ScreenshotHeightInPixels);
            if (services.ScreenCapture.CropJpeg(marked.Capture.ImageData, closeUpArea) is { } closeUp) markCloseUp = (closeUp, MarkedArea.CloseUpLabel);
            AppLog.Write($"ask: the question is about a marked area ({marked.Area.Width}×{marked.Area.Height} px)");
        }

        // Two-tier routing: the gate decides whether this is a quick question (the ask lane below) or
        // real work (the agent lane). The agent lane needs the openclicky tool; without it the quick
        // actions are offered to whoever answers instead.
        var agentLaneRuns = IsAgentModeEnabled && OpenClickyConfiguration.IsConfigured
            && AccountCapabilities.Current().UsesAgent && openClickyAgentClient.IsToolInstalled;
        if (agentLaneRuns)
        {
            AgentActivityText = "Je réfléchis…";
            DrawStageController.Shared.ClearIfShowing("a question for the agent");
            var lane = await openClickyAgentClient.ClassifyLaneAsync(transcript, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            AppLog.Write($"agent: gate says {lane}");
            if (lane == "agent")
            {
                await RunOpenClickyAgentLaneAsync(transcript, screenCaptures, cancellationToken);
                return;
            }
            AgentActivityText = null;
        }

        // A teaching question's lesson starts now, while the answer is still being asked for.
        var cursorCapture = CursorCapture(screenCaptures);
        // A question a picture answers is answered by drawing on the screen while speaking (CompanionManager.DrawStage).
        // Drawn on the screen with the mark, so the drawing can point at it.
        // Revue Codex: a drawn answer is always spoken, so « réponds par écrit » keeps the written lane below.
        if (!isGuidedStepContinuation && screenWithheld is null
            && Conversations.AnswerModeChoice.Speaks(Conversations.AnswerModeChoice.Current())
            && await TryDrawingAnswerAsync(transcript, markedCapture ?? cursorCapture, conversationHistory.ToList(), cancellationToken,
                markCloseUp, markedAreaLine))
        {
            return;
        }
        // The Teacher's own board only teaches while the drawing stage is off (the stage took this question if it wanted it).
        if (!isGuidedStepContinuation && !DrawingStageIsOn && screenWithheld is null) TeacherPlugin.StartLesson(transcript, cursorCapture);
        var labeledImages = screenCaptures.Select(ImageLabeledWithItsPixelSize).ToList();
        // The pointer's place in its screenshot goes into the question, and a close-up of what is
        // around it rides along, so "what is this?" is about the thing pointed at and not the
        // window with focus.
        var pointer = PointerInCapture.Locate(mouseLocationAtRelease, screenCaptures);
        if (markCloseUp is { } markedCloseUp) labeledImages.Add(markedCloseUp);
        else if (pointer is not null && screenCaptures.FirstOrDefault(capture => capture.Label == pointer.ScreenLabel) is { } pointedCapture
            && PointerCloseUp.CropRect(pointer, pointedCapture.ScreenshotWidthInPixels, pointedCapture.ScreenshotHeightInPixels) is { } closeUpArea
            && services.ScreenCapture.CropJpeg(pointedCapture.ImageData, closeUpArea) is { } closeUp)
        {
            labeledImages.Add((closeUp, PointerCloseUp.Label()));
        }
        // A guide's own "what's next?" is the same words every step: it is never a question asked
        // again, and is not remembered as one (the Mac compared those too).
        var isRepeatedQuestion = false;
        if (!isGuidedStepContinuation)
        {
            var secondsSinceLastQuestion = lastAskQuestion is { } last ? (DateTimeOffset.Now - last.AskedAt).TotalSeconds : double.PositiveInfinity;
            isRepeatedQuestion = RepeatedQuestion.IsRepeat(transcript, lastAskQuestion?.Transcript, secondsSinceLastQuestion);
            lastAskQuestion = (transcript, DateTimeOffset.Now);
        }
        if (isRepeatedQuestion) AppLog.Write("ask: the same question again; answering about what is under the pointer");
        // The text a "rephrase this" would replace: the highlight, or the box the cursor is in.
        // Screen privacy (0.13.2): nothing of the app in front is read when the screen is withheld.
        var (writingTarget, selectedText) = await ReadFrontAppTextAsync(screenWithheld,
            () => WritingTarget.CaptureFromFrontAppAsync(services.WriteInPlace, AppLog.Write), ReadSelectedTextAsync, AppLog.Write);
        cancellationToken.ThrowIfCancellationRequested();

        var historyForApi = conversationHistory.Select(entry => (entry.UserTranscript, entry.AssistantResponse)).ToList();
        var claudeRoute = ProviderRouter.Route(ProviderCapability.Claude, ProviderRouter.CurrentCredentials());
        // Offered wherever the agent lane doesn't run, and to a plan through PlanToolProtocol's [ACTION: …] lines.
        var offersQuickActions = AskLanePrompts.OffersQuickActionsToAskLane(agentLaneRuns, claudeRoute.AnsweringSource);
        // The Teacher's board tools only while the drawing stage is off: with it on, drawings are the stage's.
        var teacherIsOn = TeacherPlugin.IsEnabled && !DrawingStageIsOn;
        // During a guide Clicky shows and waits: it clicks only when the person's own words ask it to.
        var offersClick = offersQuickActions && GuidedStepClickPolicy.OffersClickTool(isGuidedStepContinuation, askedDuringAGuide,
            GuidedStepClickPolicy.AsksToActForThem(transcript));
        // With the stage on, a question the word lists missed can still be drawn: the model hands it to the stage
        // (draw_on_screen) instead of writing a web page in a written answer (correctif P1 de la bêta 7).
        var drawingCapture = markedCapture ?? cursorCapture;
        var stageCanDraw = !isGuidedStepContinuation && screenWithheld is null && drawingCapture is not null && DrawingStageIsOn;
        IReadOnlyList<System.Text.Json.Nodes.JsonObject> askTools =
        [
            .. AskLanePrompts.AskTools(offersQuickActions, writingTarget is not null, DesktopAction.AnthropicToolDefinitions()),
            // Windows only: with no fast voice (a free account), "click the first link" is answered here.
            .. offersClick ? [AskLaneClick.AnthropicToolDefinition()] : Array.Empty<System.Text.Json.Nodes.JsonObject>(),
            .. teacherIsOn ? TeacherPlugin.AnthropicToolDefinitions() : [],
            .. stageCanDraw ? [DrawingRequestGuard.AnthropicToolDefinition()] : Array.Empty<System.Text.Json.Nodes.JsonObject>(),
            .. WrittenAnswerToolDefinitions(),
            .. TaskAnthropicToolDefinitions(),
        ];
        var systemPrompt = AskLanePrompts.AskSystemPrompt(offersQuickActions, writingTarget is not null, TalkSkillsBlock(),
            pluginPromptLines: TeacherPlugin.PromptLines(teacherIsOn) + WrittenAnswerPromptLines()
                + (stageCanDraw ? "\n\n" + DrawingRequestGuard.PromptInstruction : ""));
        if (screenWithheld is { } withheldReason) systemPrompt += NoScreenPromptLines(withheldReason);
        // Pley Memory (off by default): the memories that matter and matching Obsidian excerpts, as data (CompanionManager.Memory).
        var memoryPromptLines = MemoryPromptLines(transcript)
            // Pley Tasks (off by default): the tasks due soon, as data, for a question about tasks or the day (CompanionManager.Tasks).
            + TaskPromptLines(transcript);
        systemPrompt += memoryPromptLines;
        var askUserPrompt = AskLanePrompts.AskUserPrompt(transcript, writingTarget, selectedText, pointer, isRepeatedQuestion, markedAreaLine);
        // Pley Local: the compact prompt, one screenshot and its element list (CompanionManager.PleyLocal).
        var localRequest = LocalLlm.LocalAskTurn.AnswersLocally(claudeRoute.AnsweringSource)
            ? await LocalAskRequestAsync(askUserPrompt, memoryPromptLines, writingTarget is not null, screenWithheld, markedCapture ?? cursorCapture,
                Conversations.AnswerModeChoice.Speaks(Conversations.AnswerModeChoice.Current()), cancellationToken)
            : null;
        cancellationToken.ThrowIfCancellationRequested();
        // Pley Local points in the one screenshot it saw, whatever screen the pointer is on now.
        var answerCaptures = localRequest is null ? screenCaptures
            : LocalLlm.LocalAskTurn.AnswerCaptures(screenCaptures, markedCapture ?? cursorCapture, localRequest.Images.Count > 0);

        // Spoken while it is still being written: each finished sentence goes to the voice, and the
        // pointer moves when the voice starts (the prompt puts the tag first).
        // Mission 2: in written mode nothing is said, the answer window shows it (AnswerModeChoice).
        var answerMode = Conversations.AnswerModeChoice.Current();
        var speaksAnswer = Conversations.AnswerModeChoice.Speaks(answerMode);
        var answerSpeaker = MakeAnswerSpeaker(
            onVoiceStarts: () =>
            {
                TurnLatency.Mark(Conversations.VoiceTurnMark.FirstSound);
                VoiceState = CompanionVoiceState.Responding;
                Overlay.DismissCursorCaption();
                AppLog.Write("ask: voice started");
            },
            onPointTag: pointTag => PointAtAnswerTag(pointTag, answerCaptures));
        var playbackCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var answerPlayback = answerSpeaker.PlayAsync(playbackCancellation.Token);
        activeAnswerSpeaker = answerSpeaker;
        activeAnswerPlayback = playbackCancellation;
        var askStartedAt = DateTimeOffset.UtcNow;
        AnsweringSourceName = claudeRoute.AnsweringSource?.ShortName();
        AppLog.Write($"ask: sending to claude ({screenCaptures.Count} screen(s))");
        TurnLatency.SetRoute($"{AnsweringSourceName ?? "?"}, {(speaksAnswer ? "voix" : "écrit")}");
        TurnLatency.Mark(Conversations.VoiceTurnMark.RequestSent);

        string fullResponseText;
        IReadOnlyList<Answers.ClaudeToolCall> toolCalls;
        try
        {
            (fullResponseText, toolCalls, _) = await claudeAPI.AnalyzeImageStreamingAsync(
                localRequest?.Images ?? labeledImages,
                localRequest?.SystemPrompt ?? systemPrompt,
                historyForApi,
                localRequest?.UserPrompt ?? askUserPrompt,
                askTools,
                accumulatedAnswer =>
                {
                    TurnLatency.Mark(Conversations.VoiceTurnMark.FirstToken);
                    if (speaksAnswer) services.MainThread.Post(() => answerSpeaker.Receive(accumulatedAnswer));
                },
                cancellationToken,
                maxTokens: Answers.WrittenAnswer.MaximumOutputTokens);
        }
        catch
        {
            answerSpeaker.Cancel();
            playbackCancellation.Cancel();
            throw;
        }
        AppLog.Write($"ask: answer {fullResponseText.Length} chars in {(DateTimeOffset.UtcNow - askStartedAt).TotalSeconds:0.0} s");
        TurnLatency.Mark(Conversations.VoiceTurnMark.AnswerComplete);
        // Stopped (esc, the island, a new question) while the answer was coming in: nothing it asked
        // for may run. Each call is checked too, since a rewrite or an action awaits.
        if (cancellationToken.IsCancellationRequested)
        {
            answerSpeaker.Cancel();
            playbackCancellation.Cancel();
            return;
        }

        // A drawing, an animation or a 3D model is drawn on the screen by the stage, never shown as a web page's code in a
        // written answer: the model asked for the stage (draw_on_screen), or wrote a web page the person did not ask for.
        var calledDrawTool = toolCalls.Any(call => call.Name == DrawingRequestGuard.DrawToolName);
        var writtenMarkdown = toolCalls.Where(call => call.Name == WrittenAnswer.ToolName)
            .Select(call => WrittenAnswer.FromArguments(call.Arguments)?.Markdown).FirstOrDefault(markdown => markdown is not null);
        if (DrawingRequestGuard.ShouldDrawInstead(stageCanDraw, calledDrawTool, transcript, writtenMarkdown, fullResponseText))
        {
            AppLog.Write($"ask: {(calledDrawTool ? "the model asked for the drawing stage" : "the answer was a web page")}; the stage draws it instead");
            answerSpeaker.Cancel();
            playbackCancellation.Cancel();
            if (await TryDrawingAnswerAsync(transcript, drawingCapture, conversationHistory.ToList(), cancellationToken, markCloseUp, markedAreaLine, asked: true))
                return;
            cancellationToken.ThrowIfCancellationRequested();
            // What was said before the hand-off, without a web page's code; otherwise a short sentence.
            var said = PointTagParser.ParsePointingCoordinates(UnsureMarker.RemovingMarkers(GuidedStepMarker.RemovingMarkers(fullResponseText))).SpokenText.Trim();
            AppLog.Write("ask: the stage could not draw it; answering in words");
            Overlay.DismissCursorCaption();
            LastQuestionFailed = said.Length == 0 || DrawingRequestGuard.LooksLikeWebPage(said);
            SpeakWithSystemVoice(LastQuestionFailed ? DrawingRequestGuard.StageFailedSentence(ReplyLanguage.CurrentCode) : said);
            if (!LastQuestionFailed) RememberExchange(transcript, said);
            return;
        }

        var toolOutcomes = new List<string>();
        WrittenAnswer? writtenAnswer = null;
        foreach (var call in toolCalls.Take(2))
        {
            if (cancellationToken.IsCancellationRequested) break;
            if (call.Name == DrawingRequestGuard.DrawToolName) continue;
            // The answer to read: shown once the reply is complete, beside the short spoken summary.
            if (call.Name == WrittenAnswer.ToolName)
            {
                var written = WrittenAnswer.FromArguments(call.Arguments);
                // A web page of a drawing nobody asked to see as code is never shown as raw HTML.
                if (written is not null && !DrawingRequestGuard.MayShowWritten(transcript, written.Markdown))
                {
                    AppLog.Write("ask: a written answer that was a web page was not shown");
                    continue;
                }
                writtenAnswer ??= written;
                continue;
            }
            // The drawing is the answer's picture, not something to say: nothing is added to the spoken reply.
            if (TeacherPlugin.ToolNames.Contains(call.Name))
            {
                TeacherPlugin.Perform(call.Name, call.Arguments, cursorCapture);
                continue;
            }
            // pley_tasks: one change at once, several proposed for the person's « oui » (CompanionManager.Tasks).
            if (call.Name == TaskAssistant.TaskAssistantTool.Name)
            {
                if (await RunTaskToolForAskLaneAsync(call.Arguments) is { Length: > 0 } taskSentence) toolOutcomes.Add(taskSentence);
                continue;
            }
            if (call.Name == WriteInPlace.ToolName)
            {
                if (writingTarget is null) continue;
                var rewrite = await WriteInPlace.ReplaceAsync(writingTarget, call.Arguments.GetValueOrDefault("text") ?? "", services.WriteInPlace, AppLog.Write);
                if (rewrite.DidReplace()) LastSuccessfulQuickActionAt = DateTimeOffset.Now;
                toolOutcomes.Add(rewrite.SpokenSentence());
                continue;
            }
            if (call.Name == AskLaneClick.ToolName)
            {
                // Not offered (a guide under way): a click asked for anyway never runs.
                if (!offersClick)
                {
                    AppLog.Write("ask: click not offered during a guide, ignored");
                    continue;
                }
                toolOutcomes.Add(await ClickForAskLaneAsync(call.Arguments, answerCaptures, cancellationToken));
                continue;
            }
            switch (DesktopAction.Parse(call.Name, call.Arguments))
            {
                case DesktopActionParseResult.Action action:
                    var outcome = await desktopActionRunner.PerformAsync(action.Value);
                    if (outcome.DidSomething) LastSuccessfulQuickActionAt = DateTimeOffset.Now;
                    toolOutcomes.Add(outcome.SpokenSentence);
                    break;
                case DesktopActionParseResult.BadArguments badArguments:
                    toolOutcomes.Add(badArguments.Outcome.SpokenSentence);
                    break;
                default:
                    toolOutcomes.Add(AccountLimitError.NotOnPlan.Message());
                    break;
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            answerSpeaker.Cancel();
            playbackCancellation.Cancel();
            return;
        }
        if (speaksAnswer)
        {
            answerSpeaker.Finish(toolOutcomes);
        }
        else
        {
            // Written mode: nothing is said; the answer window shows it below.
            answerSpeaker.Cancel();
            playbackCancellation.Cancel();
        }

        // The tag and the markers are stripped so they don't confuse future context. A reply that is
        // not sure what to point at never points, and is never a guide's step: the guide ends there
        // and the person asks again with what they see. Keeping the guide waiting for a click would
        // only guess at what the next click means.
        var replyIsUnsure = UnsureMarker.ContainsMarker(fullResponseText);
        var replyIsAGuidedStep = !replyIsUnsure && GuidedStepMarker.ContainsMarker(fullResponseText);
        var parseResult = PointTagParser.ParsePointingCoordinates(UnsureMarker.RemovingMarkers(GuidedStepMarker.RemovingMarkers(fullResponseText)));
        var pointedCoordinate = replyIsUnsure ? null : parseResult.Coordinate;
        var spokenText = AskLaneFailures.SpokenReply(parseResult.SpokenText, toolOutcomes);
        if (replyIsUnsure)
        {
            AppLog.Write($"ask: not sure what to point at{(parseResult.Coordinate is null ? "" : " (its point tag ignored)")}");
            // The marker came after a tag the pointer already flew to: bring it back.
            Overlay.ClearDetectedElementLocation();
            ShowAskIslandStatus(UnsureMarker.IslandStatus, 10);
        }

        if (spokenText.Length == 0 && writtenAnswer is null)
        {
            // Nothing to say (an empty answer, or a bare tag): "thinking…" would stay up in silence.
            AppLog.Write($"ask: empty answer ({(pointedCoordinate is null ? "no point" : "point only")})");
            Overlay.DismissCursorCaption();
            if (pointedCoordinate is null)
            {
                LastQuestionFailed = true;
                SpeakWithSystemVoice(AskLaneFailures.EmptyAnswerSentence);
            }
        }
        else
        {
            if (spokenText.Length == 0 || !speaksAnswer) Overlay.DismissCursorCaption();
            // Written mode: the voice never started, so the pointer flies now.
            if (!speaksAnswer && pointedCoordinate is not null) PointAtAnswerTag(fullResponseText, answerCaptures);
            RememberExchange(transcript, Answers.WrittenAnswer.ForHistory(spokenText, writtenAnswer));
            ShowWrittenAnswer(transcript, spokenText, writtenAnswer, cursorCapture);
            if (replyIsAGuidedStep) WaitForTheGuidedStepToBeDone();
        }
        // A "what's next?" answered without a step: the guide is over (an unsure reply's own status stays).
        if (isGuidedStepContinuation && guidedStepWatcher is null) EndGuidedStepStatus(GuidedStepEndReason.Finished);

        // An answer spent some of the allowance: the profile store notices crossing 80%.
        if (AccountCapabilities.Current().Kind == AccountKind.Account) AccountProfileStore.Shared.Refresh();

        // Wait for the voice to finish; a question asked meanwhile cancels the playback too.
        try
        {
            await answerPlayback;
            if (speaksAnswer && !cancellationToken.IsCancellationRequested) NoteAnswerSpoken(spokenText);
        }
        catch (SpeechQueueFailure failure)
        {
            AppLog.Write($"ask: voice failed ({failure.UnderlyingError.GetType().Name}); using the system voice");
            if (!cancellationToken.IsCancellationRequested)
            {
                // The success path dismisses "thinking…" when the voice starts; the system voice starts here.
                Overlay.DismissCursorCaption();
                SpeakWithSystemVoice(string.Join(" ", failure.UnspokenText));
                answerSpeaker.VoiceFellBack();
            }
        }
        catch (OperationCanceledException)
        {
        }
        if (cancellationToken.IsCancellationRequested) TurnLatency.Cancel();
        else FinishTurnLatency();
    }

    /// <summary>The highlighted text in the app in front, as context for "this".</summary>
    private async Task<string?> ReadSelectedTextAsync()
    {
        try { return await services.FocusedElements.SelectedTextAsync(); }
        catch (Exception error)
        {
            AppLog.Write($"ask: couldn't read the selection ({error.GetType().Name})");
            return null;
        }
    }

    /// <summary>What the person hears or reads when a question fails.</summary>
    private async Task SayWhyTheQuestionFailedAsync(Exception error)
    {
        AppLog.Write($"ask: failed: {error.GetType().Name} {error.HResult}");
        LastQuestionFailed = true;
        Overlay.DismissCursorCaption();
        AgentActivityText = null;
        if (error is AnswerProviderException providerError)
        {
            // A key or plan the person set up refused: say which and why, in text.
            AppLog.Write($"ask: {providerError.AnswerSource.RawValue()} refused ({providerError.Status})");
            ShowAskCaption($"{providerError.AnswerSource.DisplayName()} n’a pas pu répondre : {providerError.VendorMessage}", 8);
        }
        else if (error is ProviderRouteUnavailableException unavailable)
        {
            // Not an outage: nothing is set up to answer yet. Said in text beside the pointer.
            ShowAskCaption(unavailable.Sentence, 8);
        }
        else if (error is BackendSignInException signInError)
        {
            SpeakWithSystemVoice(OpenClickyAuthSession.SpokenSentence(signInError.Error));
        }
        else if (AskLaneFailures.RefusedQuestion(error) is { Status: 401 } refusal)
        {
            SpeakWithSystemVoice(await OpenClickyAuthSession.Shared.SentenceAfterBackendRejectionAsync(refusal.Body));
        }
        else if (IsAccountNotice(error))
        {
            if (AccountNoticeToSpeak(error, spokenAccountNotices) is { } notice) SpeakWithSystemVoice(notice);
        }
        else
        {
            SpeakWithSystemVoice(ReplyLanguage.CurrentCode == "fr" ? AskLaneFailures.FrenchAskFailureSentence(error) : AskLaneFailures.AskFailureSentence(error));
        }
    }

    // MARK: - Speaking

    private StreamingAnswerSpeaker MakeAnswerSpeaker(Action onVoiceStarts, Action<string> onPointTag)
    {
        // One session per answer, so a late or failed free voice hands the rest of this answer to the local voice
        // and the next answer tries again (AccountVoiceGuard.cs).
        // Estelle plays each piece while it is still being generated (AnswerVoicePlayer.MakeSpeechQueue).
        return new(answerVoicePlayer.MakeSpeechQueue(),
            onVoiceStarts: () => services.MainThread.Post(onVoiceStarts),
            onPointTag: pointTag => services.MainThread.Post(() => onPointTag(pointTag)));
    }

    /// <summary>
    /// Speaks a reply that is already whole (the agent's result) in pieces through SpeechQueue,
    /// kept as the active answer so the stop button and a new question silence it.
    /// </summary>
    private async Task SpeakWholeReplyAsync(string replyText, CancellationToken cancellationToken)
    {
        var answerSpeaker = MakeAnswerSpeaker(
            onVoiceStarts: () =>
            {
                VoiceState = CompanionVoiceState.Responding;
                Overlay.DismissCursorCaption();
            },
            // The agent's reply carries no [POINT:…] tag; the chunker would only strip one.
            onPointTag: _ => { });
        var playbackCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var answerPlayback = answerSpeaker.PlayAsync(playbackCancellation.Token);
        activeAnswerSpeaker = answerSpeaker;
        activeAnswerPlayback = playbackCancellation;
        answerSpeaker.ReceiveWholeReply(replyText);
        try
        {
            await answerPlayback;
        }
        catch (SpeechQueueFailure failure)
        {
            if (cancellationToken.IsCancellationRequested) return;
            AppLog.Write($"agent: voice failed ({failure.UnderlyingError.GetType().Name}); using the system voice");
            SpeakWithSystemVoice(string.Join(" ", failure.UnspokenText));
            await WaitForSystemVoiceNoticeToEndAsync();
        }
        catch (OperationCanceledException)
        {
            // Interrupted by a new question or the stop button.
        }
    }

    // MARK: - Notices in this PC's voice

    /// <summary>Bumped for every notice and every interruption, so the end of an older notice never ends a newer turn.</summary>
    private int systemVoiceNoticeNumber;
    private bool isSystemVoiceNoticeSpeaking;
    private CancellationTokenSource? systemVoiceNoticeCancellation;
    private readonly List<TaskCompletionSource> systemVoiceNoticeEndWaiters = [];

    /// <summary>
    /// Says <paramref name="text"/> in this PC's voice, or plays its recording when it is one of the
    /// fixed notices. Responding while it talks, idle when it ends.
    /// </summary>
    private void SpeakWithSystemVoice(string text)
    {
        AnsweringSourceName = null;
        StopSystemVoice();
        var noticeNumber = systemVoiceNoticeNumber;
        isSystemVoiceNoticeSpeaking = true;
        void NoticeEnded() => services.MainThread.Post(() => SystemVoiceNoticeEnded(noticeNumber));
        VoiceState = CompanionVoiceState.Responding;
        AppLog.Write($"voice: notice ({text.Length} chars)");
        // A fixed notice that has a recording plays it, in the app's own voice.
        if (RecordedVoice.LineFor(text) is { } line && RecordedVoice.Play(line, NoticeEnded)) return;
        var cancellation = new CancellationTokenSource();
        systemVoiceNoticeCancellation = cancellation;
        _ = SpeakNoticeAsync(text, cancellation.Token, NoticeEnded);
    }

    private async Task SpeakNoticeAsync(string text, CancellationToken cancellationToken, Action noticeEnded)
    {
        try
        {
            var audio = await systemVoice.AudioAsync(text, cancellationToken: cancellationToken);
            await noticePlayer.PlayToCompletionAsync(audio, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // No voice installed, or no speakers: the notice ends at once (the caption still says what happened).
            AppLog.Write($"voice: this pc's voice failed ({error.GetType().Name})");
        }
        catch (OperationCanceledException)
        {
        }
        noticeEnded();
    }

    private void SystemVoiceNoticeEnded(int noticeNumber)
    {
        if (noticeNumber != systemVoiceNoticeNumber || !isSystemVoiceNoticeSpeaking) return;
        isSystemVoiceNoticeSpeaking = false;
        ResumeSystemVoiceNoticeEndWaiters();
        // A notice is the last thing a turn says: once it has been said, the turn is over.
        if (VoiceState != CompanionVoiceState.Responding) return;
        VoiceState = CompanionVoiceState.Idle;
        Overlay.ScheduleTransientHideIfNeeded();
    }

    /// <summary>Stops a notice being said or played from its recording.</summary>
    private void StopSystemVoice()
    {
        systemVoiceNoticeNumber++;
        isSystemVoiceNoticeSpeaking = false;
        systemVoiceNoticeCancellation?.Cancel();
        systemVoiceNoticeCancellation = null;
        noticePlayer.StopPlayback();
        RecordedVoice.Stop();
        ResumeSystemVoiceNoticeEndWaiters();
    }

    /// <summary>Returns once the notice being said has ended or was stopped; at once when none is.</summary>
    private Task WaitForSystemVoiceNoticeToEndAsync()
    {
        if (!isSystemVoiceNoticeSpeaking) return Task.CompletedTask;
        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        systemVoiceNoticeEndWaiters.Add(waiter);
        return waiter.Task;
    }

    private void ResumeSystemVoiceNoticeEndWaiters()
    {
        var waiters = systemVoiceNoticeEndWaiters.ToList();
        systemVoiceNoticeEndWaiters.Clear();
        foreach (var waiter in waiters) waiter.TrySetResult();
    }

    /// <summary>Spoken when the agent lane fails (the synthesizer every new question stops).</summary>
    private void SpeakCreditsErrorFallback() =>
        SpeakWithSystemVoice("Un problème est survenu avec l’agent. Vérifiez sa configuration dans les paramètres, puis réessayez.");

    // MARK: - Guided steps

    /// <summary>Steps given in the guide under way (0 when none is).</summary>
    private int guidedStepsGivenSoFar;
    private GuidedStepWatcher? guidedStepWatcher;
    /// <summary>What the person asked that started the guide, repeated in every "what's next?".</summary>
    private string guidedStepGoal = "";
    /// <summary>
    /// Where the pointer last pointed for the answer under way (global physical pixels), and the
    /// scale of that monitor, so the click that finishes a step can be checked against it. Cleared
    /// with each new request.
    /// </summary>
    private ScreenPoint? guidedStepPointedLocation;
    private double guidedStepPointedScale = 1;

    /// <summary>The reply was one step of a guide: once the person does it, ask for the next on a fresh screenshot.</summary>
    private void WaitForTheGuidedStepToBeDone()
    {
        guidedStepsGivenSoFar++;
        if (guidedStepsGivenSoFar >= GuidedStepRules.MaximumSteps)
        {
            AppLog.Write($"guide: stopped after {guidedStepsGivenSoFar} steps");
            EndGuidedStepStatus(GuidedStepEndReason.StepLimit);
            return;
        }
        StopWatchingForGuidedStep();
        AppLog.Write($"guide: step {guidedStepsGivenSoFar} given, waiting for a click or return");
        GuidedStepWatcher? watcher = null;
        watcher = new GuidedStepWatcher(
            services.GuidedStepInput,
            onStepDone: clickLocation => services.MainThread.Post(() =>
            {
                if (guidedStepWatcher != watcher) return;
                var clickCheck = GuidedStepClickCheck.Check(guidedStepPointedLocation, guidedStepPointedBounds, clickLocation, guidedStepPointedScale);
                AppLog.Write($"guide: step {guidedStepsGivenSoFar} done ({GuidedStepClickCheck.Describe(clickCheck)}), asking for the next");
                guidedStepWatcher = null;
                if (clickCheck is GuidedStepClickCheck.Verdict.OffTarget) ShowAskCaption(GuidedStepClickCheck.OffTargetCaption, 4);
                AskForTheNextGuidedStep(GuidedStepRules.NextStepRequest(guidedStepGoal, clickCheck), GuidedStepStatus.Looking(guidedStepsGivenSoFar));
            }),
            onEnded: reason => services.MainThread.Post(() =>
            {
                if (guidedStepWatcher != watcher) return;
                AppLog.Write($"guide: ended ({GuidedStepWatcher.Describe(reason)}) after {guidedStepsGivenSoFar} steps");
                // Esc means stop: the step still being said goes quiet too, as esc does anywhere else.
                // (The global esc usually gets there first; then this watcher was already stopped.)
                // Stopped while the watcher is still set, so the guide counts as something to stop.
                if (reason == GuidedStepWatcher.EndReason.Escape)
                {
                    StopAskLane("esc during a guide");
                    return;
                }
                EndGuidedStepStatus(GuidedStepEndReason.GaveUp);
                guidedStepWatcher = null;
                guidedStepsGivenSoFar = 0;
            }));
        guidedStepWatcher = watcher;
        watcher.Start();
        ShowGuidedStepStatus(GuidedStepStatus.Waiting(guidedStepsGivenSoFar), GuidedStepStatus.WaitingHoldSeconds);
    }

    /// <summary>When a press or a typed request stopped the step that was waiting; null otherwise.</summary>
    private DateTimeOffset? guidedStepWaitInterruptedAt;
    /// <summary>The step status the guide last put on the island, so only that one is replaced when the guide ends.</summary>
    private string? guidedStepIslandStatus;

    /// <summary>OpenClicky's own "what's next?" (or « répète »'s relance), with the step indicator while it looks.</summary>
    private void AskForTheNextGuidedStep(string request, string islandStatus)
    {
        SendTranscriptToClaudeWithScreenshot(request, isGuidedStepContinuation: true);
        ShowGuidedStepStatus(islandStatus, GuidedStepStatus.LookingHoldSeconds);
    }

    private void ShowGuidedStepStatus(string status, double holdSeconds)
    {
        ShowAskIslandStatus(status, holdSeconds);
        guidedStepIslandStatus = status;
    }

    /// <summary>The guide ended: its step status gives way to how it ended, unless something else took the island since.</summary>
    private void EndGuidedStepStatus(GuidedStepEndReason reason)
    {
        var shown = guidedStepIslandStatus;
        guidedStepIslandStatus = null;
        if (shown is null || Island.AskIslandStatus != shown) return;
        ShowAskIslandStatus(GuidedStepStatus.Ended(reason), GuidedStepStatus.EndedHoldSeconds);
    }

    /// <summary>
    /// « C’est fait », « répète », « arrête le guide »… said or typed while a step waits (GuidedStepVoiceCommand). Done
    /// counts the step as done, as a click would (no position, so the check is unknown); Repeat asks for the same step
    /// again; Stop ends the guide as Esc does. Returns false for anything else, which is a question as usual.
    /// </summary>
    private bool TryGuidedStepCommand(string transcript)
    {
        double? secondsSinceInterrupted = guidedStepWaitInterruptedAt is { } interruptedAt ? (DateTimeOffset.Now - interruptedAt).TotalSeconds : null;
        if (!GuidedStepVoiceCommand.GuideIsWaiting(guidedStepWatcher is not null, secondsSinceInterrupted)
            || GuidedStepVoiceCommand.Parse(transcript) is not { } command) return false;
        var step = Math.Max(guidedStepsGivenSoFar, 1);
        AppLog.Write($"guide: step {step}, command {command} (said or typed)");
        switch (command)
        {
            case GuidedStepCommand.Done:
                AskForTheNextGuidedStep(GuidedStepRules.NextStepRequest(guidedStepGoal), GuidedStepStatus.Looking(step));
                break;
            case GuidedStepCommand.Repeat:
                // The same step is given again, under the same number.
                guidedStepsGivenSoFar = Math.Max(guidedStepsGivenSoFar - 1, 0);
                AskForTheNextGuidedStep(GuidedStepRules.RepeatStepRequest(guidedStepGoal), GuidedStepStatus.LookingAgain(step));
                break;
            default:
                guidedStepsGivenSoFar = 0;
                InterruptCurrentAnswer(includingAgentWork: false);
                guidedStepWaitInterruptedAt = null;
                Overlay.ClearDetectedElementLocation();
                IsAskInFlight = false;
                VoiceState = CompanionVoiceState.Idle;
                var ended = GuidedStepStatus.Ended(GuidedStepEndReason.Stopped);
                ShowAskCaption(ended, 2);
                ShowAskIslandStatus(ended, GuidedStepStatus.EndedHoldSeconds);
                Overlay.ScheduleTransientHideIfNeeded();
                break;
        }
        return true;
    }

    // MARK: - Stopping the ask lane

    private bool isAskInFlight;
    /// <summary>
    /// From the moment the ask lane takes a question (the pause before sending included) until its
    /// answer has been said, failed, or was stopped. Esc and a click on the island stop it.
    /// </summary>
    public bool IsAskInFlight
    {
        get => isAskInFlight;
        private set
        {
            if (!SetProperty(ref isAskInFlight, value)) return;
            Island.IsAskInFlight = value;
        }
    }

    /// <summary>The expiry of a status shown for a while (<see cref="ShowAskIslandStatus"/>).</summary>
    private CancellationTokenSource? askIslandStatusExpiry;

    /// <summary>
    /// What the island's status says instead of the ask lane's state, while set: the pause before
    /// sending the screen, or a reply that was not sure what to point at. Null gives the status back
    /// to the state.
    /// </summary>
    private void SetAskIslandStatus(string? status)
    {
        askIslandStatusExpiry?.Cancel();
        askIslandStatusExpiry = null;
        Island.AskIslandStatus = status;
    }

    /// <summary>Puts <paramref name="status"/> on the island for a while (a new question or a stop takes it away sooner).</summary>
    private void ShowAskIslandStatus(string status, double holdSeconds)
    {
        SetAskIslandStatus(status);
        var expiry = new CancellationTokenSource();
        askIslandStatusExpiry = expiry;
        _ = ClearAskIslandStatusLaterAsync(status, holdSeconds, expiry.Token);
    }

    private async Task ClearAskIslandStatusLaterAsync(string status, double holdSeconds, CancellationToken cancellationToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(holdSeconds), cancellationToken); }
        catch (OperationCanceledException) { return; }
        services.MainThread.Post(() =>
        {
            if (cancellationToken.IsCancellationRequested || Island.AskIslandStatus != status) return;
            Island.AskIslandStatus = null;
        });
    }

    /// <summary>
    /// Whether esc has anything in the ask lane to stop: a press still listening or transcribing, a
    /// question on its way or being answered, or a guide waiting for its step to be done.
    /// </summary>
    public bool AskLaneCanBeStopped =>
        AskLaneEscape.CanStop(askOutcome == AskOutcome.Resolved, IsAskInFlight, guidedStepWatcher is null ? null : guidedStepsGivenSoFar);

    /// <summary>
    /// Esc, or a click on the island while a question is on its way: what a new question does,
    /// without the question. The request in flight is cancelled (so nothing it asked for runs), the
    /// voice and the pointer stop, a guide ends, and the island goes back to rest. Returns false when
    /// there was nothing to stop.
    /// </summary>
    public bool StopAskLane(string source)
    {
        if (!AskLaneCanBeStopped) return false;
        AppLog.Write($"ask: stopped ({source})");
        if (askOutcome != AskOutcome.Resolved)
        {
            askOutcome = AskOutcome.Resolved;
            askPressWasStopped = true;
            pendingKeyboardShortcutStart?.Cancel();
            pendingKeyboardShortcutStart = null;
            BuddyDictationManager.CancelCurrentDictation(preserveDraftText: false);
        }
        guidedStepsGivenSoFar = 0;
        InterruptCurrentAnswer(includingAgentWork: true);
        guidedStepWaitInterruptedAt = null;
        Overlay.ClearDetectedElementLocation();
        // A cancelled answer skips its own reset to idle.
        VoiceState = CompanionVoiceState.Idle;
        ShowAskCaption("Arrêté", 1.5);
        Overlay.ScheduleTransientHideIfNeeded();
        return true;
    }

    private void StopWatchingForGuidedStep()
    {
        guidedStepWatcher?.Stop();
        guidedStepWatcher = null;
    }

    // MARK: - History

    /// <summary>Remembers one exchange, keeping only the last 10.</summary>
    private void RememberExchange(string userTranscript, string assistantResponse)
    {
        conversationHistory.Add((userTranscript, assistantResponse));
        if (conversationHistory.Count > AskLanePrompts.MaximumRememberedExchanges)
        {
            conversationHistory.RemoveRange(0, conversationHistory.Count - AskLanePrompts.MaximumRememberedExchanges);
        }
        // Mission 2: also into the local history, when it is on.
        RecordConversationExchange(userTranscript, assistantResponse);
        // Mission E: the welcome tour's AI trial waits for a real answer.
        NoteAssistantAnswered(userTranscript, assistantResponse);
    }

    // MARK: - Pure rules (AskLaneFailureTests)

    /// <summary>A screenshot with its label and real pixel size, so Claude's coordinates are in the image it saw.</summary>
    public static (byte[] Data, string Label) ImageLabeledWithItsPixelSize(CompanionScreenCapture capture) =>
        (capture.ImageData, AskLanePrompts.ImageLabelWithItsPixelSize(capture.Label, capture.ScreenshotWidthInPixels, capture.ScreenshotHeightInPixels));

    /// <summary>The screens a question carries: the cursor's screen first, and for an account at most one other.</summary>
    public static IReadOnlyList<CompanionScreenCapture> ScreensForAsk(IReadOnlyList<CompanionScreenCapture> captures, AccountCapabilities capabilities)
    {
        var cursorFirst = captures.Where(capture => capture.IsCursorScreen).Concat(captures.Where(capture => !capture.IsCursorScreen)).ToList();
        return capabilities.MaxAskScreens is { } limit ? cursorFirst.Take(limit).ToList() : cursorFirst;
    }

    /// <summary>The plain sentence for an account limit, when the ask lane's Claude call answered 402.</summary>
    public static string? LimitSentence(Exception error)
    {
        if (AskLaneFailures.RefusedQuestion(error) is not { Status: 402 } refusal) return null;
        var message = AccountLimitErrors.From(402, refusal.Body)?.Message() ?? "";
        return message.Length == 0 ? AccountLimitError.PersonalLimit.Message() : message;
    }

    /// <summary>The account's answer to a failed ask: a 402 limit, or the free service's 503 trouble.</summary>
    public static bool IsAccountNotice(Exception error) =>
        AskLaneFailures.RefusedQuestion(error) is { } refusal && (refusal.Status == 402 || IsServiceTrouble(refusal));

    /// <summary>The sentence for an account notice the first time this session; null afterwards.</summary>
    public static string? AccountNoticeToSpeak(Exception error, ISet<string> alreadySpoken)
    {
        var sentence = AskLaneFailures.RefusedQuestion(error) is { } refusal && IsServiceTrouble(refusal)
            ? AccountLimitErrors.ServiceTroubleMessage
            : LimitSentence(error);
        if (sentence is null || !alreadySpoken.Add(sentence)) return null;
        return sentence;
    }

    private static bool IsServiceTrouble(BackendHttpException refusal) =>
        refusal.Status == 503 && AccountLimitErrors.IsServiceTrouble(refusal.Status, refusal.Body);
}
