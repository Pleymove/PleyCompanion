//
//  ScreenRegionProbe.cs
//  PleyCompanion (Windows, 0.14)
//
//  A CI check of the screen region selection with the real window, the real OCR of Windows and a real PNG crop:
//  run with "--pley-smoke-screen-region <folder>". The « screen » is a picture drawn by the probe (a title, a
//  paragraph and a small table), never the runner's desktop, so the result does not depend on what is open there.
//  Nothing is sent anywhere: the AI actions are recorded by a fake host, the clipboard is a fake one, and captures are
//  saved under <folder>.
//
//  Checks: the window opens over the picture and is left out of screenshots; a selection opens the menu with the nine
//  actions; the search finds « Traduire »; « Copier le texte » reads the selected words by OCR; a preset action runs
//  without the menu; « Enregistrer une capture » writes a PNG of the zone's size; an AI action asks about the zone at
//  the right place on the screen; « Ne pas regarder l'écran » leaves only the local actions; an excluded app in front
//  never opens the window; Esc goes back from the menu to the selection, then closes. It also saves pictures of the
//  window with its menu (selection-menu.png) and while paused (selection-paused.png) for a visual review.
//  Results: <folder>\results.txt (one line per check), screen-region-report.json, PNG files, or error.txt.
//

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenRegion;
using OpenClicky.Core.ScreenUnderstanding;
using OpenClicky.Windows.Overlay;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.ScreenRegion;

internal static class ScreenRegionProbe
{
    internal const string Argument = "--pley-smoke-screen-region";

