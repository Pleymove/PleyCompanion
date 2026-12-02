// A CI check of the shared Pley components (Mission 8), in the spirit of SnippetProbe: run with
// "--pley-smoke-gallery <folder>". It proves Theme/PleyComponents.xaml loads, that its colours are the values of
// Core/Appearance/PleyDesignTokens.cs (whose contrast the Core tests check) and that the 0.12.6 keys kept theirs, that
// every style exists for its control, that Pley.Font.Ui really finds the embedded Inter, and that a notification never
// takes the focus, stacks at most three and closes by itself. It draws the gallery at 100, 125, 150 and 200 %, and once
// as a high-contrast theme would. Results: <folder>\gallery-report.json and PNG files, or error.txt with the exception.

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Appearance;

namespace OpenClicky.Windows.Theme;

internal static class PleyGalleryProbe
{
    public const string Argument = "--pley-smoke-gallery";

    /// <summary>Every style of the components, with the control it is for.</summary>
    private static readonly (string Key, Type Target)[] Styles =
    [
        ("Pley.Heading.Display", typeof(TextBlock)), ("Pley.Heading.Title", typeof(TextBlock)), ("Pley.Heading.Section", typeof(TextBlock)),
        ("Pley.Body", typeof(TextBlock)), ("Pley.Body.Secondary", typeof(TextBlock)), ("Pley.Label", typeof(TextBlock)), ("Pley.Icon", typeof(TextBlock)),
        ("Pley.Button.Base", typeof(ButtonBase)), ("Pley.Button.Primary", typeof(ButtonBase)), ("Pley.Button.Secondary", typeof(ButtonBase)),
        ("Pley.Button.Ghost", typeof(ButtonBase)), ("Pley.Button.Danger", typeof(ButtonBase)), ("Pley.Button.Icon", typeof(ButtonBase)),
        ("Pley.Button.TitleBar", typeof(ButtonBase)), ("Pley.Chip", typeof(ButtonBase)), ("Pley.ChoiceChip", typeof(ToggleButton)),
        ("Pley.Field", typeof(TextBox)), ("Pley.Field.Search", typeof(TextBox)), ("Pley.Switch", typeof(ToggleButton)), ("Pley.CheckBox", typeof(CheckBox)),
        ("Pley.ListRow", typeof(ListBoxItem)), ("Pley.Card", typeof(Border)), ("Pley.Badge", typeof(Border)), ("Pley.Separator", typeof(Separator)),
        ("Pley.ToolTip", typeof(ToolTip)), ("Pley.ProgressBar", typeof(ProgressBar)), ("Pley.Message", typeof(Border)), ("Pley.Message.Error", typeof(Border)),
        ("Pley.Message.Warning", typeof(Border)), ("Pley.Message.Success", typeof(Border)), ("Pley.Toast", typeof(Border)),
        // 0.12.6, unchanged:
        ("Pley.Caption", typeof(TextBlock)), ("Pley.QuietButton", typeof(Button)), ("Pley.Menu", typeof(ContextMenu)), ("Pley.MenuItem", typeof(MenuItem)),
    ];

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new Dictionary<string, object?>();
        var failures = new List<string>();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var loading = Stopwatch.StartNew();
                var components = PleyTheme.LoadComponents();
                report["loadMilliseconds"] = loading.Elapsed.TotalMilliseconds;

                // Colours: the XAML and the Core table agree, and the 0.12.6 values are untouched.
                var colours = 0;
                foreach (var (key, hex) in PleyDesignTokens.Components.Concat(PleyDesignTokens.Base))
                {
                    var expected = Rgba.Parse(hex);
                    if (components[key] is not SolidColorBrush brush) { failures.Add($"{key} is not a brush"); continue; }
                    var actual = new Rgba(brush.Color.A, brush.Color.R, brush.Color.G, brush.Color.B);
                    if (actual != expected) failures.Add($"{key} is {actual}, the token table says {expected}");
                    colours++;
                }
                report["colours"] = colours;

                // Styles: each one exists and is for its control.
                foreach (var (key, target) in Styles)
                    if (components[key] is not Style style) failures.Add($"{key} is missing");
                    else if (!style.TargetType.IsAssignableFrom(target) && !target.IsAssignableFrom(style.TargetType)) failures.Add($"{key} targets {style.TargetType.Name}, not {target.Name}");
                report["styles"] = Styles.Length;
                var glyphs = components.Keys.OfType<string>().Count(key => key.StartsWith("Pley.Glyph.", StringComparison.Ordinal));
                report["glyphs"] = glyphs;
                if (glyphs < 30) failures.Add($"only {glyphs} glyphs");

                // Inter: the XAML family's first entry is the embedded font (not a silent fallback to Segoe UI).
                var inter = new List<string>();
                foreach (var key in new[] { "Pley.Font.Ui", "Pley.Font.Display" })
                {
                    var family = (FontFamily)components[key];
                    var first = new FontFamily(family.BaseUri, family.Source.Split(',')[0].Trim());
                    var faces = first.GetTypefaces()
                        .Where(face => face.TryGetGlyphTypeface(out var glyphFace) && glyphFace.FamilyNames.Values.Any(name => name.StartsWith("Inter", StringComparison.Ordinal)))
                        .Select(face => $"{face.Weight}/{face.Style}").Distinct().Order(StringComparer.Ordinal).ToList();
                    if (faces.Count < 4) failures.Add($"{key} does not find Inter ({family.BaseUri} {family.Source}): {string.Join(", ", faces)}");
                    inter.Add($"{key}: {string.Join(", ", faces)}");
                }
                report["inter"] = inter;

