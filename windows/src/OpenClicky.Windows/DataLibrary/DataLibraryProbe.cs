//
//  DataLibraryProbe.cs
//  PleyCompanion (Mes données)
//
//  A CI check for the « Mes données » window, in the spirit of SnippetProbe: run with a folder. Everything happens in
//  <folder> (a demonstration library of simple categories, its preferences, its backups, the captures); no real data
//  of the person is read or written (OpenClickyPaths is pointed at <folder>). It proves the window builds and measures,
//  writes a backup, opens it and restores it, and captures it at 100, 125, 150 and 200 %. PleyPremium has one, dark,
//  appearance: there is no light capture. Results: <folder>\data-library-report.json and PNG files, or error.txt.
//

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.DataLibrary;
using CoreDataLibrary = OpenClicky.Core.DataLibrary.DataLibrary;

namespace OpenClicky.Windows.DataLibrary;

internal static class DataLibraryProbe
{
    internal const string Argument = "--pley-smoke-data";

    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        OpenClickyPaths.OverrideRoots(folder, folder);
        try { return RunIsolated(folder); }
        catch (Exception error) { File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString()); return 1; }
        finally { OpenClickyPaths.ResetOverrides(); }
    }

    private static int RunIsolated(string folder)
    {
        var report = new Dictionary<string, object?>();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            DataLibraryWindow? window = null;
            try
            {
                var demo = Path.Combine(folder, "demo");
                Directory.CreateDirectory(demo);
                var preferences = new Preferences(Path.Combine(demo, "preferences.json"));
                var library = new CoreDataLibrary(preferences, Path.Combine(demo, "Sauvegardes"), "0.13.0");
                foreach (var category in DemoCategories()) library.Register(category);

                window = new DataLibraryWindow(library);
                var opening = Stopwatch.StartNew();
                window.Present();
                await WaitUntil(() => !window.IsMeasuring, TimeSpan.FromSeconds(10));
                await Settle();
                report["openMilliseconds"] = opening.Elapsed.TotalMilliseconds;
                report["theme"] = "sombre (PleyPremium n’a pas d’apparence claire)";
                report["total"] = window.TotalText;
                report["categories"] = library.Measure().Select(result => new
                {
                    id = result.Category.Id,
                    title = result.Category.Title,
                    kind = result.Category.Kind.ToString(),
                    size = DataLabels.Size(result.Usage.Bytes),
                    items = result.Usage.Items,
                    canBackUp = result.Category.CanBackUp,
                    canClear = result.Category.CanClear,
                }).ToList();
                Capture(window, folder, "liste");

                var backupPath = Path.Combine(demo, BackupFormat.SuggestedFileName(new DateTime(2026, 12, 2, 9, 30, 0)));
                await window.CreateBackupAsync(backupPath);
                await Settle();
                report["backupWritten"] = File.Exists(backupPath);
                report["backupBytes"] = File.Exists(backupPath) ? new FileInfo(backupPath).Length : 0;
                report["backupStatus"] = window.StatusText;
                window.ScrollToBackup();
                await Settle();
                Capture(window, folder, "sauvegarde");

                await window.OpenBackupAsync(backupPath);
                await Settle();
                report["previewCategories"] = window.RestorePreviewCount;
                report["previewStatus"] = window.StatusText;
                window.ScrollToRestore();
                await Settle();
                Capture(window, folder, "apercu");

                await window.RestoreSelectionAsync();
                await WaitUntil(() => !window.IsBusy && !window.IsMeasuring, TimeSpan.FromSeconds(10));
                await Settle();
                report["restoreStatus"] = window.StatusText;
                var safety = Path.Combine(demo, "Sauvegardes");
                report["safetyBackups"] = Directory.Exists(safety) ? Directory.GetFiles(safety, "*" + BackupFormat.Extension).Length : 0;
                window.ScrollToRestore();
                await Settle();
                Capture(window, folder, "restauration");

                window.Close();
                window = null;
                report["files"] = Directory.GetFiles(folder, "*.png").Select(Path.GetFileName).Order().ToArray();
                File.WriteAllText(Path.Combine(folder, "data-library-report.json"),
                    JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                if (!File.Exists(backupPath)) throw new InvalidOperationException("La sauvegarde de démonstration n’a pas été écrite : " + report["backupStatus"]);
                exitCode = 0;
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                exitCode = 1;
            }
            finally
            {
                window?.Close();
                app.Shutdown(exitCode);
            }
        };
        app.Run();
        return exitCode;
    }

    private static IEnumerable<IDataCategory> DemoCategories() =>
    [
        new DemoCategory("notes", "Notes", "Les notes de Pley Notes, sans la corbeille.", "", DataCategoryKind.Content, 184_320, 42, canBackUp: true, canClear: false),
        new DemoCategory("snippets", "Extraits de texte", "Les modèles de texte et leurs abréviations.", "", DataCategoryKind.Content, 12_288, 17, canBackUp: true, canClear: false),
        new DemoCategory("drawings", "Dessins", "Les dessins enregistrés dans Vidéos\\PleyCompanion.", "", DataCategoryKind.Content, 48_234_496, 6, canBackUp: true, canClear: false),
        new DemoCategory("settings", "Réglages", "Vos préférences, sans clé ni jeton.", "", DataCategoryKind.Settings, 6_144, null, canBackUp: true, canClear: false),
        new DemoHistory("clipboard", "Historique du presse-papiers", "Les textes et images copiés, chiffrés pour cet utilisateur Windows.", "", 2_621_440, 230, 30),
        new DemoHistory("dictation-history", "Historique des dictées", "Le texte de chaque dictée, pour le retrouver ou le recoller.", "", 409_600, 128, 0),
        new DemoCategory("logs", "Journaux", "Les journaux techniques, sans contenu dicté ni copié.", "", DataCategoryKind.Cache, 1_048_576, null, canBackUp: false, canClear: true),
        new DemoCategory("voice-models", "Modèles vocaux", "Les modèles téléchargés, gérés dans Paramètres › Modèles vocaux.", "", DataCategoryKind.Models, 734_003_200, 3, canBackUp: false, canClear: false),
    ];

    /// <summary>A category holding a list of names: exported as JSON, previewed and restored by counting.</summary>
    private class DemoCategory(string id, string title, string description, string glyph, DataCategoryKind kind, long bytes, int? items, bool canBackUp, bool canClear)
        : IDataCategory
    {
        private readonly bool counted = items is not null;
        private long size = bytes;
        private int count = items ?? 0;

        public string Id => id;
        public string Title => title;
        public string Description => description;
        public string Glyph => glyph;
        public DataCategoryKind Kind => kind;
        public bool CanBackUp => canBackUp;
        public bool CanClear => canClear;
        public string ClearWarning => $"Effacer « {title} » ? Cette action est définitive.";

        public DataUsage Measure(CancellationToken cancellationToken) => new(size, counted ? count : null);

        public CategoryExportResult Export(BackupWriter writer, CancellationToken cancellationToken)
        {
            var names = Enumerable.Range(1, Math.Min(count, 50)).Select(i => $"{title} {i}").ToList();
            writer.AddJson($"{Id}/items.json", names);
            return new CategoryExportResult(names.Count, Id == "notes" ? ["Note « Codes Wi-Fi » : elle ressemble à un mot de passe, elle n’est pas sauvegardée."] : []);
        }

        public CategoryPreview Preview(BackupContents backup, CancellationToken cancellationToken)
        {
            if (backup.Read($"{Id}/items.json") is not { } bytes) return CategoryPreview.Failed(Id, Title, "Cette partie de la sauvegarde manque.");
            var names = JsonSerializer.Deserialize<List<string>>(bytes, BackupJson.ReadOptions) ?? [];
            var fresh = Math.Min(2, names.Count);
            var conflicts = names.Count > 3 ? 1 : 0;
            IReadOnlyList<string> rejected = Id == "snippets" ? ["Extrait « ;x » : abréviation trop courte."] : [];
            return new CategoryPreview(Id, Title, names.Count, fresh, Math.Max(0, names.Count - fresh - conflicts), conflicts, rejected, names.Take(3).ToList());
        }

        public CategoryRestoreResult Restore(BackupContents backup, DuplicatePolicy policy, CancellationToken cancellationToken) =>
            new(Id, Title, 2, policy == DuplicatePolicy.ReplaceMine ? 1 : 0, 1, []);

        public DataClearResult Clear()
        {
            var removed = count;
            count = 0;
            size = 0;
            return new DataClearResult(removed);
        }
    }

    private sealed class DemoHistory(string id, string title, string description, string glyph, long bytes, int items, int defaultDays)
        : DemoCategory(id, title, description, glyph, DataCategoryKind.History, bytes, items, canBackUp: false, canClear: true), IRetainedDataCategory
    {
        public string RetentionKey => $"probe.{Id}.retentionDays";
        public IReadOnlyList<int> RetentionChoices => [1, 7, 30, 90, 365, 0];
        public int DefaultRetentionDays => defaultDays;
        public int Prune(int days, DateTimeOffset now) => 0;
    }

    private static async Task WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < timeout) await Task.Delay(30);
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(120);
    }

    private static void Capture(Window window, string folder, string state)
    {
        window.UpdateLayout();
        var root = (FrameworkElement)window.Content;
        foreach (var dpi in new[] { 96, 120, 144, 192 })
        {
            var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi / 96),
                (int)Math.Ceiling(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
            image.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var output = File.Create(Path.Combine(folder, $"donnees-{state}-{dpi * 100 / 96}.png"));
            png.Save(output);
        }
    }
}
