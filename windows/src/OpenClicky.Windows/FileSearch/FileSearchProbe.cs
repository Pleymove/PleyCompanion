// The file search measured and driven like a person uses it, on a throwaway tree of about 5 000 files:
// A. the fallback folder scan (cold), B. the provider's search latency on that tree, C. the real Windows index of the
// machine when it answers (latency only, never a pass/fail check: CI runners may run without the indexer),
// D. the real launcher with real keys sent through SendInput: results, preview pane, copy path, Ctrl + K menu,
// confirmation before a script starts (the script is never run), exclusion of a folder, files mode with 50 rows.
//
// Run with "--pley-smoke-files <folder>". Writes <folder>\results.txt (one line per check), metrics.json, PNG captures
// of the results with their preview at 100, 125, 150 and 200 %, or error.txt with the failing check.

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.FileSearch;
using OpenClicky.Core.Launcher;
using OpenClicky.Windows.Launcher;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.FileSearch;

internal static class FileSearchProbe
{
    internal const string Argument = "--pley-smoke-files";

    private const int Control = 0x11, Shift = 0x10, Alt = 0x12, Space = 0x20, Enter = 0x0D, Escape = 0x1B, Back = 0x08,
        Down = 0x28, A = 0x41, C = 0x43, K = 0x4B;

