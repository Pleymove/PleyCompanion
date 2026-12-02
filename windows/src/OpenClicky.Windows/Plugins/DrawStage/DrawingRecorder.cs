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
using System.Runtime.InteropServices;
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

    /// <summary>Whether an exported animation carries the voice (it can be muted in the page). Settings › Dessins.</summary>
    public bool AnimationWithVoice { get; set; } = true;

    /// <summary>Whether a video carries the drawing's voice. Settings › Dessins.</summary>
    public bool VideoWithVoice { get; set; } = true;

    /// <summary>The largest video, as its height (720, 1080 or 1440). Settings › Dessins.</summary>
    public int Resolution { get; set; } = DrawingVideoQuality.DefaultResolution;

    /// <summary>A drawing was saved (the library lists it again).</summary>
    public event Action? Saved;

    public async Task<DrawingSaved> SaveAsync(DrawnAnswer drawing, DrawingSaveKind what, Action<DrawingSaveProgress> progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Folder);
        var name = FileNameFor(drawing.Title, DateTime.Now);
        DrawingSaved saved;
        try
        {
            saved = what == DrawingSaveKind.Animation
                ? await SaveAnimationAsync(drawing, name, progress, cancellationToken)
                : await SaveMediaAsync(drawing, name, what, progress, cancellationToken);
        }
        finally
        {
            Saved?.Invoke();
        }
        return saved;
    }

    /// <summary>A picture of the drawing, a video of it drawn again with its voice, or both, and its project (to open it again
    /// from the library).</summary>
    private async Task<DrawingSaved> SaveMediaAsync(DrawnAnswer drawing, string name, DrawingSaveKind what, Action<DrawingSaveProgress> progress,
        CancellationToken cancellationToken)
    {
        var picturePath = what == DrawingSaveKind.Video ? null : Path.Combine(Folder, name + ".png");
        var videoPath = what == DrawingSaveKind.Picture ? null : Path.Combine(Folder, name + ".mp4");
        // What drew it, asked before anything changes on the page: the video draws it again from this, and the project keeps it.
        var recording = await stage.ExportRecordingAsync(TimeSpan.FromSeconds(3));
        string? thumbnail = null;
        stage.SetRecording(true);
        var replayed = false;
        RecordStats? replay = null;
        try
        {
            // The drawing's box, with paper behind it now and the buttons gone.
            var bounds = await stage.MeasureAsync(TimeSpan.FromSeconds(3));
            if (bounds is null || bounds.IsEmpty) return new DrawingSaved(null, null, "rien n’est dessiné");
            await Task.Delay(120, cancellationToken);
            var still = await window.CaptureAsync(png: true);
            if (still is null) return new DrawingSaved(null, null, "la scène de dessin n’est pas affichée");
            Rectangle crop;
            using (var image = new Bitmap(new MemoryStream(still)))
            {
                crop = CropFor(bounds, image.Width, image.Height);
                thumbnail = Thumbnail(image, crop);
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
                return new DrawingSaved(picturePath, null, ProjectPath: await WriteProjectAsync(drawing, name, recording, thumbnail));
            }

            // How it will be made, said first (the settings' and the library's « Qualité des vidéos »).
            progress(new DrawingSaveProgress($"Vidéo {DrawingVideoQuality.Summary(FramesPerSecond, Resolution, VideoWithVoice)}…", 0));
            replayed = true;
            var timeline = DrawingTimeline.Of(drawing.Lines);
            List<(double At, byte[] Audio)> voice = !VideoWithVoice ? [] : timeline.Lines.Select((line, k) => (line.Start, drawing.Lines[k].Audio))
                .Where(each => each.Audio is { Length: > 0 }).Select(each => (each.Start, each.Audio!)).ToList();
            var video = new DrawingVideoWriter(videoPath, crop, FramesPerSecond, voice, timeline.FrameCount(FramesPerSecond) / (double)FramesPerSecond,
                cancellationToken, Resolution);
            var clock = Stopwatch.StartNew();
            var stats = new RecordStats();
            replay = stats;
            try
            {
                await RecordFramesAsync(drawing, recording, timeline, bounds, video, stats,
                    done => progress(new DrawingSaveProgress(DrawingExportProgress.Text("Enregistrement de la vidéo…", clock.Elapsed, done), done)),
                    cancellationToken);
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
            progress(new DrawingSaveProgress("Finalisation de la vidéo…", DrawingExportProgress.Recorded));
            await video.FinishAsync();
            AppLog.Write($"draw: video recorded frame by frame in {clock.Elapsed.TotalSeconds:0.0} s: {video.Written} frames at {FramesPerSecond} fps "
                + $"({timeline.End:0.0} s, {voice.Count} lines of voice), from {(stats.FromRecording ? "the recording" : "the program")}, "
                + $"{stats.BoxCaptures} box captures, {stats.WholeCaptures} whole, {stats.Repeated} repeated, {stats.Late} late, {stats.Extra} after the timeline, "
                + $"capture {stats.CaptureMilliseconds / Math.Max(1, stats.BoxCaptures + stats.WholeCaptures):0} ms on average");
            AppLog.Write($"draw: video saved ({new FileInfo(videoPath).Length / 1024} KB, {video.Width}×{video.Height})");
            var projectPath = await WriteProjectAsync(drawing, name, recording, thumbnail);
            if (RevealWhenSaved) Reveal(videoPath);
            return new DrawingSaved(picturePath, videoPath, ProjectPath: projectPath);
        }
        catch (Exception error) when (error is not OperationCanceledException && picturePath is not null && File.Exists(picturePath))
        {
            AppLog.Write($"draw: the video could not be made ({error.GetType().Name}: {error.Message})");
            try { if (videoPath is not null) File.Delete(videoPath); } catch (IOException) { }
            if (RevealWhenSaved) Reveal(picturePath);
            return new DrawingSaved(picturePath, null, ProjectPath: await WriteProjectAsync(drawing, name, recording, thumbnail));
        }
        catch (Exception error) when (error is not OperationCanceledException && videoPath is not null)
        {
            AppLog.Write($"draw: the video could not be made ({error.GetType().Name}: {error.Message})");
            try { File.Delete(videoPath); } catch (IOException) { }
            return new DrawingSaved(null, null, "la vidéo n’a pas pu être créée");
        }
        finally
        {
            stage.SetRecording(false);
            // The replay drew it again from the start: it is the same drawing, kept for follow-ups and saving. A save stopped
            // with its Annuler button leaves the drawing up: it is finished at once and kept the same way (esc or a new
            // question has taken it away already). Only while the stage still shows this replay: a drawing opened or asked
            // for meanwhile is another one, left as it is.
            var ours = replayed && stage.IsShowing && replay?.Shown == stage.Showing;
            if (ours && cancellationToken.IsCancellationRequested) stage.FinishNow();
            if (ours) stage.Remember(drawing);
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
        /// <summary>The stage's <see cref="DrawStageController.Showing"/> once the replay started on it; null before.</summary>
        public int? Shown;
        public int BoxCaptures, WholeCaptures, Repeated, Late, Extra;
        public double CaptureMilliseconds;
    }

    /// <summary>Draws <paramref name="drawing"/> again where it is (from <paramref name="recording"/>, else by running its
    /// program again) on the page's virtual clock and queues each frame for <paramref name="video"/>. <paramref name="done"/>
    /// hears how far through it is (0 to 1).</summary>
    private async Task RecordFramesAsync(DrawnAnswer drawing, string? recording, DrawingTimeline timeline, DrawStageBounds bounds,
        DrawingVideoWriter video, RecordStats stats, Action<double> done, CancellationToken cancellationToken)
    {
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
            stats.Shown = stage.Showing;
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
                // Only forward, and never the end while frames are still recorded (the drawing may not have finished).
                var fraction = DrawingExportProgress.VideoFraction(n + 1, count, finishedAt, tail, most);
                if (fraction - lastShown >= 0.01) { lastShown = fraction; done(fraction); }
            }
            stats.Extra = Math.Max(0, video.Queued - count);
            if (finishedAt is null) AppLog.Write("draw: the drawing didn't say it had finished; the video stops 10 s after its last line");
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
    /// again later. The page shows paper behind the drawing for a moment, for its thumbnail.</summary>
    private async Task<DrawingSaved> SaveAnimationAsync(DrawnAnswer drawing, string name, Action<DrawingSaveProgress> progress,
        CancellationToken cancellationToken)
    {
        var recording = await stage.ExportRecordingAsync(TimeSpan.FromSeconds(5));
        if (recording is null) return new DrawingSaved(null, null, "l’enregistrement du dessin n’est pas disponible");
        var htmlPath = Path.Combine(Folder, name + DrawingAnimationExport.Extension);
        progress(new DrawingSaveProgress("Création de l’animation…", 0.2));
        var thumbnail = await CaptureThumbnailAsync(cancellationToken);
        progress(new DrawingSaveProgress("Création de l’animation…", 0.4));
        var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "DrawStage");
        var withVoice = AnimationWithVoice;
        await Task.Run(() =>
        {
            var assets = DrawingExportAssets.Load(file => File.ReadAllText(Path.Combine(folder, file.Replace('/', Path.DirectorySeparatorChar))));
            File.WriteAllText(htmlPath, DrawingAnimationExport.Build(assets, drawing.Title, recording, drawing.Lines, withVoice));
        }, cancellationToken);
        progress(new DrawingSaveProgress("Création de l’animation…", 0.8));
        var projectPath = await WriteProjectAsync(drawing, name, recording, thumbnail);
        AppLog.Write($"draw: animation saved ({new FileInfo(htmlPath).Length / 1024} KB, voice {withVoice}, project {(projectPath is null ? "not written" : "written")})");
        if (RevealWhenSaved) Reveal(htmlPath);
        return new DrawingSaved(null, null, AnimationPath: htmlPath, ProjectPath: projectPath);
    }

    /// <summary>The drawing's project beside its other files (DrawingProject: its lines and voice, program, recording and
    /// thumbnail), written off the UI thread; null when there is no recording or it can't be written (the save still counts).</summary>
    private static async Task<string?> WriteProjectAsync(DrawnAnswer drawing, string name, string? recording, string? thumbnail)
    {
        if (recording is null) return null;
        var path = Path.Combine(Folder, name + DrawingProject.Extension);
        try
        {
            await Task.Run(() => File.WriteAllText(path, (DrawingProject.Of(drawing, recording) with { Thumbnail = thumbnail })
                .ToJson($"{AppIdentity.Name} {AppBundleConfiguration.ShortVersionString}", DateTimeOffset.UtcNow)));
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"draw: the drawing's project couldn't be written ({error.GetType().Name})");
            return null;
        }
    }

    /// <summary>A thumbnail of the drawing as it is, on paper (the page shows it, without its buttons, for a moment).</summary>
    private async Task<string?> CaptureThumbnailAsync(CancellationToken cancellationToken)
    {
        stage.SetRecording(true);
        try
        {
            var bounds = await stage.MeasureAsync(TimeSpan.FromSeconds(3));
            if (bounds is null || bounds.IsEmpty) return null;
            await Task.Delay(120, cancellationToken);
            var still = await window.CaptureAsync(png: false);
            if (still is null) return null;
            using var image = new Bitmap(new MemoryStream(still));
            return Thumbnail(image, CropFor(bounds, image.Width, image.Height));
        }
        catch (Exception error) when (error is ArgumentException or ExternalException)
        {
            return null;
        }
        finally
        {
            stage.SetRecording(false);
        }
    }

    /// <summary>The drawing's box in <paramref name="image"/>, at most 480 × 320, as a JPEG data URL (DrawingProject.Thumbnail).</summary>
    internal static string? Thumbnail(Bitmap image, Rectangle crop)
    {
        try
        {
            var scale = Math.Min(1, Math.Min(480.0 / crop.Width, 320.0 / crop.Height));
            var width = Math.Max(1, (int)Math.Round(crop.Width * scale));
            var height = Math.Max(1, (int)Math.Round(crop.Height * scale));
            using var small = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            using (var graphics = Graphics.FromImage(small))
            {
                graphics.Clear(Color.FromArgb(0xF4, 0xEF, 0xE6));
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                graphics.DrawImage(image, new Rectangle(0, 0, width, height), crop, GraphicsUnit.Pixel);
            }
            using var stream = new MemoryStream();
            var jpeg = ImageCodecInfo.GetImageEncoders().First(codec => codec.FormatID == ImageFormat.Jpeg.Guid);
            using var parameters = new EncoderParameters(1);
            parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 82L);
            small.Save(stream, jpeg, parameters);
            return DrawingProject.CleanThumbnail("data:image/jpeg;base64," + Convert.ToBase64String(stream.ToArray()));
        }
        catch (Exception error) when (error is ArgumentException or ExternalException or InvalidOperationException)
        {
            return null;
        }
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

    /// <summary>"Inside a jet engine 2026-11-02 15.30.00": the title without characters a file name can't hold.</summary>
    internal static string FileNameFor(string title, DateTime when) => DrawingLibrary.FileNameFor(title, when);

    /// <summary>The saved file, selected in the Explorer window already on Videos\PleyCompanion when there is one (a second
    /// save doesn't open a second window).</summary>
    private static void Reveal(string path)
    {
        if (!Platform.ExplorerReveal.Select(path)) AppLog.Write("draw: could not show the saved file");
    }
}
