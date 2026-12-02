//
//  DrawStageSmoke.cs
//  OpenClicky (Windows; no Swift twin yet)
//
//  Draws a program on the cursor's screen without a voice turn, then exits: the stage's own sample
//  (Assets/DrawStage/samples/rocket.js) or a program file, streamed a few characters at a time the
//  way a model's answer arrives. --speech plays the voice's part (each line asked for, started and
//  ended on a clock) instead of the page's estimate. The stage is left capturable so `--shot` can
//  save the screen with the drawing on it. Exits 1 if the page reported an error.
//
//  reply:<file> and lesson:<question> run a whole drawing answer (DrawingAnswer) on a screenshot of
//  the cursor's screen, as a question does: a written model reply streamed in (the sample is
//  samples/heart-reply.md), or the answer model's own reply to the question (needs a key or an
//  account in shell.json). Its lines are said by this PC's voice with --voice, else on a silent
//  clock. --then reply:<file> answers a follow-up about the drawing (keep() adds to it), and
//  --save saves the drawing at the end, as a question's would be (Videos\OpenClicky). --pieces offers
//  the model 3D pieces (f.piece) whatever Settings say; they are made by the maker Settings pick.
//  --program <file.js> writes the program the model wrote (a follow-up's after it), to read or replay.
//
//    OpenClicky --openclicky-drawstage-smoke [program.js] [--speech] [--shot <file.png>]
//    OpenClicky --openclicky-drawstage-smoke reply:<file> | lesson:<question> [--then reply:<file>] [--voice] [--save] [--language <code>] [--shot <file.png>]
//                                            [--program <file.js>]
//
//  --language asks the lesson in that language (ReplyLanguage: ur for Urdu), whatever Settings say.
//

using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Plugins.DrawStage;
using OpenClicky.Core.Speech;
using OpenClicky.Windows.Overlay;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Plugins.DrawStage;

internal static class DrawStageSmoke
{
    public const string Flag = "--openclicky-drawstage-smoke";

    /// <summary>The canvas the sample is drawn on is this wide (a screenshot's width); its height follows the screen.</summary>
    private const int CanvasWidth = 1280;
    private const int ChunkCharacters = 40;
    private static readonly TimeSpan ChunkInterval = TimeSpan.FromMilliseconds(30);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    /// <summary>The lesson's language: --language, else Settings' own.</summary>
    private static string languageCode = "en";

    public static int Run(string[] args)
    {
        ConsoleAttachment.Attach();
        var flagIndex = Array.IndexOf(args, Flag);
        var programPath = flagIndex + 1 < args.Length && !args[flagIndex + 1].StartsWith("--", StringComparison.Ordinal) ? args[flagIndex + 1] : null;
        var shotIndex = Array.IndexOf(args, "--shot");
        var shotPath = shotIndex >= 0 && shotIndex + 1 < args.Length ? args[shotIndex + 1] : null;
        var pace = args.Contains("--speech") ? DrawStagePace.Speech : DrawStagePace.Estimate;
        var languageIndex = Array.IndexOf(args, "--language");
        languageCode = languageIndex >= 0 && languageIndex + 1 < args.Length ? args[languageIndex + 1] : ReplyLanguage.CurrentCode;

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        application.Startup += async (_, _) =>
        {
            try
            {
                var thenIndex = Array.IndexOf(args, "--then");
                var followUp = thenIndex >= 0 && thenIndex + 1 < args.Length ? args[thenIndex + 1] : null;
                var programIndex = Array.IndexOf(args, "--program");
                var programOut = programIndex >= 0 && programIndex + 1 < args.Length ? args[programIndex + 1] : null;
                exitCode = programPath is not null && (programPath.StartsWith("reply:", StringComparison.Ordinal) || programPath.StartsWith("lesson:", StringComparison.Ordinal))
                    ? await RunAnswerAsync(programPath, followUp, shotPath, args.Contains("--voice"), args.Contains("--save"), args.Contains("--pieces"), programOut)
                    : await RunAsync(programPath, shotPath, pace);
            }
            catch (Exception error)
            {
                Console.WriteLine($"smoke: failed: {error}");
                exitCode = 1;
            }
            application.Shutdown(exitCode);
        };
        application.Run();
        return exitCode;
    }

