//
//  PointingProbe.cs
//  PleyCompanion (compréhension de l'écran, 0.13.2)
//
//  "--pley-smoke-pointing <folder>": the pointing bench on a real Windows desktop, with the real capture (GDI), the
//  real OCR (Windows.Media.Ocr) and the real UI Automation tree. The probe shows its own test window (French buttons,
//  a list whose rows all have « Modifier », icons with and without an accessible name, a link, a settings-like list),
//  takes the true rectangle of each element from WPF, simulates the model's estimate (centre + 30 to 150 px, fixed
//  seed, five draws per element) and runs the shared locator three ways: OCR only, UI Automation only, both. It also
//  times the capture, the OCR and the UI Automation reading (p50 / p95 over ten runs).
//
//  No network, no Claude, nothing of the person's screen: only the probe's own window on the runner's desktop.
//  Results: <folder>\pointing-report.json, <folder>\pointing-windows.md, <folder>\pointing-capture.png, or error.txt.
//

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.ScreenUnderstanding;
using OpenClicky.Windows.Platform;
using WpfPoint = System.Windows.Point;

namespace OpenClicky.Windows.ScreenUnderstanding;

internal static class PointingProbe
{
    internal const string Flag = "--pley-smoke-pointing";
    private const int Seed = 1302;
    private const int DrawsPerElement = 5;
    private const int TimedRuns = 10;

    private enum Kind { Text, Repeated, Icon, IconWithoutName }

