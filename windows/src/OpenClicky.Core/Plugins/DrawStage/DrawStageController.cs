//
//  DrawStageController.cs
//  OpenClicky (Windows; no Swift twin yet)
//
//  The drawing stage: a see-through page over one monitor where an answer is drawn while it is
//  spoken. The model writes its answer as a small program (step(n), say("…") and drawing calls);
//  the program is fed to the page as it streams, and the page runs each statement once it is
//  complete and draws its marks with a pen, each beat's strokes in step with that beat's line.
//
//  This class decides what the page is told and when; the window and the browser that shows the
//  page are the Windows side's (IDrawStageSurface: OpenClicky.Windows/Plugins/DrawStage). Messages
//  sent before the page has loaded wait for its "ready".
//
//  A drawing that finished stays up and is remembered (Current): a new question holds it, so a
//  follow-up can add to it or draw it again another way; one that isn't about it clears it. It can
//  be saved (IDrawingSaver) from the page's Picture, Video and Animation buttons or by asking; the page shows
//  how the save is going (ShowSaving).
//
//  Threading: called on the UI thread; page messages come back on it.
//

using OpenClicky.Core.Annotations;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Plugins.DrawStage;

/// <summary>Where a saved drawing went: a picture of it and a video of it being drawn, or why it could not be saved.</summary>
/// <param name="AnimationPath">The animation exported as one HTML page (it plays in any browser, offline).</param>
/// <param name="ProjectPath">The drawing's project (.pleydessin), to open it again in PleyCompanion.</param>
public sealed record DrawingSaved(string? PicturePath, string? VideoPath, string? Failure = null, string? AnimationPath = null, string? ProjectPath = null);

/// <summary>What to save of a drawing: a picture of it, a video of it being drawn, both, or its animation (an HTML page that
/// plays it in a browser, with its project file).</summary>
public enum DrawingSaveKind
{
    Both,
    Picture,
    Video,
    Animation,
}

/// <summary>How a save is going: what it is doing, and how far through it is (0 to 1) when it can tell.</summary>
public sealed record DrawingSaveProgress(string Text, double? Fraction = null);

/// <summary>Saves the drawing on the stage to disk (the Windows side: a picture, and a video of it replayed with its voice).</summary>
public interface IDrawingSaver
{
    /// <summary>Saves <paramref name="what"/> of <paramref name="drawing"/>, which is on the stage now; <paramref name="progress"/>
    /// says how it is going.</summary>
    Task<DrawingSaved> SaveAsync(DrawnAnswer drawing, DrawingSaveKind what, Action<DrawingSaveProgress> progress, CancellationToken cancellationToken);
}

/// <summary>What only the app's windows can do for the stage.</summary>
public interface IDrawStageSurface
{
    /// <summary>Shows the stage over <paramref name="frame"/> (physical pixels, on a monitor of <paramref name="scale"/>) and
    /// loads the page if it isn't loaded. The page says "ready" through <see cref="MessageReceived"/> once it can take messages.</summary>
    void Present(PixelRect frame, double scale);

    /// <summary>Hides the stage; the page stays loaded for the next answer.</summary>
    void Hide();

    /// <summary>Loads the page without showing anything, so the first drawing doesn't wait for the browser to start.</summary>
    void Prepare();

    /// <summary>Sends one message (JSON, see <see cref="DrawStageMessages"/>) to the page.</summary>
    void Post(string json);

    /// <summary>Every message the page sends, as its JSON text.</summary>
    Action<string>? MessageReceived { get; set; }
}

public sealed class DrawStageController
{
    public static DrawStageController Shared { get; } = new();

    private IDrawStageSurface? surface;
    private readonly List<string> waiting = [];

    /// <summary>The windows (set by the composition root); without one, the stage only logs.</summary>
    public IDrawStageSurface? Surface
    {
        get => surface;
        set
        {
            if (surface is not null) surface.MessageReceived = null;
            surface = value;
            IsReady = false;
            waiting.Clear();
            if (surface is not null) surface.MessageReceived = Receive;
        }
    }

    /// <summary>Finds a real photo for a query (the Teacher's Wikimedia search); set by the composition root. Without one,
    /// photo cards say none was found.</summary>
    public Func<string, string, CancellationToken, Task<DrawStagePhoto?>>? FindPhoto { get; set; }

