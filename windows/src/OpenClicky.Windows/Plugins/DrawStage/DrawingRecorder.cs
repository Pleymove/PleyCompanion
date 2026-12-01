//
//  DrawingRecorder.cs
//  OpenClicky (Windows; no Swift twin yet)
//
//  Saves the drawing on the stage (IDrawingSaver) to Videos\PleyCompanion: a PNG of it as it is, an
//  MP4 of it being drawn with its voice, both, or its animation (an HTML page that plays it in any
//  browser, with its project file). Only the drawing's box is kept, on paper (the page puts paper
//  behind it while it is recorded): never the screen under the stage.
//
//  PleyCompanion: the video is made frame by frame. The drawing is drawn again from the page's
//  recording of it (no photo or 3D piece is asked for again), on the page's virtual clock: for each
//  frame, at a steady 30 a second, the lines due by then are started or ended at their times on the
//  timeline (DrawingTimeline), the page is stepped to the frame's time (frameAt), and once it says
//  the frame is on screen only the drawing's box is captured and queued for the MP4 writer. How long
//  a capture takes changes only how long the save takes, never the video: before, the page was
//  captured whole, on the real clock, as fast as the PC managed (often well under 15 a second, and
//  unevenly), and the 15 fps video repeated captures to fill the gaps, which made it judder.
//

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Plugins.DrawStage;

namespace OpenClicky.Windows.Plugins.DrawStage;

internal sealed class DrawingRecorder(DrawStageWindow window, DrawStageController stage) : IDrawingSaver
{
    /// <summary>The video's steady rate (60 is possible: twice the frames, twice as long to save). Settings › Dessins.</summary>
    public int FramesPerSecond { get; set; } = DrawingVideoRate.Default;

    /// <summary>How long a frame may take to reach the screen before it is captured anyway.</summary>
    private static readonly TimeSpan FrameWait = TimeSpan.FromSeconds(2);

