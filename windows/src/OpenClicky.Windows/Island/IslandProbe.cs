//
//  IslandProbe.cs
//  PleyCompanion 0.13.1
//
//  `--pley-smoke-island <folder>`: the island alone (an IslandCompanionModel and its windows, no
//  pointer, no orb, a throwaway profile), driven through its states, captured and measured. The CI
//  copies this same file into the previous version and runs both, so before and after come from one
//  harness: what only exists from 0.13.1 (the graphite style, the frame loop that rests, the island
//  palette) is reached by reflection and skipped where absent.
//
//  Writes, per run: PNG of each state on a dark and a light page at 96 DPI, and of the main states at
//  120, 144 and 192 DPI (WPF raster exports of the island's window, the shadow included); the hover
//  and the rest gauge driven by the real mouse; results.txt and metrics.json (frames drawn and CPU
//  with the island at rest, rest-to-open time, memory after 100 openings). The checks that fail the
//  run only apply to 0.13.1 and later.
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
using OpenClicky.Core.Shortcuts;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Island;

internal static class IslandProbe
{
    private static readonly double[] Scales = [1, 1.25, 1.5, 2];
    private static readonly Color DarkPage = Color.FromRgb(0x20, 0x21, 0x24);
    private static readonly Color LightPage = Color.FromRgb(0xF3, 0xF3, 0xF3);
    private const string OpensOnRestKey = "pley.island.openOnRest";

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        OpenClickyPaths.OverrideRoots(folder, folder);
        try { return RunIsolated(folder); }
        catch (Exception e) { File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString()); return 1; }
        finally { OpenClickyPaths.ResetOverrides(); }
    }

    private static int RunIsolated(string folder)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var notes = new List<string>();
        var failures = new List<string>();
        var version = typeof(IslandProbe).Assembly.GetName().Version?.ToString() ?? "?";
        var isPley = typeof(IslandProbe).Assembly.GetType("OpenClicky.Windows.Theme.PleyIslandPalette") is not null;

        app.Startup += async (_, _) =>
        {
            using var screens = new Screens();
            var preferences = Preferences.InMemory();
            var hub = new IslandCompanionModel();
            IslandWindowManager? manager = null;
            try
            {
                manager = new IslandWindowManager(hub, null, screens, preferences);
                var primary = screens.Primary() ?? screens.All().First();
                var center = new PixelPoint(primary.Bounds.Left + primary.Bounds.Width / 2, primary.Bounds.Top + primary.Bounds.Height / 2);
                MoveMouse(center.X, center.Y);
                manager.Show();
                await Task.Delay(1200);
                var window = manager.Windows.FirstOrDefault(candidate => candidate.Screen.DeviceName == primary.DeviceName) ?? manager.Windows[0];
                var model = window.Model;
                var pollTimer = typeof(IslandWindowManager).GetField("hoverPollTimer", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(manager) as DispatcherTimer;
                notes.Add($"version {version}, screen scale {primary.Scale:0.##}, style {model.Look}, Pley palette: {isPley}");

                async Task Shot(string name, bool allScales = false, double settle = 0.9)
                {
                    await Task.Delay(TimeSpan.FromSeconds(settle));
                    try
                    {
                        foreach (var scale in allScales ? Scales : [1.0])
                        {
                            Save(window, Path.Combine(folder, $"{name}@{scale * 100:0}-dark.png"), scale, DarkPage);
                            if (scale == 1) Save(window, Path.Combine(folder, $"{name}@{scale * 100:0}-light.png"), scale, LightPage);
                        }
                    }
                    catch (Exception e) { notes.Add($"capture {name} failed: {e.GetType().Name} {e.Message}"); }
                }

                // Deterministic states: the hover poll is paused so it cannot undo what the probe sets.
                pollTimer?.Stop();
                await Shot("collapsed", allScales: true);
                foreach (var progress in new[] { 0.0, 0.5, 1.0 })
                {
                    model.SetRestProgress(progress);
                    await Shot($"gauge-{progress * 100:0}", allScales: progress == 0.5, settle: 0.4);
                }
                model.SetRestProgress(0);
                await Task.Delay(400);

                // The busy strip.
                hub.VoiceState = CompanionVoiceState.Listening;
                for (var index = 0; index < 12; index++)
                {
                    hub.CurrentAudioPowerLevel = 0.25 + 0.2 * Math.Sin(index);
                    await Task.Delay(50);
                }
                await Shot("strip-listening", allScales: true, settle: 0.2);
                hub.VoiceState = CompanionVoiceState.Processing;
                await Shot("strip-thinking");
                hub.VoiceState = CompanionVoiceState.Responding;
                hub.LastTranscript = "où se trouve le bouton d’enregistrement ?";
                hub.AnsweringSourceName = "Claude";
                await Shot("strip-speaking");
                hub.VoiceState = CompanionVoiceState.Idle;
                hub.LastTranscript = null;
                hub.AnsweringSourceName = null;
                hub.AgentActivityText = "lit README.md";
                await Shot("strip-agent");
                hub.AgentActivityText = null;
                await Task.Delay(800);

                // The open panel, then the styles.
                manager.OpenPanel();
                await Shot("panel", allScales: true, settle: 1.2);
                hub.EngineWarning = IslandEngineWarning.Make("Parakeet", "needs its 465 MB download", "télécharger");
                hub.EngineBlockedPillLabel = "télécharger ›";
                await Shot("panel-engine-warning");
                var lookType = typeof(IslandLook);
                foreach (var name in new[] { "Glass", "Blend", "Black", "Graphite" })
                {
                    if (!Enum.TryParse(lookType, name, out var look)) continue;
                    model.Look = (IslandLook)look!;
                    await Shot($"panel-style-{name.ToLowerInvariant()}", settle: 0.6);
                }
                manager.CloseAll();
                await Shot("collapsed-attention", settle: 1.0);
                hub.EngineWarning = null;
                hub.EngineBlockedPillLabel = null;
                await Task.Delay(600);

                // The composer and the cards.
                hub.OpenTextComposer();
                await Shot("composer", settle: 1.0);
                hub.CloseTextComposer();
                await Task.Delay(700);
                hub.PermissionPrompt = new PermissionPrompt(PermissionStep.Microphone, new PermissionStatus());
                await Shot("card-permission", allScales: true, settle: 1.0);
                hub.PermissionPrompt = null;
                await Task.Delay(700);
                hub.ConnectPrompt = new AppConnectPrompt("gmail", "Gmail", "gmail", null,
                    new[] { "Écrire un e-mail", "Trouver la facture de la semaine dernière", "Archiver les lettres d’information" });
                await Shot("card-connect", settle: 1.0);
                hub.ConnectPrompt = null;
                await Task.Delay(700);
                var inputs = new FirstRunTourCardInputs(DictationHotkey.RightControl, CanAsk: true, UsesAgent: true, MicrophoneName: "Réseau de microphones (Realtek)");
                hub.TourCard = FirstRunTourCards.Make(FirstRunTourStep.Meet, inputs);
                await Shot("card-tour-meet", settle: 1.0);
                hub.TourCard = FirstRunTourCards.Make(FirstRunTourStep.Dictate, inputs);
                await Shot("card-tour-dictate", settle: 1.6);
                hub.TourCard = null;
                await Task.Delay(1500);

                // Frames and CPU with the island at rest (the poll back on, the mouse far away).
                pollTimer?.Start();
                MoveMouse(center.X, center.Y);
                await Task.Delay(2500);
                var framesField = typeof(IslandWindow).GetField("RenderedFrames", BindingFlags.Public | BindingFlags.Static);
                var framesBefore = framesField?.GetValue(null) as long?;
                var process = Process.GetCurrentProcess();
                process.Refresh();
                var cpuBefore = process.TotalProcessorTime;
                var clock = Stopwatch.StartNew();
                await Task.Delay(5000);
                process.Refresh();
                var idleCpuPercent = (process.TotalProcessorTime - cpuBefore).TotalMilliseconds / clock.Elapsed.TotalMilliseconds * 100;
                var framesAtRest = framesField?.GetValue(null) is long framesAfter && framesBefore is long before ? framesAfter - before : (long?)null;
                var restingProperty = typeof(IslandWindow).GetProperty("IsRendering");
                var loopRests = restingProperty?.GetValue(window) is bool rendering ? !rendering : (bool?)null;
                notes.Add($"at rest 5 s: island frames {framesAtRest?.ToString() ?? "n/a (drawn every frame)"}, loop resting: {loopRests?.ToString() ?? "n/a"}, process CPU {idleCpuPercent:F2} % of one core");
                if (isPley)
                {
                    if (framesAtRest is not 0) failures.Add($"frames drawn at rest: {framesAtRest}");
                    if (loopRests is not true) failures.Add("the island's frame loop does not rest");
                }

                // The hover with "open on rest" off: the handle lights up (the old build shows its "click to open" band).
                var handle = window.RestZoneInPixels();
                var onHandle = new PixelPoint(handle.Left + handle.Width / 2, handle.Top + Math.Max(1, handle.Height / 2));
                preferences.Set(OpensOnRestKey, false);
                MoveMouse(onHandle.X, onHandle.Y);
                await Shot("hover-click-only", settle: 0.6);
                MoveMouse(center.X, center.Y);
                await Task.Delay(900);
                preferences.Set(OpensOnRestKey, true);

                // Resting on the handle (0.12.9's rest, unchanged): the gauge fills, then the panel opens.
                MoveMouse(onHandle.X, onHandle.Y);
                var restClock = Stopwatch.StartNew();
                await Shot("rest-charging", settle: 0.4);
                double? restToOpenMs = null;
                while (restClock.Elapsed.TotalSeconds < 3)
                {
                    if (model.Expansion == IslandExpansion.Full) { restToOpenMs = restClock.Elapsed.TotalMilliseconds; break; }
                    await Task.Delay(10);
                }
                notes.Add($"rest to open: {restToOpenMs?.ToString("F0") ?? "did not open"} ms (0.6 s delay, 50 ms poll)");
                if (restToOpenMs is null) failures.Add("resting on the handle did not open the island");
                await Shot("rest-open", settle: 0.6);
                MoveMouse(center.X, center.Y);
                await Task.Delay(1200);
                notes.Add($"after leaving: {model.Expansion}");
                if (model.Expansion != IslandExpansion.Collapsed) failures.Add($"the island stayed {model.Expansion} after the pointer left");

                // Memory after 100 openings and closings.
                GC.Collect();
                GC.WaitForPendingFinalizers();
                process.Refresh();
                var memoryBefore = process.PrivateMemorySize64;
                for (var cycle = 0; cycle < 100; cycle++)
                {
                    manager.OpenPanel();
                    await Task.Delay(120);
                    manager.CloseAll();
                    await Task.Delay(120);
                }
                await Task.Delay(1500);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                process.Refresh();
                var memoryGrowth = process.PrivateMemorySize64 - memoryBefore;
                notes.Add($"private memory after 100 openings: {memoryGrowth / 1048576.0:+0.00;-0.00} MB");

                // The island's own words and the palette (0.13.1).
                if (isPley)
                {
                    var status = hub.CompactStatusText;
                    if (status.Contains("clicky", StringComparison.OrdinalIgnoreCase)) failures.Add($"status still says {status}");
                    var palette = typeof(IslandProbe).Assembly.GetType("OpenClicky.Windows.Theme.PleyIslandPalette");
                    if (palette?.GetProperty("Tokens")?.GetValue(null) is IEnumerable tokens)
                    {
                        var premium = new ResourceDictionary { Source = new Uri($"pack://application:,,,/{typeof(IslandProbe).Assembly.GetName().Name};component/Theme/PleyPremium.xaml", UriKind.Absolute) };
                        foreach (var token in tokens)
                        {
                            var key = (string)token.GetType().GetField("Item1")!.GetValue(token)!;
                            var color = (Color)token.GetType().GetField("Item2")!.GetValue(token)!;
                            if (premium[key] is not SolidColorBrush brush || brush.Color != color) failures.Add($"PleyPremium.xaml {key} does not match the palette");
                        }
                        notes.Add("tokens: Pley.Island.* and Pley.Text.Tertiary in PleyPremium.xaml match the code palette");
                    }
                }

                var metrics = new
                {
                    version,
                    screenScale = primary.Scale,
                    style = model.Look.ToString(),
                    islandFramesAtRest5s = framesAtRest,
                    islandLoopRests = loopRests,
                    processCpuAtRestPercent = idleCpuPercent,
                    restToOpenMs,
                    privateMemoryGrowthAfter100OpeningsBytes = memoryGrowth,
                    failures,
                };
                File.WriteAllText(Path.Combine(folder, "metrics.json"), JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
                notes.Add("PNG: WPF raster exports of the island's window at 96/120/144/192 DPI over a dark and a light page; high contrast and physical mixed-DPI monitors remain manual checks.");
                notes.AddRange(failures.Select(failure => "FAILED: " + failure));
                File.WriteAllLines(Path.Combine(folder, "results.txt"), notes);
                manager.Dispose();
                app.Shutdown(failures.Count == 0 ? 0 : 2);
            }
            catch (Exception e)
            {
                File.WriteAllLines(Path.Combine(folder, "results.txt"), notes);
                File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString());
                manager?.Dispose();
                app.Shutdown(1);
            }
        };
        return app.Run();
    }

    /// <summary>The island's window as WPF draws it (shadow included) over a plain page, at <paramref name="scale"/>.</summary>
    private static void Save(IslandWindow window, string path, double scale, Color page)
    {
        if (window.Content is not FrameworkElement root) return;
        var width = Math.Max(1, window.ActualWidth);
        var height = Math.Max(1, window.ActualHeight);
        var pixelWidth = (int)Math.Ceiling(width * scale);
        var pixelHeight = (int)Math.Ceiling(height * scale);
        var island = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        island.Render(root);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(page), null, new Rect(0, 0, width, height));
            context.DrawImage(island, new Rect(0, 0, width, height));
        }
        var composed = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        composed.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(composed));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void MoveMouse(double x, double y) => SetCursorPos((int)Math.Round(x), (int)Math.Round(y));

    [DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
}