    /// <summary>Makes a 3D piece a drawing asks for (f.piece); set by the companion. Without one, the page fills each piece's
    /// box itself.</summary>
    public Func<PieceRequest, Task<DrawStagePiece?>>? MakePiece { get; set; }

    /// <summary>A part of a 3D figure was clicked: its label (or its kind when it has none).</summary>
    public event Action<string>? FigurePartClicked;

    /// <summary>The page's Picture, Video or Animation button was clicked.</summary>
    public event Action<DrawingSaveKind>? SaveRequested;

    /// <summary>The drawing's close button was clicked: it goes, as with esc.</summary>
    public event Action? CloseRequested;

    /// <summary>The Annuler button of a save in progress was clicked: the save stops.</summary>
    public event Action? SaveCancelRequested;

    /// <summary>Saves a drawing to disk; set by the composition root. Without one, drawings can't be saved.</summary>
    public IDrawingSaver? Saver { get; set; }

    /// <summary>L'annotation en cours (tracés ancrés aux éléments réels de l'écran) : elle répond aux ancres que la page
    /// demande et fait poser le curseur. Null hors d'une réponse annotée : la page reçoit alors des ancres introuvables.</summary>
    public AnnotationSession? Annotations { get; set; }

    /// <summary>Le bouton « Notes » d'une explication annotée : l'enregistrer dans Pley Notes, avec les éléments annotés.</summary>
    public event Action<IReadOnlyList<AnnotatedItem>>? AnnotationNoteRequested;

    /// <summary>The drawing on the stage, once it has finished (null while one is being drawn, and after a clear).</summary>
    public DrawnAnswer? Current { get; private set; }

    /// <summary>The drawing on the stage has finished: it is kept for a follow-up question or for saving.</summary>
    public void Remember(DrawnAnswer drawing)
    {
        if (!IsShowing) return;
        Current = drawing;
        if (IsReady) Surface?.Post(DrawStageMessages.Simple("remembered"));
    }

    /// <summary>The page has loaded and takes messages straight away.</summary>
    public bool IsReady { get; private set; }

