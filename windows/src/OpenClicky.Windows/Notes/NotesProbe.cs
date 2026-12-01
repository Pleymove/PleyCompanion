// --pley-smoke-notes <folder>: Pley Notes on the CI's Windows desktop, in a throwaway profile.
// Checks the import of the island's notes.txt (left untouched), the floating windows (open, pin, backgrounds, fonts,
// close without deleting, reopen after a restart), the launcher's quick capture and search, then exports PNG captures
// at 96/120/144/192 DPI and a few measurements. Nothing outside <folder> is read or written.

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

                // 3. A long answer in a temporary note, kept by the person.
                var answer = service.ShowAnswer("Comment fonctionnent les mises à jour ?",
                    "PleyCompanion vérifie les GitHub Releases du dépôt. Quand une version est disponible, elle est téléchargée en arrière-plan, puis installée au redémarrage. Vos réglages, vos modèles vocaux et vos notes sont conservés. Le canal Bêta reçoit aussi les préversions.");
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Capture(Window(answer.Id), "answer-temporary");
                store.Keep(answer.Id);
                results.Add("Long answer shown in a temporary floating note, then kept: passed");

                // 4. Closing keeps the note; quitting keeps open notes marked open.
                manager.Close(answer.Id);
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
                bool manager2Window(NoteWindowManager _, string id) => app.Windows.OfType<NoteWindow>().Any(w => w.NoteId == id && w.IsVisible);
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                app.Shutdown(1);
            }
        };
        return app.Run();

        void Capture(Window window, string name)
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
                using var output = File.Create(Path.Combine(folder, $"{name}-{dpi}dpi.png"));
                png.Save(output);
            }
        }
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
}
