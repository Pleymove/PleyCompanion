//
//  CompanionManager.DrawStage.cs
//  OpenClicky (Windows; no Swift twin yet)
//
//  Answering by drawing (Core/Plugins/DrawStage): a question a picture answers is sent to the
//  answer model, whichever source answers, with the drawing language as its system prompt, and
//  DrawingAnswer draws its program on the stage while the answer voice says its lines. A reply
//  with no program, or a stage that never started, hands the question back to the ask lane before
//  anything was said; a voice that fails partway hands the rest to the system voice.
//
//  A drawing that finished stays up (DrawStageController.Current). A question asked while it is up
//  may be a follow-up: the model reads the drawing's program and adds to it or draws it again, or
//  hands the question back. "Save it", or the page's Save button, saves it (IDrawingSaver).
//

using System.Collections.Concurrent;
using OpenClicky.Core.Annotations;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Plugins.DrawStage;
using OpenClicky.Core.Plugins.Teacher;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Companion;

public sealed partial class CompanionManager
{
    /// <summary>A part of the 3D drawing on the screen was clicked: "how does the hot end work?", about the question it answered.</summary>
    private void AskAboutFigurePart(string part)
    {
        var earlier = lastAskQuestion?.Transcript ?? LastTranscript;
        // Asked in the language of the drawing's question (the model answers in the language it is asked in).
        var inFrench = ReplyLanguage.CurrentCode == "fr" || (earlier is { Length: > 0 } && DrawStageFrench.LooksFrench(earlier));
        var question = (inFrench, earlier is { Length: > 0 }) switch
        {
            (true, true) => $"Comment fonctionne la partie « {part} » ? C’est une partie du dessin 3D que tu as fait pour « {earlier} ».",
            (true, false) => $"Comment fonctionne la partie « {part} » ?",
            (false, true) => $"How does the {part} work? It is a part of the 3D drawing you made for \"{earlier}\".",
            _ => $"How does the {part} work?",
        };
        AppLog.Write($"draw: a part of the figure was clicked; asking about it");
        SendTranscriptToClaudeWithScreenshot(question);
    }

    /// <summary>The fast-voice question being answered by drawing, while it is (null otherwise).</summary>
    private CancellationTokenSource? realtimeDrawing;

    /// <summary>Annotation contextuelle : retrouve sur le PC les éléments que Claude nomme. Par défaut la chaîne de la
    /// compréhension de l'écran (ScreenElements : fenêtres, UI Automation, OCR), sans appel à Claude.</summary>
    public IScreenElementFinder? AnnotationElementFinder { get; set; }

    /// <summary>Annotation contextuelle, lot A2 : lit la géométrie des éléments annotés (UI Automation, Win32) pour que les
    /// tracés les suivent. Null : les tracés restent où ils ont été dessinés.</summary>
    public IAnchorTracker? AnnotationTracker { get; set; }

    /// <summary>Le suivi des ancres de l'explication annotée affichée (une à la fois).</summary>
    private AnnotationTracking? annotationTracking;

    /// <summary>Les tracés suivent leurs éléments (préférence, activée par défaut).</summary>
    private bool AnnotationsFollow => AnnotationTracker is not null && preferences.GetBool(AnnotationIntent.FollowPreferenceKey, defaultValue: true);

    /// <summary>Le suivi pour une nouvelle explication annotée : il s'arrête quand elle quitte la scène, ou quand l'écran ne doit
    /// plus être regardé (« Ne pas regarder l'écran »).</summary>
    private AnnotationTracking? StartAnnotationTracking(CompanionScreenCapture capture)
    {
        if (!AnnotationsFollow || AnnotationTracker is not { } tracker) return null;
        var stage = DrawStageController.Shared;
        AnnotationTracking? tracking = null;
        tracking = new AnnotationTracking(capture, tracker,
            message => services.MainThread.Post(() => { if (ReferenceEquals(annotationTracking, tracking)) stage.Surface?.Post(message); }),
            AppLog.Write,
            () => ReferenceEquals(annotationTracking, tracking) && stage.IsShowing && (annotationUp is null || AnnotationOnStage is not null),
            // Les mêmes réglages que la capture : pause, applications exclues, navigation privée (ScreenPrivacyPolicy).
            () => OpenClicky.Core.ScreenUnderstanding.ScreenPrivacySettings.Load(preferences));
        return tracking;
    }