    /// <summary>Where saved drawings go: Videos\PleyCompanion.</summary>
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), AppIdentity.Name);

    /// <summary>Opens Explorer on the saved file (off for the smoke command).</summary>
    public bool RevealWhenSaved { get; init; } = true;

    /// <summary>Whether an exported animation carries the voice (it can be muted in the page).</summary>
    public bool AnimationWithVoice { get; init; } = true;

    public async Task<DrawingSaved> SaveAsync(DrawnAnswer drawing, DrawingSaveKind what, Action<DrawingSaveProgress> progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Folder);
        var name = FileNameFor(drawing.Title, DateTime.Now);
        if (what == DrawingSaveKind.Animation) return await SaveAnimationAsync(drawing, name, progress);
        var picturePath = what == DrawingSaveKind.Video ? null : Path.Combine(Folder, name + ".png");
        var videoPath = what == DrawingSaveKind.Picture ? null : Path.Combine(Folder, name + ".mp4");
        // What drew it, asked before anything changes on the page: the video draws it again from this.
        var recording = videoPath is null ? null : await stage.ExportRecordingAsync(TimeSpan.FromSeconds(3));
        stage.SetRecording(true);
        var replayed = false;
        try
        {
            // The drawing's box, with paper behind it now and the buttons gone.
            var bounds = await stage.MeasureAsync(TimeSpan.FromSeconds(3));
            if (bounds is null || bounds.IsEmpty) return new DrawingSaved(null, null, "nothing is drawn");
            await Task.Delay(120, cancellationToken);
            var still = await window.CaptureAsync(png: true);
            if (still is null) return new DrawingSaved(null, null, "the stage isn't showing");
            Rectangle crop;
            using (var image = new Bitmap(new MemoryStream(still)))
            {
                crop = CropFor(bounds, image.Width, image.Height);
                if (picturePath is not null)
                {
                    using var picture = image.Clone(crop, PixelFormat.Format32bppArgb);
                    picture.Save(picturePath, ImageFormat.Png);
                    AppLog.Write($"draw: picture saved ({crop.Width}×{crop.Height})");
                }
            }
            if (videoPath is null)
            {
                if (RevealWhenSaved) Reveal(picturePath!);
                return new DrawingSaved(picturePath, null);
            }

            progress(new DrawingSaveProgress("Enregistrement de la vidéo…", 0));
            replayed = true;
            var timeline = DrawingTimeline.Of(drawing.Lines);
            var voice = timeline.Lines.Select((line, k) => (line.Start, drawing.Lines[k].Audio))
                .Where(each => each.Audio is { Length: > 0 }).Select(each => (each.Start, each.Audio!)).ToList();
            var video = new DrawingVideoWriter(videoPath, crop, FramesPerSecond, voice, timeline.FrameCount(FramesPerSecond) / (double)FramesPerSecond,
                cancellationToken);
            var clock = Stopwatch.StartNew();
            RecordStats stats;
            try
            {
                stats = await RecordFramesAsync(drawing, recording, timeline, bounds, video,
                    done => progress(new DrawingSaveProgress("Enregistrement de la vidéo…", done)), cancellationToken);
            }
            catch (Exception error)
            {
                // Whatever stopped the recording, the writer's queue is closed and its thread ends (the MP4 is let go).
                var writerError = await CloseAsync(video);
                if (error is OperationCanceledException) TryDelete(videoPath);
                // The writer stopped first: its own error says why.
                if (error is ChannelClosedException && writerError is not null) ExceptionDispatchInfo.Throw(writerError);
                throw;
            }
            progress(new DrawingSaveProgress("Finalisation de la vidéo…", 1));
            await video.FinishAsync();
            AppLog.Write($"draw: video recorded frame by frame in {clock.Elapsed.TotalSeconds:0.0} s: {video.Written} frames at {FramesPerSecond} fps "
                + $"({timeline.End:0.0} s, {voice.Count} lines of voice), from {(stats.FromRecording ? "the recording" : "the program")}, "
                + $"{stats.BoxCaptures} box captures, {stats.WholeCaptures} whole, {stats.Repeated} repeated, {stats.Late} late, {stats.Extra} after the timeline, "
                + $"capture {stats.CaptureMilliseconds / Math.Max(1, stats.BoxCaptures + stats.WholeCaptures):0} ms on average");
            AppLog.Write($"draw: video saved ({new FileInfo(videoPath).Length / 1024} KB)");
            if (RevealWhenSaved) Reveal(videoPath);
            return new DrawingSaved(picturePath, videoPath);
        }
        catch (Exception error) when (error is not OperationCanceledException && picturePath is not null && File.Exists(picturePath))
        {
            AppLog.Write($"draw: the video could not be made ({error.GetType().Name}: {error.Message})");
            try { if (videoPath is not null) File.Delete(videoPath); } catch (IOException) { }
            if (RevealWhenSaved) Reveal(picturePath);
            return new DrawingSaved(picturePath, null);
        }
        catch (Exception error) when (error is not OperationCanceledException && videoPath is not null)
        {
            AppLog.Write($"draw: the video could not be made ({error.GetType().Name}: {error.Message})");
            try { File.Delete(videoPath); } catch (IOException) { }
            return new DrawingSaved(null, null, "the video couldn't be made");
        }
        finally
        {
            stage.SetRecording(false);
            // The replay drew it again from the start: it is the same drawing, kept for follow-ups and saving.
            if (replayed && !cancellationToken.IsCancellationRequested) stage.Remember(drawing);
        }
    }

    /// <summary>Closes the writer's queue and waits for its thread; its error, if it had one.</summary>
    private static async Task<Exception?> CloseAsync(DrawingVideoWriter video)
    {
        try
        {
            await video.FinishAsync();
            return null;
        }
        catch (Exception error)
        {
            return error;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private sealed class RecordStats
    {
        public bool FromRecording;
        public int BoxCaptures, WholeCaptures, Repeated, Late, Extra;
        public double CaptureMilliseconds;
    }

    /// <summary>Draws <paramref name="drawing"/> again where it is (from <paramref name="recording"/>, else by running its
    /// program again) on the page's virtual clock and queues each frame for <paramref name="video"/>. <paramref name="done"/>
    /// hears how far through it is (0 to 1).</summary>
    private async Task<RecordStats> RecordFramesAsync(DrawnAnswer drawing, string? recording, DrawingTimeline timeline, DrawStageBounds bounds,
        DrawingVideoWriter video, Action<double> done, CancellationToken cancellationToken)
    {
        var stats = new RecordStats();
        var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Ran(int lines) => ran.TrySetResult();
        var finished = false;
        void Finished() => finished = true;
        stage.ProgramRan += Ran;
        stage.Finished += Finished;
        try
        {
            stats.FromRecording = recording is not null
                && stage.PlayRecording(drawing.Frame, drawing.Scale, recording, drawing.Program, keepPlace: true, frames: true);
            if (!stats.FromRecording)
            {
                stage.Begin(drawing.Frame, drawing.Scale, drawing.CanvasWidth, drawing.CanvasHeight, DrawStagePace.Speech, keepPlace: true, frames: true);
                stage.Feed(drawing.Program, done: true);
            }
            // Every statement runs (or every recorded one is laid out) before the first frame: each frame then only draws.
            await Task.WhenAny(ran.Task, Task.Delay(TimeSpan.FromSeconds(20), cancellationToken));
            if (!ran.Task.IsCompleted) AppLog.Write("draw: the drawing took long to get ready; recording anyway");

            var count = timeline.FrameCount(FramesPerSecond);
            var cues = timeline.Cues;
            var next = 0;
            var boxCapture = true;
            var lastShown = -1.0;
            var capture = new Stopwatch();
            // The timeline ends with the last line and its tail, but the pen may still be drawing then (a short line with
            // many marks): the video goes on until the page says the drawing is finished, then the tail, at most 10 s more.
            var tail = (int)Math.Ceiling(DrawingTimeline.Tail * FramesPerSecond);
            var most = count + 10 * FramesPerSecond;
            int? finishedAt = null;
            for (var n = 0; ; n++)
            {
                if (n >= count && (finishedAt is { } at ? n >= at + tail : n >= most)) break;
                cancellationToken.ThrowIfCancellationRequested();
                var t = n / (double)FramesPerSecond;
                for (; next < cues.Count && cues[next].At <= t; next++)
                {
                    var cue = cues[next];
                    if (cue.Starts) stage.LineStarted(cue.Line, cue.At);
                    else stage.LineEnded(cue.Line, cue.At);
                }
                if (!await stage.FrameAtAsync(t, FrameWait, cancellationToken)) stats.Late++;
                if (finished && finishedAt is null) finishedAt = n;

                byte[]? image = null;
                var whole = false;
                capture.Restart();
                if (boxCapture)
                {
                    try
                    {
                        image = await window.CaptureBoxAsync(bounds);
                    }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        AppLog.Write($"draw: the box can't be captured alone ({error.GetType().Name}); capturing the whole page");
                    }
                    if (image is null) boxCapture = false;
                    else { whole = true; stats.BoxCaptures++; }
                }
                if (image is null)
                {
                    image = await window.CaptureAsync(png: false);
                    if (image is not null) stats.WholeCaptures++;
                }
                stats.CaptureMilliseconds += capture.Elapsed.TotalMilliseconds;
                if (image is null) stats.Repeated++;
                await video.AddAsync(image, whole, cancellationToken);
                var fraction = Math.Min(1, (n + 1) / (double)count);
                if (fraction - lastShown >= 0.01) { lastShown = fraction; done(fraction); }
            }
            stats.Extra = Math.Max(0, video.Queued - count);
            if (finishedAt is null) AppLog.Write("draw: the drawing didn't say it had finished; the video stops 10 s after its last line");
            return stats;
        }
        finally
        {
            stage.ProgramRan -= Ran;
            stage.Finished -= Finished;
            stage.RealClock();
        }
    }

    /// <summary>The drawing's animation: one HTML page that plays it in any browser, offline (its recording, its timeline,
    /// its voice, the stage's own code; never the program or the screen), and its project file (.pleydessin), to open it
    /// again later. Nothing on the stage changes.</summary>
    private async Task<DrawingSaved> SaveAnimationAsync(DrawnAnswer drawing, string name, Action<DrawingSaveProgress> progress)
    {
        var recording = await stage.ExportRecordingAsync(TimeSpan.FromSeconds(5));
        if (recording is null) return new DrawingSaved(null, null, "the drawing's recording isn't available");
        var htmlPath = Path.Combine(Folder, name + DrawingAnimationExport.Extension);
        var projectPath = Path.Combine(Folder, name + DrawingProject.Extension);
        progress(new DrawingSaveProgress("Création de l’animation…", 0.3));
        var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "DrawStage");
        await Task.Run(() =>
        {
            var assets = DrawingExportAssets.Load(file => File.ReadAllText(Path.Combine(folder, file.Replace('/', Path.DirectorySeparatorChar))));
            File.WriteAllText(htmlPath, DrawingAnimationExport.Build(assets, drawing.Title, recording, drawing.Lines, AnimationWithVoice));
            File.WriteAllText(projectPath, DrawingProject.Of(drawing, recording).ToJson($"{AppIdentity.Name} {AppBundleConfiguration.ShortVersionString}", DateTimeOffset.UtcNow));
        });
        AppLog.Write($"draw: animation saved ({new FileInfo(htmlPath).Length / 1024} KB, project {new FileInfo(projectPath).Length / 1024} KB)");
        if (RevealWhenSaved) Reveal(htmlPath);
        return new DrawingSaved(null, null, AnimationPath: htmlPath, ProjectPath: projectPath);
    }

    /// <summary>The drawing's box (page pixels) in the captured image's pixels, with even sides for the video.</summary>
    internal static Rectangle CropFor(DrawStageBounds bounds, int imageWidth, int imageHeight)
    {
        var sx = imageWidth / bounds.PageWidth;
        var sy = imageHeight / bounds.PageHeight;
        var left = Math.Clamp((int)Math.Floor(bounds.X * sx), 0, imageWidth - 2);
        var top = Math.Clamp((int)Math.Floor(bounds.Y * sy), 0, imageHeight - 2);
        var width = Math.Clamp((int)Math.Ceiling(bounds.Width * sx), 2, imageWidth - left) & ~1;
        var height = Math.Clamp((int)Math.Ceiling(bounds.Height * sy), 2, imageHeight - top) & ~1;
        return new Rectangle(left, top, width, height);
    }

    /// <summary>"Inside a jet engine 2026-11-02 15.30": the title without characters a file name can't hold.</summary>
    internal static string FileNameFor(string title, DateTime when)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(title.Select(c => invalid.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray());
        clean = string.Join(' ', clean.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (clean.Length > 60) clean = clean[..60].TrimEnd('.', ' ');
        if (clean.Length == 0) clean = "Dessin";
        return $"{clean} {when:yyyy-MM-dd HH.mm.ss}";
    }

    /// <summary>The saved file, selected in the Explorer window already on Videos\PleyCompanion when there is one (a second
    /// save doesn't open a second window).</summary>
    private static void Reveal(string path)
    {
        if (!Platform.ExplorerReveal.Select(path)) AppLog.Write("draw: could not show the saved file");
    }
}
