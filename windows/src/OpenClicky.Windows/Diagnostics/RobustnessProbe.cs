// Mission 9 and 10 (0.14): the in-process half of the robustness checks, run on the CI runner with
// "--pley-smoke-robustness <folder>". The other half (cold and warm start, idle cost, a second launch, a crash and
// a restart, Explorer restarting, a resolution change, the voice helpers ending with their pipe) drives the real
// app from windows/scripts/test-robustness.ps1.
//
// Here, in a throwaway data folder:
//   1. the diagnostics report is built, and its export is checked against a log seeded with a key, an e-mail, a
//      private address, a quoted dictation and the user's own name and paths: none of them may come out;
//   2. the diagnostics window is shown and captured;
//   3. the window is opened and closed 40 times, and the GDI, USER, handle and memory counters must not climb;
//   4. the launcher is searched with 5 000 and 20 000 rows, the clipboard history filled with 3 000 copies and
//      searched, each against a budget.
// Results: <folder>\results.txt (one line per check), measurements.json, diagnostics.png, export.txt, or error.txt.

using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Diagnostics;

namespace OpenClicky.Windows.Diagnostics;

internal static class RobustnessProbe
{
    internal const string Argument = "--pley-smoke-robustness";

    /// <summary>Planted in the seeded log; none may reach the export.</summary>
    private const string FakeKey = "sk-ant-api03-PROBEPROBEPROBEPROBEPROBEPROBE0123456789";
    private const string FakeEmail = "prenom.nom@exemple.fr";
    private const string FakePrivateUrl = "http://192.168.1.42:8080/hermes/profil";
    private const string FakeDictation = "Compte rendu confidentiel du rendez-vous avec le notaire mardi";

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var data = Path.Combine(folder, "data");
        Directory.CreateDirectory(data);
        // The data folder moves, the user's name and profile stay real: they are what the export must hide.
        OpenClickyPaths.OverrideRoots(null, data);
        AppLog.UseFile(Path.Combine(data, AppIdentity.Name, "Logs", "app.log"));
        try { return RunIsolated(folder); }
        catch (Exception error) { File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString()); return 1; }
        finally
        {
            AppLog.UseFile(null);
            OpenClickyPaths.ResetOverrides();
        }
    }

    private static int RunIsolated(string folder)
    {
        var results = new List<string>();
        var measurements = new Dictionary<string, object?>();
        var failures = 0;
        void Check(string name, bool passed, string detail = "")
        {
            results.Add($"{(passed ? "OK" : "ÉCHEC")} · {name}{(detail.Length > 0 ? " · " + detail : "")}");
            if (!passed) failures++;
        }

        var context = DiagnosticScrubContext.Current();
        SeedLog(context);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                // 1. The report and its export.
                var sources = new DiagnosticsSources
                {
                    Shortcuts = () => [new DiagnosticItem("Lanceur", "Alt + Espace · enregistré", "ok")],
                    Updates = () => [new DiagnosticItem("Canal de mise à jour", "Stable")],
                };
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var report = await DiagnosticsCollector.CollectAsync(sources, Dispatcher.CurrentDispatcher);
                measurements["reportMs"] = watch.Elapsed.TotalMilliseconds;
                string[] expected = ["versions", "models", "shortcuts", "processes", "data"];
                Check("rapport : versions, modèles, raccourcis, processus et données", expected.All(id => report.Sections.Any(section => section.Id == id)),
                    $"{report.Sections.Count} sections en {watch.Elapsed.TotalMilliseconds:0} ms");
                Check("erreurs récentes lues dans app.log et regroupées", report.RecentProblems.Count >= 3 && report.RecentProblems.Any(problem => problem.Count >= 2),
                    $"{report.RecentProblems.Count} entrées");
                var text = DiagnosticExport.Build(report, context);
                var json = DiagnosticExport.Build(report, context, json: true);
                File.WriteAllText(Path.Combine(folder, "export.txt"), text);
                File.WriteAllText(Path.Combine(folder, "export.json"), json);
                var leaked = Planted(context).Where(secret => text.Contains(secret, StringComparison.OrdinalIgnoreCase)
                    || json.Contains(secret, StringComparison.OrdinalIgnoreCase)).ToList();
                Check("export anonymisé : clé, e-mail, adresse privée, dictée, utilisateur, machine et profil retirés",
                    leaked.Count == 0 && DiagnosticAnonymizer.LooksClean(text, context) && DiagnosticAnonymizer.LooksClean(json, context),
                    leaked.Count == 0 ? $"{text.Length} caractères" : $"{leaked.Count} donnée(s) encore présente(s)");
                using (var parsed = JsonDocument.Parse(json))
                {
                    Check("export JSON lisible et versionné", parsed.RootElement.TryGetProperty("formatVersion", out var version) && version.GetInt32() == DiagnosticReport.FormatVersion);
                }

                // 2. The window, shown and captured.
                var window = new DiagnosticsWindow(sources) { Left = 40, Top = 40, ShowActivated = false };
                window.Show();
                var shown = await Until(() => window.Report is not null, TimeSpan.FromSeconds(15));
                await Settle();
                Check("page de diagnostic affichée", shown);
                Capture(window, Path.Combine(folder, "diagnostics.png"));
                window.Close();

                // 3. Open and close the window 40 times; the counters must settle.
                var gdi = new List<ResourceSample>();
                var user = new List<ResourceSample>();
                var handles = new List<ResourceSample>();
                var managed = new List<ResourceSample>();
                const int cycles = 40;
                for (var cycle = 0; cycle < cycles; cycle++)
                {
                    var loop = new DiagnosticsWindow(sources) { Left = 60, Top = 60, ShowActivated = false };
                    loop.Show();
                    await Until(() => loop.Report is not null, TimeSpan.FromSeconds(15));
                    loop.Close();
                    await Settle();
                    if (cycle % 4 != 3) continue;
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    var sample = ProcessMetrics.Current();
                    gdi.Add(new(cycle, sample.GdiObjects));
                    user.Add(new(cycle, sample.UserObjects));
                    handles.Add(new(cycle, sample.Handles));
                    managed.Add(new(cycle, GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0)));
                }
                void Leak(string name, List<ResourceSample> samples, double maxGrowth, string unit)
                {
                    var stats = ResourceTrend.Analyze(samples, warmupSamples: 2);
                    measurements[$"loop.{name}"] = stats;
                    Check($"{cycles} ouvertures et fermetures : {name} stable", !ResourceTrend.LooksLikeLeak(stats, maxGrowth),
                        $"de {samples.FirstOrDefault().Value:0.#} à {samples.LastOrDefault().Value:0.#} {unit}, croissance après chauffe {stats.Growth:0.#} (limite {maxGrowth})");
                }
                Leak("objets GDI", gdi, 40, "objets");
                Leak("objets USER", user, 40, "objets");
                Leak("handles", handles, 150, "handles");
                Leak("mémoire gérée", managed, 15, "Mo");

                // 4. The launcher and the clipboard history under load.
                foreach (var (rows, budget) in new[] { (5_000, 40.0), (20_000, 150.0) })
                {
                    var search = PerformanceBench.LauncherSearch(rows);
                    measurements[$"launcher.{rows}"] = search;
                    Check($"lanceur, {rows} lignes : recherche p95 sous {budget} ms", search.P95Ms <= budget,
                        $"médiane {search.MedianMs:0.0} ms, p95 {search.P95Ms:0.0} ms, max {search.MaxMs:0.0} ms ({search.Detail})");
                }
                var clip = PerformanceBench.ClipboardHistory(3_000);
                measurements["clipboard.add"] = clip.Add;
                measurements["clipboard.search"] = clip.Search;
                Check("presse-papiers, 3 000 copies : ajout p95 sous 5 ms", clip.Add.P95Ms <= 5,
                    $"médiane {clip.Add.MedianMs:0.00} ms, p95 {clip.Add.P95Ms:0.00} ms ({clip.Add.Detail})");
                Check("presse-papiers : recherche « pp » p95 sous 30 ms", clip.Search.P95Ms <= 30,
                    $"médiane {clip.Search.MedianMs:0.0} ms, p95 {clip.Search.P95Ms:0.0} ms ({clip.Search.Detail})");

                var after = ProcessMetrics.Current();
                measurements["process.end"] = after;
                exitCode = failures == 0 ? 0 : 2;
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                exitCode = 1;
            }
            finally
            {
                File.WriteAllLines(Path.Combine(folder, "results.txt"), results);
                File.WriteAllText(Path.Combine(folder, "measurements.json"), JsonSerializer.Serialize(measurements, new JsonSerializerOptions { WriteIndented = true }));
                app.Shutdown(exitCode);
            }
        };
        app.Run();
        return exitCode;
    }

    /// <summary>A log with personal data in it, the way a real one could have: the export must hide every piece.</summary>
    private static void SeedLog(DiagnosticScrubContext context)
    {
        var home = context.HomeDirectory ?? @"C:\Users\inconnu";
        for (var repeat = 0; repeat < 3; repeat++)
        {
            AppLog.Write($"launcher: RegisterHotKey failed hwnd=0x1A2B id={9 + repeat} shortcut=Alt+Space error=1409 (Hot key is already registered.) saved=0");
        }
        AppLog.Write($"error: unhandled on the UI thread: System.IO.IOException: The process cannot access the file '{home}\\Documents\\Contrat client.docx' because it is being used by another process.");
        AppLog.Write($"   at OpenClicky.Windows.Notes.NoteWindows.Save(String path)");
        AppLog.Write($"answers: request failed with key {FakeKey} for {FakeEmail} via {FakePrivateUrl}");
        AppLog.Write($"dictation: insertion failed in \"{FakeDictation}\" (user {context.UserName} on {context.MachineName})");
        AppLog.Write("ui: the window has not answered for 5.0 s while running Dispatcher.Invoke");
        AppLog.Write("launch: ready");
    }

    private static IEnumerable<string> Planted(DiagnosticScrubContext context)
    {
        yield return FakeKey;
        yield return FakeEmail;
        yield return "192.168.1.42";
        yield return FakeDictation;
        yield return "Contrat client";
        if (context.HomeDirectory is { Length: > 3 } home) yield return home;
        if (context.UserName is { Length: >= 2 } name) yield return name;
        if (context.MachineName is { Length: >= 2 } machine) yield return machine;
    }

    private static async Task<bool> Until(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) return false;
            await Task.Delay(25);
        }
        return true;
    }

    private static async Task Settle()
    {
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(30);
    }

    private static void Capture(Window window, string path)
    {
        if (window.Content is not FrameworkElement root || root.ActualWidth < 1) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var context = background.RenderOpen())
        {
            context.DrawRectangle(window.Background ?? Brushes.Black, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        image.Render(background);
        image.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