    private readonly TaskCompletionSource pageReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>True once the page has loaded; false when it hasn't within <paramref name="timeout"/> (it never will, most
    /// likely) or <paramref name="cancellationToken"/> stops the wait.</summary>
    public async Task<bool> WhenReadyAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (IsReady) return true;
        await Task.WhenAny(pageReady.Task, Task.Delay(timeout, cancellationToken));
        return IsReady;
    }

    /// <summary>A program is being drawn (from <see cref="Begin"/> until it is cleared).</summary>
    public bool IsShowing { get; private set; }

    /// <summary>What the stage shows, as a number that changes each time a drawing starts on it (<see cref="Begin"/>,
    /// <see cref="PlayRecording"/>, <see cref="Continue"/>) or it is cleared: work that outlives its drawing (a save
    /// stopped while another drawing was opened) checks it before touching the stage again.</summary>
    public int Showing { get; private set; }

    /// <summary>The program said line <c>k</c> (a say()), as soon as its statement ran: a voice can start fetching its audio.</summary>
    public event Action<int, string>? LineAdded;

    /// <summary>Every statement of the program has run, so every line it says has been added (the count).</summary>
    public event Action<int>? ProgramRan;

    /// <summary>The page wants line <c>k</c> spoken now (pace "speech": its strokes wait for <see cref="LineStarted"/>).</summary>
    public event Action<int, string>? LineDue;

    /// <summary>Everything the program drew is on screen and the program is done.</summary>
    public event Action? Finished;

    /// <summary>A line the page logged (errors included, prefixed "error: ").</summary>
    public event Action<string>? Logged;

    /// <summary>Gets the page loaded ahead of a drawing (the talk key went down); does nothing once it is.</summary>
    public void Prepare() => Surface?.Prepare();

    /// <summary>Opens the stage over <paramref name="frame"/> for a new program drawn on a canvas of
    /// <paramref name="canvasWidth"/> × <paramref name="canvasHeight"/> units (the screenshot the model saw), clearing
    /// anything drawn before. <paramref name="keepPlace"/> draws it where the last one was moved to (a replay of it).
    /// <paramref name="frames"/> holds the page's clock: it moves only with <see cref="FrameAtAsync"/> (a video's replay).</summary>
    public void Begin(PixelRect frame, double scale, int canvasWidth, int canvasHeight, DrawStagePace pace = DrawStagePace.Estimate,
        bool keepPlace = false, bool frames = false)
    {
        IsShowing = true;
        Showing++;
        Current = null;
        Send(DrawStageMessages.BeginStream(canvasWidth, canvasHeight, pace, keepPlace,
            Configuration.OpenClickyConfiguration.Settings.DrawingScriptFont?.Trim(), frames));
        Surface?.Present(frame, scale);
    }

    /// <summary>Draws a drawing again from its recording (<see cref="ExportRecordingAsync"/>) over <paramref name="frame"/>: no
    /// photo or 3D piece is asked for again, and its <paramref name="program"/> runs (drawing nothing) only so a follow-up
    /// finds its names. <paramref name="keepPlace"/> and <paramref name="frames"/> as for <see cref="Begin"/>.</summary>
    public bool PlayRecording(PixelRect frame, double scale, string recordingJson, string? program, bool keepPlace = false, bool frames = false)
    {
        if (DrawingRecording.Clean(recordingJson) is not { } recording) return false;
        IsShowing = true;
        Showing++;
        Current = null;
        Send(DrawStageMessages.PlayRecording(recording, program, keepPlace, frames));
        Surface?.Present(frame, scale);
        return true;
    }

    /// <summary>A follow-up's program, run after the drawing on the stage, which stays (its names too).</summary>
    public void Continue(PixelRect frame, double scale, DrawStagePace pace = DrawStagePace.Estimate)
    {
        IsShowing = true;
        Showing++;
        Current = null;
        Send(DrawStageMessages.ContinueStream(pace));
        Surface?.Present(frame, scale);
    }

    /// <summary>A new question: a finished drawing stays up while it is answered (it may be about the drawing); anything
    /// else on the stage is cleared.</summary>
    public void HoldForFollowUp(string reason)
    {
        if (Current is null) ClearIfShowing(reason);
        else Logged?.Invoke($"drawing kept for a follow-up ({reason})");
    }

    /// <summary>What is drawn on the page, as a box in page pixels; null without an answer within <paramref name="timeout"/>.</summary>
    public async Task<DrawStageBounds?> MeasureAsync(TimeSpan timeout)
    {
        if (Surface is null || !IsReady) return null;
        var measured = new TaskCompletionSource<DrawStageBounds>(TaskCreationOptions.RunContinuationsAsynchronously);
        measuring = measured;
        Surface.Post(DrawStageMessages.Simple("measure"));
        var done = await Task.WhenAny(measured.Task, Task.Delay(timeout));
        if (ReferenceEquals(measuring, measured)) measuring = null;
        return done == measured.Task ? measured.Task.Result : null;
    }

    private TaskCompletionSource<DrawStageBounds>? measuring;

    /// <summary>While a drawing is recorded, the page leaves out its caption and its buttons.</summary>
    public void SetRecording(bool on) => Send(DrawStageMessages.Recording(on));

    /// <summary>Shows how a save is going beside the drawing (its buttons wait meanwhile).</summary>
    public void ShowSaving(DrawingSaveProgress progress) => Send(DrawStageMessages.Saving(progress.Text, progress.Fraction, "working"));

    /// <summary>Shows how a save ended beside the drawing, for a few seconds: saved, or <paramref name="failed"/>.</summary>
    public void ShowSaved(string text, bool failed = false) => Send(DrawStageMessages.Saving(text, null, failed ? "failed" : "done"));

    /// <summary>The program so far (the whole text each time, as a stream accumulates it); <paramref name="done"/> on the last.</summary>
    public void Feed(string programSoFar, bool done) => Send(DrawStageMessages.Feed(programSoFar, done));

    /// <summary>Line <paramref name="k"/>'s voice started (pace "speech"); <paramref name="at"/>: when, on the page's virtual
    /// clock (a video's replay).</summary>
    public void LineStarted(int k, double? at = null) => Send(DrawStageMessages.Line("lineStarted", k, at));

    /// <summary>Line <paramref name="k"/>'s voice ended (pace "speech"); <paramref name="at"/> as for <see cref="LineStarted"/>.</summary>
    public void LineEnded(int k, double? at = null) => Send(DrawStageMessages.Line("lineEnded", k, at));

    private TaskCompletionSource<int>? frameShown;
    private int frameSeq;

    /// <summary>Sets the page's clock to <paramref name="seconds"/> and steps the drawing there (strokes, captions, 3D figures);
    /// true once that frame is on screen, false without an answer within <paramref name="timeout"/>. One frame at a time, on the
    /// UI thread (the page is told from it).</summary>
    public async Task<bool> FrameAtAsync(double seconds, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (Surface is null || !IsReady) return false;
        var seq = ++frameSeq;
        var shown = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        frameShown = shown;
        Surface.Post(DrawStageMessages.FrameAt(seconds, seq));
        var done = await Task.WhenAny(shown.Task, Task.Delay(timeout, cancellationToken));
        if (ReferenceEquals(frameShown, shown)) frameShown = null;
        cancellationToken.ThrowIfCancellationRequested();
        return done == shown.Task;
    }

    /// <summary>The page's clock is the real one again (after a video's replay).</summary>
    public void RealClock() => Send(DrawStageMessages.FrameAt(null));

    private TaskCompletionSource<string>? recordingAsked;

    /// <summary>What drew the drawing on the stage, as the page recorded it (JSON: each statement's marks and lines, the
    /// photos and 3D pieces it was sent; never the program): what an exported animation plays. Null without an answer within
    /// <paramref name="timeout"/>.</summary>
    public async Task<string?> ExportRecordingAsync(TimeSpan timeout)
    {
        if (Surface is null || !IsReady) return null;
        var asked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        recordingAsked = asked;
        Surface.Post(DrawStageMessages.Simple("exportRecording"));
        var done = await Task.WhenAny(asked.Task, Task.Delay(timeout));
        if (ReferenceEquals(recordingAsked, asked)) recordingAsked = null;
        return done == asked.Task ? asked.Task.Result : null;
    }

    /// <summary>Draws everything still waiting right away (the voice was cut short or skipped).</summary>
    public void FinishNow() => Send(DrawStageMessages.Simple("finishNow"));

    /// <summary>Wipes the drawing and hides the stage.</summary>
    public void Clear(string reason)
    {
        Logged?.Invoke($"stage cleared ({reason})");
        IsShowing = false;
        Showing++;
        Current = null;
        waiting.Clear();
        if (IsReady) Surface?.Post(DrawStageMessages.Simple("clear"));
        Surface?.Hide();
    }

    /// <summary>Clears the stage when something is drawn on it (a new question, esc); otherwise does nothing.</summary>
    public bool ClearIfShowing(string reason)
    {
        if (!IsShowing) return false;
        Clear(reason);
        return true;
    }

    private async Task SendPhotoAsync(string id, string query, string caption)
    {
        DrawStagePhoto? photo = null;
        try
        {
            if (FindPhoto is { } find && query.Trim().Length > 0)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                photo = await find(query, caption, timeout.Token);
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Logged?.Invoke($"photo search failed ({error.GetType().Name})");
        }
        Logged?.Invoke(photo is null ? $"no photo for \"{query}\"" : $"photo for \"{query}\" ({photo.ImageData.Length / 1024} KB, {photo.Credit})");
        var message = DrawStageMessages.Photo(id, photo);
        if (MainThread is { } mainThread) mainThread.Post(() => Surface?.Post(message));
        else Surface?.Post(message);
    }

    private async Task SendPieceAsync(string id, PieceRequest request)
    {
        var startedAt = DateTimeOffset.UtcNow;
        DrawStagePiece? piece = null;
        try
        {
            if (MakePiece is { } make) piece = await make(request);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Logged?.Invoke($"piece failed ({error.GetType().Name})");
        }
        Logged?.Invoke(piece is null
            ? $"no piece for \"{request.Make}\""
            : $"piece \"{request.Make}\" ({piece.Kind}, {(piece.Data?.Length ?? piece.Text?.Length ?? 0) / 1024} KB) by {piece.MadeBy} in {(DateTimeOffset.UtcNow - startedAt).TotalSeconds:0.0} s");
        var message = DrawStageMessages.Piece(id, piece);
        if (MainThread is { } mainThread) mainThread.Post(() => Surface?.Post(message));
        else Surface?.Post(message);
    }

    /// <summary>Les messages des tracés ancrés (anchorWanted, cursorTo, saveNote) vont à l'annotation en cours ; sans elle,
    /// chaque ancre est répondue « introuvable », pour que la page ne l'attende pas.</summary>
    private bool TryReceiveAnnotation(string json)
    {
        if (!json.Contains("\"anchorWanted\"", StringComparison.Ordinal) && !json.Contains("\"cursorTo\"", StringComparison.Ordinal)
            && !json.Contains("\"saveNote\"", StringComparison.Ordinal)) return false;
        if (AnnotationMessages.Parse(json) is not { } message || message["type"] is not System.Text.Json.Nodes.JsonValue typeValue
            || !typeValue.TryGetValue<string>(out var type)) return false;
        if (type is not ("anchorWanted" or "cursorTo" or "saveNote")) return false;
        if (type == "saveNote")
        {
            AnnotationNoteRequested?.Invoke(AnnotationMessages.ParseSaveNote(message));
            return true;
        }
        if (Annotations is { } session) return session.Receive(type, message, reply => Surface?.Post(reply));
        if (type == "anchorWanted" && message["id"] is System.Text.Json.Nodes.JsonValue idValue && idValue.TryGetValue<string>(out var id) && id.Length > 0)
            Surface?.Post(new AnchorReply(id, AnchorPrecision.Lost, null, null, "none").ToJson());
        return true;
    }

    /// <summary>Where page replies are posted (the UI thread); set by the composition root.</summary>
    public IMainThread? MainThread { get; set; }

    private void Send(string json)
    {
        if (Surface is null) return;
        if (IsReady) Surface.Post(json);
        else waiting.Add(json);
    }

    private void Receive(string json)
    {
        if (TryReceiveAnnotation(json)) return;
        if (DrawStageMessages.ParseEvent(json) is not { } message) return;
        switch (message.Type)
        {
            case "ready":
                IsReady = true;
                pageReady.TrySetResult();
                var queued = waiting.ToArray();
                waiting.Clear();
                foreach (var each in queued) Surface?.Post(each);
                break;
            case "line" when message.K is { } k:
                LineAdded?.Invoke(k, message.Text ?? "");
                break;
            case "lineDue" when message.K is { } k:
                LineDue?.Invoke(k, message.Text ?? "");
                break;
            case "programRan":
                ProgramRan?.Invoke(message.K ?? 0);
                break;
            case "figurePart" when message.Text is { Length: > 0 } part:
                FigurePartClicked?.Invoke(part);
                break;
            case "save":
                SaveRequested?.Invoke(message.Text switch
                {
                    "picture" => DrawingSaveKind.Picture,
                    "video" => DrawingSaveKind.Video,
                    "animation" => DrawingSaveKind.Animation,
                    _ => DrawingSaveKind.Both,
                });
                break;
            case "close":
                CloseRequested?.Invoke();
                break;
            case "cancelSave":
                SaveCancelRequested?.Invoke();
                break;
            case "bounds" when message.Bounds is { } bounds:
                measuring?.TrySetResult(bounds);
                break;
            case "frameReady" when message.K is { } seq:
                if (seq == frameSeq) frameShown?.TrySetResult(seq);
                break;
            case "recordingData" when message.Data is { } recording:
                recordingAsked?.TrySetResult(recording);
                break;
            case "photoWanted" when message.Id is { } photoId:
                _ = SendPhotoAsync(photoId, message.Query ?? "", message.Text ?? "");
                break;
            case "pieceWanted" when message.Id is { } pieceId && message.Text is { Length: > 0 } make:
                var size = message.Size ?? [1, 1, 1];
                _ = SendPieceAsync(pieceId, new PieceRequest(make, size[0], size[1], size[2], message.Of));
                break;
            case "finished":
                Finished?.Invoke();
                break;
            case "error":
                Logged?.Invoke("error: " + message.Text);
                break;
            case "log":
                Logged?.Invoke(message.Text ?? "");
                break;
        }
    }
}