                // The gallery, drawn at four scales and in high contrast.
                var drawing = Stopwatch.StartNew();
                var sheet = PleyGallery.BuildSheet();
                Draw(sheet, folder, "galerie");
                report["drawMilliseconds"] = drawing.Elapsed.TotalMilliseconds;
                var contrast = PleyGallery.BuildSheet(highContrast: true);
                Draw(contrast, folder, "galerie-contraste-eleve", [96]);
                if (contrast.Background is SolidColorBrush contrastSurface && contrastSurface.Color != SystemColors.WindowColor)
                    failures.Add("high contrast: the surface is not the system window colour");
                if (!ReferenceEquals(contrast.FindResource("Pley.Accent.Fill"), SystemColors.HighlightBrush)) failures.Add("high contrast: Pley.Accent.Fill is not the highlight");
                if (sheet.FindResource("Pley.Accent.Fill") is not SolidColorBrush { Color: var accent } || accent != Color.FromRgb(0xC5, 0xAC, 0xFF))
                    failures.Add("graphite: Pley.Accent.Fill is not violet");

                // Notifications: never focused, three at most, closed by themselves.
                var host = new Window { Width = 200, Height = 120, Left = 40, Top = 40, Title = "Fenêtre de test", ShowActivated = true };
                host.Show();
                host.Activate();
                await Settle();
                // A runner may refuse the foreground to a background process: the check needs the window to have it first.
                var hostWasActive = host.IsActive;
                report["hostWasActive"] = hostWasActive;
                var toasts = new List<PleyToast>();
                for (var i = 1; i <= 4; i++)
                    toasts.Add(PleyToast.Show(i == 2 ? PleyMessageKind.Error : PleyMessageKind.Info, $"Notification {i}",
                        "Texte d’essai, sans action.", duration: TimeSpan.FromMilliseconds(i == 4 ? 900 : 60000), reduceMotion: true));
                await Settle();
                report["toastStackedAtMost"] = PleyToast.Shown.Count;
                if (PleyToast.Shown.Count != PleyToast.MaximumShown) failures.Add($"{PleyToast.Shown.Count} notifications on screen, not {PleyToast.MaximumShown}");
                if (toasts[0].IsVisible) failures.Add("the oldest notification stayed open");
                if (toasts.Any(toast => toast.IsActive)) failures.Add("a notification took the focus");
                if (hostWasActive && !host.IsActive) failures.Add("the window in front lost the focus to a notification");
                var area = SystemParameters.WorkArea;
                foreach (var toast in toasts.Skip(1))
                    if (toast.Left < area.Left || toast.Top < area.Top || toast.Left + toast.ActualWidth > area.Right + 1 || toast.Top + toast.ActualHeight > area.Bottom + 1)
                        failures.Add($"{toast.Title} is outside the work area");
                DrawWindow(toasts[^1], folder, "notification");
                await Task.Delay(1500);
                await Settle();
                if (toasts[^1].IsVisible) failures.Add("the notification did not close by itself");
                foreach (var toast in toasts.Where(toast => toast.IsVisible)) toast.Dismiss(immediately: true);
                host.Close();

                report["files"] = Directory.GetFiles(folder, "*.png").Select(Path.GetFileName).Order().ToArray();
                report["failures"] = failures;
                exitCode = failures.Count == 0 ? 0 : 1;
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                exitCode = 1;
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, "gallery-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                if (failures.Count > 0) File.WriteAllLines(Path.Combine(folder, "failures.txt"), failures);
                app.Shutdown(exitCode);
            }
        };
        app.Run();
        return exitCode;
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(150);
    }

    private static void Draw(FrameworkElement root, string folder, string name, int[]? scales = null)
    {
        root.Measure(new Size(PleyGallery.SheetWidth, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
        foreach (var dpi in scales ?? [96, 120, 144, 192])
            Save(root, root.ActualWidth, root.ActualHeight, dpi, Path.Combine(folder, $"{name}-{dpi * 100 / 96}.png"));
    }

    private static void DrawWindow(Window window, string folder, string name)
    {
        window.UpdateLayout();
        var root = (FrameworkElement)window.Content;
        foreach (var dpi in new[] { 96, 192 })
            Save(root, root.ActualWidth + root.Margin.Left + root.Margin.Right, root.ActualHeight + root.Margin.Top + root.Margin.Bottom, dpi, Path.Combine(folder, $"{name}-{dpi * 100 / 96}.png"));
    }

    private static void Save(Visual visual, double width, double height, int dpi, string path)
    {
        var image = new RenderTargetBitmap((int)Math.Ceiling(width * dpi / 96), (int)Math.Ceiling(height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        image.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(path);
        png.Save(output);
    }
}