    /// <summary>L'explication annotée affichée sur la scène (sa question et ses phrases), tant qu'elle y est.</summary>
    private (DrawnAnswer Drawing, string Question, IReadOnlyList<string> Lines)? annotationUp;

    /// <summary>Les annotations à l'écran sont activées (préférence, activée par défaut) et la scène de dessin aussi.</summary>
    private bool AnnotationsAreOn => DrawingStageIsOn && preferences.GetBool(AnnotationIntent.PreferenceKey, defaultValue: true);

    /// <summary>L'explication annotée encore affichée, quand c'est bien elle qui est sur la scène.</summary>
    private (DrawnAnswer Drawing, string Question, IReadOnlyList<string> Lines)? AnnotationOnStage =>
        annotationUp is { } up && ReferenceEquals(DrawStageController.Shared.Current, up.Drawing) ? up : null;

    /// <summary>Le bouton « Notes » d'une explication annotée, ou « enregistre l'explication » : une note Pley Notes avec la
    /// question, les phrases dites et les éléments annotés.</summary>
    private void SaveAnnotationAsNote(IReadOnlyList<AnnotatedItem> items)
    {
        if (AnnotationOnStage is not { } up)
        {
            ShowAskCaption("Aucune explication annotée à enregistrer.", 4);
            return;
        }
        if (OpenClicky.Core.Notes.AnswerNotes.Current is not { } notes)
        {
            ShowAskCaption("Pley Notes n’est pas disponible.", 4);
            return;
        }
        notes.Keep(AnnotationNote.Title(up.Question), AnnotationNote.Text(up.Question, up.Lines, items, DateTimeOffset.Now));
        AppLog.Write($"annotation: saved in Pley Notes ({up.Lines.Count} lines, {items.Count} items)");
        ShowAskCaption("Explication enregistrée dans Pley Notes.", 3);
    }

    /// <summary>Until then the fast voice's own replies are cut (it was asked to save the drawing, which the app does).</summary>
    private DateTimeOffset fastVoiceQuietUntil;

    /// <summary>
    /// Fast voice (Realtime): a spoken question a picture answers is drawn on the stage and narrated by the answer voice,
    /// as on the ask lane, while the fast voice's own reply is cut so two voices never talk over each other. False when
    /// the question isn't one for a drawing; when the drawing can't be made, the fast voice answers it in words.
    /// </summary>
    private bool StartRealtimeDrawing(string transcript, CompanionScreenCapture? capture, bool asked = false)
    {
        // asked: the fast voice itself asked for a drawing (the Teacher's draw tool), whatever the question's words.
        if (asked ? capture is null || !DrawingStageIsOn : !IsForTheStage(transcript, capture))
        {
            // Hands-free moved on: a drawing still being narrated stops with its stage, and the fast voice answers this one
            // (its reply would otherwise be cut for the drawing's sake).
            StopRealtimeDrawing("a question that isn't about the drawing");
            DrawStageController.Shared.ClearIfShowing("a question that isn't about the drawing");
            return false;
        }
        StopRealtimeDrawing("a new question for the stage");
        var cancellation = new CancellationTokenSource();
        realtimeDrawing = cancellation;
        RealtimeVoiceClient.StopSpeaking();
        AppLog.Write("talk: answering by drawing; the fast voice steps aside");
        _ = RunRealtimeDrawingAsync(transcript, capture, cancellation, asked);
        return true;
    }

