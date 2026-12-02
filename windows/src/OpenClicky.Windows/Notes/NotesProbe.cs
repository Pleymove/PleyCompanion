// --pley-smoke-notes <folder>: Pley Notes on the CI's Windows desktop, in a throwaway profile.
// Checks the import of the island's notes.txt (left untouched), the floating windows (open, pin, backgrounds, fonts,
// close without deleting, reopen after a restart), the launcher's quick capture and search, then exports PNG captures
// at 96/120/144/192 DPI and a few measurements. Since 0.13.0-beta.4 every header button and menu is used with real
// mouse clicks (SetCursorPos + mouse_event), and the transparent note is captured from the screen over light, dark
// and busy backdrops. Since Mission 1 (written answers), a Markdown answer is checked rendered (titles, lists, tasks,
// table, code), shown and used without taking the keyboard from the app in front, copied with its formatting, edited
// by a double-click and rendered again with Échap, and captured in Inter and Segoe UI Variable, before and after.
// Nothing outside <folder> is read or written.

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
using OpenClicky.Windows.Theme;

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

                // 3b. Written answers (Mission 1): Markdown rendered, shown and used without taking the keyboard.
                // The kept answer opened at the same place as the next one: hidden meanwhile, so the real clicks land on the new one.
                Window(answer.Id).Hide();
                var written = await WrittenAnswers();
                results.AddRange(written.Lines);
                Window(answer.Id).Show();
                await Idle();

                // 3c. Organising notes (night mission of 1 December 2026): the formatting bar by real clicks, arranging.
                var personal = service.Create("pain et lait", open: false);
                store.SetWindow(personal.Id, store.Find(personal.Id)!.Window with { RenderMarkdown = true, IsPinned = true });
                manager.Open(personal.Id, activate: true);
                await Idle();
                var personalWindow = Window(personal.Id);
                personalWindow.BeginEditing();
                await Idle();
                Check(personalWindow.FormatButtons["bold"].IsVisible, "The formatting bar shows while writing a Markdown note");
                personalWindow.Editor.Select(0, 4);
                await Click(personalWindow.FormatButtons["bold"]);
                Check(store.Find(personal.Id)!.Content == "**pain** et lait", $"Bold by a click on the bar (text: {store.Find(personal.Id)!.Content})");
                await Click(personalWindow.FormatButtons["task"]);
                Check(store.Find(personal.Id)!.Content == "- [ ] **pain** et lait", $"A task by a click on the bar (text: {store.Find(personal.Id)!.Content})");
                Capture(personalWindow, "notes-format-bar");
                personalWindow.EndEditing();
                await Idle();
                Check(!personalWindow.FormatButtons["bold"].IsVisible && personalWindow.IsReading, "The bar hides with the rendering");
                Capture(personalWindow, "notes-format-rendered");
                results.Add("Formatting bar (bold, task) by real clicks, then rendered: passed");

                // A known size for every open note, so that they all fit in columns on the runner's small screen (on a
                // screen too small for them, the last ones cascade on purpose: tested in Core, NotesOrganisationTests).
                foreach (var open in app.Windows.OfType<NoteWindow>().Where(window => window.IsVisible))
                {
                    open.Width = 300;
                    open.Height = 200;
                }
                await Idle();
                manager.ArrangeOpen();
                await Idle();
                var arranged = app.Windows.OfType<NoteWindow>().Where(window => window.IsVisible)
                    .Select(window => new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight)).ToList();
                var overlaps = arranged.SelectMany((first, i) => arranged.Skip(i + 1).Where(second => Rect.Intersect(first, second) is { IsEmpty: false } both && both.Width * both.Height > 1)).Count();
                var layout = $"work area {SystemParameters.WorkArea}; " + string.Join(" | ", arranged.Select(rect => $"{rect.Left:0},{rect.Top:0} {rect.Width:0}x{rect.Height:0}"));
                Check(arranged.Count >= 2 && overlaps == 0, $"Arranged open notes do not overlap ({arranged.Count} windows, {overlaps} overlaps; {layout})");
                results.Add($"« Ranger les notes ouvertes »: {arranged.Count} windows side by side without overlap: passed");
                manager.Close(personal.Id);
                await Idle();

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
                    readView5000CharactersMs = written.ReadViewMs,
                    interFaces = written.InterFaces,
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

                async Task<(List<string> Lines, double ReadViewMs, IReadOnlyList<string> InterFaces)> WrittenAnswers()
                {
                    var lines = new List<string>();
                    var interFaces = PleyFonts.InterFaces();
                    Check(interFaces.Count >= 4, $"Inter is embedded with its weights ({string.Join(", ", interFaces)})");
                    lines.Add($"Inter embedded, real faces: {string.Join(", ", interFaces)}: passed");

                    // The app in front: a window with a text box that has the keyboard.
                    var frontBox = new System.Windows.Controls.TextBox { Text = "Texte en cours de saisie", Margin = new Thickness(20) };
                    var front = new Window { Title = "Application en cours", Width = 520, Height = 300, Left = 40, Top = 120, Content = frontBox, ShowInTaskbar = true };
                    front.Show();
                    var frontHandle = new System.Windows.Interop.WindowInteropHelper(front).Handle;
                    SetForegroundWindow(frontHandle);
                    front.Activate();
                    frontBox.Focus();
                    await Idle();
                    await Task.Delay(300);
                    Check(GetForegroundWindow() == frontHandle, "The probe's front app has the keyboard");

                    var shownAnswer = service.ShowAnswer("Comment installer Python ?", SampleAnswer);
                    await Idle();
                    await Task.Delay(400);
                    var answerWindow = Window(shownAnswer.Id);
                    Check(answerWindow.IsVisible && answerWindow.IsReading, "The answer is shown rendered");
                    Check(answerWindow.IsWithoutActivation, "The answer window does not activate");
                    Check(GetForegroundWindow() == frontHandle && !answerWindow.IsActive, "Showing the answer leaves the keyboard to the app in front");
                    Check(store.Find(shownAnswer.Id)!.Window.Font == NoteFonts.AnswerDefaultId, "The answer uses Inter");
                    var counts = answerWindow.ReadView.Counts;
                    string Count(string kind) => $"{kind} {counts.GetValueOrDefault(kind)}";
                    Check(counts.GetValueOrDefault("heading") >= 2 && counts.GetValueOrDefault("table") == 1 && counts.GetValueOrDefault("code") == 1
                        && counts.GetValueOrDefault("task") == 2 && counts.GetValueOrDefault("list") == 2 && counts.GetValueOrDefault("quote") == 1,
                        $"Rendered blocks ({Count("heading")}, {Count("list")}, {Count("task")}, {Count("table")}, {Count("code")}, {Count("quote")})");
                    Capture(answerWindow, "answer-markdown-inter");
                    lines.Add($"Markdown answer rendered without taking the keyboard ({Count("heading")}, {Count("list")}, {Count("task")}, {Count("table")}, {Count("code")}, {Count("quote")}): passed");

                    // Before: the same answer as the raw text the beta 4 showed.
                    Set(shownAnswer.Id, current => current with { RenderMarkdown = false });
                    Capture(answerWindow, "answer-before-raw");
                    Set(shownAnswer.Id, current => current with { RenderMarkdown = null, Font = NoteFonts.DefaultId });
                    Capture(answerWindow, "answer-markdown-segoe");
                    Set(shownAnswer.Id, current => current with { Font = NoteFonts.AnswerDefaultId });

                    // Real clicks on a non-activating window: pin, copy, a task's box.
                    var pinned = store.Find(shownAnswer.Id)!.Window.IsPinned;
                    var answerHandle = new System.Windows.Interop.WindowInteropHelper(answerWindow).Handle;
                    foreach (var buttonName in new[] { "pin", "copy" })
                    {
                        var button = answerWindow.HeaderButtons[buttonName];
                        var center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                        var under = GetAncestor(WindowFromPoint(new ScreenPoint((int)Math.Round(center.X), (int)Math.Round(center.Y))), 2);
                        Check(under == answerHandle, $"Nothing covers the answer's {buttonName} button");
                    }
                    Check(GetForegroundWindow() == frontHandle, $"The app in front still has the keyboard before the clicks (now {ForegroundTitle()})");
                    await Click(answerWindow.HeaderButtons["pin"]);
                    Check(store.Find(shownAnswer.Id)!.Window.IsPinned != pinned, "The pin button works on the answer");
                    Check(GetForegroundWindow() == frontHandle, $"Unpinning the answer leaves the keyboard to the app in front (now {ForegroundTitle()})");
                    await Click(answerWindow.HeaderButtons["pin"]);
                    Check(store.Find(shownAnswer.Id)!.Window.IsPinned == pinned, "A second click on the pin button pins the answer again");
                    Check(GetForegroundWindow() == frontHandle, $"Pinning the answer leaves the keyboard to the app in front (now {ForegroundTitle()})");
                    Clipboard.Clear();
                    await Click(answerWindow.HeaderButtons["copy"]);
                    var copied = Clipboard.GetText();
                    Check(copied.StartsWith("Installer Python", StringComparison.Ordinal) && !copied.Contains("**", StringComparison.Ordinal) && !copied.Contains("##", StringComparison.Ordinal),
                        $"Copy puts the text without its Markdown syntax (clipboard: « {(copied.Length > 90 ? copied[..90] : copied).Replace("\n", "⏎")} », formats: {string.Join(", ", Clipboard.GetDataObject()?.GetFormats() ?? [])}; copy button {(answerWindow.HeaderButtons["copy"].IsVisible ? "visible" : "hidden")}{(NoteMarkdownView.LastRichCopyError is { } copyError ? $", rich copy: {copyError}" : "")})");
                    Check(Clipboard.ContainsData(DataFormats.Rtf), $"Copy also puts the formatted text (RTF){(NoteMarkdownView.LastRichCopyError is { } richError ? $": {richError}" : "")}");
                    Check(GetForegroundWindow() == frontHandle, $"Copying leaves the keyboard to the app in front (now {ForegroundTitle()})");
                    lines.Add("Pin and copy (plain text without syntax, and RTF) by real clicks, keyboard left to the app in front: passed");

                    var box = TaskBoxes(answerWindow.ReadView.Document).First();
                    await Click(box);
                    Check(store.Find(shownAnswer.Id)!.Content.Contains("- [x] Télécharger", StringComparison.Ordinal), "A click on a task's box checks it in the text");
                    var frontAfterBox = GetForegroundWindow() == frontHandle;
                    lines.Add($"Task box checked by a real click and saved in the text: passed (keyboard {(frontAfterBox ? "left to" : "taken from")} the app in front)");

                    // Editing: a double-click shows the raw text with the keyboard, Échap renders again.
                    answerWindow.ReadView.UpdateLayout();
                    var inside = answerWindow.ReadView.PointToScreen(new Point(answerWindow.ReadView.ActualWidth * 0.75, 12));
                    SetCursorPos((int)Math.Round(inside.X), (int)Math.Round(inside.Y));
                    await Idle();
                    for (var click = 0; click < 2; click++)
                    {
                        mouse_event(MouseLeftDown, 0, 0, 0, 0);
                        mouse_event(MouseLeftUp, 0, 0, 0, 0);
                        await Task.Delay(60);
                    }
                    await Idle();
                    await Task.Delay(300);
                    Check(!answerWindow.IsReading && !answerWindow.IsWithoutActivation, "A double-click edits the raw text");
                    Capture(answerWindow, "answer-editing");
                    keybd_event(0x1B, 0, 0, 0);
                    keybd_event(0x1B, 0, 2, 0);
                    await Idle();
                    await Task.Delay(200);
                    Check(answerWindow.IsReading, "Échap shows the rendering again");
                    lines.Add("Double-click edits the raw text (the window then takes the keyboard), Échap renders again: passed");

                    // Without a background, over light and dark pages (the halo and the derived colours).
                    Set(shownAnswer.Id, current => current with { Background = NoteBackground.Transparent, TextColor = NoteColors.DefaultId, IsPinned = true });
                    foreach (var backdropName in new[] { "light", "dark" })
                    {
                        var backdrop = Backdrop(backdropName, answerWindow);
                        backdrop.Show();
                        answerWindow.Topmost = false; answerWindow.Topmost = true;
                        SetCursorPos(0, 0);
                        await Idle();
                        await Task.Delay(400);
                        answerWindow.SampleBackdropNow();
                        await Idle();
                        await Task.Delay(200);
                        ScreenShot(answerWindow, $"answer-transparent-{backdropName}");
                        backdrop.Close();
                    }
                    Set(shownAnswer.Id, current => current with { Background = NoteBackground.Opaque });
                    lines.Add("Answer without a background captured over light and dark pages (answer-transparent-*.png): passed");

                    // A long note's read view stays quick to build.
                    var big = string.Concat(Enumerable.Repeat(SampleAnswer + "\n\n", 1 + 5000 / SampleAnswer.Length))[..5000];
                    var view = new NoteMarkdownView();
                    var watch = Stopwatch.StartNew();
                    view.Show(big, NoteFonts.Find(NoteFonts.AnswerDefaultId), 14);
                    var readViewMs = watch.Elapsed.TotalMilliseconds;
                    lines.Add($"Read view of 5 000 characters built in {readViewMs:F1} ms");

                    front.Close();
                    return (lines, readViewMs, interFaces);
                }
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

    /// <summary>A written answer as an assistant would send it with show_written_answer.</summary>
    private const string SampleAnswer = """
        ## Installer Python

        Voici les **3 étapes**, à suivre dans l’ordre :

        1. Télécharger l’installateur sur [python.org](https://www.python.org/downloads/).
        2. Cocher *Add python.exe to PATH*, puis cliquer sur **Install Now**.
        3. Vérifier dans un terminal :
           ```powershell
           python --version
           ```

        ### Versions

        | Version | Sortie | Support |
        |:---|:---:|---:|
        | 3.13 | 2024 | 2029 |
        | 3.12 | 2023 | 2028 |

        ### À faire

        - [ ] Télécharger l’installateur
        - [ ] Créer un environnement avec `python -m venv .venv`

        > Astuce : redémarrez le terminal après l’installation.
        """;

    /// <summary>The task boxes drawn in a read view, in order.</summary>
    private static IEnumerable<FrameworkElement> TaskBoxes(System.Windows.Documents.FlowDocument document)
    {
        foreach (var element in Descendants(document))
            if (element is System.Windows.Documents.InlineUIContainer { Child: System.Windows.Controls.TextBlock box }) yield return box;
    }

    private static IEnumerable<object> Descendants(object parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren((DependencyObject)parent))
        {
            if (child is not DependencyObject node) continue;
            yield return node;
            foreach (var inner in Descendants(node)) yield return inner;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32")] private static extern nint GetForegroundWindow();
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private readonly record struct ScreenPoint(int X, int Y);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern nint WindowFromPoint(ScreenPoint point);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern nint GetAncestor(nint window, uint flags);
    [System.Runtime.InteropServices.DllImport("user32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int GetWindowText(nint window, System.Text.StringBuilder text, int length);

    /// <summary>The window that has the keyboard, by its title, to say what took it when a check fails.</summary>
    private static string ForegroundTitle()
    {
        var text = new System.Text.StringBuilder(256);
        GetWindowText(GetForegroundWindow(), text, text.Capacity);
        return $"« {text} »";
    }
    [System.Runtime.InteropServices.DllImport("user32")] private static extern bool SetForegroundWindow(nint window);
    [System.Runtime.InteropServices.DllImport("user32")] private static extern void keybd_event(byte key, byte scan, uint flags, nint extraInfo);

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