    private const string Title = "Rapport trimestriel PleyCompanion";
    private const string Paragraph = "Les ventes progressent nettement ce trimestre.";

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        try { return RunOnUiThread(folder); }
        catch (Exception error) { File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString()); return 1; }
    }

    private static int RunOnUiThread(string folder)
    {
        var results = new List<string>();
        var report = new Dictionary<string, object?>();
        var failures = 0;
        void Check(string name, bool passed, string detail = "")
        {
            results.Add($"{(passed ? "OK" : "ÉCHEC")} · {name}{(detail.Length > 0 ? " · " + detail : "")}");
            if (!passed) failures++;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var screens = new Screens();
                var screen = screens.CursorScreen() ?? screens.Primary() ?? throw new InvalidOperationException("no screen");
                var picture = DrawScreen(screen.Bounds.Width, screen.Bounds.Height, screen.Scale);
                File.WriteAllBytes(Path.Combine(folder, "fake-screen.png"), picture);
                var capture = new CompanionScreenCapture(picture, "image/png", "probe screen", true, (int)screen.BoundsInDips.Width,
                    (int)screen.BoundsInDips.Height, screen.Bounds, screen.Scale, screen.DeviceName, screen.Bounds.Width, screen.Bounds.Height);
                var host = new ProbeHost(capture, folder);
                var window = new RegionSelectionWindow(screens);
                var recognizer = new ScreenTextRecognizer();
                report["ocrAvailable"] = recognizer.IsAvailable();
                var controller = new ScreenRegionController(host, window, recognizer, line => results.Add("  journal · " + line));
                var s = screen.Scale;
                var titleZone = new PixelRect((int)(60 * s), (int)(60 * s), (int)(900 * s), (int)(150 * s));

                // 1. Open, select, the menu.
                var opening = Stopwatch.StartNew();
                await controller.StartAsync();
                await Until(() => window.HandleForProbe != 0, TimeSpan.FromSeconds(5));
                report["openMs"] = opening.ElapsedMilliseconds;
                Check("la fenêtre s'ouvre sur l'image figée", window.IsOpen, $"{opening.ElapsedMilliseconds} ms");
                Check("la fenêtre est exclue des captures d'écran", WindowCaptureExclusion.IsExcluded(window.HandleForProbe));
                await Settle();
                window.SelectForProbe(titleZone);
                await Settle();
                Check("une sélection ouvre le menu d'actions", window.MenuIsOpen);
                Check("le menu propose les neuf actions", window.ShownForProbe.Count == 9, string.Join(", ", window.ShownForProbe.Select(entry => entry.Title)));
                Check("toutes les actions sont disponibles quand l'écran est partagé", window.ShownForProbe.All(entry => entry.IsEnabled));
                await SaveWindow(window, Path.Combine(folder, "selection-menu.png"));
                window.SearchForProbe("trad");
                await Settle();
                Check("la recherche « trad » trouve Traduire", window.ShownForProbe.Any(entry => entry.Action.Kind == RegionActionKind.Translate)
                    && window.ShownForProbe.Count < 9, string.Join(", ", window.ShownForProbe.Select(entry => entry.Title)));
                window.SearchForProbe("");
                await Settle();

                // 2. Copy the text, by the real OCR.
                var reading = Stopwatch.StartNew();
                window.RunForProbe(RegionActionKind.CopyText);
                Check("l'action ferme la fenêtre", !window.IsOpen);
                await controller.LastRun;
                report["copyTextMs"] = reading.ElapsedMilliseconds;
                report["copiedChars"] = host.Copied?.Length ?? 0;
                Check("« Copier le texte » lit le titre sélectionné par OCR", host.Copied?.Contains("PleyCompanion", StringComparison.OrdinalIgnoreCase) == true,
                    $"{reading.ElapsedMilliseconds} ms · « {host.Copied} »");
                Check("le texte hors de la zone n'est pas copié", host.Copied?.Contains("ventes", StringComparison.OrdinalIgnoreCase) != true);

                // 3. A preset action, no menu.
                await controller.StartAsync(RegionActionKind.ExtractText);
                await Until(() => window.HandleForProbe != 0, TimeSpan.FromSeconds(5));
                await Settle();
                window.SelectForProbe(new PixelRect((int)(60 * s), (int)(200 * s), (int)(1100 * s), (int)(90 * s)));
                await controller.LastRun;
                Check("une action choisie dans le lanceur s'exécute sans menu", !window.IsOpen && host.Shown.Count == 1,
                    host.Shown.Count == 1 ? $"« {host.Shown[0].Text} »" : "");
                Check("« Extraire le texte » lit le paragraphe", host.Shown.Count == 1 && host.Shown[0].Text.Contains("ventes", StringComparison.OrdinalIgnoreCase));

                // 4. Save a capture.
                await controller.StartAsync(RegionActionKind.SaveCapture);
                await Until(() => window.HandleForProbe != 0, TimeSpan.FromSeconds(5));
                await Settle();
                window.SelectForProbe(titleZone);
                await controller.LastRun;
                var saved = host.SavedPath is { } path && File.Exists(path) ? BitmapFrame.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad) : null;
                Check("« Enregistrer une capture » écrit un PNG de la taille de la zone", saved is not null && saved.PixelWidth == titleZone.Width && saved.PixelHeight == titleZone.Height,
                    saved is null ? "aucun fichier" : $"{saved.PixelWidth} × {saved.PixelHeight}");

                // 5. An AI action: asked about the zone, at its place on the screen.
                await controller.StartAsync(RegionActionKind.Translate);
                await Until(() => window.HandleForProbe != 0, TimeSpan.FromSeconds(5));
                await Settle();
                window.SelectForProbe(titleZone);
                await controller.LastRun;
                var expected = new PixelRect(screen.Bounds.Left + titleZone.Left, screen.Bounds.Top + titleZone.Top, titleZone.Width, titleZone.Height);
                Check("« Traduire » pose la question sur la zone, à sa place à l'écran",
                    host.Asked.Count == 1 && host.Asked[0].Zone == expected && host.Asked[0].Question == RegionPrompts.Question(RegionActionKind.Translate),
                    host.Asked.Count == 1 ? $"{host.Asked[0].Zone}" : "aucune question");

                // 6. Paused screen: only the local actions.
                host.Paused = true;
                await controller.StartAsync();
                await Until(() => window.HandleForProbe != 0, TimeSpan.FromSeconds(5));
                await Settle();
                window.SelectForProbe(titleZone);
                await Settle();
                Check("écran en pause : seules les actions sur ce PC sont disponibles",
                    window.ShownForProbe.All(entry => entry.IsEnabled == (entry.Action.Locality == RegionActionLocality.Local)));
                Check("écran en pause : une action IA ne part pas", !window.RunForProbe(RegionActionKind.Explain) && host.Asked.Count == 1);
                await SaveWindow(window, Path.Combine(folder, "selection-paused.png"));
                window.BackForProbe();
                await Settle();
                Check("Échap revient du menu à la sélection", window.IsOpen && !window.MenuIsOpen);
                window.BackForProbe();
                await Settle();
                Check("Échap ferme la sélection sans rien faire", !window.IsOpen && host.Asked.Count == 1);

                // 7. An excluded app in front, the screen still paused: never opened (the pause does not lift the refusal).
                host.Decision = new ScreenDecision.Withhold(ScreenWithheldReason.ExcludedApp);
                var capturesBefore = host.Captures;
                await controller.StartAsync();
                await Settle();
                Check("application exclue au premier plan, même écran en pause : rien n'est capturé ni ouvert", !window.IsOpen && host.Captures == capturesBefore
                    && host.Notices.LastOrDefault() == RegionActions.RefusedSentence);

                report["notices"] = host.Notices;
                exitCode = failures == 0 ? 0 : 1;
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                exitCode = 1;
            }
            finally
            {
                File.WriteAllLines(Path.Combine(folder, "results.txt"), results.Where(line => !line.StartsWith("  journal", StringComparison.Ordinal))
                    .Append($"{(failures == 0 ? "OK" : "ÉCHEC")} · {results.Count(line => line.StartsWith("OK", StringComparison.Ordinal))} vérifications réussies, {failures} en échec"));
                File.WriteAllLines(Path.Combine(folder, "journal.txt"), results.Where(line => line.StartsWith("  journal", StringComparison.Ordinal)));
                File.WriteAllText(Path.Combine(folder, "screen-region-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                app.Shutdown(exitCode);
            }
        };
        return app.Run();
    }

    /// <summary>A fake « screen »: a title, a paragraph and a small table, dark text on a light page, at the monitor's size.</summary>
    private static byte[] DrawScreen(int width, int height, double scale)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF7, 0xF6, 0xF2)), null, new Rect(0, 0, width, height));
            var typeface = new Typeface("Segoe UI");
            void Text(string text, double x, double y, double size, bool bold = false) => context.DrawText(
                new FormattedText(text, CultureInfo.GetCultureInfo("fr-FR"), FlowDirection.LeftToRight,
                    bold ? new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal) : typeface,
                    size * scale, Brushes.Black, 1), new Point(x * scale, y * scale));
            Text(Title, 80, 90, 44, bold: true);
            Text(Paragraph, 80, 220, 26);
            Text("Trimestre", 80, 330, 22, bold: true);
            Text("Ventes", 360, 330, 22, bold: true);
            Text("T1", 80, 370, 22);
            Text("1 250", 360, 370, 22);
            Text("T2", 80, 410, 22);
            Text("1 480", 360, 410, 22);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static async Task SaveWindow(RegionSelectionWindow window, string path)
    {
        await Settle();
        if (window.ContentForProbe is not FrameworkElement content || content.ActualWidth <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(content);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(content.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static Task Settle() => Task.Delay(250);

    private static async Task<bool> Until(Func<bool> condition, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > timeout) return false;
            await Task.Delay(50);
        }
        return true;
    }

    /// <summary>Records what the actions ask for; the capture is the probe's picture; nothing leaves the PC.</summary>
    private sealed class ProbeHost(CompanionScreenCapture capture, string folder) : IScreenRegionHost
    {
        public ScreenDecision Decision = new ScreenDecision.Send([]);
        public bool Paused;
        public int Captures;
        public string? Copied;
        public string? SavedPath;
        public readonly List<string> Notices = [];
        public readonly List<(string Title, string Text)> Shown = [];
        public readonly List<(PixelRect Zone, string Question)> Asked = [];

        public bool AiAvailable => true;

        public Task<RegionPrivacy> DecidePrivacyAsync(CancellationToken cancellationToken) => Task.FromResult(new RegionPrivacy(Paused, Decision));

        public Task<CompanionScreenCapture?> CaptureCursorScreenAsync(IReadOnlyList<PixelRect> masks, CancellationToken cancellationToken)
        {
            Captures++;
            return Task.FromResult<CompanionScreenCapture?>(capture);
        }

        public byte[]? CropPng(byte[] image, PixelRect area) => ScreenRegionModule.Crop(image, area);

        public bool CopyText(string text)
        {
            Copied = text;
            return true;
        }

        public string? SaveCapture(byte[] png, DateTimeOffset now)
        {
            var path = Path.Combine(folder, RegionCaptureFiles.FileName(now, name => File.Exists(Path.Combine(folder, name))));
            File.WriteAllBytes(path, png);
            SavedPath = path;
            return path;
        }

        public void ShowNotice(string sentence) => Notices.Add(sentence);
        public void ShowText(string title, string text) => Shown.Add((title, text));
        public void CreateNote(string title, string content) { }
        public void Ask(PixelRect onScreen, string question) => Asked.Add((onScreen, question));
    }
}