    /// <summary>The screen with the drawing on it, saved as a PNG: the frame DWM composed (<see cref="MonitorFrameCapture"/>),
    /// else a BitBlt grab. BitBlt alone tears over the stage now and then (a block shows the desktop behind it).</summary>
    private static async Task SaveShotAsync(string shotPath, PixelRect screenBounds, ScreenCapture fallback)
    {
        var frame = await MonitorFrameCapture.CapturePngAsync(screenBounds);
        var how = "composed frame";
        if (frame is null)
        {
            var shots = await fallback.CaptureAllScreensAsync(new ScreenCaptureOptions { MaxDimension = 0, Format = ScreenImageFormat.Png, CursorScreenOnly = true });
            frame = shots.Count > 0 ? shots[0].ImageData : null;
            how = "BitBlt";
        }
        if (frame is null) { Console.WriteLine("smoke: no screen to save"); return; }
        await File.WriteAllBytesAsync(shotPath, frame);
        Console.WriteLine($"smoke: screen saved to {shotPath} ({how})");
    }

    private static async Task<int> RunAsync(string? programPath, string? shotPath, DrawStagePace pace)
    {
        FloatingWindowSupport.AllowsScreenCapture = true;
        using var screens = new Screens();
        if (screens.CursorScreen() is not { } screen)
        {
            Console.WriteLine("smoke: no screen");
            return 1;
        }
        var program = await File.ReadAllTextAsync(programPath ?? Path.Combine(AppContext.BaseDirectory, "Assets", "DrawStage", "samples", "rocket.js"));

        using var window = new DrawStageWindow();
        var stage = DrawStageController.Shared;
        stage.Surface = window;
        stage.MainThread = new DispatcherMainThread(Application.Current.Dispatcher);
        stage.FindPhoto = DrawStagePhotos.Finder(() => null);
        var errors = 0;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        stage.Logged += line =>
        {
            if (line.StartsWith("error: ", StringComparison.Ordinal)) errors++;
            Console.WriteLine($"smoke: page: {line}");
        };
        stage.Finished += () => finished.TrySetResult();
        if (pace == DrawStagePace.Speech) stage.LineDue += (k, text) => _ = SpeakAsync(stage, k, text);

        var canvasHeight = (int)Math.Round(CanvasWidth * screen.Bounds.Height / (double)Math.Max(1, screen.Bounds.Width));
        Console.WriteLine($"smoke: stage over {screen.DeviceName} {screen.Bounds.Width}×{screen.Bounds.Height} at {screen.Scale:0.##}x, canvas {CanvasWidth}×{canvasHeight}, pace {pace}");
        var started = DateTime.UtcNow;
        stage.Begin(screen.Bounds, screen.Scale, CanvasWidth, canvasHeight, pace);

        for (var length = ChunkCharacters; length < program.Length; length += ChunkCharacters)
        {
            stage.Feed(program[..length], done: false);
            await Task.Delay(ChunkInterval);
        }
        stage.Feed(program, done: true);
        Console.WriteLine($"smoke: streamed {program.Length} characters");

        if (await Task.WhenAny(finished.Task, Task.Delay(Timeout)) != finished.Task)
        {
            Console.WriteLine(window.StartFailure is { } failure ? $"smoke: the stage did not start: {failure}" : "smoke: timed out waiting for the drawing to finish");
            return 1;
        }
        Console.WriteLine($"smoke: finished drawing in {(DateTime.UtcNow - started).TotalSeconds:0.0} s");

        if (shotPath is not null) await SaveShotAsync(shotPath, screen.Bounds, new ScreenCapture(screens));
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        stage.Clear("smoke done");
        stage.Surface = null;
        return errors == 0 ? 0 : 1;
    }

