//
//  CursorProbe.cs
//  PleyCompanion 0.13.0
//
//  `--pley-smoke-cursor <folder>`: the pointer overlay alone (an OverlayModel and its windows, no
//  island, no orb, a throwaway profile), driven through every state, captured and measured. The CI
//  copies this same file into the previous version (0.12.10) and runs both, so the comparison uses one
//  harness: features that only exist from 0.13.0 (the Éclat, reduced motion, high contrast, target
//  rectangles and confidence, "not found") are reached by reflection and skipped where absent.
//
//  Writes, per run: PNG of each state (96, 120, 144 and 192 DPI on graphite, 96 DPI on light too),
//  metrics.json (idle and moving CPU, UI-thread render work and frame pacing during flights, memory
//  after 50 flights) and timings.txt. The budgets are checked by scripts/compare-cursor.ps1 against the
//  previous version.
//
//  From 0.13.0-beta.2 it also records animated demonstrations (demos/<scenario>/): the overlay's real
//  frames at 192 DPI, timestamped, with the viewport's place and the mouse's, over a mock desktop
//  described in demos/scene.json. scripts/cursor-demos.py turns them into MP4, GIF and poster images.
//
//  With PLEY_CURSOR_PROBE_MODE=moving-cpu, it only measures the moving CPU (after the welcome, with the same
//  look) and writes moving-cpu.json. scripts/compare-cursor.ps1 runs it several times, alternating the two
//  builds, so that the moving budget compares medians of series measured side by side rather than two single
//  measurements taken minutes apart on a shared runner (0.12.10 alone ranged from 2.98 to 4.09 %).
//

using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Overlay;