    /// <summary>The drawing's close button: the drawing goes, and so does what it was doing (its answer still being drawn
    /// and said, on the ask lane or the fast voice, and a save), as with esc.</summary>
    private void CloseDrawing()
    {
        AppLog.Write("draw: closed with its close button");
        StopSavingTheDrawing();
        StopRealtimeDrawing("the drawing was closed");
        var stage = DrawStageController.Shared;
        if (stage.IsShowing && stage.Current is null && AskLaneCanBeStopped) StopAskLane("the drawing was closed");
        TeacherPlugin.ClearBoard("its close button");
    }

    /// <summary>The fast voice called the Teacher's draw or picture tool while the drawing stage is on: the stage draws the
    /// question instead (its words weren't ones the stage knew), so the drawing can be moved, saved and closed like any
    /// other; null for a tool that isn't the Teacher's.</summary>
    private string? DrawOnTheStageInstead(string toolName, CompanionScreenCapture? capture)
    {
        if (!TeacherPlugin.ToolNames.Contains(toolName)) return null;
        const string LeaveItToTheDrawing = "the drawing is appearing on their screen and its own voice explains it; say nothing more";
        if (realtimeDrawing is not null) return LeaveItToTheDrawing;
        if (LastTranscript is not { Length: > 0 } question || !StartRealtimeDrawing(question, capture, asked: true)) return "explain it in words";
        AppLog.Write($"talk: the fast voice asked for {toolName}; the drawing stage draws it");
        return LeaveItToTheDrawing;
    }