    /// <summary>A whole drawing answer, as a question gets one: on the cursor screen's screenshot, spoken line by line; then a
    /// follow-up about it, and saving it, when asked for.</summary>
    private static async Task<int> RunAnswerAsync(string argument, string? followUpArgument, string? shotPath, bool withVoice, bool save, bool pieces,
        string? programOut)
    {
        FloatingWindowSupport.AllowsScreenCapture = true;
        SpeechVoiceServices.Current = SpeechVoiceServices.ForThisPC(new WindowsSystemVoice());
        using var screens = new Screens();
        var screenCapture = new ScreenCapture(screens);
        // Taken before the stage is up, as a question's is.
        if (await screenCapture.CaptureCursorScreenAsync() is not { } capture)
        {
            Console.WriteLine("smoke: no screenshot");
            return 1;
        }
        // A written reply streamed in, or the answer model's own reply to a question (a follow-up's prompt has the drawing).
        Func<Action<string>, CancellationToken, Task<string>> WriterFor(string source, DrawnAnswer? drawingUp)
        {
            if (source.StartsWith("reply:", StringComparison.Ordinal))
            {
                var reply = File.ReadAllText(source["reply:".Length..]);
                return async (onReplySoFar, token) =>
                {
                    for (var length = ChunkCharacters; length < reply.Length; length += ChunkCharacters)
                    {
                        onReplySoFar(reply[..length]);
                        await Task.Delay(ChunkInterval, token);
                    }
                    onReplySoFar(reply);
                    return reply;
                };
            }
            var question = source["lesson:".Length..];
            Console.WriteLine($"smoke: asking the answer model (wants a drawing: {DrawStageLesson.WantsADrawing(question)})");
            var answers = DrawStageLesson.WriterFor(OpenClickyConfiguration.Settings, new ClaudeAPI(() => $"{OpenClickyConfiguration.BackendBaseUrl}/chat"));
            return async (onReplySoFar, token) => (await answers.AnalyzeImageStreamingAsync(
                [Core.Companion.CompanionManager.ImageLabeledWithItsPixelSize(capture)],
                DrawStageLesson.SystemPrompt(capture.ScreenshotWidthInPixels, capture.ScreenshotHeightInPixels,
                    DrawStageLesson.DetailFrom(OpenClickyConfiguration.Settings.DrawingDetail), OpenClickyConfiguration.Settings.DrawingInstructions,
                    pieces || DrawStageLesson.OffersPieces(OpenClickyConfiguration.Settings), languageCode),
                null,
                drawingUp is null ? DrawStageLesson.UserPrompt(question) : DrawStageLesson.FollowUpPrompt(question, drawingUp),
                null,
                onReplySoFar,
                token,
                DrawStageLesson.OutputTokens(DrawStageLesson.DetailFrom(OpenClickyConfiguration.Settings.DrawingDetail)),
                forDrawing: true)).Text;
        }

        // This PC's voice, or a silent one that takes as long as reading the line at 2.6 words a second. The voice's audio
        // is kept with the drawing, as a question's is.
        var player = new AudioPlayer();
        var audioByLine = new ConcurrentDictionary<string, byte[]>();
        SpeechQueue MakeSpeech()
        {
            var speech = withVoice
                ? new SpeechQueue(async (text, token) => audioByLine[text] = await CloudVoiceSpeaker.AudioAsync(text, SpeechVoiceChoice.Mac, cancellationToken: token),
                    (audio, token) => player.PlayToCompletionAsync(audio, token))
                : new SpeechQueue((text, _) => Task.FromResult(BitConverter.GetBytes(text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length)),
                    (audio, token) => Task.Delay(TimeSpan.FromSeconds(Math.Max(0.8, BitConverter.ToInt32(audio) / 2.6)), token));
            speech.PieceStarted += k => Console.WriteLine($"smoke: voice: line {k} starts");
            return speech;
        }

        using var window = new DrawStageWindow();
        var stage = DrawStageController.Shared;
        stage.Surface = window;
        stage.MainThread = new DispatcherMainThread(Application.Current.Dispatcher);
        stage.FindPhoto = DrawStagePhotos.Finder(() => null);
        var errors = 0;
        stage.Logged += line => { if (line.StartsWith("error: ", StringComparison.Ordinal)) errors++; };
        stage.LineAdded += (k, text) => Console.WriteLine($"smoke: line {k}: {text}");
        stage.Logged += line => { if (line.StartsWith("piece", StringComparison.Ordinal) || line.StartsWith("no piece", StringComparison.Ordinal)) Console.WriteLine($"smoke: {line}"); };
        // Pieces (f.piece) are made as a question's are: by the maker Settings picks, the drawing model when it fails.
        var pieceWorkshop = new PieceWorkshop(() => PieceMakers.For(OpenClickyConfiguration.Settings,
            DrawStageLesson.WriterFor(OpenClickyConfiguration.Settings, new ClaudeAPI(() => $"{OpenClickyConfiguration.BackendBaseUrl}/chat")),
            () => Core.Providers.ProviderRouter.CurrentCredentials().OpenAIKey));
        var piecesAsked = new List<Task<DrawStagePiece?>>();
        stage.MakePiece = request => { var made = pieceWorkshop.MakeAsync(request); lock (piecesAsked) piecesAsked.Add(made); return made; };
        var mainThread = Application.Current.Dispatcher;
        var started = DateTime.UtcNow;
        Console.WriteLine($"smoke: canvas {capture.ScreenshotWidthInPixels}×{capture.ScreenshotHeightInPixels} over {capture.DeviceName}, voice {(withVoice ? "this PC's" : "silent")}");
        using var timeout = new CancellationTokenSource(DrawingAnswer.Limit * 2 + PieceWorkshop.Limit);
        DrawnAnswer? drawing = null;
        var drew = true;
        foreach (var (source, question) in new[] { (argument, "smoke question"), (followUpArgument, "smoke follow-up") })
        {
            if (source is null || !drew) continue;
            var drawingUp = drawing;
            var result = await DrawingAnswer.RunAsync(stage, capture, WriterFor(source, drawingUp), MakeSpeech(),
                action => mainThread.BeginInvoke(action),
                onFirstAudio: () => Console.WriteLine($"smoke: voice started after {(DateTime.UtcNow - started).TotalSeconds:0.0} s"),
                line => Console.WriteLine($"smoke: {line}"),
                timeout.Token,
                followUp: drawingUp);
            Console.WriteLine($"smoke: drew {result.Drew}, {result.SpokenLines.Count} lines, {result.ProgramCharacters} chars, in {(DateTime.UtcNow - started).TotalSeconds:0.0} s"
                + (drawingUp is null ? "" : result.KeptTheDrawing ? ", kept the drawing" : ", drew afresh")
                + (result.UnspokenAfterVoiceFailure is { } unspoken ? $", voice failed with {unspoken.Count} unsaid" : ""));
            if (programOut is not null && result.Program.Length > 0)
            {
                var written = drawingUp is null ? result.Program : "\n// the follow-up\n" + result.Program;
                if (drawingUp is null) await File.WriteAllTextAsync(programOut, written); else await File.AppendAllTextAsync(programOut, written);
                Console.WriteLine($"smoke: program written to {programOut}");
            }
            drew = result.Drew;
            if (!drew) break;
            var lines = result.DrawnLines(text => withVoice && audioByLine.TryGetValue(text, out var audio) ? audio : null);
            drawing = result.KeptTheDrawing && drawingUp is not null
                ? drawingUp.AddedTo(question, result.Program, lines)
                : new DrawnAnswer([question], result.Program, capture.DisplayFrame, capture.DisplayScale, capture.ScreenshotWidthInPixels, capture.ScreenshotHeightInPixels, lines);
            stage.Remember(drawing);
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        // Pieces made apart may still be arriving after the last line: they get until the workshop's limit to land.
        if (pieces && drawing is not null)
        {
            Task[] waiting;
            lock (piecesAsked) waiting = [.. piecesAsked];
            await Task.WhenAny(Task.WhenAll(waiting), Task.Delay(PieceWorkshop.Limit));
            await Task.Delay(TimeSpan.FromSeconds(3));
            Console.WriteLine($"smoke: {waiting.Length} pieces asked for, all in after {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
        }
        if (save && drawing is not null)
        {
            var recorder = new DrawingRecorder(window, stage) { RevealWhenSaved = false };
            var savingStarted = DateTime.UtcNow;
            var lastSaid = "";
            var probe = new ExportLoadProbe(Application.Current.Dispatcher);
            var saved = await recorder.SaveAsync(drawing, DrawingSaveKind.Both, progress =>
            {
                // Every tenth of the way.
                var said = progress.Fraction is { } fraction ? $"{progress.Text} {(int)(fraction * 10) * 10}%" : progress.Text;
                if (said != lastSaid) Console.WriteLine($"smoke: save: {said}");
                lastSaid = said;
                // Shown beside the drawing as a question's save is (it must stay out of the video).
                mainThread.BeginInvoke(() => stage.ShowSaving(progress));
            }, timeout.Token);
            Console.WriteLine($"smoke: export load: picture and video at {recorder.FramesPerSecond} fps, {recorder.Resolution}p: {await probe.StopAsync()}");
            stage.ShowSaved(saved.Failure is null ? "Saved" : "Couldn't save it", failed: saved.Failure is not null);
            Console.WriteLine($"smoke: saved in {(DateTime.UtcNow - savingStarted).TotalSeconds:0.0} s: picture {saved.PicturePath ?? "none"}, video {saved.VideoPath ?? "none"}"
                + (saved.Failure is { } failure ? $", failed: {failure}" : ""));
            if (saved.VideoPath is null) errors++;
            if (!await ReopenAsync(stage, recorder, saved, drawing.Frame, drawing.Scale, timeout.Token)) errors++;
            if (!await CaptureLibraryAsync()) errors++;
        }
        if (shotPath is not null && drew) await SaveShotAsync(shotPath, capture.DisplayFrame, screenCapture);
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        stage.Clear("smoke done");
        stage.Surface = null;
        return drew && errors == 0 ? 0 : 1;
    }

    /// <summary>The library's part (--save): the project just saved is listed with its thumbnail, read back as an opened file
    /// is (DrawingLibrary.ReadProject), drawn again from its recording at once, kept, and exported again as an animation,
    /// as the library's Exporter does. False when any step fails.</summary>
    private static async Task<bool> ReopenAsync(DrawStageController stage, DrawingRecorder recorder, DrawingSaved saved, PixelRect frame, double scale,
        CancellationToken cancellationToken)
    {
        if (saved.ProjectPath is not { } projectPath)
        {
            Console.WriteLine("smoke: reopen: no project was saved");
            return false;
        }
        var entry = DrawingLibrary.List(DrawingRecorder.Folder).FirstOrDefault(each => string.Equals(each.ProjectPath, projectPath, StringComparison.OrdinalIgnoreCase));
        Console.WriteLine($"smoke: library: {(entry is null ? "the drawing isn't listed" : $"\"{entry.Title}\" listed ({entry.Kinds}, thumbnail {(entry.Thumbnail?.StartsWith("data:image/jpeg", StringComparison.Ordinal) == true ? "yes" : "no")})")}");
        var project = DrawingLibrary.ReadProject(projectPath, out var problem);
        if (entry is null || project?.Recording is null)
        {
            Console.WriteLine($"smoke: reopen: the project can't be opened ({problem ?? "not listed"})");
            return false;
        }
        var drawing = project.ToDrawnAnswer(frame, scale);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Finished() => finished.TrySetResult();
        stage.Finished += Finished;
        try
        {
            stage.Clear("smoke: reopening the saved drawing");
            var started = DateTime.UtcNow;
            if (!stage.PlayRecording(drawing.Frame, drawing.Scale, project.Recording.ToJsonString(), drawing.Program))
            {
                Console.WriteLine("smoke: reopen: the recording was refused");
                return false;
            }
            stage.FinishNow();
            await Task.WhenAny(finished.Task, Task.Delay(TimeSpan.FromSeconds(15), cancellationToken));
            Console.WriteLine($"smoke: reopen: drawn again from its recording in {(DateTime.UtcNow - started).TotalSeconds:0.0} s ({drawing.Lines.Count} lines, finished {finished.Task.IsCompleted})");
            if (!finished.Task.IsCompleted) return false;
        }
        finally
        {
            stage.Finished -= Finished;
        }
        stage.Remember(drawing);
        var again = await recorder.SaveAsync(drawing, DrawingSaveKind.Animation, _ => { }, cancellationToken);
        Console.WriteLine($"smoke: reopen: exported again: animation {again.AnimationPath ?? "none"}, project {again.ProjectPath ?? "none"}"
            + (again.Failure is { } failure ? $", failed: {failure}" : ""));
        if (again.AnimationPath is null || again.ProjectPath is null) return false;
        return await LongExportAsync(recorder, drawing, cancellationToken);
    }

    /// <summary>The heaviest export (--save): the reopened drawing as a video at 60 images/s and 1440p, its memory and the
    /// UI thread's waits measured all along. False when no video is written.</summary>
    private static async Task<bool> LongExportAsync(DrawingRecorder recorder, DrawnAnswer drawing, CancellationToken cancellationToken)
    {
        var (rate, resolution) = (recorder.FramesPerSecond, recorder.Resolution);
        recorder.FramesPerSecond = 60;
        recorder.Resolution = 1440;
        var started = DateTime.UtcNow;
        var shown = new List<string>();
        var probe = new ExportLoadProbe(Application.Current.Dispatcher);
        try
        {
            var saved = await recorder.SaveAsync(drawing, DrawingSaveKind.Video, progress =>
            {
                if (shown.Count == 0 || shown[^1] != progress.Text) shown.Add(progress.Text);
            }, cancellationToken);
            var load = await probe.StopAsync();
            Console.WriteLine($"smoke: long export: video at 60 fps, 1440p in {(DateTime.UtcNow - started).TotalSeconds:0.0} s: {saved.VideoPath ?? "none"}"
                + (saved.Failure is { } failure ? $", failed: {failure}" : ""));
            Console.WriteLine($"smoke: export load: video at 60 fps, 1440p: {load}");
            Console.WriteLine($"smoke: long export: progress said {shown.Count} times: {string.Join(" | ", shown.Where((_, k) => k % Math.Max(1, shown.Count / 8) == 0 || k == shown.Count - 1))}");
            return saved.VideoPath is not null;
        }
        finally
        {
            await probe.StopAsync();
            (recorder.FramesPerSecond, recorder.Resolution) = (rate, resolution);
        }
    }

    /// <summary>Measures an export's weight while it runs: the process's private memory every 200 ms, and how long an input
    /// waits for the UI thread (a probe at input priority every 50 ms), with the full collections it caused.</summary>
    private sealed class ExportLoadProbe
    {
        private readonly DrawingExportLoad load = new();
        private readonly CancellationTokenSource stop = new();
        private readonly Task running;
        private readonly int collections = GC.CollectionCount(2);
        private string? summary;

        public ExportLoadProbe(System.Windows.Threading.Dispatcher dispatcher)
        {
            var memory = Task.Run(async () =>
            {
                using var process = System.Diagnostics.Process.GetCurrentProcess();
                while (!stop.IsCancellationRequested)
                {
                    process.Refresh();
                    lock (load) load.AddMemory(process.PrivateMemorySize64);
                    try { await Task.Delay(200, stop.Token); } catch (OperationCanceledException) { break; }
                }
            });
            var interface_ = Task.Run(async () =>
            {
                var watch = new System.Diagnostics.Stopwatch();
                while (!stop.IsCancellationRequested)
                {
                    watch.Restart();
                    await dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Input);
                    lock (load) load.AddLatency(watch.Elapsed.TotalMilliseconds);
                    try { await Task.Delay(50, stop.Token); } catch (OperationCanceledException) { break; }
                }
            });
            running = Task.WhenAll(memory, interface_);
        }

        /// <summary>Stops measuring (once) and says what was measured, in one line.</summary>
        public async Task<string> StopAsync()
        {
            if (summary is not null) return summary;
            stop.Cancel();
            await running;
            lock (load) summary = $"{load.Summary()}, {GC.CollectionCount(2) - collections} full collections";
            stop.Dispose();
            return summary;
        }

        public override string ToString() => summary ?? "still measuring";
    }

    /// <summary>The library window (--save) with the drawings just saved, drawn at 100, 125, 150 and 200 % into
    /// Videos\PleyCompanion as smoke-bibliotheque-*.png (not named as drawings are, so the library never lists them). Nothing
    /// in it is clicked: its host opens, plays and deletes nothing.</summary>
    private static async Task<bool> CaptureLibraryAsync()
    {
        var preferences = new Preferences(Path.Combine(Path.GetTempPath(), $"pley-library-smoke-{Environment.ProcessId}.json"));
        var index = new DrawingLibraryIndex(() => DrawingRecorder.Folder);
        var window = new DrawingLibraryWindow(new NoHost(), index, preferences);
        try
        {
            window.Present(null, rename: false);
            for (var waited = 0; window.ListedCount == 0 && waited < 50; waited++) await Task.Delay(100);
            await Task.Delay(400);
            await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var frame = window.Frame;
            frame.UpdateLayout();
            foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
            {
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    (int)Math.Ceiling(frame.ActualWidth * scale), (int)Math.Ceiling(frame.ActualHeight * scale),
                    96 * scale, 96 * scale, System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(frame);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                await using var file = File.Create(Path.Combine(DrawingRecorder.Folder, $"smoke-bibliotheque-{scale * 100:0}.png"));
                encoder.Save(file);
            }
            Console.WriteLine($"smoke: library window: {window.ListedCount} drawings shown, captured at 100, 125, 150 and 200 %");
            return window.ListedCount > 0;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Console.WriteLine($"smoke: library window failed ({error.GetType().Name}: {error.Message})");
            return false;
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The library's host for the smoke: it opens, plays, shows and deletes nothing.</summary>
    private sealed class NoHost : IDrawingLibraryHost
    {
        public void ShowLibrary(string? name = null, bool rename = false) { }
        public void Open(string projectPath, DrawingSaveKind? thenSave = null) { }
        public bool OpenFile(string path) => false;
        public void Reveal(string path) { }
        public bool Recycle(IReadOnlyList<string> paths) => false;
    }

    /// <summary>The voice's part for one line: it starts now and lasts as long as reading it at 2.6 words a second.</summary>
    private static async Task SpeakAsync(DrawStageController stage, int k, string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        Console.WriteLine($"smoke: voice: line {k} \"{text}\"");
        stage.LineStarted(k);
        await Task.Delay(TimeSpan.FromSeconds(Math.Max(0.8, words / 2.6)));
        stage.LineEnded(k);
    }
}