    private sealed class Unavailable : IFileIndex
    {
        public Task<IReadOnlyList<FileHit>?> QueryAsync(string sql, CancellationToken token) => Task.FromResult<IReadOnlyList<FileHit>?>(null);
    }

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
        var results = new List<string>();
        var metrics = new Dictionary<string, object?>();
        app.Startup += async (_, _) =>
        {
            LauncherWindow? window = null;
            try
            {
                var tree = Path.Combine(folder, "arbre");
                var (report, picture, script, marker, excluded) = BuildTree(tree);
                metrics["treeEntries"] = Directory.EnumerateFileSystemEntries(tree, "*", SearchOption.AllDirectories).Count();

                // A. The fallback scan, cold.
                // The runner's temporary folder is under AppData, which the default exclusions hide: keep the others.
                string[] probeExclusions = ["node_modules", ".git", "$Recycle.Bin"];
                var timer = Stopwatch.StartNew();
                var scanned = await Task.Run(() => FolderScan.Scan([tree], FileExclusions.FromPreferences(probeExclusions), FolderScan.DefaultMaxEntries,
                    FolderScan.DefaultMaxDepth, CancellationToken.None));
                metrics["scanColdMs"] = Math.Round(timer.Elapsed.TotalMilliseconds, 1);
                metrics["scanEntries"] = scanned.Count;
                Check(scanned.Count > 4000, $"Le parcours de secours liste {scanned.Count} éléments en {timer.Elapsed.TotalMilliseconds:0} ms");
                Check(!scanned.Any(hit => hit.Path.Contains(@"\node_modules\", StringComparison.OrdinalIgnoreCase)),
                    "Le parcours de secours ignore node_modules");
                Check(!scanned.Any(hit => hit.Name.StartsWith("caché", StringComparison.Ordinal)), "Le parcours de secours ignore les fichiers cachés");

                // B. The provider on that tree, without the index.
                var preferences = new Preferences(Path.Combine(folder, "probe-preferences.json"));
                preferences.Set(FileSearchSettings.Excluded, probeExclusions);
                var provider = FileSearchModule.Create(new DesktopActionExecutor(), preferences, new Unavailable(), () => [tree]);
                var latencies = new Dictionary<string, object>();
                foreach (var text in new[] { "rapport", "factur", "notes 12", "facture-1 .pdf", "vacances", "introuvable-xyz" })
                {
                    await provider.SearchAsync(new LauncherQuery(text), CancellationToken.None);
                    var samples = new List<double>();
                    for (var run = 0; run < 15; run++)
                    {
                        var watch = Stopwatch.StartNew();
                        await provider.SearchAsync(new LauncherQuery(text), CancellationToken.None);
                        samples.Add(watch.Elapsed.TotalMilliseconds);
                    }
                    latencies[text] = Summary(samples);
                }
                metrics["fallbackSearchMs"] = latencies;
                var worst = latencies.Values.Cast<Dictionary<string, double>>().Max(s => s["p95"]);
                Check(worst < 150, $"Recherche de secours : 95 % des requêtes sous {worst:0.0} ms (seuil 150 ms)");
                var top = await provider.SearchAsync(new LauncherQuery("rapport annuel"), CancellationToken.None);
                Check(top.Count > 0 && top[0].Title == Path.GetFileName(report), $"« rapport annuel » donne d’abord « {top.FirstOrDefault()?.Title} »");
                var pdfs = await provider.SearchAsync(new LauncherQuery("facture-1 .pdf"), CancellationToken.None);
                Check(pdfs.Count > 0 && pdfs.All(row => row.Title.EndsWith(".pdf", StringComparison.Ordinal)), "Le filtre « .pdf » ne garde que des PDF");
                var preview = await top[0].LoadPreview!(CancellationToken.None);
                Check(preview?.Text?.StartsWith("Rapport annuel", StringComparison.Ordinal) == true, "L’aperçu lit le début du fichier texte");

                // C. The machine's real Windows index, when it answers.
                metrics["windowsIndex"] = await MeasureIndex();

                // D. The real launcher, driven with real keys.
                var providers = new LauncherProviderRegistry();
                providers.Register(provider);
                using var screens = new Screens();
                window = new LauncherWindow(screens, new DesktopActionExecutor(), preferences, new LocalToolRegistry(), providers);
                await window.Load();

                await OpenAsync();
                // From the last key press to the file rows on screen (debounce 120 ms included), polled every 5 ms.
                var shownSamples = new List<double>();
                foreach (var text in new[] { "facture-12", "notes 07", "rapport annuel" })
                {
                    await Keys(Control, A);
                    await Keys(Back);
                    await Settle();
                    Send(text.SelectMany(letter => new[]
                    {
                        NativeMethods.KeyboardInput(0, letter, NativeMethods.KEYEVENTF_UNICODE),
                        NativeMethods.KeyboardInput(0, letter, NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP),
                    }).ToArray());
                    var shown = Stopwatch.StartNew();
                    while (!FileRows().Any() && shown.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(5);
                    shownSamples.Add(shown.Elapsed.TotalMilliseconds);
                    Check(FileRows().Any(), $"« {text} » : les fichiers s’affichent {shown.Elapsed.TotalMilliseconds:0} ms après la dernière touche");
                }
                metrics["launcherRowsAfterLastKeyMs"] = Summary(shownSamples);
                await Settle();
                await Select(Path.GetFileName(report));
                await WaitUntil(() => window!.PreviewShown && window.PreviewText.Text.StartsWith("Rapport annuel", StringComparison.Ordinal));
                Check(window.PreviewShown && window.PreviewText.Text.StartsWith("Rapport annuel", StringComparison.Ordinal),
                    "Le volet d’aperçu montre le début du rapport");
                Capture("fichier-texte");

                await Keys(Control, Shift, C);
                Check(Clipboard.GetText() == report, "Ctrl + Maj + C copie le chemin complet");
                await OpenAsync();
                await Type("rapport annuel");
                await Select(Path.GetFileName(report));
                await Keys(Control, K);
                var titles = window.ActionList.Items.Cast<LauncherMenuEntry>().Select(entry => entry.Title).ToList();
                // The launcher adds its own actions (favourites, alias, shortcut) after the module's.
                Check(titles.Take(5).SequenceEqual(["Ouvrir", "Ouvrir le dossier", "Copier le chemin", "Ouvrir avec…", "Exclure « Documents » de la recherche"]),
                    $"Ctrl + K propose : {string.Join(", ", titles)}");
                Capture("menu-fichier");
                await Keys(Escape);

                await Keys(Control, A);
                await Type("vacances");
                await Select(Path.GetFileName(picture));
                await WaitUntil(() => window!.PreviewImage.Source != null);
                Check(window.PreviewImage.Source != null, "Le volet d’aperçu montre l’image");
                Capture("fichier-image");

                await Keys(Control, A);
                await Type("installer-outil");
                await Select(Path.GetFileName(script));
                await Keys(Enter);
                Check(window.Confirming, "Entrée sur un script demande d’abord « Lancer … ? »");
                Capture("confirmation-script");
                await Keys(Escape);
                await Task.Delay(500);
                Check(!window.Confirming && !File.Exists(marker), "Échap annule : le script n’a pas été lancé");

                await Keys(Control, A);
                await Type("ancien contrat");
                await Select("ancien contrat.txt");
                await Keys(Control, K);
                await Type("exclure");
                await Keys(Enter);
                await Settle();
                Check(!FileRows().Contains("ancien contrat.txt"), "« Exclure » retire le dossier des résultats, le lanceur reste ouvert");
                Check(preferences.GetStringArray(FileSearchSettings.Excluded)?.Contains(excluded) == true, "Le dossier exclu est enregistré dans les préférences");

                // Undo from the launcher itself: « exclus » lists the excluded folders, Entrée restores one.
                await Keys(Control, A);
                await Type("exclus");
                await Select("Exclu de la recherche : Archives");
                Capture("dossiers-exclus");
                await Keys(Enter);
                await Settle();
                Check(preferences.GetStringArray(FileSearchSettings.Excluded)?.Contains(excluded) == false && window.IsVisible,
                    "« exclus » puis Entrée rétablit le dossier, le lanceur reste ouvert");
                await Keys(Control, A);
                await Type("ancien contrat");
                await WaitUntil(() => FileRows().Contains("ancien contrat.txt"));
                Check(FileRows().Contains("ancien contrat.txt"), "Le fichier du dossier rétabli réapparaît");

                await Keys(Control, A);
                await Type("Rechercher des fichiers");
                await Select("Rechercher des fichiers");
                await Keys(Enter);
                await Type("facture");
                await WaitUntil(() => FileRows().Count() > 8);
                Check(FileRows().Count() > 8 && FileRows().Count() <= LauncherProviderRegistry.MaxPerScope,
                    $"Le mode « Rechercher des fichiers » montre {FileRows().Count()} factures (8 hors de ce mode)");
                Capture("mode-fichiers");
                await Keys(Escape);
                await Keys(Escape);

                File.WriteAllLines(Path.Combine(folder, "results.txt"), results);
                File.WriteAllText(Path.Combine(folder, "metrics.json"), JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
                window.Close();
                app.Shutdown(0);
            }
            catch (Exception e)
            {
                File.WriteAllLines(Path.Combine(folder, "results.txt"), results);
                File.WriteAllText(Path.Combine(folder, "metrics.json"), JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
                File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString());
                window?.Close();
                app.Shutdown(1);
            }

            void Check(bool passed, string label)
            {
                if (!passed) throw new InvalidOperationException("Échec : " + label);
                results.Add("✓ " + label);
            }

            IEnumerable<string> FileRows() => window!.Results.Items.Cast<object>()
                .Where(row => Property(row, "Category") == FileSearchProvider.Category)
                .Select(row => Property(row, "Name") ?? "");

            string? SelectedName() => window!.Results.SelectedItem is { } row ? Property(row, "Name") : null;

            async Task OpenAsync()
            {
                var launcher = window!;
                var handle = new WindowInteropHelper(launcher).Handle;
                if (!launcher.IsVisible && launcher.HasShortcut)
                {
                    Send(NativeMethods.VirtualKeyInput(Alt, false), NativeMethods.VirtualKeyInput(Space, false),
                        NativeMethods.VirtualKeyInput(Space, true), NativeMethods.VirtualKeyInput(Alt, true));
                    await WaitUntil(() => launcher.IsVisible);
                }
                if (!launcher.IsVisible) launcher.Toggle();
                for (var attempt = 0; attempt < 20 && NativeMethods.GetForegroundWindow() != handle; attempt++)
                {
                    SetForegroundWindow(handle);
                    launcher.Activate();
                    await Task.Delay(50);
                }
                if (NativeMethods.GetForegroundWindow() != handle) throw new InvalidOperationException("Le lanceur n’a pas le premier plan : les touches ne lui arriveraient pas.");
                await Settle();
            }

            async Task Select(string name)
            {
                await Settle();
                for (var step = 0; step < 60 && SelectedName() != name; step++) await Keys(Down);
                Check(SelectedName() == name, $"« {name} » est sélectionné au clavier");
                await Task.Delay(250);
                await Idle();
            }

            async Task Settle()
            {
                var field = typeof(LauncherWindow).GetField("pending", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var watch = Stopwatch.StartNew();
                while (field.GetValue(window) != null && watch.Elapsed < TimeSpan.FromSeconds(15)) await Task.Delay(20);
                await Idle();
            }

            async Task Keys(params int[] chord)
            {
                Send(chord.Select(key => NativeMethods.VirtualKeyInput(key, false))
                    .Concat(chord.Reverse().Select(key => NativeMethods.VirtualKeyInput(key, true))).ToArray());
                await Idle();
            }

            async Task Type(string text)
            {
                Send(text.SelectMany(letter => new[]
                {
                    NativeMethods.KeyboardInput(0, letter, NativeMethods.KEYEVENTF_UNICODE),
                    NativeMethods.KeyboardInput(0, letter, NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP),
                }).ToArray());
                await Idle();
                await Settle();
            }

            async Task Idle()
            {
                await Task.Delay(110);
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }

            async Task WaitUntil(Func<bool> condition)
            {
                var watch = Stopwatch.StartNew();
                while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(20);
                await Idle();
            }

            void Capture(string state)
            {
                var root = (FrameworkElement)window!.Content;
                window.UpdateLayout();
                foreach (var dpi in new[] { 96, 120, 144, 192 })
                {
                    var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi / 96),
                        (int)Math.Ceiling(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
                    image.Render(root);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using var output = File.Create(Path.Combine(folder, $"{state}-{dpi}dpi.png"));
                    png.Save(output);
                }
            }
        };
        return app.Run();
    }

    /// <summary>The real index of this machine: whether it answers, the first connection and the query latency.</summary>
    private static async Task<Dictionary<string, object?>> MeasureIndex()
    {
        var measure = new Dictionary<string, object?>();
        using var index = new WindowsSearchIndex();
        var samples = new List<double>();
        var counts = new Dictionary<string, int>();
        var terms = new[] { "readme", "setup", "notepad", "config", "licen" };
        try
        {
            foreach (var round in Enumerable.Range(0, 4))
                foreach (var term in terms)
                {
                    var sql = FileSearchSql.Build(FileSearchQuery.Parse(term)!, FileExclusions.FromPreferences(null));
                    var watch = Stopwatch.StartNew();
                    var hits = await index.QueryAsync(sql, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
                    if (hits is null) { measure["available"] = false; return measure; }
                    if (round > 0) samples.Add(watch.Elapsed.TotalMilliseconds);
                    counts[term] = hits.Count;
                }
            measure["available"] = true;
            measure["connectMs"] = Math.Round(index.LastConnect.TotalMilliseconds, 1);
            measure["queryMs"] = Summary(samples);
            measure["rows"] = counts;
        }
        catch (Exception error)
        {
            measure["available"] = false;
            measure["error"] = error.GetType().Name;
        }
        return measure;
    }

    private static Dictionary<string, double> Summary(List<double> samples)
    {
        var sorted = samples.Order().ToList();
        double At(double q) => sorted.Count == 0 ? 0 : Math.Round(sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(q * sorted.Count) - 1)], 2);
        return new() { ["p50"] = At(0.5), ["p95"] = At(0.95), ["max"] = sorted.Count == 0 ? 0 : Math.Round(sorted[^1], 2) };
    }

    /// <summary>About 5 000 entries under Documents, Images and Téléchargements, plus the rows the launcher checks.</summary>
    private static (string Report, string Picture, string Script, string Marker, string Excluded) BuildTree(string tree)
    {
        if (Directory.Exists(tree)) Directory.Delete(tree, recursive: true);
        var documents = Directory.CreateDirectory(Path.Combine(tree, "Documents")).FullName;
        var invoices = Directory.CreateDirectory(Path.Combine(documents, "Factures", "2026")).FullName;
        for (var i = 0; i < 200; i++) File.WriteAllText(Path.Combine(invoices, $"facture-{i:000}.pdf"), "%PDF-1.4");
        for (var project = 0; project < 60; project++)
        {
            var folder = Directory.CreateDirectory(Path.Combine(documents, "Projets", $"projet {project:00}", "notes")).FullName;
            for (var note = 0; note < 75; note++) File.WriteAllText(Path.Combine(folder, $"notes {note:00}.md"), $"# Note {note}");
        }
        var report = Path.Combine(documents, "Rapport annuel 2026.txt");
        File.WriteAllText(report, "Rapport annuel 2026\n\nChiffre d’affaires en hausse.\nÉquipe : 12 personnes.\n");
        Directory.CreateDirectory(Path.Combine(documents, "rapports"));
        var modules = Directory.CreateDirectory(Path.Combine(documents, "node_modules", "outil")).FullName;
        File.WriteAllText(Path.Combine(modules, "rapport annuel cache.js"), "");
        var hidden = Path.Combine(documents, "caché rapport annuel.txt");
        File.WriteAllText(hidden, "");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        var excluded = Directory.CreateDirectory(Path.Combine(tree, "Archives")).FullName;
        File.WriteAllText(Path.Combine(excluded, "ancien contrat.txt"), "Contrat de 2019");

        var pictures = Directory.CreateDirectory(Path.Combine(tree, "Images")).FullName;
        var picture = Path.Combine(pictures, "vacances au bord de la mer.png");
        var pixels = new WriteableBitmap(320, 200, 96, 96, PixelFormats.Bgra32, null);
        var data = new byte[320 * 200 * 4];
        for (var p = 0; p < data.Length; p += 4) { data[p] = 0xE0; data[p + 1] = (byte)(p / 1280 % 256); data[p + 2] = 0x6A; data[p + 3] = 0xFF; }
        pixels.WritePixels(new Int32Rect(0, 0, 320, 200), data, 320 * 4, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixels));
        using (var output = File.Create(picture)) encoder.Save(output);

        var downloads = Directory.CreateDirectory(Path.Combine(tree, "Téléchargements")).FullName;
        var marker = Path.Combine(downloads, "LE-SCRIPT-A-ETE-LANCE.txt");
        var script = Path.Combine(downloads, "installer-outil.bat");
        File.WriteAllText(script, $"@echo off\r\necho lancé > \"{marker}\"\r\n");
        return (report, picture, script, marker, excluded);
    }

    private static void Send(params NativeMethods.INPUT[] inputs)
    {
        if (NativeMethods.Send(inputs) != inputs.Length) throw new InvalidOperationException($"SendInput n’a pas injecté les {inputs.Length} évènements (erreur {Marshal.GetLastWin32Error()}).");
    }

    private static string? Property(object row, string name) => row.GetType().GetProperty(name)?.GetValue(row) as string;

    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
}