    /// <summary>Stops the fast-voice question being answered by drawing, its narration with it.</summary>
    private void StopRealtimeDrawing(string reason)
    {
        if (realtimeDrawing is not { } drawing) return;
        realtimeDrawing = null;
        AppLog.Write($"talk: the drawing being narrated stops ({reason})");
        try { drawing.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private async Task RunRealtimeDrawingAsync(string transcript, CompanionScreenCapture capture, CancellationTokenSource cancellation, bool asked)
    {
        var drew = false;
        try
        {
            drew = await TryDrawingAnswerAsync(transcript, capture, conversationHistory.ToList(), cancellation.Token, asked: asked);
        }
        catch (Exception error) when (error is OperationCanceledException || cancellation.IsCancellationRequested)
        {
            drew = true;
        }
        catch (Exception error)
        {
            AppLog.Write($"talk: the drawing failed ({error.GetType().Name}); the fast voice answers instead");
        }
        finally
        {
            if (ReferenceEquals(realtimeDrawing, cancellation)) realtimeDrawing = null;
            cancellation.Dispose();
        }
        // Nothing was drawn or said: the fast voice answers the same question in words.
        if (!drew) await RealtimeVoiceClient.SendTextTurnAsync(transcript);
    }

    /// <summary>
    /// Answers <paramref name="transcript"/> by drawing on <paramref name="capture"/>'s screen while speaking. False when the
    /// question isn't one for a drawing or nothing could be drawn: the ask lane then answers it as usual. Cancellation (esc,
    /// a new question) is thrown as from the ask lane.
    /// </summary>
    private async Task<bool> TryDrawingAnswerAsync(string transcript, CompanionScreenCapture? capture,
        IReadOnlyList<(string UserTranscript, string AssistantResponse)> history, CancellationToken cancellationToken,
        (byte[] Data, string Label)? markCloseUp = null, string? markedAreaLine = null, bool asked = false)
    {
        var stage = DrawStageController.Shared;
        // asked: the fast voice asked for a drawing (its draw tool), so the question's words aren't checked again; they may be
        // in a language the word lists don't know, or written in another script ("बारिश कैसे बरसती है" for Urdu).
        if (capture is null || !(asked ? DrawingStageIsOn : IsForTheStage(transcript, capture)))
        {
            stage.ClearIfShowing("a question that isn't about the drawing");
            return false;
        }
        // Annotation contextuelle : une demande d'explication de ce qui est à l'écran est annotée sur les éléments réels.
        var annotating = !asked && AnnotationsAreOn && AnnotationIntent.AsksToExplainTheScreen(transcript, markCloseUp is not null);
        // The drawing still up, when the question is asked on its screen: the question may be about it (not an annotated
        // explanation, which a new one replaces).
        var drawingUp = annotating || AnnotationOnStage is not null ? null : DrawingUpOn(capture);
        if (drawingUp is null) stage.ClearIfShowing("a new answer on the stage");
        annotationUp = null;
        annotationTracking?.Dispose();
        annotationTracking = annotating ? StartAnnotationTracking(capture) : null;
        var tracking = annotationTracking;
        var wantsADrawing = asked || annotating || DrawStageLesson.WantsADrawing(transcript) || TeacherQuestion.IsTeachingQuestion(transcript);
        AppLog.Write($"draw: answering by {(annotating ? "annotating the screen" : "drawing")} ({capture.ScreenshotWidthInPixels}×{capture.ScreenshotHeightInPixels} canvas"
            + (drawingUp is null ? ")" : $", a follow-up to the drawing up ({drawingUp.Lines.Count} lines))"));
        // One lesson per question: the Teacher's own board stays away from this one.
        TeacherBoard.Shared.QuestionHasLesson = true;

        var voiceSession = answerVoicePlayer.MakeAnswerSession();
        // Each line's audio is kept with the drawing, so a saved video says it in the same voice.
        var audioByLine = new ConcurrentDictionary<string, byte[]>();
        var speech = new SpeechQueue(async (text, token) => audioByLine[text] = await voiceSession.AudioAsync(text, token),
            (audio, token) => answerVoicePlayer.PlayToCompletionAsync(audio, token));
        // The stop button and a new question stop this answer's voice like any other (StopActiveAnswer).
        using var answerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        activeAnswerSpeaker = null;
        activeAnswerPlayback = answerCancellation;
        var startedAt = DateTimeOffset.UtcNow;
        var settings = OpenClickyConfiguration.Settings;
        var writer = DrawStageLesson.WriterFor(settings, claudeAPI);
        var detail = DrawStageLesson.DetailFrom(settings.DrawingDetail);
        // Les ancres de l'annotation sont cherchées sur la capture de la question, pendant que Claude écrit.
        using var annotation = annotating
            ? new AnnotationSession(capture, AnnotationElementFinder ??= new ScreenElementsAdapter(ScreenElements),
                services.MainThread.Post, AppLog.Write, tracking is null ? null : tracking.Attach)
            : null;
        if (annotation is not null)
        {
            annotation.CursorWanted += target => services.MainThread.Post(() => PointAt(target.Location, target.DisplayFrame, target.Label));
            stage.Annotations = annotation;
        }
        var systemPrompt = annotating
            ? AnnotationPrompt.SystemPrompt(capture.ScreenshotWidthInPixels, capture.ScreenshotHeightInPixels, ReplyLanguage.CurrentCode)
            : DrawStageLesson.SystemPrompt(capture.ScreenshotWidthInPixels, capture.ScreenshotHeightInPixels, detail, settings.DrawingInstructions,
                DrawStageLesson.OffersPieces(settings), ReplyLanguage.CurrentCode);
        var userPrompt = annotating ? AnnotationPrompt.UserPrompt(transcript, markedAreaLine)
            : drawingUp is null ? DrawStageLesson.UserPrompt(transcript, markedAreaLine) : DrawStageLesson.FollowUpPrompt(transcript, drawingUp, markedAreaLine);
        try
        {
            // The drawing model reads what was said before, never a written answer's code (correctif P1 de la bêta 7).
            var historyForDrawing = DrawingRequestGuard.HistoryForDrawing(history);
            IReadOnlyList<(byte[] Data, string Label)> images =
                markCloseUp is { } closeUp ? [ImageLabeledWithItsPixelSize(capture), closeUp] : [ImageLabeledWithItsPixelSize(capture)];
            var outputTokens = annotating ? AnnotationPrompt.OutputTokens : DrawStageLesson.OutputTokens(detail);
            var result = await DrawingAnswer.RunAsync(
                stage,
                capture,
                // A web page written instead of the drawing's program is asked again once, in the drawing language.
                DrawingRequestGuard.AskingAgainForAProgram(
                    async (correction, onReplySoFar, token) => (await writer.AnalyzeImageStreamingAsync(images, systemPrompt, historyForDrawing,
                        correction is null ? userPrompt : userPrompt + "\n\n" + correction, tools: null, onReplySoFar, token, outputTokens,
                        forDrawing: true)).Text,
                    line => AppLog.Write($"draw: {line}")),
                speech,
                services.MainThread.Post,
                onFirstAudio: () => services.MainThread.Post(() =>
                {
                    VoiceState = CompanionVoiceState.Responding;
                    Overlay.DismissCursorCaption();
                    AppLog.Write($"draw: voice started after {(DateTimeOffset.UtcNow - startedAt).TotalSeconds:0.0} s");
                }),
                line => AppLog.Write($"draw: {line}"),
                answerCancellation.Token,
                // A question that may not be about the drawing at all says nothing until it is drawn.
                holdLine: annotating ? DrawingAnswer.AnnotationHoldLineFor(transcript, ReplyLanguage.CurrentCode)
                    : wantsADrawing ? DrawingAnswer.HoldLineFor(transcript, ReplyLanguage.CurrentCode) : null,
                followUp: drawingUp);
            if (!result.Drew)
            {
                TeacherBoard.Shared.QuestionHasLesson = false;
                return false;
            }
            if (result.UnspokenAfterVoiceFailure is { Count: > 0 } unspoken && !cancellationToken.IsCancellationRequested)
            {
                Overlay.DismissCursorCaption();
                SpeakWithSystemVoice(string.Join(" ", unspoken));
            }
            if (result.SpokenLines.Count > 0) RememberExchange(transcript, string.Join(" ", result.SpokenLines));
            if (!cancellationToken.IsCancellationRequested)
            {
                var lines = result.DrawnLines(text => audioByLine.TryGetValue(text, out var audio) ? audio : null);
                var drawing = result.KeptTheDrawing && drawingUp is not null
                    ? drawingUp.AddedTo(transcript, result.Program, lines)
                    : new DrawnAnswer([transcript], result.Program, capture.DisplayFrame, capture.DisplayScale, capture.ScreenshotWidthInPixels,
                        capture.ScreenshotHeightInPixels, lines);
                var spoken = result.SpokenLines;
                services.MainThread.Post(() =>
                {
                    stage.Remember(drawing);
                    if (annotating) annotationUp = (drawing, transcript, spoken);
                });
            }
            AppLog.Write($"draw: done in {(DateTimeOffset.UtcNow - startedAt).TotalSeconds:0.0} s ({result.SpokenLines.Count} lines, {result.ProgramCharacters} chars)");
            return true;
        }
        finally
        {
            if (ReferenceEquals(activeAnswerPlayback, answerCancellation)) activeAnswerPlayback = null;
            if (annotation is not null && ReferenceEquals(stage.Annotations, annotation)) stage.Annotations = null;
        }
    }

    /// <summary>The drawing stage answers what a picture answers (Teacher on, its drawing stage on); the Teacher's own board
    /// is left for when it is off, so every drawing can be moved, saved, shrunk and closed the same way.</summary>
    private bool DrawingStageIsOn =>
        DrawStageController.Shared.Surface is not null && DrawStageLesson.IsEnabled(preferences, TeacherPlugin.IsEnabled);

    /// <summary>Whether the stage answers <paramref name="transcript"/>: one a picture answers (the stage's words, or a
    /// question the Teacher would teach on its board), or one that may be about the drawing still up on
    /// <paramref name="capture"/>'s screen.</summary>
    private bool IsForTheStage(string transcript, CompanionScreenCapture? capture) =>
        capture is not null && DrawingStageIsOn
        && (DrawStageLesson.WantsADrawing(transcript) || TeacherQuestion.IsTeachingQuestion(transcript)
            || (AnnotationsAreOn && AnnotationIntent.AsksToExplainTheScreen(transcript, ScreenMarker.Shared.Current is not null))
            || (DrawingUpOn(capture) is not null && DrawStageLesson.MayBeAFollowUp(transcript)));

    /// <summary>The finished drawing on the stage, when it is on <paramref name="capture"/>'s screen.</summary>
    private static DrawnAnswer? DrawingUpOn(CompanionScreenCapture capture) =>
        DrawStageController.Shared.Current is { } drawing && drawing.Frame == capture.DisplayFrame ? drawing : null;

    // MARK: - Saving the drawing

    /// <summary>The drawing being saved, while it is.</summary>
    private CancellationTokenSource? drawingSave;

    /// <summary>A spoken command about the drawing up, answered without asking the model: "save it" / "enregistre-le" saves it
    /// (the picture, the video or both, as asked), "ferme le dessin" / "close the drawing" takes it away, as its close button
    /// does. True when it was one; otherwise false (the request is answered as usual).</summary>
    private bool TrySaveDrawing(string request)
    {
        var stage = DrawStageController.Shared;
        if (ShowDrawingLibrary is { } showLibrary && DrawStageLesson.IsLibraryRequest(request))
        {
            AppLog.Write("draw: asked for the drawings library");
            showLibrary();
            return true;
        }
        if (stage.IsShowing && DrawStageLesson.IsCloseRequest(request))
        {
            AppLog.Write("draw: asked to close the drawing");
            CloseDrawing();
            return true;
        }
        // Une explication annotée s'enregistre dans Pley Notes (une image des seules annotations, sans l'écran, n'aurait pas de sens).
        if (AnnotationOnStage is not null && (AnnotationNote.IsNoteRequest(request) || DrawStageLesson.SaveRequestKind(request) is not null))
        {
            AppLog.Write("annotation: asked to save the explanation");
            // La page garde les annotations à l'écran et renvoie la liste des éléments annotés (saveNote) ; sans page, la
            // note est enregistrée sans cette liste.
            if (stage.Surface is { } surface) surface.Post(DrawStageMessages.Simple("annotationSave"));
            else SaveAnnotationAsNote([]);
            return true;
        }
        if (DrawStageLesson.SaveRequestKind(request) is not { } what || stage.Current is null) return false;
        AppLog.Write($"draw: asked to save the drawing ({what})");
        SaveDrawing(what);
        return true;
    }

    /// <summary>Saves the drawing up on the stage: a picture of it, a video of it drawn again with its voice, both, or its
    /// animation (a page that plays it in a browser, with its project file). How it goes shows beside the drawing.</summary>
    private void SaveDrawing(DrawingSaveKind what)
    {
        var stage = DrawStageController.Shared;
        if (drawingSave is not null) return;
        if (stage.Current is not { } drawing || stage.Saver is not { } saver)
        {
            ShowAskCaption("Aucun dessin terminé à enregistrer.", 4);
            return;
        }
        var cancellation = new CancellationTokenSource();
        drawingSave = cancellation;
        _ = SaveDrawingAsync(saver, drawing, what, cancellation);
    }

    private async Task SaveDrawingAsync(IDrawingSaver saver, DrawnAnswer drawing, DrawingSaveKind what, CancellationTokenSource cancellation)
    {
        var stage = DrawStageController.Shared;
        var startedAt = DateTimeOffset.UtcNow;
        try
        {
            stage.ShowSaving(new DrawingSaveProgress(what switch
            {
                DrawingSaveKind.Picture => "Enregistrement de l’image…",
                DrawingSaveKind.Animation => "Création de l’animation…",
                _ => "Préparation…",
            }));
            var saved = await saver.SaveAsync(drawing, what, progress => services.MainThread.Post(() =>
            {
                if (!cancellation.IsCancellationRequested) stage.ShowSaving(progress);
            }), cancellation.Token);
            if (saved.Failure is { } failure)
            {
                AppLog.Write($"draw: saving failed ({failure})");
                stage.ShowSaved($"Enregistrement impossible : {failure}", failed: true);
                return;
            }
            AppLog.Write($"draw: saved in {(DateTimeOffset.UtcNow - startedAt).TotalSeconds:0.0} s (picture {saved.PicturePath is not null}, video {saved.VideoPath is not null}, animation {saved.AnimationPath is not null}, project {saved.ProjectPath is not null})");
            var where = saved.AnimationPath ?? saved.VideoPath ?? saved.PicturePath;
            var lostTheVideo = what is (DrawingSaveKind.Both or DrawingSaveKind.Video) && saved.VideoPath is null;
            stage.ShowSaved(where is null ? "Enregistré."
                : lostTheVideo ? $"La vidéo n’a pas pu être créée. L’image est dans {Path.GetFileName(Path.GetDirectoryName(where))}."
                : $"Enregistré dans {Path.GetFileName(Path.GetDirectoryName(where))} : {Path.GetFileName(where)}", failed: lostTheVideo);
        }
        catch (Exception error) when (error is OperationCanceledException || cancellation.IsCancellationRequested)
        {
            AppLog.Write("draw: saving stopped");
            stage.ShowSaved("Enregistrement interrompu.", failed: true);
        }
        catch (Exception error)
        {
            AppLog.Write($"draw: saving failed ({error.GetType().Name}: {error.Message})");
            stage.ShowSaved("Impossible d’enregistrer le dessin.", failed: true);
        }
        finally
        {
            if (ReferenceEquals(drawingSave, cancellation)) drawingSave = null;
            cancellation.Dispose();
        }
    }

    /// <summary>A new question or esc stops a save in progress (its replay is on the stage the next answer needs), and a
    /// saved drawing being drawn again (it is finished at once, so the question can be about it).</summary>
    private void StopSavingTheDrawing()
    {
        StopDrawingReplay();
        if (drawingSave is null) return;
        drawingSave.Cancel();
        drawingSave = null;
    }

    // MARK: - Opening a saved drawing

    /// <summary>Shows the library of saved drawings (set by the Windows half; null without it).</summary>
    public Action? ShowDrawingLibrary { get; set; }

    /// <summary>A saved drawing being drawn again on the stage with its voice, while it is.</summary>
    private (CancellationTokenSource Cancellation, DrawnAnswer Drawing)? drawingReplay;

    /// <summary>
    /// Opens the drawing project at <paramref name="path"/> (a .pleydessin, untrusted: DrawingLibrary.ReadProject checks it)
    /// on the screen under the cursor: it is drawn again from its recording, line by line with its own voice, then stays
    /// up like any finished drawing, so a follow-up question adds to it and it can be saved again. With
    /// <paramref name="thenSave"/> it is drawn at once, silently, and saved that way (the library's Exporter).
    /// </summary>
    public void OpenDrawingProject(string path, DrawingSaveKind? thenSave = null) =>
        services.MainThread.Post(() => _ = OpenDrawingProjectAsync(path, thenSave));

    private async Task OpenDrawingProjectAsync(string path, DrawingSaveKind? thenSave)
    {
        var stage = DrawStageController.Shared;
        if (stage.Surface is null || stage.Saver is null)
        {
            ShowAskCaption("La scène de dessin n’est pas disponible.", 4);
            return;
        }
        var (project, problem) = await Task.Run(() => (DrawingLibrary.ReadProject(path, out var why), why));
        if (project?.Recording is null)
        {
            AppLog.Write($"draw: a saved drawing couldn't be opened ({problem})");
            ShowAskCaption($"Impossible d’ouvrir ce dessin : {problem ?? "il est illisible"}.", 5);
            return;
        }
        if ((services.Screens.CursorScreen() ?? services.Screens.Primary()) is not { } screen) return;

        // Whatever the stage or the ask lane was doing stops, as for a new question.
        StopSavingTheDrawing();
        StopRealtimeDrawing("a saved drawing was opened");
        if (AskLaneCanBeStopped) StopAskLane("a saved drawing was opened");
        stage.ClearIfShowing("a saved drawing was opened");
        annotationUp = null;

        var drawing = project.ToDrawnAnswer(screen.Bounds, screen.Scale);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Finished() => finished.TrySetResult();
        var cancellation = new CancellationTokenSource();
        stage.Finished += Finished;
        try
        {
            stage.Prepare();
            if (!stage.PlayRecording(drawing.Frame, drawing.Scale, project.Recording.ToJsonString(), drawing.Program))
            {
                ShowAskCaption("Impossible d’ouvrir ce dessin : son enregistrement est illisible.", 5);
                return;
            }
            drawingReplay = (cancellation, drawing);
            // The talk key, the stop button and a new question stop its voice as they stop an answer's (StopActiveAnswer).
            activeAnswerPlayback = cancellation;
            AppLog.Write($"draw: a saved drawing was opened ({drawing.Lines.Count} lines{(thenSave is { } kind ? $", to save as {kind}" : "")})");
            if (thenSave is null) await SayTheLinesAgainAsync(stage, drawing, cancellation.Token);
            else stage.FinishNow();
            // The last strokes end a moment after the last line; a page that never says so is taken as finished.
            await Task.WhenAny(finished.Task, Task.Delay(TimeSpan.FromSeconds(thenSave is null ? 15 : 8), cancellation.Token));
            if (!finished.Task.IsCompleted) stage.FinishNow();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Stopped: by StopDrawingReplay (esc, a new question, the close button), which already finished it or saw the
            // stage go; or by the talk key or the stop button, as an answer's voice is: it is finished and kept the same way.
            if (drawingReplay is { } stopped && ReferenceEquals(stopped.Cancellation, cancellation)) StopDrawingReplay();
            return;
        }
        finally
        {
            stage.Finished -= Finished;
            if (ReferenceEquals(activeAnswerPlayback, cancellation)) activeAnswerPlayback = null;
            if (drawingReplay is { } replay && ReferenceEquals(replay.Cancellation, cancellation)) drawingReplay = null;
            cancellation.Dispose();
        }
        if (!stage.IsShowing) return;
        stage.Remember(drawing);
        if (thenSave is { } what) SaveDrawing(what);
    }

    /// <summary>The drawing's lines said again in their order, each with the pause it had before it and its own audio (a
    /// line without audio takes as long as it took), its strokes drawn with it.</summary>
    private async Task SayTheLinesAgainAsync(DrawStageController stage, DrawnAnswer drawing, CancellationToken cancellationToken)
    {
        var timeline = DrawingTimeline.Of(drawing.Lines);
        for (var k = 0; k < drawing.Lines.Count; k++)
        {
            var pause = k == 0 ? timeline.Lines[0].Start : timeline.Lines[k].Start - timeline.Lines[k - 1].End;
            if (pause > 0) await Task.Delay(TimeSpan.FromSeconds(pause), cancellationToken);
            stage.LineStarted(k);
            if (drawing.Lines[k].Audio is { Length: > 0 } audio)
            {
                try
                {
                    await answerVoicePlayer.PlayToCompletionAsync(audio, cancellationToken);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    AppLog.Write($"draw: a line of the saved drawing couldn't be played ({error.GetType().Name})");
                    await Task.Delay(TimeSpan.FromSeconds(timeline.Lines[k].End - timeline.Lines[k].Start), cancellationToken);
                }
            }
            else await Task.Delay(TimeSpan.FromSeconds(timeline.Lines[k].End - timeline.Lines[k].Start), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            stage.LineEnded(k);
        }
    }

    /// <summary>Stops a saved drawing being drawn again: its voice stops and it is finished at once, kept for a follow-up.</summary>
    private void StopDrawingReplay()
    {
        if (drawingReplay is not { } replay) return;
        drawingReplay = null;
        try { replay.Cancellation.Cancel(); }
        catch (ObjectDisposedException) { }
        var stage = DrawStageController.Shared;
        if (!stage.IsShowing || stage.Current is not null) return;
        stage.FinishNow();
        stage.Remember(replay.Drawing);
    }
}
