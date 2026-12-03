//
//  AnnotationFollowProbe.cs
//  PleyCompanion 0.13 (annotation contextuelle, lot A2)
//
//  `--pley-smoke-annotation-follow <folder>`: the real tracking chain (AnnotationTracking in Core, UiaAnchorTracker over
//  UI Automation and Win32) against real windows on the Windows desktop, with no screenshot and no remote call used for
//  the tracking itself.
//
//  1. A WPF window of this process (a scrolling list of buttons): a mark on one button and a zone over three rows, then
//     scrolling, resizing, moving, scrolling out of sight, covering with another window, minimizing and closing. These
//     checks fail the run.
//  2. Notepad and a local page in Microsoft Edge, when the runner has them: moving, scrolling, minimizing, closing.
//     Reported in results.txt, they do not fail the run (third-party windows on a hosted desktop are not deterministic).
//
//  A see-through stand-in for the drawing stage (a violet outline per anchor, moved by the very anchorsMoved messages the
//  page receives) stays on top during the whole scenario, which also proves the anchors are found beneath PleyCompanion's
//  own click-through overlay. Frames of the screen are saved every 100 ms for the demonstration video (frames/), and paused
//  while CPU is measured. Writes results.txt and metrics.json.
//

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using OpenClicky.Core.Annotations;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.ScreenUnderstanding;
using OpenClicky.Windows.Platform;
using Drawing = System.Drawing;
using Shapes = System.Windows.Shapes;

namespace OpenClicky.Windows.Annotations;