internal static class CursorProbe
{
    private const int Warmups = 5;
    private const int Samples = 25;
    private const int SampleMilliseconds = 200;
    private const int Flights = 50;
    private const int WarmupFlights = 12;
    internal const string ModeVariable = "PLEY_CURSOR_PROBE_MODE";
    internal const string MovingCpuMode = "moving-cpu";

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        OpenClickyPaths.OverrideRoots(folder, folder);
        try { return RunIsolated(folder, Environment.GetEnvironmentVariable(ModeVariable) == MovingCpuMode); }
        catch (Exception e) { File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString()); return 1; }
        finally { OpenClickyPaths.ResetOverrides(); }
    }

    private static int RunIsolated(string folder, bool movingCpuOnly)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var screens = new Screens();
        var model = new OverlayModel();
        var manager = new OverlayWindowManager(model, screens);
        var notes = new List<string>();
        var version = typeof(CursorProbe).Assembly.GetName().Version?.ToString() ?? "?";
        var primary = screens.Primary() ?? throw new InvalidOperationException("No screen.");
        var bounds = primary.Bounds;
        var scale = primary.Scale;
        var center = new ScreenPoint(bounds.Left + bounds.Width / 2.0, bounds.Top + bounds.Height / 2.0);
        var frame = new ScreenRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        var hasEclat = Enum.TryParse<PointerStyle>("Eclat", out var eclatStyle);
        var pointAtWithTarget = typeof(OverlayModel).GetMethods().FirstOrDefault(method => method.Name == "PointAt" && method.GetParameters().Length == 5);
        var notFound = typeof(OverlayModel).GetMethod("ShowTargetNotFound");
        var reduceMotion = typeof(OverlayModel).GetProperty("ReduceMotion");
        var highContrast = typeof(OverlayModel).GetProperty("HighContrast");

        app.Startup += async (_, _) =>
        {
            try
            {
                _ = CyclesPerMillisecond;
                MoveMouse(center.X, center.Y);
                manager.ShowOverlay();
                var window = manager.Windows.FirstOrDefault(candidate => candidate.ScreenFrame.Contains(center)) ?? manager.Windows[0];

                // The first launch's welcome.
                await Task.Delay(3800);
                Capture(window, "welcome");
                await WaitUntil(() => Field(window, "showWelcome") is false, 8000, "welcome to end");
                var welcome = Field(window, "welcomeText") as string ?? "";
                notes.Add($"welcome: {welcome}");
                if (hasEclat) Check(welcome == "Bonjour, je suis Pley.", $"French welcome, got \"{welcome}\"");

                // The new look for new profiles (0.13.0); the previous version keeps its only default, the red triangle.
                if (hasEclat) PointerTriangleView.ApplyLook(Theme.DS.Hex(PointerLook.HexFor("violet")), eclatStyle);

                if (movingCpuOnly)
                {
                    // One series of the alternated moving measurement (scripts/compare-cursor.ps1), in a fresh process: the
                    // mouse circles 3 s first (JIT and first renders, which the full probe pays during its captures), then the
                    // same sequence as the full probe below (overlay hidden then shown, mouse still 6 s, then moving), without
                    // the captures, the demonstrations and the floor and idle samples.
                    await Follow(window, 500);
                    await SampleMovingCpu(center, warmupMilliseconds: 3000);
                    await Follow(window, 1000);
                }
                else
                {
                    await CaptureStates(window, "", full: true);

                    if (hasEclat)
                    {
                        // The inherited look, for non-regression: the red triangle with the new bubbles.
                        PointerTriangleView.ApplyLook(Theme.DS.Hex(PointerLook.HexFor("red")), PointerStyle.Triangle);
                        await CaptureStates(window, "triangle-", full: false);
                        PointerTriangleView.ApplyLook(Theme.DS.Hex(PointerLook.HexFor("violet")), eclatStyle);
                    }
                    if (highContrast is not null)
                    {
                        highContrast.SetValue(model, true);
                        await CaptureStates(window, "contrast-", full: false);
                        highContrast.SetValue(model, false);
                    }
                    if (reduceMotion is not null)
                    {
                        reduceMotion.SetValue(model, true);
                        await Follow(window, 0);
                        PointAt(new ScreenPoint(center.X - 420, center.Y - 120), null, null);
                        await Task.Delay(60);
                        Capture(window, "reduced-flight");
                        await WaitForMode(window, "PointingAtTarget", 3000);
                        await Task.Delay(900);
                        Capture(window, "reduced-pointing");
                        await WaitForMode(window, "FollowingCursor", 8000);
                        notFound?.Invoke(model, null);
                        await Task.Delay(150);
                        Capture(window, "reduced-not-found");
                        await Task.Delay(3200);
                        reduceMotion.SetValue(model, false);
                    }

                    // Animated demonstrations of the real rendering; a failure here is reported but never hides the measurements.
                    try { await RecordDemos(window); }
                    catch (Exception e)
                    {
                        File.WriteAllText(Path.Combine(folder, "demos", "error.txt"), e.ToString());
                        notes.Add($"demos: failed ({e.GetType().Name}), see demos/error.txt");
                        reduceMotion?.SetValue(model, false);
                        model.VoiceState = CompanionVoiceState.Idle;
                        model.CurrentAudioPowerLevel = 0;
                        await Task.Delay(4000);
                    }

                    // Tokens: the code's palette and PleyPremium.xaml agree.
                    var palette = typeof(CursorProbe).Assembly.GetType("OpenClicky.Windows.Theme.PleyCursorPalette");
                    if (palette?.GetProperty("Tokens")?.GetValue(null) is IEnumerable tokens)
                    {
                        var premium = new ResourceDictionary { Source = new Uri($"pack://application:,,,/{typeof(CursorProbe).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute) };
                        foreach (var token in tokens)
                        {
                            var key = (string)token.GetType().GetField("Item1")!.GetValue(token)!;
                            var color = (Color)token.GetType().GetField("Item2")!.GetValue(token)!;
                            Check(premium[key] is SolidColorBrush brush && brush.Color == color, $"PleyPremium.xaml {key} matches the palette");
                        }
                        notes.Add("tokens: Pley.Cursor.* and Pley.Bubble.* in PleyPremium.xaml match the code palette");
                    }
                }

                // Performance. First the process without any pointer window (the runtime's own background work), the
                // floor the idle measurement is read against.
                await WaitForMode(window, "FollowingCursor", 10000);
                manager.HideOverlay();
                await Task.Delay(3000);
                var floor = movingCpuOnly ? new List<double>() : await SampleCpu();
                manager.ShowOverlay();
                window = manager.Windows.FirstOrDefault(candidate => candidate.ScreenFrame.Contains(center)) ?? manager.Windows[0];
                await Task.Delay(1000);

                // Idle: the mouse still for 6 s (the Éclat breathes once, then the loop rests).
                await Follow(window, 0);
                await Task.Delay(6000);
                var loopRests = typeof(OverlayWindow).GetProperty("IsDrawingFrames", BindingFlags.Instance | BindingFlags.NonPublic) is { } drawing
                    ? drawing.GetValue(window) is false : (bool?)null;
                if (hasEclat) Check(loopRests == true, "The frame loop rests with the mouse still");
                var idle = movingCpuOnly ? new List<double>() : await SampleCpu();

                // Moving: a synthetic mouse circling at about 60 Hz.
                var moving = await SampleMovingCpu(center, warmupMilliseconds: 500);
                if (movingCpuOnly)
                {
                    var series = new
                    {
                        version,
                        framework = RuntimeInformation.FrameworkDescription,
                        look = hasEclat ? "eclat-violet" : "triangle-red",
                        samples = Samples,
                        movingCpuP50Percent = Percentile(moving, .5),
                        movingCpuP95Percent = Percentile(moving, .95),
                    };
                    File.WriteAllText(Path.Combine(folder, "moving-cpu.json"), JsonSerializer.Serialize(series, new JsonSerializerOptions { WriteIndented = true }));
                    manager.Dispose();
                    app.Shutdown(0);
                    return;
                }
                await Follow(window, 0);
                await Task.Delay(1000);

                // Warm-up flights first, not measured: the first flights fill one-time caches (JIT, glyphs, brushes, the render
                // thread's resources), which the memory budget read as growth and which varied from run to run by several MB.
                for (var flight = 0; flight < WarmupFlights; flight++)
                {
                    model.PointAt(flight % 2 == 0 ? new ScreenPoint(center.X - 360, center.Y - 100) : new ScreenPoint(center.X + 300, center.Y + 120), frame, "Ici");
                    await WaitForMode(window, "PointingAtTarget", 4000);
                }
                await WaitForMode(window, "FollowingCursor", 10000);
                await Task.Delay(500);

                // 50 flights between two targets, retargeted on arrival; the render operations' duration on the UI thread.
                ForceCollection();
                var memoryBefore = Process.GetCurrentProcess().PrivateMemorySize64;
                var managedBefore = GC.GetTotalMemory(forceFullCollection: true);
                // The UI thread's own CPU work per frame (its cycle count between two frames), not the wall time a frame
                // spends waiting for presentation.
                var renderWork = new List<double>();
                // And the pacing: the time between two frames, where a long gap is a visible jerk.
                var frameIntervals = new List<double>();
                ulong? lastThreadCycles = null;
                var frameClock = Stopwatch.StartNew();
                double? lastFrameAt = null;
                var recording = true;
                EventHandler onFrame = (_, _) =>
                {
                    if (!recording)
                    {
                        lastThreadCycles = null;
                        lastFrameAt = null;
                        return;
                    }
                    QueryThreadCycleTime(GetCurrentThread(), out var cycles);
                    if (lastThreadCycles is { } last) renderWork.Add((cycles - last) / CyclesPerMillisecond);
                    lastThreadCycles = cycles;
                    var at = frameClock.Elapsed.TotalMilliseconds;
                    if (lastFrameAt is { } previous) frameIntervals.Add(at - previous);
                    lastFrameAt = at;
                };
                CompositionTarget.Rendering += onFrame;
                var startsAtOnce = 0;
                long memoryMiddle = 0, managedMiddle = 0;
                var flightClock = Stopwatch.StartNew();
                for (var flight = 0; flight < Flights; flight++)
                {
                    var target = flight % 2 == 0 ? new ScreenPoint(center.X - 360, center.Y - 100) : new ScreenPoint(center.X + 300, center.Y + 120);
                    model.PointAt(target, frame, "Ici");
                    if (Field(window, "currentFlight") is not null) startsAtOnce++;
                    await WaitForMode(window, "PointingAtTarget", 4000);
                    if (flight == Flights / 2 - 1)
                    {
                        // Halfway, the same reading as before and after, outside the frame statistics: what the second
                        // half adds is the leak test, since one-time costs land in the first.
                        recording = false;
                        flightClock.Stop();
                        await WaitForMode(window, "FollowingCursor", 10000);
                        ForceCollection();
                        memoryMiddle = Process.GetCurrentProcess().PrivateMemorySize64;
                        managedMiddle = GC.GetTotalMemory(forceFullCollection: true);
                        await Task.Delay(500);
                        flightClock.Start();
                        recording = true;
                    }
                }
                var flightSeconds = flightClock.Elapsed.TotalSeconds;
                CompositionTarget.Rendering -= onFrame;
                await WaitForMode(window, "FollowingCursor", 10000);
                ForceCollection();
                var memoryAfter = Process.GetCurrentProcess().PrivateMemorySize64;
                var managedAfter = GC.GetTotalMemory(forceFullCollection: true);
                Check(startsAtOnce == Flights, $"Every flight starts on the next frame ({startsAtOnce}/{Flights})");

                var metrics = new
                {
                    version,
                    framework = RuntimeInformation.FrameworkDescription,
                    os = RuntimeInformation.OSDescription,
                    processorCount = Environment.ProcessorCount,
                    screenScale = scale,
                    look = hasEclat ? "eclat-violet" : "triangle-red",
                    samples = Samples,
                    idleCpuP50Percent = Percentile(idle, .5),
                    idleCpuP95Percent = Percentile(idle, .95),
                    floorCpuP50Percent = Percentile(floor, .5),
                    floorCpuP95Percent = Percentile(floor, .95),
                    idleOverlayCpuP50Percent = Math.Max(0, Percentile(idle, .5) - Percentile(floor, .5)),
                    idleLoopRests = loopRests,
                    movingCpuP50Percent = Percentile(moving, .5),
                    movingCpuP95Percent = Percentile(moving, .95),
                    flights = Flights,
                    flightsSeconds = flightSeconds,
                    flightStartsWithinOneFrame = startsAtOnce,
                    frames = renderWork.Count,
                    cyclesPerMillisecond = CyclesPerMillisecond,
                    renderWorkP50Ms = Percentile(renderWork, .5),
                    renderWorkP95Ms = Percentile(renderWork, .95),
                    frameIntervalP50Ms = Percentile(frameIntervals, .5),
                    frameIntervalP95Ms = Percentile(frameIntervals, .95),
                    longFramesPercent = frameIntervals.Count == 0 ? 0 : 100.0 * frameIntervals.Count(interval => interval > 25) / frameIntervals.Count,
                    privateMemoryBeforeFlightsBytes = memoryBefore,
                    privateMemoryAfterFlightsBytes = memoryAfter,
                    privateMemoryGrowthBytes = memoryAfter - memoryBefore,
                    managedMemoryGrowthBytes = managedAfter - managedBefore,
                    privateMemorySecondHalfGrowthBytes = memoryAfter - memoryMiddle,
                    managedMemorySecondHalfGrowthBytes = managedAfter - managedMiddle,
                };
                File.WriteAllText(Path.Combine(folder, "metrics.json"), JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
                notes.AddRange([
                    $"version {version}, {metrics.look}, screen scale {scale:0.##}",
                    $"idle CPU (mouse still 6 s, {Warmups} warmups then {Samples} × {SampleMilliseconds} ms) p50/p95: {metrics.idleCpuP50Percent:F3}/{metrics.idleCpuP95Percent:F3} % of one core; loop resting: {loopRests?.ToString() ?? "n/a"}",
                    $"floor CPU without pointer windows p50/p95: {metrics.floorCpuP50Percent:F3}/{metrics.floorCpuP95Percent:F3} %; the pointer at rest: {metrics.idleOverlayCpuP50Percent:F3} % of one core",
                    $"moving CPU (SetCursorPos ~60 Hz) p50/p95: {metrics.movingCpuP50Percent:F2}/{metrics.movingCpuP95Percent:F2} % of one core",
                    $"{Flights} flights in {flightSeconds:F1} s, {startsAtOnce} started at once; UI-thread CPU work per frame p50/p95: {metrics.renderWorkP50Ms:F2}/{metrics.renderWorkP95Ms:F2} ms over {renderWork.Count} frames",
                    $"frame pacing in flight p50/p95: {metrics.frameIntervalP50Ms:F1}/{metrics.frameIntervalP95Ms:F1} ms, {metrics.longFramesPercent:F1} % of frames after a gap over 25 ms",
                    $"private memory after {Flights} flights: {(memoryAfter - memoryBefore) / 1048576.0:+0.00;-0.00} MB (managed heap {(managedAfter - managedBefore) / 1048576.0:+0.00;-0.00} MB), of which the last {Flights - Flights / 2}: {(memoryAfter - memoryMiddle) / 1048576.0:+0.00;-0.00} MB (managed heap {(managedAfter - managedMiddle) / 1048576.0:+0.00;-0.00} MB)",
                    "PNG: WPF raster exports of the overlay viewport at 96/120/144/192 DPI; physical mixed-DPI monitors remain a manual check.",
                ]);
                File.WriteAllLines(Path.Combine(folder, "timings.txt"), notes);
                manager.Dispose();
                app.Shutdown(0);
            }
            catch (Exception e)
            {
                File.WriteAllLines(Path.Combine(folder, "timings.txt"), notes);
                File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString());
                app.Shutdown(1);
            }
        };
        return app.Run();

        void PointAt(ScreenPoint target, ScreenRect? rect, string? confidence, string? label = null)
        {
            if (pointAtWithTarget is not null && (rect is not null || confidence is not null))
            {
                var confidenceType = Nullable.GetUnderlyingType(pointAtWithTarget.GetParameters()[4].ParameterType)!;
                pointAtWithTarget.Invoke(model, [target, frame, label, rect, confidence is null ? null : Enum.Parse(confidenceType, confidence)]);
            }
            else
            {
                model.PointAt(target, frame, label);
            }
        }

        async Task Follow(OverlayWindow window, int settleMilliseconds)
        {
            await WaitForMode(window, "FollowingCursor", 10000);
            MoveMouse(center.X + 40, center.Y + 10);
            await Task.Delay(50);
            MoveMouse(center.X, center.Y);
            if (settleMilliseconds > 0) await Task.Delay(settleMilliseconds);
        }

        async Task CaptureStates(OverlayWindow window, string prefix, bool full)
        {
            await Follow(window, 700);
            Capture(window, prefix + "follow");
            if (full)
            {
                // The mouse still: the Éclat breathes once, its sparkle at the height of the breath.
                await Task.Delay(2200);
                Capture(window, prefix + "rest");
            }

            model.VoiceState = CompanionVoiceState.Listening;
            model.CurrentAudioPowerLevel = 0.6;
            await Task.Delay(450);
            Capture(window, prefix + "listening");
            model.VoiceState = CompanionVoiceState.Processing;
            await Task.Delay(450);
            Capture(window, prefix + "thinking");
            model.VoiceState = CompanionVoiceState.Responding;
            model.ShowLiveCaption("Voici ce que j’ai trouvé sur votre écran.");
            await Task.Delay(700);
            Capture(window, prefix + "speaking");
            model.DismissCursorCaption();
            model.CurrentAudioPowerLevel = 0;
            model.VoiceState = CompanionVoiceState.Idle;
            await Task.Delay(500);

            // A plain point (all pointing until 0.13.2): flight, arrival, bubble.
            PointAt(new ScreenPoint(center.X - 420, center.Y - 120), null, null);
            if (full)
            {
                await Task.Delay(330);
                Capture(window, prefix + "flight");
            }
            await WaitForMode(window, "PointingAtTarget", 3000);
            if (full)
            {
                await Task.Delay(110);
                Capture(window, prefix + "arrival");
            }
            await Task.Delay(full ? 800 : 900);
            Capture(window, prefix + "pointing");
            if (full)
            {
                model.ShowPointerClick();
                await Task.Delay(140);
                Capture(window, prefix + "click");
            }
            await WaitForMode(window, "FollowingCursor", 8000);

            // Demonstration values for 0.13.2: a sure target with its rectangle, then a guess.
            if (pointAtWithTarget is not null)
            {
                var target = new ScreenPoint(center.X - 300, center.Y - 60);
                var rect = new ScreenRect(target.X - 70 * scale, target.Y - 18 * scale, 140 * scale, 36 * scale);
                PointAt(target, rect, "High", "Envoyer");
                await WaitForMode(window, "PointingAtTarget", 3000);
                await Task.Delay(700);
                Capture(window, prefix + "frame");
                await WaitForMode(window, "FollowingCursor", 8000);
                if (full)
                {
                    PointAt(target, null, "Low");
                    await WaitForMode(window, "PointingAtTarget", 3000);
                    await Task.Delay(1100);
                    Capture(window, prefix + "searching");
                    await WaitForMode(window, "FollowingCursor", 8000);
                }
            }
            if (notFound is not null)
            {
                await Follow(window, 500);
                notFound.Invoke(model, null);
                await Task.Delay(120);
                Capture(window, prefix + "not-found");
                await Task.Delay(3200);
            }
        }

        // A mock desktop (a mail window with an "Envoyer" button, a paperclip, an attachment) around the screen's centre,
        // in this monitor's DIPs; the pointer is driven over it exactly as the app drives it, and recorded.
        async Task RecordDemos(OverlayWindow window)
        {
            var demos = Path.Combine(folder, "demos");
            Directory.CreateDirectory(demos);
            var monitor = window.ScreenFrame;
            var middle = new Point((center.X - monitor.Left) / scale, (center.Y - monitor.Top) / scale);
            ScreenPoint At(double x, double y) => new(center.X + x * scale, center.Y + y * scale);
            ScreenRect Box(double x, double y, double width, double height) => new(center.X + x * scale, center.Y + y * scale, width * scale, height * scale);
            object Dips(double x, double y, double width, double height) => new { x = middle.X + x, y = middle.Y + y, width, height };
            object Spot(double x, double y) => new { x = middle.X + x, y = middle.Y + y };
            var home = At(150, 120);
            var buttonCenter = At(-90, 140);
            var button = Box(-160, 122, 140, 36);
            var paperclip = At(-496, -168);
            var attachment = At(-380, 60);
            const double ZoneDips = 44;
            File.WriteAllText(Path.Combine(demos, "scene.json"), JsonSerializer.Serialize(new
            {
                version,
                look = hasEclat ? "eclat-violet" : "triangle-red",
                scale,
                dpi = DemoRecorder.Dpi,
                crop = Dips(-600, -250, 860, 480),
                window = Dips(-560, -220, 560, 400),
                button = Dips(-160, 122, 140, 36),
                paperclip = Spot(-496, -168),
                attachment = Dips(-470, 42, 180, 36),
                zone = new { x = middle.X - 380, y = middle.Y + 60, radius = ZoneDips },
                mouseHome = Spot(150, 120),
            }, new JsonSerializerOptions { WriteIndented = true }));

            var recorder = new DemoRecorder(window, demos, monitor, scale);
            var pointingTarget = typeof(OverlayModel).Assembly.GetType("OpenClicky.Core.Pointing.PointingTarget");
            var pointAtTarget = pointingTarget is null ? null : typeof(OverlayModel).GetMethod("PointAt", [pointingTarget]);
            var recorded = new List<string>();

            async Task AtHome()
            {
                await WaitForMode(window, "FollowingCursor", 12000);
                MoveMouse(home.X + 30, home.Y + 10);
                await Task.Delay(50);
                MoveMouse(home.X, home.Y);
                await Task.Delay(900);
            }

            async Task Pointing(string name, Action point, Func<Task>? whilePointing = null)
            {
                await AtHome();
                recorder.Start(name);
                await Task.Delay(400);
                point();
                await WaitForMode(window, "PointingAtTarget", 4000);
                if (whilePointing is not null) await whilePointing();
                await WaitForMode(window, "FollowingCursor", 12000);
                await Task.Delay(800);
                await recorder.Stop();
                recorded.Add(name);
            }

            void PointAtButton()
            {
                if (pointAtWithTarget is not null) PointAt(buttonCenter, button, "High", "Envoyer");
                else model.PointAt(buttonCenter, frame, "Envoyer");
            }

            // Following the mouse: a few gestures, then still (the Éclat breathes and rests).
            await AtHome();
            recorder.Start("suivi");
            await Task.Delay(300);
            await MoveMouseAlong(home, 2.6, t => new Vector(-260 * Math.Sin(Math.PI * t) - 80 * t, -150 * Math.Sin(2 * Math.PI * t)));
            await Task.Delay(3000);
            await recorder.Stop();
            recorded.Add("suivi");

            // The voice: listening (the halo follows the level), thinking, speaking with its caption.
            await AtHome();
            recorder.Start("voix");
            await Task.Delay(400);
            model.VoiceState = CompanionVoiceState.Listening;
            var voiceClock = Stopwatch.StartNew();
            while (voiceClock.Elapsed.TotalSeconds < 2.4)
            {
                var t = voiceClock.Elapsed.TotalSeconds;
                model.CurrentAudioPowerLevel = Math.Clamp(0.35 + 0.3 * Math.Sin(t * 7.1) * Math.Sin(t * 2.3 + 0.4), 0, 1);
                await Task.Delay(40);
            }
            model.CurrentAudioPowerLevel = 0;
            model.VoiceState = CompanionVoiceState.Processing;
            await Task.Delay(1900);
            model.VoiceState = CompanionVoiceState.Responding;
            model.ShowLiveCaption("Voici ce que j’ai trouvé sur votre écran.");
            await Task.Delay(3200);
            model.DismissCursorCaption();
            model.VoiceState = CompanionVoiceState.Idle;
            await Task.Delay(900);
            await recorder.Stop();
            recorded.Add("voix");

            // An element whose rectangle is known: flight, frame traced round it, bubble, return.
            if (pointAtWithTarget is not null) await Pointing("pointage-element", PointAtButton);

            // An estimate: a zone round the place, never a frame (0.13.0-beta.2 onwards).
            if (pointAtTarget is not null)
            {
                // PointingConfidence does not exist in 0.12.10, which compiles this file too.
                var confidenceType = Nullable.GetUnderlyingType(pointingTarget!.GetConstructors()[0].GetParameters().First(parameter => parameter.Name == "Confidence").ParameterType)!;
                var confidence = Enum.Parse(confidenceType, "Low");
                // By parameter name, so later optional parameters (Accompany, beta.4) keep their defaults.
                var constructor = pointingTarget!.GetConstructors()[0];
                var values = new Dictionary<string, object?>
                {
                    ["Location"] = attachment, ["DisplayFrame"] = frame, ["Label"] = "La pièce jointe", ["Confidence"] = confidence, ["ZoneRadius"] = ZoneDips * scale,
                };
                var target = constructor.Invoke(constructor.GetParameters()
                    .Select(parameter => values.TryGetValue(parameter.Name!, out var value) ? value : parameter.DefaultValue).ToArray());
                await Pointing("pointage-zone", () => pointAtTarget.Invoke(model, [target]));
            }

            // A bare point, as every [POINT] tag gives until 0.13.2.
            await Pointing("pointage-point", () => model.PointAt(paperclip, frame, null));

            // Showing a click on the element.
            await Pointing("clic", PointAtButton, async () =>
            {
                await Task.Delay(700);
                model.ShowPointerClick();
            });

            // Not found.
            if (notFound is not null)
            {
                await AtHome();
                recorder.Start("introuvable");
                await Task.Delay(400);
                notFound.Invoke(model, null);
                await Task.Delay(3400);
                await recorder.Stop();
                recorded.Add("introuvable");
            }

            // Windows' "show animations" off (or Réduire les animations): no flight, a short fade.
            if (reduceMotion is not null)
            {
                reduceMotion.SetValue(model, true);
                try { await Pointing("mouvement-reduit", PointAtButton); }
                finally { reduceMotion.SetValue(model, false); }
            }

            await AtHome();
            notes.Add($"demos: {string.Join(", ", recorded)} ({recorder.FramesWritten} frames at {DemoRecorder.Dpi} DPI)");
        }

        // Moves the mouse from origin along origin + path(t), t from 0 to 1 over the given seconds, at about 60 Hz.
        async Task MoveMouseAlong(ScreenPoint origin, double seconds, Func<double, Vector> path)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                var t = Math.Min(1, clock.Elapsed.TotalSeconds / seconds);
                var offset = path(t);
                MoveMouse(origin.X + offset.X * scale, origin.Y + offset.Y * scale);
                if (t >= 1) break;
                await Task.Delay(15);
            }
        }

        async Task WaitForMode(OverlayWindow window, string mode, int timeoutMilliseconds) =>
            await WaitUntil(() => Field(window, "buddyNavigationMode")?.ToString() == mode, timeoutMilliseconds, $"the pointer to be {mode}");

        void Capture(OverlayWindow window, string state)
        {
            window.UpdateLayout();
            var root = (FrameworkElement)window.Content;
            var size = new Size(root.ActualWidth, root.ActualHeight);
            foreach (var dpi in new[] { 96, 120, 144, 192 })
            {
                var pixelWidth = (int)Math.Ceiling(size.Width * dpi / 96);
                var pixelHeight = (int)Math.Ceiling(size.Height * dpi / 96);
                var layer = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
                layer.Render(root);
                foreach (var (name, background) in dpi == 96 ? new[] { ("graphite", "#1F1D26"), ("light", "#F3F2F7") } : new[] { ("graphite", "#1F1D26") })
                {
                    var composed = new DrawingVisual();
                    using (var context = composed.RenderOpen())
                    {
                        context.DrawRectangle(Theme.DS.Brush(Theme.DS.Hex(background)), null, new Rect(size));
                        context.DrawImage(layer, new Rect(size));
                    }
                    var image = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
                    image.Render(composed);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using var output = File.Create(Path.Combine(folder, $"{state}-{name}-{dpi}dpi.png"));
                    png.Save(output);
                }
            }
        }
    }

    /// <summary>Process CPU as a percentage of one core, over <see cref="Samples"/> windows after <see cref="Warmups"/>, from the
    /// process's cycle count (TotalProcessorTime only moves in 15.6 ms steps, too coarse for 0.2 %).</summary>
    private static async Task<List<double>> SampleCpu()
    {
        var values = new List<double>();
        for (var index = 0; index < Warmups + Samples; index++)
        {
            QueryProcessCycleTime(GetCurrentProcess(), out var before);
            var clock = Stopwatch.StartNew();
            await Task.Delay(SampleMilliseconds);
            QueryProcessCycleTime(GetCurrentProcess(), out var after);
            if (index >= Warmups) values.Add(100 * (after - before) / CyclesPerMillisecond / clock.Elapsed.TotalMilliseconds);
        }
        return values;
    }

    /// <summary>Process CPU while a synthetic mouse circles at about 60 Hz around <paramref name="center"/>, after
    /// <paramref name="warmupMilliseconds"/> of motion.</summary>
    private static async Task<List<double>> SampleMovingCpu(ScreenPoint center, int warmupMilliseconds)
    {
        var angle = 0.0;
        var mover = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(16) };
        mover.Tick += (_, _) =>
        {
            angle += 0.05;
            MoveMouse(center.X + 150 * Math.Cos(angle), center.Y + 150 * Math.Sin(angle));
        };
        mover.Start();
        try
        {
            await Task.Delay(warmupMilliseconds);
            return await SampleCpu();
        }
        finally
        {
            mover.Stop();
        }
    }

    private static double? cyclesPerMillisecond;

    /// <summary>Cycle counter ticks per millisecond, measured once by spinning this thread for 300 ms.</summary>
    private static double CyclesPerMillisecond => cyclesPerMillisecond ??= Calibrate();

    private static double Calibrate()
    {
        QueryThreadCycleTime(GetCurrentThread(), out var before);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 300) { }
        QueryThreadCycleTime(GetCurrentThread(), out var after);
        return Math.Max(1, (after - before) / clock.Elapsed.TotalMilliseconds);
    }

    private static double Percentile(List<double> values, double percentile) =>
        values.Count == 0 ? 0 : values.Order().ElementAt(Math.Max((int)Math.Ceiling(values.Count * percentile) - 1, 0));

    private static void ForceCollection()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    private static object? Field(object target, string name) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(target);

    private static async Task WaitUntil(Func<bool> condition, int timeoutMilliseconds, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > timeoutMilliseconds) throw new TimeoutException($"Timed out waiting for {what}.");
            await Task.Delay(10);
        }
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }

    private static void MoveMouse(double x, double y) => SetCursorPos((int)Math.Round(x), (int)Math.Round(y));

    /// <summary>Records the overlay's frames while a demonstration plays: at most one every 30 ms, rendered at 192 DPI,
    /// with the time, the viewport's top-left and the mouse, both in the monitor's DIPs. The pixels are copied on the UI
    /// thread and compressed (zlib, premultiplied BGRA) on the thread pool, so no WPF object leaves the UI thread.</summary>
    private sealed class DemoRecorder(OverlayWindow window, string folder, ScreenRect monitor, double scale)
    {
        public const double Dpi = 192;
        private const double MinimumGapMilliseconds = 30;
        private readonly Stopwatch clock = new();
        private readonly List<string> rows = [];
        private readonly List<Task> writes = [];
        private string scenario = "";
        private double lastFrameAt = double.NegativeInfinity;
        private int index;

        public int FramesWritten { get; private set; }

        public void Start(string name)
        {
            scenario = Path.Combine(folder, name);
            Directory.CreateDirectory(scenario);
            rows.Clear();
            writes.Clear();
            index = 0;
            lastFrameAt = double.NegativeInfinity;
            clock.Restart();
            CompositionTarget.Rendering += OnFrame;
        }

        public async Task Stop()
        {
            CompositionTarget.Rendering -= OnFrame;
            await Task.WhenAll(writes);
            File.WriteAllLines(Path.Combine(scenario, "frames.csv"), ["t,file,width,height,originX,originY,mouseX,mouseY", .. rows]);
        }

        private void OnFrame(object? sender, EventArgs e)
        {
            var at = clock.Elapsed.TotalMilliseconds;
            if (at - lastFrameAt < MinimumGapMilliseconds) return;
            lastFrameAt = at;
            var root = (FrameworkElement)window.Content;
            var width = (int)Math.Ceiling(root.ActualWidth * Dpi / 96);
            var height = (int)Math.Ceiling(root.ActualHeight * Dpi / 96);
            if (width <= 0 || height <= 0) return;
            var bitmap = new RenderTargetBitmap(width, height, Dpi, Dpi, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            var origin = Field(window, "viewportOrigin") is Point point ? point : new Point();
            GetCursorPos(out var mouse);
            var file = $"{index++:D4}.bgra.z";
            rows.Add(string.Join(',', [
                at.ToString("F1", System.Globalization.CultureInfo.InvariantCulture), file, width.ToString(), height.ToString(),
                origin.X.ToString("F2", System.Globalization.CultureInfo.InvariantCulture), origin.Y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                ((mouse.X - monitor.Left) / scale).ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                ((mouse.Y - monitor.Top) / scale).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)]));
            var path = Path.Combine(scenario, file);
            writes.Add(Task.Run(() =>
            {
                using var output = File.Create(path);
                using var zlib = new System.IO.Compression.ZLibStream(output, System.IO.Compression.CompressionLevel.Fastest);
                zlib.Write(pixels);
            }));
            FramesWritten++;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MousePoint { public int X; public int Y; }

    [DllImport("user32")] private static extern bool GetCursorPos(out MousePoint point);
    [DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("kernel32")] private static extern nint GetCurrentThread();
    [DllImport("kernel32")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32")] private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
    [DllImport("kernel32")] private static extern bool QueryProcessCycleTime(nint process, out ulong cycles);
}