    private sealed record ProbeElement(string Name, Kind Kind, FrameworkElement Element, string Text, string Label, string? Request = null);

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        try { return RunOnDesktop(folder); }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
            return 1;
        }
    }

    private static int RunOnDesktop(string folder)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var (window, elements, password) = BuildWindow();
                window.Show();
                window.Activate();
                window.Topmost = true;
                await Task.Delay(1200);
                exitCode = await MeasureAsync(folder, window, elements, password);
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                exitCode = 1;
            }
            finally
            {
                app.Shutdown(exitCode);
            }
        };
        app.Run();
        return exitCode;
    }

    private static async Task<int> MeasureAsync(string folder, Window window, IReadOnlyList<ProbeElement> elements, PasswordBox password)
    {
        var report = new Dictionary<string, object?>();
        var screens = new Screens();
        var capturer = new ScreenCapture(screens);
        var recognizer = new ScreenTextRecognizer();
        var reader = new FocusedElementReader();

        // The capture of the monitor holding the window.
        var windowCenter = window.PointToScreen(new WpfPoint(window.ActualWidth / 2, window.ActualHeight / 2));
        var captureTimes = new List<double>();
        CompanionScreenCapture? capture = null;
        for (var run = 0; run < TimedRuns; run++)
        {
            var watch = Stopwatch.StartNew();
            var captures = await capturer.CaptureAllScreensAsync();
            captureTimes.Add(watch.Elapsed.TotalMilliseconds);
            capture = captures.FirstOrDefault(each => Contains(each.DisplayFrame, windowCenter)) ?? captures[0];
        }
        if (capture is null) throw new InvalidOperationException("Aucune capture.");
        File.WriteAllBytes(Path.Combine(folder, "pointing-capture" + (capture.MimeType.Contains("png") ? ".png" : ".jpg")), capture.ImageData);
        report["capture"] = new { capture.ScreenshotWidthInPixels, capture.ScreenshotHeightInPixels, capture.DisplayScale, frame = capture.DisplayFrame.ToString() };
        report["ocrAvailable"] = recognizer.IsAvailable();

        // The readings, timed.
        var ocrTimes = new List<double>();
        var uiaTimes = new List<double>();
        IReadOnlyList<ScreenTextLine> lines = [];
        IReadOnlyList<AccessibleElementCandidate> controls = [];
        for (var run = 0; run < TimedRuns; run++)
        {
            var watch = Stopwatch.StartNew();
            lines = await ScreenElementFinder.ReadTextAsync(recognizer, capture, CancellationToken.None);
            ocrTimes.Add(watch.Elapsed.TotalMilliseconds);
            watch.Restart();
            controls = await ScreenElementFinder.ReadControlsAsync(reader, capture, CancellationToken.None);
            uiaTimes.Add(watch.Elapsed.TotalMilliseconds);
        }
        report["ocrLines"] = lines.Count;
        report["uiaControls"] = controls.Count;

        // The true rectangles, in the capture's pixels.
        var truths = elements.Select(element => (Element: element, Bounds: BoundsInCapture(element.Element, capture))).ToList();

        var modes = new (string Name, IReadOnlyList<ScreenTextLine> Lines, IReadOnlyList<AccessibleElementCandidate> Controls)[]
        {
            ("OCR seul", lines, []),
            ("UI Automation seule", [], controls),
            ("OCR + UI Automation", lines, controls),
        };
        var results = new List<object>();
        var markdown = new StringBuilder();
        markdown.AppendLine("# Banc d'essai du pointage sur Windows (OCR et UI Automation réels)");
        markdown.AppendLine();
        markdown.AppendLine($"Capture {capture.ScreenshotWidthInPixels}×{capture.ScreenshotHeightInPixels}, échelle {capture.DisplayScale:0.##}. OCR : {lines.Count} lignes ; UI Automation : {controls.Count} contrôles.");
        markdown.AppendLine();
        markdown.AppendLine($"| Mesure | p50 | p95 |");
        markdown.AppendLine("|---|---|---|");
        markdown.AppendLine($"| Capture GDI (ms) | {Percentile(captureTimes, 0.5):0} | {Percentile(captureTimes, 0.95):0} |");
        markdown.AppendLine($"| OCR (ms) | {Percentile(ocrTimes, 0.5):0} | {Percentile(ocrTimes, 0.95):0} |");
        markdown.AppendLine($"| UI Automation (ms) | {Percentile(uiaTimes, 0.5):0} | {Percentile(uiaTimes, 0.95):0} |");
        var locateTimes = new List<double>();
        var misses = new List<string>();
        foreach (var mode in modes)
        {
            var random = new Random(Seed);
            var snapshot = ScreenElementsSnapshot.Of(capture, mode.Lines, mode.Controls);
            var byKind = Enum.GetValues<Kind>().ToDictionary(kind => kind, _ => new int[5]); // draws, raw hits, hits, located, false high
            foreach (var (element, bounds) in truths)
            {
                for (var draw = 0; draw < DrawsPerElement; draw++)
                {
                    var angle = random.NextDouble() * Math.PI * 2;
                    var distance = 30 + random.NextDouble() * 120;
                    var guess = new ScreenPoint(
                        Math.Clamp(bounds.MidX + Math.Cos(angle) * distance, 0, capture.ScreenshotWidthInPixels - 1),
                        Math.Clamp(bounds.MidY + Math.Sin(angle) * distance, 0, capture.ScreenshotHeightInPixels - 1));
                    var watch = Stopwatch.StartNew();
                    var found = await ElementLocator.LocateAsync(new ElementQuery(element.Text, Near: guess, Label: element.Label, UserRequest: element.Request), snapshot);
                    locateTimes.Add(watch.Elapsed.TotalMilliseconds);
                    var counts = byKind[element.Kind];
                    var hit = Inside(bounds, found!.PointInScreenshot);
                    counts[0]++;
                    if (Inside(bounds, guess)) counts[1]++;
                    if (hit) counts[2]++;
                    if (found.IsLocated) counts[3]++;
                    if (found.Confidence == PointingConfidence.High && !hit)
                    {
                        counts[4]++;
                        misses.Add($"{mode.Name} · {element.Name} : {found.Resolution}");
                    }
                }
            }
            markdown.AppendLine();
            markdown.AppendLine($"## {mode.Name}");
            markdown.AppendLine();
            markdown.AppendLine("| Type | Estimations | Avant (point brut) dans l'élément | Après dans l'élément | Confirmé | Confiance haute hors de l'élément |");
            markdown.AppendLine("|---|---|---|---|---|---|");
            foreach (var (kind, counts) in byKind)
            {
                markdown.AppendLine($"| {KindName(kind)} | {counts[0]} | {Percent(counts[1], counts[0])} | {Percent(counts[2], counts[0])} | {Percent(counts[3], counts[0])} | {Percent(counts[4], counts[0])} |");
                results.Add(new { mode = mode.Name, kind = kind.ToString(), draws = counts[0], rawHits = counts[1], hits = counts[2], located = counts[3], falseHigh = counts[4] });
            }
        }
        markdown.AppendLine();
        markdown.AppendLine($"Recherche dans une lecture déjà faite : p50 {Percentile(locateTimes, 0.5):0.0} ms, p95 {Percentile(locateTimes, 0.95):0.0} ms.");
        if (misses.Count > 0)
        {
            markdown.AppendLine();
            markdown.AppendLine("Confiance haute hors de l'élément :");
            foreach (var miss in misses.Distinct()) markdown.AppendLine($"- {miss}");
        }
        markdown.AppendLine();
        markdown.AppendLine("Lignes lues par l'OCR : " + string.Join(" · ", lines.Select(line => line.Text).Take(60)));

        // Screen privacy (0.13.2): the probe's window declared private is painted graphite before encoding.
        var windowTopLeft = window.PointToScreen(new WpfPoint(0, 0));
        var windowBottomRight = window.PointToScreen(new WpfPoint(window.ActualWidth, window.ActualHeight));
        var windowRect = PixelRect.FromEdges((int)windowTopLeft.X, (int)windowTopLeft.Y, (int)windowBottomRight.X, (int)windowBottomRight.Y);
        var masked = (await capturer.CaptureAllScreensAsync(new ScreenCaptureOptions { Masks = [windowRect] }))
            .FirstOrDefault(each => Contains(each.DisplayFrame, windowCenter));
        var maskApplied = false;
        if (masked is not null)
        {
            using var stream = new MemoryStream(masked.ImageData);
            using var image = new System.Drawing.Bitmap(stream);
            var (sampleX, sampleY) = masked.ScreenshotPoint(new PixelPoint((int)windowCenter.X, (int)windowCenter.Y));
            var pixel = image.GetPixel(Math.Clamp((int)sampleX, 0, image.Width - 1), Math.Clamp((int)sampleY, 0, image.Height - 1));
            maskApplied = Math.Abs(pixel.R - 0x1E) <= 12 && Math.Abs(pixel.G - 0x1D) <= 12 && Math.Abs(pixel.B - 0x24) <= 12;
            File.WriteAllBytes(Path.Combine(folder, "pointing-capture-masked.jpg"), masked.ImageData);
        }
        report["privacyMaskApplied"] = maskApplied;
        markdown.AppendLine();
        markdown.AppendLine($"Confidentialité : fenêtre déclarée privée masquée avant l'encodage : {(maskApplied ? "oui" : "NON")}.");

        // Password fields: found by UI Automation (as before every real capture), then painted over.
        var passwordTimes = new List<double>();
        IReadOnlyList<PixelRect> passwordFields = [];
        for (var run = 0; run < TimedRuns; run++)
        {
            var watch = Stopwatch.StartNew();
            passwordFields = await reader.PasswordFieldsInForegroundWindowAsync();
            passwordTimes.Add(watch.Elapsed.TotalMilliseconds);
        }
        var passwordTopLeft = password.PointToScreen(new WpfPoint(0, 0));
        var passwordBottomRight = password.PointToScreen(new WpfPoint(password.ActualWidth, password.ActualHeight));
        var passwordTruth = PixelRect.FromEdges((int)Math.Round(passwordTopLeft.X), (int)Math.Round(passwordTopLeft.Y), (int)Math.Round(passwordBottomRight.X), (int)Math.Round(passwordBottomRight.Y));
        var passwordFound = passwordFields.Any(field =>
            Math.Abs(field.Left - passwordTruth.Left) <= 4 && Math.Abs(field.Top - passwordTruth.Top) <= 4
            && Math.Abs(field.Right - passwordTruth.Right) <= 4 && Math.Abs(field.Bottom - passwordTruth.Bottom) <= 4);
        var passwordMasked = false;
        if (passwordFound)
        {
            var withField = (await capturer.CaptureAllScreensAsync(new ScreenCaptureOptions { Masks = passwordFields }))
                .FirstOrDefault(each => Contains(each.DisplayFrame, windowCenter));
            if (withField is not null)
            {
                using var stream = new MemoryStream(withField.ImageData);
                using var image = new System.Drawing.Bitmap(stream);
                var (sampleX, sampleY) = withField.ScreenshotPoint(new PixelPoint(passwordTruth.Left + passwordTruth.Width / 2, passwordTruth.Top + passwordTruth.Height / 2));
                var pixel = image.GetPixel(Math.Clamp((int)sampleX, 0, image.Width - 1), Math.Clamp((int)sampleY, 0, image.Height - 1));
                passwordMasked = Math.Abs(pixel.R - 0x1E) <= 12 && Math.Abs(pixel.G - 0x1D) <= 12 && Math.Abs(pixel.B - 0x24) <= 12;
                File.WriteAllBytes(Path.Combine(folder, "pointing-capture-password-masked.jpg"), withField.ImageData);
            }
        }
        report["passwordFields"] = passwordFields.Select(field => field.ToString()).ToList();
        report["passwordFieldTruth"] = passwordTruth.ToString();
        report["passwordFieldMasked"] = passwordMasked;
        markdown.AppendLine($"Confidentialité : champ de mot de passe trouvé par UI Automation : {(passwordFound ? "oui" : "NON")} ({passwordFields.Count} champ(s), p50 {Percentile(passwordTimes, 0.5):0} ms, p95 {Percentile(passwordTimes, 0.95):0} ms) ; masqué avant l'encodage : {(passwordMasked ? "oui" : "NON")}.");
        File.WriteAllText(Path.Combine(folder, "pointing-windows.md"), markdown.ToString());

        // Capture engines (0.13.2, L4): Windows.Graphics.Capture against GDI, the windows kept out of captures, the border.
        var engines = await MeasureEnginesAsync(folder, screens, windowCenter, markdown, report);

        report["timings"] = new
        {
            captureP50 = Percentile(captureTimes, 0.5), captureP95 = Percentile(captureTimes, 0.95),
            ocrP50 = Percentile(ocrTimes, 0.5), ocrP95 = Percentile(ocrTimes, 0.95),
            uiaP50 = Percentile(uiaTimes, 0.5), uiaP95 = Percentile(uiaTimes, 0.95),
            passwordFieldsP50 = Percentile(passwordTimes, 0.5), passwordFieldsP95 = Percentile(passwordTimes, 0.95),
            locateP50 = Percentile(locateTimes, 0.5), locateP95 = Percentile(locateTimes, 0.95),
        };
        report["results"] = results;
        File.WriteAllText(Path.Combine(folder, "pointing-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(folder, "pointing-windows.md"), markdown.ToString());
        window.Close();
        return !maskApplied ? 2 : !passwordMasked ? 3 : engines;
    }

    // MARK: - Capture engines

    /// <summary>0 when fine; 4 when a window kept out of captures shows in a WGC capture; 5 when « auto » would take WGC
    /// and the yellow border is still drawn.</summary>
    private static async Task<int> MeasureEnginesAsync(string folder, Screens screens, WpfPoint windowCenter, StringBuilder markdown, Dictionary<string, object?> report)
    {
        markdown.AppendLine();
        markdown.AppendLine("## Moteurs de capture (Windows.Graphics.Capture et GDI)");
        markdown.AppendLine();
        var availability = await Task.Run(() => WgcScreenCapture.Availability);
        markdown.AppendLine($"Windows.Graphics.Capture : {(availability.Supported ? "disponible" : "indisponible")}, sans bordure : {(availability.Borderless ? "oui" : "non")}, Direct3D : {WgcScreenCapture.DeviceKind ?? "aucun"}"
                            + (WgcScreenCapture.AvailabilityNote is { } note ? $" ({note})." : "."));
        markdown.AppendLine($"Choix du mode « auto » : {ScreenCaptureEngineChoice.Choose(null, availability)}.");
        markdown.AppendLine();
        markdown.AppendLine("| Moteur demandé | Moteur utilisé | p50 (ms) | p95 (ms) |");
        markdown.AppendLine("|---|---|---|---|");
        var engineReport = new Dictionary<string, object?>
        {
            ["supported"] = availability.Supported, ["borderless"] = availability.Borderless,
            ["device"] = WgcScreenCapture.DeviceKind, ["note"] = WgcScreenCapture.AvailabilityNote,
            ["autoChoice"] = ScreenCaptureEngineChoice.Choose(null, availability).ToString(),
        };
        foreach (var setting in new[] { "gdi", "wgc" })
        {
            var capturer = new ScreenCapture(screens, () => setting);
            var times = new List<double>();
            CompanionScreenCapture? last = null;
            for (var run = 0; run < TimedRuns; run++)
            {
                var watch = Stopwatch.StartNew();
                last = (await capturer.CaptureAllScreensAsync(new ScreenCaptureOptions { CursorScreenOnly = true })).FirstOrDefault();
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            if (last is not null) File.WriteAllBytes(Path.Combine(folder, $"capture-{setting}.jpg"), last.ImageData);
            markdown.AppendLine($"| {setting} | {capturer.LastEngine} | {Percentile(times, 0.5):0} | {Percentile(times, 0.95):0} |");
            engineReport[$"{setting}Used"] = capturer.LastEngine.ToString();
            engineReport[$"{setting}P50"] = Percentile(times, 0.5);
            engineReport[$"{setting}P95"] = Percentile(times, 0.95);
        }

        var exitCode = 0;
        // A window kept out of captures (WDA_EXCLUDEFROMCAPTURE, as the overlay, the island and the orb): a magenta square.
        var square = new Window
        {
            Width = 220, Height = 220, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Topmost = true, ShowActivated = false, Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0xFF)),
            WindowStartupLocation = WindowStartupLocation.Manual, Left = windowCenter.X - 110, Top = windowCenter.Y - 110,
        };
        square.Show();
        await Task.Delay(400);
        var squareCenter = square.PointToScreen(new WpfPoint(110, 110));
        var handle = new System.Windows.Interop.WindowInteropHelper(square).Handle;
        var wgc = new ScreenCapture(screens, () => "wgc");
        var visibleWhenIncluded = await IsMagentaAsync(wgc, squareCenter);
        var usedWgc = wgc.LastEngine == ScreenCaptureEngine.Wgc;
        var excluded = WindowCaptureExclusion.Exclude(handle);
        await Task.Delay(300);
        var visibleWhenExcluded = await IsMagentaAsync(wgc, squareCenter);
        square.Close();
        markdown.AppendLine();
        markdown.AppendLine($"Fenêtre exclue des captures (WDA_EXCLUDEFROMCAPTURE) avec {wgc.LastEngine} : visible avant l'exclusion : {(visibleWhenIncluded ? "oui" : "non")} ; "
                            + $"exclusion acceptée : {(excluded ? "oui" : "non")} ; absente après : {(visibleWhenExcluded ? "NON" : "oui")}.");
        engineReport["exclusion"] = new { usedWgc, visibleWhenIncluded, excluded, visibleWhenExcluded };
        if (usedWgc && excluded && visibleWhenExcluded) exitCode = 4;

        // The yellow border: GDI captures of the screen's outer ring, first with no session (the baseline: anything
        // yellow there is not the border), then during a session without the border, then with it.
        var screen = screens.All().FirstOrDefault(each => each.Bounds.Contains(windowCenter.X, windowCenter.Y)) ?? screens.All()[0];
        var baseline = await Task.Run(() =>
        {
            using var shot = ScreenCapture.CaptureRegion(screen.Bounds);
            if (shot is not null) shot.Save(Path.Combine(folder, "border-baseline.png"), System.Drawing.Imaging.ImageFormat.Png);
            return shot is null ? -1 : YellowEdgeShare(shot);
        });
        var borders = new Dictionary<bool, (double Yellow, string? Failure)>();
        foreach (var required in new[] { false, true })
        {
            await Task.Delay(800); // the previous session's border, if any, is gone
            string? failure = null;
            var share = await Task.Run(() => WgcScreenCapture.WhileCapturing(screen, required, () =>
            {
                using var shot = ScreenCapture.CaptureRegion(screen.Bounds);
                if (shot is not null) shot.Save(Path.Combine(folder, $"border-{(required ? "required" : "off")}.png"), System.Drawing.Imaging.ImageFormat.Png);
                return shot is null ? (double?)null : YellowEdgeShare(shot);
            }, out failure));
            borders[required] = (share ?? -1, failure);
        }
        var conclusive = baseline is >= 0 and < 0.05 && borders[true].Yellow > 0.3;
        var borderSeenWhenOff = conclusive && borders[false].Yellow > 0.3;
        markdown.AppendLine($"Bordure jaune (part jaune du bord de l'écran sur une capture GDI) : sans session {Share((baseline, null))} ; session sans bordure {Share(borders[false])} ; session avec bordure {Share(borders[true])}. "
                            + $"Accès « sans bordure » : {WgcScreenCapture.BorderlessAccess ?? "non demandé"}. "
                            + (conclusive ? (borderSeenWhenOff ? "La bordure reste visible : « auto » ne doit pas prendre WGC." : "La bordure est bien retirée.") : "Mesure non concluante."));
        engineReport["border"] = new
        {
            baselineYellowShare = baseline, access = WgcScreenCapture.BorderlessAccess, conclusive,
            requiredYellowShare = borders[true].Yellow, requiredFailure = borders[true].Failure,
            offYellowShare = borders[false].Yellow, offFailure = borders[false].Failure,
        };
        if (availability is { Supported: true, Borderless: true } && borderSeenWhenOff) exitCode = 5;
        report["engines"] = engineReport;
        return exitCode;

        static string Share((double Yellow, string? Failure) border) =>
            border.Failure is { } failure ? $"non mesurée ({failure})" : border.Yellow < 0 ? "non mesurée" : border.Yellow.ToString("P0", CultureInfo.GetCultureInfo("fr-FR"));
    }

    private static async Task<bool> IsMagentaAsync(ScreenCapture capturer, WpfPoint point)
    {
        var capture = (await capturer.CaptureAllScreensAsync()).FirstOrDefault(each => Contains(each.DisplayFrame, point));
        if (capture is null) return false;
        using var stream = new MemoryStream(capture.ImageData);
        using var image = new System.Drawing.Bitmap(stream);
        var (x, y) = capture.ScreenshotPoint(new PixelPoint((int)point.X, (int)point.Y));
        var pixel = image.GetPixel(Math.Clamp((int)x, 0, image.Width - 1), Math.Clamp((int)y, 0, image.Height - 1));
        return pixel.R > 200 && pixel.G < 70 && pixel.B > 200;
    }

    /// <summary>The share of the screen's outer ring (3 px) that is the capture border's yellow.</summary>
    private static double YellowEdgeShare(System.Drawing.Bitmap shot)
    {
        int yellow = 0, total = 0;
        void Sample(int x, int y)
        {
            var pixel = shot.GetPixel(x, y);
            total++;
            if (pixel.R > 200 && pixel.G > 150 && pixel.B < 90) yellow++;
        }
        for (var ring = 0; ring < 3; ring++)
        {
            for (var x = 0; x < shot.Width; x += 4) { Sample(x, ring); Sample(x, shot.Height - 1 - ring); }
            for (var y = 0; y < shot.Height; y += 4) { Sample(ring, y); Sample(shot.Width - 1 - ring, y); }
        }
        return total == 0 ? 0 : yellow / (double)total;
    }

    // MARK: - The test window

    private static (Window Window, IReadOnlyList<ProbeElement> Elements, PasswordBox Password) BuildWindow()
    {
        var elements = new List<ProbeElement>();
        var root = new StackPanel { Margin = new Thickness(16) };
        var font = new FontFamily("Segoe UI");

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
        foreach (var name in new[] { "Nouveau", "Ouvrir", "Enregistrer", "Partager", "Renommer" })
        {
            var button = new Button { Content = name, FontSize = 15, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
            toolbar.Children.Add(button);
            elements.Add(new ProbeElement($"barre/{name}", Kind.Text, button, name, name.ToLowerInvariant()));
        }
        // Icons: two named for UI Automation, one without any name.
        foreach (var (glyph, name) in new[] { ("", "Paramètres"), ("", "Rechercher"), ("", "") })
        {
            var icon = new Button { Content = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18, Width = 40, Height = 34, Margin = new Thickness(0, 0, 8, 0) };
            if (name.Length > 0) AutomationProperties.SetName(icon, name);
            toolbar.Children.Add(icon);
            elements.Add(name.Length > 0
                ? new ProbeElement($"icône/{name}", Kind.Icon, icon, "", name.ToLowerInvariant())
                : new ProbeElement("icône/crayon sans nom", Kind.IconWithoutName, icon, "", "crayon"));
        }
        root.Children.Add(toolbar);

        foreach (var row in new[] { "Rapport annuel", "Budget 2027", "Planning équipe", "Factures" })
        {
            var group = new GroupBox { Header = row, FontSize = 14, Margin = new Thickness(0, 0, 0, 6) };
            AutomationProperties.SetName(group, row);
            var line = new DockPanel();
            var edit = new Button { Content = "Modifier", FontSize = 14, Padding = new Thickness(12, 4, 12, 4) };
            DockPanel.SetDock(edit, Dock.Right);
            line.Children.Add(edit);
            line.Children.Add(new TextBlock { Text = "Dernière modification hier", FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            group.Content = line;
            root.Children.Add(group);
            elements.Add(new ProbeElement($"liste/Modifier {row}", Kind.Repeated, edit, "Modifier", "modifier", $"comment je modifie {row.ToLowerInvariant()}"));
        }

        var settings = new ListBox { FontSize = 15, Margin = new Thickness(0, 10, 0, 10), Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var item in new[] { "Arrière-plan", "Couleurs", "Écran de verrouillage", "Thèmes" })
        {
            var entry = new ListBoxItem { Content = item, Padding = new Thickness(8, 6, 8, 6) };
            settings.Items.Add(entry);
            elements.Add(new ProbeElement($"paramètres/{item}", Kind.Text, entry, item, item.ToLowerInvariant()));
        }
        root.Children.Add(settings);

        var help = new TextBlock { FontSize = 14, HorizontalAlignment = HorizontalAlignment.Left };
        var link = new Hyperlink(new Run("Obtenir de l'aide"));
        help.Inlines.Add(link);
        root.Children.Add(help);
        elements.Add(new ProbeElement("lien/Obtenir de l'aide", Kind.Text, help, "Obtenir de l'aide", "aide"));

        // Screen privacy: a password field (UIA IsPassword), never focused, which the capture must paint over.
        var password = new PasswordBox { Password = "probe-secret", FontSize = 14, Width = 240, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(password, "Mot de passe");
        root.Children.Add(password);

        var window = new Window
        {
            Title = "Banc d'essai du pointage",
            Content = root,
            FontFamily = font,
            Width = 900,
            Height = 640,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Brushes.White,
        };
        return (window, elements, password);
    }

    // MARK: - Helpers

    private static ScreenRect BoundsInCapture(FrameworkElement element, CompanionScreenCapture capture)
    {
        var topLeft = element.PointToScreen(new WpfPoint(0, 0));
        var bottomRight = element.PointToScreen(new WpfPoint(element.ActualWidth, element.ActualHeight));
        var physical = PixelRect.FromEdges((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y), (int)Math.Round(bottomRight.X), (int)Math.Round(bottomRight.Y));
        return ScreenshotGeometry.ToScreenshot(capture, physical);
    }

    private static bool Contains(PixelRect frame, WpfPoint point) =>
        point.X >= frame.Left && point.X < frame.Right && point.Y >= frame.Top && point.Y < frame.Bottom;

    private static bool Inside(ScreenRect bounds, ScreenPoint point) =>
        point.X >= bounds.Left && point.X <= bounds.Right && point.Y >= bounds.Top && point.Y <= bounds.Bottom;

    private static double Percentile(List<double> values, double fraction)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(value => value).ToList();
        var index = (int)Math.Ceiling(fraction * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }

    private static string Percent(int part, int whole) =>
        whole == 0 ? "–" : (part / (double)whole).ToString("P0", CultureInfo.GetCultureInfo("fr-FR"));

    private static string KindName(Kind kind) => kind switch
    {
        Kind.Text => "Texte",
        Kind.Repeated => "Libellé répété",
        Kind.Icon => "Icône nommée",
        _ => "Icône sans nom",
    };
}
