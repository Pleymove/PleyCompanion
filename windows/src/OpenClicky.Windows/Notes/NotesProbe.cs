// --pley-smoke-notes <folder>: Pley Notes on the CI's Windows desktop, in a throwaway profile.
// Checks the import of the island's notes.txt (left untouched), the floating windows (open, pin, backgrounds, fonts,
// close without deleting, reopen after a restart), the launcher's quick capture and search, then exports PNG captures
// at 96/120/144/192 DPI and a few measurements. Since 0.13.0-beta.4 every header button and menu is used with real
// mouse clicks (SetCursorPos + mouse_event), and the transparent note is captured from the screen over light, dark
// and busy backdrops. Nothing outside <folder> is read or written.

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Plugins.Notes;
using OpenClicky.Windows.Launcher;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Notes;

internal static class NotesProbe
{
    public const string Argument = "--pley-smoke-notes";

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var profile = Path.Combine(folder, "profile");
        OpenClickyPaths.OverrideRoots(profile, profile);
        try { return RunIsolated(folder); }
        catch (Exception error) { File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString()); return 1; }
        finally { OpenClickyPaths.ResetOverrides(); }
    }

    private static int RunIsolated(string folder)
    {
        var results = new List<string>();
        var legacy = NotesStore.DefaultFilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
        const string legacyText = "Liste de l’encoche\nlait, œufs, crème fraîche";
        File.WriteAllText(legacy, legacyText);
        var legacyWrittenAt = File.GetLastWriteTimeUtc(legacy);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var preferences = new Preferences(Path.Combine(folder, "probe-preferences.json"));
        app.Startup += async (_, _) =>
        {
            try
            {
                SetCursorPos(0, 0);
                // 1. The island's notepad becomes « Bloc-notes »; notes.txt stays as it was.
                var store = new PleyNotesStore(PleyNotesStore.DefaultFilePath, legacy);
                var scratchpad = store.Find(PleyNotesStore.ScratchpadId) ?? throw new InvalidOperationException("Import missing.");
                Check(scratchpad.Content == legacyText, "Imported text");
                Check(File.ReadAllText(legacy) == legacyText && File.GetLastWriteTimeUtc(legacy) == legacyWrittenAt, "notes.txt untouched");
                results.Add("Import of the island's notes.txt into « Bloc-notes », notes.txt untouched: passed");

                var service = new PleyNotesService(store);
                var manager = new NoteWindowManager(service, preferences);
                service.Windows = manager;

                // 2. A personal note, opened and measured.
                var note = store.Create("Réunion produit", "Ordre du jour\n• Curseur Éclat, bêta 2\n• Pley Notes : notes flottantes\n• Liens rapides et extraits\n\nDécisions à prendre avant vendredi.");
                var timer = Stopwatch.StartNew();
                manager.Open(note.Id, activate: true);
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var openMs = timer.Elapsed.TotalMilliseconds;
                var window = Window(note.Id);
                Check(window.IsVisible, "Note window visible");
                Capture(window, "note-opaque");
                Set(note.Id, state => state with { Background = NoteBackground.Translucent });
                Capture(window, "note-translucent");
                Set(note.Id, state => state with { Background = NoteBackground.Transparent });
                Capture(window, "note-transparent");
                Set(note.Id, state => state with { Background = NoteBackground.Opaque, IsPinned = true, Font = "classique", FontSize = 18 });
                Check(window.Topmost, "Pinned window is topmost");
                Capture(window, "note-pinned-serif-18");
                Set(note.Id, state => state with { IsPinned = false, Font = NoteFonts.DefaultId, FontSize = NoteWindowState.DefaultFontSize });
                Check(!window.Topmost, "Unpinned window");
                results.Add("Floating note: opaque, semi-transparent, transparent, pinned above other windows, font and size: passed");

                // 2b. Every header button and menu, with the real mouse (0.13.0-beta.3: the menus showed nothing).
                window.Activate();
                await Idle();
                await Click(window.HeaderButtons["background"]);
                var menu = window.LastMenu ?? throw new InvalidOperationException("No background menu.");
                Check(menu.IsOpen, "Background menu opens on a click");
                Check(menu.Background is SolidColorBrush { Color.A: 255 }, "Background menu has the Pley background");
                Capture(menu, "menu-background");
                var translucentItem = Item(menu, "Fond semi-transparent");
                await Hover(translucentItem);
                Check(window.ShownLook.Background == NoteBackground.Translucent && store.Find(note.Id)!.Window.Background == NoteBackground.Opaque,
                    "Hovering a background previews it without saving it");
                await Click(Item(menu, "Sans fond (texte détouré)"));
                Check(!menu.IsOpen && store.Find(note.Id)!.Window.Background == NoteBackground.Transparent, "Clicking « Sans fond » saves it");
                Check(window.TextHalo is not null, "The text gets a halo without a background");
                results.Add("Background menu by real clicks: opens with the Pley look, previews on hover, saves on click, halo without background: passed");

                await Click(window.HeaderButtons["font"]);
                menu = window.LastMenu!;
                Check(menu.IsOpen, "Font menu opens on a click");
                Capture(menu, "menu-font");
                await Click(Item(menu, "Classique"));
                Check(store.Find(note.Id)!.Window.Font == "classique", "Font chosen by a click");
                await Click(window.HeaderButtons["font"]);
                await Click(Item(window.LastMenu!, "Jaune"));
                Check(store.Find(note.Id)!.Window.TextColor == "jaune", "Text colour chosen by a click");
                await Click(window.HeaderButtons["font"]);
                await Click(Item(window.LastMenu!, "Agrandir le texte"));
                Check(store.Find(note.Id)!.Window.FontSize == NoteWindowState.DefaultFontSize + 1, "Text size by a click");
                results.Add("Font menu by real clicks: font, text colour and size saved: passed");

                var pinnedBefore = store.Find(note.Id)!.Window.IsPinned;
                await Click(window.HeaderButtons["more"]);
                menu = window.LastMenu!;
                Check(menu.IsOpen, "More menu opens on a click");
                Capture(menu, "menu-more");
                await Click(Item(menu, "Toujours au premier plan"));
                Check(store.Find(note.Id)!.Window.IsPinned != pinnedBefore && window.Topmost != pinnedBefore, "« Toujours au premier plan » toggles by a click");
                await Click(window.HeaderButtons["pin"]);
                Check(store.Find(note.Id)!.Window.IsPinned == pinnedBefore && window.Topmost == pinnedBefore, "The pin button toggles back");
                await Click(window.HeaderButtons["more"]);
                await Click(Item(window.LastMenu!, "Afficher le contour"));
                Check(!store.Find(note.Id)!.Window.ShowBorder && window.BorderShown == 0, "Outline hidden by a click");
                await Click(window.HeaderButtons["background"]);
                await Click(Item(window.LastMenu!, "Afficher le contour"));
                Check(store.Find(note.Id)!.Window.ShowBorder && window.BorderShown == 1, "Outline shown again from the background menu");
                await Click(window.HeaderButtons["more"]);
                await Click(Item(window.LastMenu!, "Utiliser cette apparence pour les nouvelles notes"));
                Check(store.NewNoteLook == store.Find(note.Id)!.Window.Look, "Look saved for new notes");
                store.SetNewNoteLook(NoteLook.Default);
                await Click(window.HeaderButtons["more"]);
                await Click(Item(window.LastMenu!, "Supprimer la note…"));
                Check(window.IsConfirmingDelete, "Delete asks first");
                await Click(window.CancelDeleteButton!);
                Check(!window.IsConfirmingDelete && store.Find(note.Id) is { IsDeleted: false }, "« Annuler » keeps the note");
                results.Add("More menu and pin button by real clicks: above other apps, outline, look for new notes, delete then cancel: passed");

                // 2c. Readability without a background, captured from the screen over light, dark and busy backdrops.
                Set(note.Id, current => current with { Background = NoteBackground.Transparent, TextColor = NoteColors.DefaultId, Font = NoteFonts.DefaultId, FontSize = 15, IsPinned = true });
                foreach (var (backdropName, backdropTextColor) in new[] { ("light", "auto"), ("light", "noir"), ("dark", "auto"), ("busy", "auto"), ("busy", "jaune") })
                {
                    var backdrop = Backdrop(backdropName, window);
                    backdrop.Show();
                    Set(note.Id, current => current with { TextColor = backdropTextColor });
                    window.Topmost = false; window.Topmost = true;
                    SetCursorPos(0, 0);
                    await Idle();
                    await Task.Delay(400);
                    if (backdropTextColor == NoteColors.DefaultId && backdropName != "busy")
                    {
                        window.SampleBackdropNow();
                        await Idle();
                        Check(window.AutoTextIsDark == (backdropName == "light"),
                            $"Automatic text follows the {backdropName} backdrop ({(window.AutoTextIsDark ? "dark" : "light")} text)");
                    }
                    ScreenShot(window, $"readability-{backdropName}-{backdropTextColor}");
                    backdrop.Close();
                }
                Set(note.Id, current => current with { Background = NoteBackground.Opaque, TextColor = NoteColors.DefaultId, FontSize = NoteWindowState.DefaultFontSize, IsPinned = false });
                results.Add("Readability: automatic text dark over a light backdrop and light over a dark one; transparent note captured from the screen over light, dark and busy backdrops (readability-*.png): passed");

                // 3. A long answer in a temporary note, kept by the person.
                var answer = service.ShowAnswer("Comment fonctionnent les mises à jour ?",
                    "PleyCompanion vérifie les GitHub Releases du dépôt. Quand une version est disponible, elle est téléchargée en arrière-plan, puis installée au redémarrage. Vos réglages, vos modèles vocaux et vos notes sont conservés. Le canal Bêta reçoit aussi les préversions.");
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Capture(Window(answer.Id), "answer-temporary");
                Check(store.Find(answer.Id)!.Window.IsPinned, "A new answer note stays above other applications");
                Window(answer.Id).Activate();
                await Click(Window(answer.Id).HeaderButtons["keep"]);
                Check(store.Find(answer.Id) is { IsKept: true }, "« Garder » keeps the answer by a click");
                results.Add("Long answer shown in a temporary floating note, then kept: passed");

                // 4. Closing keeps the note; quitting keeps open notes marked open.
                await Click(Window(answer.Id).HeaderButtons["close"]);
                Check(store.Find(answer.Id) is { IsDeleted: false, Window.IsOpen: false }, "Closed, not deleted");
                manager.Dispose();
                store.SaveNow();
                var reopened = new PleyNotesStore(PleyNotesStore.DefaultFilePath, legacy);
                Check(reopened.Find(note.Id) is { Window.IsOpen: true }, "Open note reopens after a restart");
                Check(reopened.Find(answer.Id) is { Window.IsOpen: false, IsDeleted: false }, "Closed note stays closed");
                results.Add("Close without deleting, and reopening of open notes after a restart: passed");

                // 5. The launcher: quick capture and search.
                var service2 = new PleyNotesService(reopened);
                var manager2 = new NoteWindowManager(service2, preferences);
                service2.Windows = manager2;
                manager2.RestoreOpenNotes();
                Check(manager2Window(manager2, note.Id), "Restored window");
                var providers = new LauncherProviderRegistry();
                providers.Register(new NotesLauncherProvider(service2, _ => { }));
                var launcher = new LauncherWindow(new Screens(), new DesktopActionExecutor(), preferences, new LocalToolRegistry(), providers);
                await launcher.Load();
                launcher.Toggle();
                launcher.Query.Text = "note acheter du pain";
                await Settle(launcher);
                Check(RowName(launcher, 0) == "Nouvelle note : acheter du pain", "Quick capture first");
                Capture(launcher, "launcher-capture");
                launcher.Query.Text = "reunion";
                await Settle(launcher);
                Check(launcher.Results.Items.Cast<object>().Any(row => RowName(row) == "Réunion produit"), "Search ignores accents");
                Capture(launcher, "launcher-search");
                launcher.Query.Text = "note acheter du pain";
                await Settle(launcher);
                launcher.Results.SelectedIndex = 0;
                launcher.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(launcher), Environment.TickCount, Key.Enter)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Check(reopened.Notes.Any(n => n.Content == "acheter du pain"), "Quick capture created the note");
                results.Add("Alt + Espace: quick capture « note … », search without accents, Enter creates and opens: passed");

                GC.Collect();
                GC.WaitForPendingFinalizers();
                var metrics = new
                {
                    version = typeof(NotesProbe).Assembly.GetName().Version?.ToString(),
                    firstNoteWindowOpenMs = openMs,
                    privateMemoryBytes = Process.GetCurrentProcess().PrivateMemorySize64,
                    managedMemoryBytes = GC.GetTotalMemory(false),
                    notesFileBytes = new FileInfo(PleyNotesStore.DefaultFilePath).Length,
                };
                File.WriteAllText(Path.Combine(folder, "metrics.json"), JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
                results.Add($"First note window, show to idle: {openMs:F1} ms");
                results.Add("PNG: WPF raster exports at 96/120/144/192 DPI.");
                File.WriteAllLines(Path.Combine(folder, "results.txt"), results);
                launcher.Close();
                manager2.Dispose();
                app.Shutdown(0);

                NoteWindow Window(string id) =>
                    app.Windows.OfType<NoteWindow>().FirstOrDefault(w => w.NoteId == id) ?? throw new InvalidOperationException($"No window for {id}.");
                void Set(string id, Func<NoteWindowState, NoteWindowState> change)
                {
                    store.SetWindow(id, change(store.Find(id)!.Window));
                    Window(id).UpdateLayout();
                }
                async Task Idle() => await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                async Task Hover(FrameworkElement element)
                {
                    element.UpdateLayout();
                    var point = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
                    SetCursorPos((int)Math.Round(point.X), (int)Math.Round(point.Y));
                    await Idle();
                    await Task.Delay(150);
                    await Idle();
                }
                async Task Click(FrameworkElement element)
                {
                    await Hover(element);
                    mouse_event(MouseLeftDown, 0, 0, 0, 0);
                    await Task.Delay(40);
                    mouse_event(MouseLeftUp, 0, 0, 0, 0);
                    await Idle();
                    await Task.Delay(200);
                    await Idle();
                }
                bool manager2Window(NoteWindowManager _, string id) => app.Windows.OfType<NoteWindow>().Any(w => w.NoteId == id && w.IsVisible);
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                app.Shutdown(1);
            }
        };
        return app.Run();

        void ScreenShot(Window window, string name) => ScreenCaptureTo(folder, window, name);

        void Capture(FrameworkElement target, string name)
        {
            target.UpdateLayout();
            var root = target is Window window ? (FrameworkElement)window.Content : target;
            foreach (var dpi in new[] { 96, 120, 144, 192 })
            {
                var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi / 96),
                    (int)Math.Ceiling(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
                image.Render(root);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using var output = File.Create(Path.Combine(folder, $"{name}-{dpi}dpi.png"));
                png.Save(output);
            }
        }
    }

    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;

    /// <summary>The menu line named <paramref name="label"/> (its automation name).</summary>
    private static System.Windows.Controls.MenuItem Item(System.Windows.Controls.ContextMenu menu, string label) =>
        menu.Items.OfType<System.Windows.Controls.MenuItem>().FirstOrDefault(item => System.Windows.Automation.AutomationProperties.GetName(item) == label)
        ?? throw new InvalidOperationException($"No « {label} » in the menu.");

    /// <summary>A window behind the note: a light page, a dark page, or a busy wallpaper with colours and text.</summary>
    private static Window Backdrop(string kind, Window note)
    {
        var canvas = new System.Windows.Controls.Canvas { Width = 900, Height = 700, ClipToBounds = true };
        canvas.Background = kind switch
        {
            "light" => new SolidColorBrush(Color.FromRgb(0xF7, 0xF6, 0xF2)),
            "dark" => new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x16)),
            _ => new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(0xF2, 0x8C, 0x28), 0), new(Color.FromRgb(0x23, 0x6C, 0xC9), 0.35),
                new(Color.FromRgb(0xFA, 0xF0, 0xD2), 0.55), new(Color.FromRgb(0x1D, 0x7A, 0x3A), 0.8), new(Color.FromRgb(0x11, 0x11, 0x11), 1),
            }, 30),
        };
        var random = new Random(7);
        var words = "Rapport trimestriel ventes objectifs réunion planning budget équipe projet calendrier".Split(' ');
        for (var line = 0; line < 34; line++)
        {
            var text = new System.Windows.Controls.TextBlock
            {
                Text = string.Join(' ', Enumerable.Range(0, 9).Select(_ => words[random.Next(words.Length)])),
                FontSize = 12 + random.Next(10),
                Foreground = kind == "dark" ? new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xD0))
                    : kind == "light" ? new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x36))
                    : new SolidColorBrush(line % 3 == 0 ? Colors.White : line % 3 == 1 ? Colors.Black : Color.FromRgb(0xFF, 0xE0, 0x40)),
            };
            System.Windows.Controls.Canvas.SetLeft(text, random.Next(-40, 200));
            System.Windows.Controls.Canvas.SetTop(text, line * 20);
            canvas.Children.Add(text);
        }
        if (kind == "busy")
            for (var shape = 0; shape < 14; shape++)
            {
                var ellipse = new System.Windows.Shapes.Ellipse
                {
                    Width = 60 + random.Next(160), Height = 60 + random.Next(160),
                    Fill = new SolidColorBrush(Color.FromArgb(150, (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256))),
                };
                System.Windows.Controls.Canvas.SetLeft(ellipse, random.Next(800));
                System.Windows.Controls.Canvas.SetTop(ellipse, random.Next(600));
                canvas.Children.Add(ellipse);
            }
        return new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            Left = note.Left - 200, Top = note.Top - 150, Width = 900, Height = 700, Content = canvas,
        };
    }

    /// <summary>
    /// What is really on screen where the note is (its pixels over whatever is behind), as PNG. The desktop
    /// compositor already includes layered windows in a screen copy (CopyFromScreen refuses CaptureBlt as an argument).
    /// </summary>
    private static void ScreenCaptureTo(string folder, Window window, string name)
    {
        var root = (FrameworkElement)window.Content;
        var topLeft = root.PointToScreen(new Point(0, 0));
        var bottomRight = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
        var width = (int)Math.Round(bottomRight.X - topLeft.X);
        var height = (int)Math.Round(bottomRight.Y - topLeft.Y);
        using var bitmap = new System.Drawing.Bitmap(width, height);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y), 0, 0, new System.Drawing.Size(width, height),
                System.Drawing.CopyPixelOperation.SourceCopy);
        bitmap.Save(Path.Combine(folder, $"{name}.png"), System.Drawing.Imaging.ImageFormat.Png);
    }

    private static async Task Settle(LauncherWindow window)
    {
        var timer = Stopwatch.StartNew();
        var field = typeof(LauncherWindow).GetField("pending", BindingFlags.Instance | BindingFlags.NonPublic)!;
        while (field.GetValue(window) != null && timer.Elapsed < TimeSpan.FromSeconds(15)) await Task.Delay(20);
        await Task.Delay(160);
        window.BeginAnimation(UIElement.OpacityProperty, null);
        window.Opacity = 1;
        window.UpdateLayout();
    }

    private static string? RowName(LauncherWindow window, int index) =>
        index < window.Results.Items.Count ? RowName(window.Results.Items[index]) : null;

    private static string? RowName(object row) => row.GetType().GetProperty("Name")?.GetValue(row) as string;

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }

    [System.Runtime.InteropServices.DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extraInfo);
}