internal static class AnnotationFollowProbe
{
    internal const string Argument = "--pley-smoke-annotation-follow";
    private static readonly Color Violet = Color.FromRgb(0x8B, 0x5C, 0xF6);
    private static readonly Color Graphite = Color.FromRgb(0x1C, 0x1C, 0x21);

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        try { return RunOnDesktop(folder); }
        catch (Exception e) { File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString()); return 1; }
    }

    /// <summary>The last state and rectangle (screenshot pixels) the page would hold for each anchor.</summary>
    private sealed class Page
    {
        private readonly object gate = new();
        private readonly Dictionary<string, (string State, ScreenRect? Rect)> anchors = new();
        public int Messages;
        public event Action<string, string, ScreenRect?>? Changed;

        public void Seed(string id, ScreenRect rect)
        {
            lock (gate) anchors[id] = ("visible", rect);
            Changed?.Invoke(id, "visible", rect);
        }

        public void Receive(string json)
        {
            var message = JsonNode.Parse(json)!.AsObject();
            if ((string?)message["type"] != "anchorsMoved") return;
            Interlocked.Increment(ref Messages);
            foreach (var node in message["anchors"]!.AsArray())
            {
                var id = (string)node!["id"]!;
                var state = (string)node["state"]!;
                ScreenRect? rect = node["x"] is null ? null : new ScreenRect((double)node["x"]!, (double)node["y"]!, (double)node["w"]!, (double)node["h"]!);
                lock (gate) anchors[id] = (state, rect ?? (anchors.TryGetValue(id, out var before) ? before.Rect : null));
                Changed?.Invoke(id, state, rect);
            }
        }

        public (string State, ScreenRect? Rect) this[string id]
        {
            get { lock (gate) return anchors.TryGetValue(id, out var value) ? value : ("none", null); }
        }
    }

    private static int RunOnDesktop(string folder)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var results = new List<string>();
        var failures = new List<string>();
        var soft = new List<string>();
        var latencies = new List<long>();
        var logs = new ConcurrentQueue<string>();
        var metrics = new JsonObject();
        var exitCode = 1;

        app.Startup += async (_, _) =>
        {
            using var screens = new Screens();
            var fingerprintsOn = false;
            using var tracker = new UiaAnchorTracker(allowOwnProcess: true, fingerprints: () => fingerprintsOn);
            var primary = screens.Primary() ?? screens.All().First();
            var frame = primary.Bounds;
            var scale = primary.Scale;
            // The "screenshot" is the primary screen at its own size: capture pixels are screen pixels.
            var capture = new CompanionScreenCapture([], "image/jpeg", "screen", true, (int)primary.BoundsInDips.Width, (int)primary.BoundsInDips.Height,
                frame, scale, primary.DeviceName, frame.Width, frame.Height);
            var page = new Page();
            var recorder = new Recorder(Path.Combine(folder, "frames"), frame);
            var stand = StageStandIn(primary, page);
            results.Add($"screen {frame.Width} × {frame.Height} px at {scale * 100:0} %, {Environment.ProcessorCount} processors");

            ScreenRect Local(ScreenRect global) => new(global.X - frame.Left, global.Y - frame.Top, global.Width, global.Height);

            async Task<bool> Expect(string label, string id, Func<string, ScreenRect?, bool> ok, List<string> sink, int timeoutMs = 2500)
            {
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < timeoutMs)
                {
                    var (state, rect) = page[id];
                    if (ok(state, rect))
                    {
                        results.Add($"OK     {label} ({clock.ElapsedMilliseconds} ms)");
                        latencies.Add(clock.ElapsedMilliseconds);
                        return true;
                    }
                    await Task.Delay(15);
                }
                var (lastState, lastRect) = page[id];
                var failure = $"{label}: {lastState} {Describe(lastRect)}";
                results.Add($"ÉCHEC  {failure}");
                sink.Add(failure);
                return false;
            }

            AnnotationTracking NewTracking() => new(capture, tracker, page.Receive, logs.Enqueue, () => true, () => ScreenPrivacySettings.Default);

            try
            {
                stand.Show();
                recorder.Start();

                // ---------------------------------------------------------------- 1. a WPF window of this process
                var (target, list, button) = TargetWindow(primary);
                target.Show();
                target.Activate();
                await Task.Delay(900);
                var buttonAtStart = Local(RectOf(button));
                var listAtStart = Local(RectOf(list));
                var mark = Inset(buttonAtStart, 12, 6);
                var zone = new ScreenRect(listAtStart.X + 12, listAtStart.Y + 6, Math.Min(380 * scale, listAtStart.Width - 40), 120 * scale);
                var tracking = NewTracking();
                var attachClock = Stopwatch.StartNew();
                await tracking.AttachAsync("bouton", mark);
                await tracking.AttachAsync("zone", zone);
                metrics["attachMs"] = attachClock.ElapsedMilliseconds;
                page.Seed("bouton", mark);
                page.Seed("zone", zone);
                if (tracking.Count != 2) failures.Add($"only {tracking.Count} of 2 anchors attached (beneath the stage stand-in)");
                results.Add($"attached {tracking.Count}/2 anchors beneath the see-through stand-in in {attachClock.ElapsedMilliseconds} ms");
                await Task.Delay(700);

                ScreenRect MarkNow() => Translate(mark, Local(RectOf(button)), buttonAtStart);
                ScreenRect ZoneNow() => Translate(zone, Local(RectOf(list)), listAtStart);

                await Animate(list.VerticalOffset, 120, value => list.ScrollToVerticalOffset(value), 900);
                await Expect("list scrolled by 120: the mark follows its button", "bouton", (s, r) => s == "visible" && Near(r, MarkNow()), failures);
                await Expect("list scrolled: the zone over the list's content hides", "zone", (s, _) => s == "hidden", failures);
                await Task.Delay(500);
                await Animate(list.VerticalOffset, 0, value => list.ScrollToVerticalOffset(value), 900);
                await Expect("scrolled back: the mark is back", "bouton", (s, r) => s == "visible" && Near(r, mark), failures);
                await Expect("scrolled back: the zone shows again", "zone", (s, r) => s == "visible" && Near(r, zone), failures);
                await Task.Delay(500);

                var width = target.Width;
                await Animate(width, width + 150, value => target.Width = value, 700);
                await Expect("window widened: the mark keeps its button", "bouton", (s, r) => s == "visible" && Near(r, MarkNow()), failures);
                await Expect("window widened: the zone (its list was resized) hides", "zone", (s, _) => s == "hidden", failures);
                await Animate(target.Width, width, value => target.Width = value, 700);
                await Expect("window restored: the zone shows again", "zone", (s, r) => s == "visible" && Near(r, zone), failures);
                await Task.Delay(500);

                var (left, top) = (target.Left, target.Top);
                await Animate(0, 1, t => { target.Left = left + 150 * t; target.Top = top + 80 * t; }, 1200);
                await Expect("window moved: the mark follows", "bouton", (s, r) => s == "visible" && Near(r, MarkNow()), failures);
                await Expect("window moved: the zone follows", "zone", (s, r) => s == "visible" && Near(r, ZoneNow()), failures);
                await Task.Delay(500);

                await Animate(0, 1600, value => list.ScrollToVerticalOffset(value), 900);
                await Expect("button scrolled out of sight: the mark hides", "bouton", (s, _) => s == "hidden", failures);
                await Animate(list.VerticalOffset, 0, value => list.ScrollToVerticalOffset(value), 900);
                await Expect("button back in sight: the mark shows again", "bouton", (s, r) => s == "visible" && Near(r, MarkNow()), failures);
                await Task.Delay(500);

                var buttonNow = RectOf(button);
                var cover = new Window
                {
                    Title = "Fenêtre devant", WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = (buttonNow.X - 40) / scale, Top = (buttonNow.Y - 40) / scale, Width = 420, Height = 200,
                    Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x33)),
                    Content = new TextBlock { Text = "Une autre fenêtre passe devant", Foreground = Brushes.White, Margin = new Thickness(20), FontSize = 16 },
                };
                cover.Show();
                await Expect("another window covers the button: the mark hides", "bouton", (s, _) => s == "hidden", failures);
                await Task.Delay(400);
                cover.Close();
                await Expect("the window is closed: the mark shows again", "bouton", (s, r) => s == "visible" && Near(r, MarkNow()), failures);
                await Task.Delay(400);

                target.WindowState = WindowState.Minimized;
                await Expect("window minimized: the mark hides", "bouton", (s, _) => s == "hidden", failures);
                await Task.Delay(400);
                target.WindowState = WindowState.Normal;
                target.Activate();
                await Expect("window restored: the mark is back in place", "bouton", (s, r) => s == "visible" && Near(r, MarkNow()), failures);

                // CPU, without frames being saved: at rest (the slow reading rate), then while the window keeps moving.
                recorder.Pause();
                await Task.Delay(2000);
                var messagesBefore = page.Messages;
                var rest = await MeasureCpu(TimeSpan.FromSeconds(6), () => Task.CompletedTask);
                var restMessages = page.Messages - messagesBefore;
                var (movingLeft, movingTop) = (target.Left, target.Top);
                var moving = await MeasureCpu(TimeSpan.FromSeconds(4), () => Animate(0, 1, t =>
                {
                    target.Left = movingLeft + 120 * Math.Sin(t * Math.PI * 4);
                    target.Top = movingTop + 40 * Math.Sin(t * Math.PI * 2);
                }, 4000));
                var readings = await TimeReadings(tracker, RectOf(button));
                recorder.Resume();
                metrics["cpuAtRestPercent"] = Math.Round(rest, 2);
                metrics["messagesAtRest"] = restMessages;
                metrics["cpuWhileMovingPercent"] = Math.Round(moving, 2);
                metrics["readingMsP50"] = readings.P50;
                metrics["readingMsP95"] = readings.P95;
                results.Add($"CPU of the whole process: {rest:F2} % at rest with 2 anchors followed ({restMessages} messages), {moving:F2} % while the window moves (WPF drawing included)");
                results.Add($"one UI Automation reading of a followed element: p50 {readings.P50:F2} ms, p95 {readings.P95:F2} ms");
                if (restMessages != 0) failures.Add($"{restMessages} messages sent while nothing moved");
                if (rest > 2.0) failures.Add($"CPU at rest {rest:F2} % (more than 2 %)");

                target.Close();
                await Expect("window closed: the mark is dropped", "bouton", (s, _) => s == "lost", failures);
                await Expect("window closed: the zone is dropped", "zone", (s, _) => s == "lost", failures);
                await Task.Delay(400);
                if (tracking.Count != 0) failures.Add($"{tracking.Count} anchors still followed after their window closed");
                tracking.Dispose();
                metrics["workingSetMb"] = Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1048576.0, 1);

                // ---------------------------------------------------------------- 1b. a window with nothing to follow
                // Only painted shapes, no UI Automation element and no scrolling area under the anchor: the marks follow the
                // window as a whole, and any input that may change its content (here the wheel) hides them for good.
                var (painted, canvas) = PaintedWindow(primary);
                painted.Show();
                painted.Activate();
                await Task.Delay(800);
                var paintedAtStart = Local(RectOf(canvas));
                var blindMark = new ScreenRect(paintedAtStart.X + 150 * scale, paintedAtStart.Y + 40 * scale, 90 * scale, 40 * scale);
                var blindTracking = NewTracking();
                await blindTracking.AttachAsync("aveugle", blindMark);
                page.Seed("aveugle", blindMark);
                if (blindTracking.Count != 1) failures.Add("the painted window's anchor was not attached");
                await Task.Delay(500);
                var (paintedLeft, paintedTop) = (painted.Left, painted.Top);
                await Animate(0, 1, t => { painted.Left = paintedLeft + 100 * t; painted.Top = paintedTop + 50 * t; }, 900);
                await Expect("window without elements moved: the mark follows the window", "aveugle",
                    (s, r) => s == "visible" && Near(r, Translate(blindMark, Local(RectOf(canvas)), paintedAtStart)), failures);
                await Task.Delay(400);
                var canvasNow = RectOf(canvas);
                SetCursorPos((int)(canvasNow.X + canvasNow.Width / 2), (int)(canvasNow.Y + canvasNow.Height / 2));
                mouse_event(MOUSEEVENTF_WHEEL, 0, 0, -120, UIntPtr.Zero);
                await Expect("wheel over a window without elements: the mark hides (its content may have moved)", "aveugle", (s, _) => s == "hidden", failures);
                await Task.Delay(400);
                painted.Close();
                await Expect("window without elements closed: the mark is dropped", "aveugle", (s, _) => s == "lost", failures);
                blindTracking.Dispose();

                // ---------------------------------------------------------------- 1c. option B: the area read again after an input
                // The same kind of window with « annotations.fingerprint » on. The stand-in is kept out of captures for this case,
                // as the real drawing stage always is: its outline must never be read with the content beneath it.
                fingerprintsOn = true;
                var standHandle = new WindowInteropHelper(stand).Handle;
                if (!WindowCaptureExclusion.Exclude(standHandle)) failures.Add("option B: the stage stand-in could not be kept out of captures");
                var (sampled, shapes) = PaintedWindow(primary);
                sampled.Title = "Fenêtre sans éléments (empreinte)";
                sampled.Show();
                sampled.Activate();
                await Task.Delay(800);
                var shapesAtStart = Local(RectOf(shapes));
                var sampledMark = new ScreenRect(shapesAtStart.X + 150 * scale, shapesAtStart.Y + 40 * scale, 90 * scale, 40 * scale);
                var sampledTracking = NewTracking();
                await sampledTracking.AttachAsync("empreinte", sampledMark);
                page.Seed("empreinte", sampledMark);
                var samplesAtStart = tracker.Samples;
                if (sampledTracking.Count != 1) failures.Add("option B: the painted window's anchor was not attached");
                if (samplesAtStart == 0) failures.Add("option B: no fingerprint taken when the anchor was attached");
                await Task.Delay(500);

                void WheelOver(FrameworkElement element)
                {
                    var r = RectOf(element);
                    SetCursorPos((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
                    mouse_event(MOUSEEVENTF_WHEEL, 0, 0, -120, UIntPtr.Zero);
                }

                void ShiftShapes(double by)
                {
                    foreach (UIElement shape in shapes.Children) Canvas.SetTop(shape, Canvas.GetTop(shape) + by);
                }

                WheelOver(shapes);
                await Task.Delay(50);
                await Expect("option B, a wheel over the window: its area is read once the wheel is over", "empreinte",
                    (_, _) => tracker.Samples > samplesAtStart, failures);
                await Task.Delay(400);
                await Expect("option B, the wheel changed nothing: the mark stays", "empreinte",
                    (s, r) => s == "visible" && Near(r, sampledMark), failures);
                await Task.Delay(700);

                var samplesBeforeChange = tracker.Samples;
                ShiftShapes(-60);
                WheelOver(shapes);
                await Expect("option B, the content moved after the wheel: the mark hides", "empreinte", (s, _) => s == "hidden", failures);
                // The mark hides at once; the area is read once the wheel is over (Settle), and then never without an input.
                await Expect("option B, the content moved: its area is read once after the wheel", "empreinte",
                    (_, _) => tracker.Samples > samplesBeforeChange, failures);
                await Task.Delay(100);
                var samplesAfterChange = tracker.Samples;
                await Task.Delay(1500);
                if (page["empreinte"].State == "hidden") results.Add("OK     option B, the content stays changed: the mark stays hidden (1.5 s)");
                else { results.Add("ÉCHEC  option B, changed content: the mark came back"); failures.Add("option B: the mark came back over changed content"); }
                if (tracker.Samples == samplesAfterChange) results.Add("OK     option B, no input: the area is not read again (1.5 s)");
                else { results.Add($"ÉCHEC  option B: {tracker.Samples - samplesAfterChange} readings without any input"); failures.Add("option B: the area was read without any input"); }

                ShiftShapes(60);
                WheelOver(shapes);
                await Expect("option B, scrolled back to the same content: the mark is back", "empreinte",
                    (s, r) => s == "visible" && Near(r, sampledMark), failures);
                metrics["fingerprintSamples"] = tracker.Samples;
                metrics["fingerprintSampleMs"] = Math.Round(tracker.LastSampleMs, 2);
                results.Add($"option B: {tracker.Samples} readings of the area in all, the last one took {tracker.LastSampleMs:F2} ms");
                sampled.Close();
                await Expect("option B, window closed: the mark is dropped", "empreinte", (s, _) => s == "lost", failures);
                sampledTracking.Dispose();
                fingerprintsOn = false;
                WindowCaptureExclusion.Include(standHandle);

                // ---------------------------------------------------------------- 2. other applications (reported only)
                await TryNotepad(folder, primary, NewTracking, page, Expect, Local, soft, results);
                await TryEdge(folder, primary, NewTracking, page, Expect, Local, soft, results);

                exitCode = failures.Count == 0 ? 0 : 1;
            }
            catch (Exception error)
            {
                failures.Add($"probe error: {error}");
            }
            finally
            {
                recorder.Stop();
                stand.Close();
                metrics["latencyMsP50"] = Percentile(latencies, 0.5);
                metrics["latencyMsMax"] = latencies.Count == 0 ? 0 : latencies.Max();
                metrics["frames"] = recorder.Saved;
                if (recorder.Error is { } frameError) results.Add($"frames: {recorder.Saved} saved, first error {frameError}");
                metrics["failures"] = new JsonArray([.. failures.Select(f => (JsonNode?)f)]);
                metrics["otherApps"] = new JsonArray([.. soft.Select(f => (JsonNode?)f)]);
                results.Add($"time from the end of each change to the page's update: p50 {Percentile(latencies, 0.5):0} ms, max {(latencies.Count == 0 ? 0 : latencies.Max())} ms (polling at 66 ms while moving, 300 ms at rest)");
                results.Add(failures.Count == 0 ? "PleyCompanion window checks: all passed" : $"PleyCompanion window checks: {failures.Count} failed");
                results.Add(soft.Count == 0 ? "other applications: no difference" : $"other applications: {soft.Count} not as expected (not blocking)");
                foreach (var line in logs.Where(line => !line.Contains("stopped", StringComparison.Ordinal)).Take(20)) results.Add($"log    {line}");
                File.WriteAllText(Path.Combine(folder, "results.txt"), string.Join(Environment.NewLine, results) + Environment.NewLine, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(folder, "metrics.json"), metrics.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                app.Shutdown(exitCode);
            }
        };
        app.Run();
        return exitCode;
    }

    // ------------------------------------------------------------------------------------------ windows of the probe

    /// <summary>A window with only painted shapes: no UI Automation element and no scrolling area under its anchors.</summary>
    private static (Window Window, Canvas Canvas) PaintedWindow(ScreenInfo screen)
    {
        var canvas = new Canvas { Background = new SolidColorBrush(Color.FromRgb(0x24, 0x22, 0x2E)), ClipToBounds = true };
        for (var index = 0; index < 6; index++)
        {
            var shape = new Shapes.Rectangle { Width = 90, Height = 40, Fill = new SolidColorBrush(Color.FromRgb(0x5B, 0x3F, 0xD0)), RadiusX = 6, RadiusY = 6 };
            Canvas.SetLeft(shape, 30 + index % 3 * 120);
            Canvas.SetTop(shape, 40 + index / 3 * 90);
            canvas.Children.Add(shape);
        }
        var window = new Window
        {
            Title = "Fenêtre sans éléments", WindowStartupLocation = WindowStartupLocation.Manual,
            Left = screen.WorkAreaInDips.X + 80, Top = screen.WorkAreaInDips.Y + 80, Width = 440, Height = 320, Content = canvas,
        };
        return (window, canvas);
    }

    private static (Window Window, ScrollViewer List, Button Button) TargetWindow(ScreenInfo screen)
    {
        var rows = new StackPanel();
        Button? watched = null;
        for (var index = 1; index <= 80; index++)
        {
            var row = new Button
            {
                Content = $"Ligne {index} · Valider", Width = 240, Height = 32, Margin = new Thickness(16, 4, 0, 4),
                HorizontalAlignment = HorizontalAlignment.Left, FontSize = 14,
            };
            if (index == 4) watched = row;
            rows.Children.Add(row);
        }
        var list = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var window = new Window
        {
            Title = "Cible de suivi", WindowStartupLocation = WindowStartupLocation.Manual,
            Left = screen.WorkAreaInDips.X + 60, Top = screen.WorkAreaInDips.Y + 60, Width = 560, Height = 420,
            Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF6)), Content = list,
        };
        return (window, list, watched!);
    }

    /// <summary>A click-through, see-through window over the whole screen that draws one violet outline per anchor where
    /// the page would draw its marks: a stand-in for the drawing stage, moved by the same messages.</summary>
    private static Window StageStandIn(ScreenInfo screen, Page page)
    {
        var canvas = new Canvas { IsHitTestVisible = false };
        var window = new Window
        {
            Title = "Scène (doublure)", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            Topmost = true, ShowActivated = false, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, IsHitTestVisible = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = screen.BoundsInDips.X, Top = screen.BoundsInDips.Y, Width = screen.BoundsInDips.Width, Height = screen.BoundsInDips.Height,
            Content = canvas,
        };
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            var style = GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(handle, GWL_EXSTYLE, new IntPtr(style | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
        };
        var outlines = new Dictionary<string, Shapes.Rectangle>();
        page.Changed += (id, state, rect) => window.Dispatcher.InvokeAsync(() =>
        {
            if (!outlines.TryGetValue(id, out var outline))
            {
                outline = new Shapes.Rectangle
                {
                    Stroke = new SolidColorBrush(Violet), StrokeThickness = 3, RadiusX = 8, RadiusY = 8,
                    Fill = new SolidColorBrush(Color.FromArgb(0x26, Violet.R, Violet.G, Violet.B)),
                };
                outlines[id] = outline;
                canvas.Children.Add(outline);
            }
            if (state == "lost") { canvas.Children.Remove(outline); outlines.Remove(id); return; }
            outline.Opacity = state == "visible" ? 1 : 0;
            if (rect is not { } r) return;
            var dips = screen.Scale;
            Canvas.SetLeft(outline, r.X / dips - 4);
            Canvas.SetTop(outline, r.Y / dips - 4);
            outline.Width = r.Width / dips + 8;
            outline.Height = r.Height / dips + 8;
        });
        return window;
    }

    // ------------------------------------------------------------------------------------------ other applications

    private static async Task TryNotepad(string folder, ScreenInfo screen, Func<AnnotationTracking> newTracking, Page page,
        Func<string, string, Func<string, ScreenRect?, bool>, List<string>, int, Task<bool>> expect, Func<ScreenRect, ScreenRect> local,
        List<string> soft, List<string> results)
    {
        var file = Path.Combine(folder, "suivi-bloc-notes.txt");
        File.WriteAllLines(file, Enumerable.Range(1, 400).Select(index => $"Ligne {index} : le suivi des annotations reste attaché au texte."));
        Process? process = null;
        try
        {
            process = Process.Start(new ProcessStartInfo("notepad.exe", $"\"{file}\"") { UseShellExecute = true });
            var window = await FindTopWindow("suivi-bloc-notes", TimeSpan.FromSeconds(10));
            if (window == IntPtr.Zero) { results.Add("Notepad: no window found, skipped"); return; }
            var origin = (X: screen.WorkArea.Left + 60, Y: screen.WorkArea.Top + 60);
            SetWindowPos(window, IntPtr.Zero, origin.X, origin.Y, 760, 520, SWP_NOZORDER);
            SetForegroundWindow(window);
            await Task.Delay(1200);
            GetWindowRect(window, out var rect);
            var anchor = local(new ScreenRect(rect.Left + 60, rect.Top + 170, 260, 22));
            var tracking = newTracking();
            await tracking.AttachAsync("texte", anchor);
            page.Seed("texte", anchor);
            if (tracking.Count == 0) { results.Add("Notepad: nothing to follow under the anchor"); soft.Add("Notepad: not attached"); return; }

            await AnimateWindow(window, origin.X, origin.Y, origin.X + 140, origin.Y + 70, 760, 520, 1000);
            var moved = anchor with { X = anchor.X + 140, Y = anchor.Y + 70 };
            await expect("Notepad moved: the mark follows the text", "texte", (s, r) => s == "visible" && Near(r, moved, 4), soft, 2500);
            await Task.Delay(400);
            var className = new StringBuilder(256);
            GetClassName(window, className, className.Capacity);
            var scroller = await Task.Run(() => UiaSupport.Safe(() => AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true))));
            double? Percent() => scroller is null ? null : UiaSupport.Safe(() => scroller.GetCurrentPropertyValue(ScrollPattern.VerticalScrollPercentProperty) as double?);
            var percentBefore = await Task.Run(Percent);
            SetForegroundWindow(window);
            SetCursorPos(origin.X + 140 + 380, origin.Y + 70 + 300);
            for (var step = 0; step < 6; step++) { mouse_event(MOUSEEVENTF_WHEEL, 0, 0, -120, UIntPtr.Zero); await Task.Delay(60); }
            await Task.Delay(300);
            var percentAfter = await Task.Run(Percent);
            results.Add($"Notepad: window class {className}, scrolling area {(scroller is null ? "none" : UiaSupport.Safe(() => scroller.Current.ControlType.ProgrammaticName) ?? "?")}, "
                + $"vertical scroll {percentBefore?.ToString("0.#") ?? "?"} % → {percentAfter?.ToString("0.#") ?? "?"} % after the wheel");
            await expect("Notepad scrolled: the mark hides or moves up with its line", "texte",
                (s, r) => s == "hidden" || (s == "visible" && r is { } now && now.Y < moved.Y - 20), soft, 2500);
            for (var step = 0; step < 6; step++) { mouse_event(MOUSEEVENTF_WHEEL, 0, 0, 120, UIntPtr.Zero); await Task.Delay(60); }
            await expect("Notepad scrolled back: the mark is back", "texte", (s, r) => s == "visible" && Near(r, moved, 4), soft, 2500);
            await Task.Delay(400);
            ShowWindow(window, SW_MINIMIZE);
            await expect("Notepad minimized: the mark hides", "texte", (s, _) => s == "hidden", soft, 2500);
            ShowWindow(window, SW_RESTORE);
            await expect("Notepad restored: the mark is back", "texte", (s, r) => s == "visible" && Near(r, moved, 4), soft, 2500);
            await Task.Delay(400);
            PostMessage(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            await expect("Notepad closed: the mark is dropped", "texte", (s, _) => s == "lost", soft, 4000);
            tracking.Dispose();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            results.Add($"Notepad: {error.GetType().Name} {error.Message}");
            soft.Add($"Notepad: {error.GetType().Name}");
        }
        finally
        {
            try { if (process is { HasExited: false }) process.Kill(true); } catch (Exception) { }
            foreach (var other in Process.GetProcessesByName("notepad")) { try { other.Kill(true); } catch (Exception) { } }
        }
    }

    private static async Task TryEdge(string folder, ScreenInfo screen, Func<AnnotationTracking> newTracking, Page page,
        Func<string, string, Func<string, ScreenRect?, bool>, List<string>, int, Task<bool>> expect, Func<ScreenRect, ScreenRect> local,
        List<string> soft, List<string> results)
    {
        var edge = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
        }.FirstOrDefault(File.Exists);
        if (edge is null) { results.Add("Edge: not installed, skipped"); return; }
        var html = Path.Combine(folder, "suivi-page.html");
        File.WriteAllText(html, WebPage, new UTF8Encoding(false));
        var profile = Path.Combine(Path.GetTempPath(), "pley-follow-edge-" + Environment.ProcessId);
        var origin = (X: screen.WorkArea.Left + 40, Y: screen.WorkArea.Top + 40);
        Process? process = null;
        try
        {
            process = Process.Start(new ProcessStartInfo(edge)
            {
                UseShellExecute = false,
                ArgumentList =
                {
                    $"--user-data-dir={profile}", "--no-first-run", "--no-default-browser-check", "--disable-sync", "--new-window",
                    $"--window-position={origin.X},{origin.Y}", "--window-size=900,640", new Uri(html).AbsoluteUri,
                },
            });
            var window = await FindTopWindow("Suivi PleyCompanion", TimeSpan.FromSeconds(20));
            if (window == IntPtr.Zero) { results.Add("Edge: no window with the page, skipped"); soft.Add("Edge: page not opened"); return; }
            SetWindowPos(window, IntPtr.Zero, origin.X, origin.Y, 900, 640, SWP_NOZORDER);
            SetForegroundWindow(window);
            await Task.Delay(1500);

            // The page's line as UI Automation sees it (found once by its text, only to place the anchor like a model would).
            var top = AutomationElement.FromHandle(window);
            AutomationElement? total = null;
            var clock = Stopwatch.StartNew();
            while (total is null && clock.Elapsed < TimeSpan.FromSeconds(12))
            {
                total = await Task.Run(() => UiaSupport.Safe(() => top.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty, "Total annuel : 12 480 €"))));
                if (total is null) await Task.Delay(500);
            }
            if (total is null || total.Current.BoundingRectangle is not { IsEmpty: false })
            {
                results.Add("Edge: the page's text is not exposed to UI Automation, skipped");
                soft.Add("Edge: text not found");
                return;
            }
            ScreenRect TotalNow() => local(Inset(new ScreenRect(total.Current.BoundingRectangle.X, total.Current.BoundingRectangle.Y,
                total.Current.BoundingRectangle.Width, total.Current.BoundingRectangle.Height), 2, 2));
            var anchor = TotalNow();
            var tracking = newTracking();
            await tracking.AttachAsync("web", anchor);
            page.Seed("web", anchor);
            if (tracking.Count == 0) { results.Add("Edge: nothing to follow under the anchor"); soft.Add("Edge: not attached"); return; }
            await Task.Delay(600);

            GetWindowRect(window, out var rect);
            SetCursorPos((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2);
            for (var step = 0; step < 2; step++) { mouse_event(MOUSEEVENTF_WHEEL, 0, 0, -120, UIntPtr.Zero); await Task.Delay(120); }
            await Task.Delay(600);
            await expect("web page scrolled: the mark follows its text", "web",
                (s, r) => s == "visible" && r is { } now && now.Y < anchor.Y - 20 && Near(r, TotalNow(), 4), soft, 3000);
            await Task.Delay(400);
            for (var step = 0; step < 2; step++) { mouse_event(MOUSEEVENTF_WHEEL, 0, 0, 120, UIntPtr.Zero); await Task.Delay(120); }
            await Task.Delay(600);
            await expect("web page scrolled back: the mark is back", "web", (s, r) => s == "visible" && Near(r, TotalNow(), 4), soft, 3000);
            await AnimateWindow(window, origin.X, origin.Y, origin.X + 120, origin.Y + 60, 900, 640, 1000);
            await expect("Edge moved: the mark follows", "web", (s, r) => s == "visible" && Near(r, TotalNow(), 4), soft, 3000);
            await Task.Delay(400);
            ShowWindow(window, SW_MINIMIZE);
            await expect("Edge minimized: the mark hides", "web", (s, _) => s == "hidden", soft, 2500);
            ShowWindow(window, SW_RESTORE);
            await expect("Edge restored: the mark is back", "web", (s, r) => s == "visible" && Near(r, TotalNow(), 4), soft, 3000);
            await Task.Delay(400);
            PostMessage(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            await expect("Edge closed: the mark is dropped", "web", (s, _) => s == "lost", soft, 5000);
            tracking.Dispose();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            results.Add($"Edge: {error.GetType().Name} {error.Message}");
            soft.Add($"Edge: {error.GetType().Name}");
        }
        finally
        {
            try { if (process is { HasExited: false }) process.Kill(true); } catch (Exception) { }
            await Task.Delay(500);
            try { Directory.Delete(profile, true); } catch (Exception) { }
        }
    }

    private const string WebPage = """
        <!doctype html>
        <html lang="fr"><head><meta charset="utf-8"><title>Suivi PleyCompanion</title>
        <style>
          body { font: 18px "Segoe UI", sans-serif; margin: 40px; background: #f6f6f8; color: #1c1c21; }
          h1 { font-size: 28px; } p { max-width: 640px; line-height: 1.6; }
          .total { display: inline-block; font-weight: 600; font-size: 22px; padding: 6px 10px; background: #fff; border-radius: 8px; }
          .spacer { height: 2400px; }
        </style></head>
        <body>
          <h1>Budget de l'association</h1>
          <p>Cette page sert à vérifier qu'une annotation reste attachée à son texte quand la page défile, quand la fenêtre
          bouge ou quand elle est réduite.</p>
          <p><span class="total">Total annuel : 12 480 €</span></p>
          <p>Les dépenses du deuxième trimestre sont en baisse de 12 % par rapport au premier.</p>
          <div class="spacer"></div>
        </body></html>
        """;

    // ------------------------------------------------------------------------------------------ helpers

    private static ScreenRect RectOf(FrameworkElement element)
    {
        var topLeft = element.PointToScreen(new Point(0, 0));
        var bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        return new ScreenRect(topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
    }

    private static ScreenRect Inset(ScreenRect rect, double x, double y) => new(rect.X + x, rect.Y + y, Math.Max(rect.Width - 2 * x, 1), Math.Max(rect.Height - 2 * y, 1));

    /// <summary>The anchor drawn at the start, moved the way its element moved since.</summary>
    private static ScreenRect Translate(ScreenRect anchor, ScreenRect elementNow, ScreenRect elementThen) =>
        anchor with { X = anchor.X + elementNow.X - elementThen.X, Y = anchor.Y + elementNow.Y - elementThen.Y };

    private static bool Near(ScreenRect? actual, ScreenRect expected, double tolerance = 3) =>
        actual is { } a && Math.Abs(a.X - expected.X) <= tolerance && Math.Abs(a.Y - expected.Y) <= tolerance
        && Math.Abs(a.Width - expected.Width) <= tolerance && Math.Abs(a.Height - expected.Height) <= tolerance;

    private static string Describe(ScreenRect? rect) => rect is { } r ? $"({r.X:0.#}, {r.Y:0.#}, {r.Width:0.#} × {r.Height:0.#})" : "(no rectangle)";

    private static async Task Animate(double from, double to, Action<double> apply, int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds)
        {
            var t = clock.ElapsedMilliseconds / (double)milliseconds;
            var eased = t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
            apply(from + (to - from) * eased);
            await Task.Delay(16);
        }
        apply(to);
        await Task.Delay(50);
    }

    private static Task AnimateWindow(IntPtr window, int fromX, int fromY, int toX, int toY, int width, int height, int milliseconds) =>
        Animate(0, 1, t => SetWindowPos(window, IntPtr.Zero, (int)Math.Round(fromX + (toX - fromX) * t), (int)Math.Round(fromY + (toY - fromY) * t),
            width, height, SWP_NOZORDER | SWP_NOACTIVATE), milliseconds);

    /// <summary>This process's CPU over a span, as a share of the whole machine.</summary>
    private static async Task<double> MeasureCpu(TimeSpan span, Func<Task> during)
    {
        using var self = Process.GetCurrentProcess();
        var cpuBefore = self.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        var work = during();
        await Task.WhenAll(work, Task.Delay(span));
        self.Refresh();
        return 100.0 * (self.TotalProcessorTime - cpuBefore).TotalMilliseconds / clock.Elapsed.TotalMilliseconds / Environment.ProcessorCount;
    }

    private static async Task<(double P50, double P95)> TimeReadings(UiaAnchorTracker tracker, ScreenRect global)
    {
        var hold = await tracker.AttachAsync(global, ScreenPrivacySettings.Default, CancellationToken.None);
        if (hold is null) return (0, 0);
        var times = new List<long>();
        for (var index = 0; index < 60; index++)
        {
            var clock = Stopwatch.StartNew();
            await tracker.ReadAsync([hold.Handle], CancellationToken.None);
            times.Add(clock.ElapsedTicks);
        }
        tracker.Release(hold.Handle);
        var ms = times.Select(ticks => ticks * 1000.0 / Stopwatch.Frequency).OrderBy(value => value).ToList();
        return (Math.Round(ms[ms.Count / 2], 2), Math.Round(ms[(int)(ms.Count * 0.95)], 2));
    }

    private static double Percentile(List<long> values, double share)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(value => value).ToList();
        return sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * share))];
    }

    private static async Task<IntPtr> FindTopWindow(string titlePart, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            for (var window = GetTopWindow(IntPtr.Zero); window != IntPtr.Zero; window = GetWindow(window, GW_HWNDNEXT))
            {
                if (!IsWindowVisible(window)) continue;
                var title = new StringBuilder(512);
                GetWindowText(window, title, title.Capacity);
                if (title.ToString().Contains(titlePart, StringComparison.OrdinalIgnoreCase)) return window;
            }
            await Task.Delay(250);
        }
        return IntPtr.Zero;
    }

    /// <summary>Screen frames for the demonstration, every 100 ms on a background thread, as JPEG.</summary>
    private sealed class Recorder(string folder, PixelRect screen)
    {
        private readonly CancellationTokenSource stop = new();
        private volatile bool paused;
        private Task? loop;
        public int Saved;
        public string? Error;

        public void Start()
        {
            Directory.CreateDirectory(folder);
            loop = Task.Run(async () =>
            {
                var codec = Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == Drawing.Imaging.ImageFormat.Jpeg.Guid);
                using var parameters = new Drawing.Imaging.EncoderParameters(1);
                parameters.Param[0] = new Drawing.Imaging.EncoderParameter(Drawing.Imaging.Encoder.Quality, 85L);
                var width = Math.Min(screen.Width, 1600) & ~1;
                var height = Math.Min(screen.Height, 1000) & ~1;
                while (!stop.IsCancellationRequested)
                {
                    var clock = Stopwatch.StartNew();
                    if (!paused)
                    {
                        try
                        {
                            using var bitmap = new Drawing.Bitmap(width, height);
                            using (var graphics = Drawing.Graphics.FromImage(bitmap))
                            {
                                // BitBlt with CAPTUREBLT, so the see-through stand-in (a layered window) is in the frame;
                                // Graphics.CopyFromScreen refuses that flag combined with SRCCOPY.
                                var target = graphics.GetHdc();
                                var source = GetDC(IntPtr.Zero);
                                try { BitBlt(target, 0, 0, width, height, source, screen.Left, screen.Top, SRCCOPY | CAPTUREBLT); }
                                finally
                                {
                                    ReleaseDC(IntPtr.Zero, source);
                                    graphics.ReleaseHdc(target);
                                }
                            }
                            bitmap.Save(Path.Combine(folder, $"frame-{Saved + 1:D4}.jpg"), codec, parameters);
                            Saved++;
                        }
                        catch (Exception error) when (error is not OutOfMemoryException)
                        {
                            Error ??= $"{error.GetType().Name}: {error.Message}";
                        }
                    }
                    var wait = 100 - (int)clock.ElapsedMilliseconds;
                    try { await Task.Delay(Math.Max(wait, 10), stop.Token); }
                    catch (OperationCanceledException) { }
                }
            });
        }

        public void Pause() => paused = true;
        public void Resume() => paused = false;

        public void Stop()
        {
            stop.Cancel();
            try { loop?.Wait(2000); } catch (AggregateException) { }
        }
    }

    // ------------------------------------------------------------------------------------------ Win32

    private const int GWL_EXSTYLE = -20, SW_MINIMIZE = 6, SW_RESTORE = 9;
    private const long WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010, GW_HWNDNEXT = 2, WM_CLOSE = 0x0010, MOUSEEVENTF_WHEEL = 0x0800;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr parent);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);

    private const uint SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;
}
