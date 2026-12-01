// The launcher's action menu (Ctrl + K) driven the way a person drives it: real key presses and real mouse clicks
// sent through SendInput to a launcher that holds the foreground, over real Notes, Quicklinks and Snippets stores
// kept in a throwaway folder. Nothing is opened in a browser, nothing is pasted into another application.
//
// Run with "--pley-smoke-launcher-actions <folder>". Writes <folder>\results.txt (one line per check), PNG captures of
// the menu and of the confirmation at 100, 125, 150 and 200 %, or error.txt with the failing check.

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Snippets;
using OpenClicky.Windows.Platform;
using OpenClicky.Windows.Quicklinks;
using OpenClicky.Windows.Snippets;

namespace OpenClicky.Windows.Launcher;

internal static class LauncherActionsProbe
{
    internal const string Argument = "--pley-smoke-launcher-actions";

    private const int Control = 0x11, Shift = 0x10, Alt = 0x12, Space = 0x20, Enter = 0x0D, Escape = 0x1B, Back = 0x08,
        Delete = 0x2E, Down = 0x28, End = 0x23, A = 0x41, D = 0x44, E = 0x45, K = 0x4B;
    private const uint RightDown = 0x0008, RightUp = 0x0010;

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        OpenClickyPaths.OverrideRoots(folder, folder);
        try { return RunIsolated(folder); }
        catch (Exception e) { File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString()); return 1; }
        finally { OpenClickyPaths.ResetOverrides(); }
    }

    private sealed class RecordingNoteWindows : INoteWindows
    {
        public List<string> Opened { get; } = [];
        public void Open(string noteId, bool activate) => Opened.Add(noteId);
        public void Close(string noteId) { }
    }

    private static int RunIsolated(string folder)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var results = new List<string>();
        app.Startup += async (_, _) =>
        {
            LauncherWindow? window = null;
            try
            {
                var preferences = new Preferences(Path.Combine(folder, "probe-preferences.json"));
                var notesStore = new PleyNotesStore(Path.Combine(folder, "Notes", "notes.json"), saveDelay: TimeSpan.FromMilliseconds(50));
                var noteWindows = new RecordingNoteWindows();
                var notes = new PleyNotesService(notesStore, noteWindows);
                var courses = notesStore.Create("Courses du samedi", "Pain, œufs, café");
                var copiedNotes = new List<string>();
                var quicklinks = QuicklinksModule.Create(new DesktopActionExecutor(), preferences, Path.Combine(folder, "quicklinks.json"));
                var snippetStore = new SnippetStore(Path.Combine(folder, "snippets", "snippets.json"));
                var signature = snippetStore.Add(new SnippetDraft("Signature du bureau", "Cordialement,\nL’équipe")).Snippet!;
                using var snippets = SnippetsModule.CreateDetached(snippetStore, preferences, Dispatcher.CurrentDispatcher);
                var providers = new LauncherProviderRegistry();
                providers.Register(new NotesLauncherProvider(notes, copiedNotes.Add));
                providers.Register(quicklinks.Provider);
                providers.Register(snippets.LauncherProvider);
                using var screens = new Screens();
                window = new LauncherWindow(screens, new DesktopActionExecutor(), preferences, new LocalToolRegistry(), providers);
                await window.Load();

                // A. Notes, keyboard only.
                await OpenAsync();
                await Type("courses");
                await Select("Courses du samedi");
                await Keys(Control, K);
                Check(window.ActionMenuOpen, "Ctrl + K ouvre le menu d’actions de la note");
                var startsPinned = notesStore.Find(courses.Id)!.Window.IsPinned;
                var pinTitle = startsPinned ? "Ne plus épingler" : "Épingler au premier plan";
                // The module's actions first (Pley Notes v2 adds favourites and exports after them), the deletion last.
                Check(Titles().Take(4).SequenceEqual(["Ouvrir", "Copier le texte", "Modifier", pinTitle]) && Titles().Last() == "Mettre à la corbeille",
                    $"Le menu de la note propose : {string.Join(", ", Titles())}");
                Check(Labels().Take(4).SequenceEqual(["↵", "Ctrl + ↵", "Ctrl + E", "Ctrl + P"]) && Labels().Last() == "Ctrl + Maj + Suppr",
                    "Les raccourcis sont affichés dans le menu");
                Capture("menu-note");
                await Keys(Escape);
                Check(!window.ActionMenuOpen && window.IsVisible, "Échap ferme le menu et revient aux résultats");

                await Keys(Control, Enter);
                Check(copiedNotes.SequenceEqual(["Pain, œufs, café"]) && !window.IsVisible, "Ctrl + Entrée copie toujours le texte de la note");
                await OpenAsync();
                await Type("courses");
                await Select("Courses du samedi");

                await Keys(Control, K);
                await Type("epingl");
                Check(window.ActionList.Items.Count == 1, "Le filtre du menu trouve « épingler » sans accent");
                await Keys(Enter);
                Check(notesStore.Find(courses.Id)!.Window.IsPinned != startsPinned && window.IsVisible && !window.ActionMenuOpen,
                    "Entrée dans le menu épingle la note et garde le lanceur ouvert");
                Check(window.Status.Text.Contains("premier plan", StringComparison.Ordinal), $"Le lanceur le confirme : « {window.Status.Text} »");
                await Keys(Control, 0x50);
                Check(notesStore.Find(courses.Id)!.Window.IsPinned == startsPinned, "Ctrl + P rétablit l’épinglage sans ouvrir le menu");

                // Ctrl + Maj + Suppr then Entrée in the same burst, like a hurried double press: the question stays.
                Send(NativeMethods.VirtualKeyInput(Control, false), NativeMethods.VirtualKeyInput(Shift, false),
                    NativeMethods.VirtualKeyInput(Delete, false), NativeMethods.VirtualKeyInput(Delete, true),
                    NativeMethods.VirtualKeyInput(Shift, true), NativeMethods.VirtualKeyInput(Control, true),
                    NativeMethods.VirtualKeyInput(Enter, false), NativeMethods.VirtualKeyInput(Enter, true));
                await Idle();
                Check(window.Confirming, "Ctrl + Maj + Suppr demande confirmation");
                Check(!notesStore.Find(courses.Id)!.IsDeleted, "Une Entrée trop rapide (double appui) est ignorée");
                Capture("confirm-note");
                await Keys(Escape);
                Check(!window.Confirming && !notesStore.Find(courses.Id)!.IsDeleted && window.IsVisible, "Échap annule : rien n’est supprimé");
                await Keys(Control, Shift, Delete);
                await Task.Delay(LauncherActions.ConfirmationKeyDelay + TimeSpan.FromMilliseconds(150));
                await Keys(Enter);
                Check(notesStore.Find(courses.Id)!.IsDeleted && window.IsVisible, "Entrée confirme : la note part à la corbeille, le lanceur reste ouvert");

                await Keys(Control, A);
                Check(window.Query.SelectionLength > 0, "Le texte de la recherche est sélectionné");
                await Keys(Control, Shift, Delete);
                Check(!window.Confirming, "Avec du texte sélectionné, Ctrl + Maj + Suppr n’est pas pris pour une suppression");
                await Keys(Back);
                await Type("corbeille");
                await Select("Courses du samedi");
                await Keys(Control, K);
                await Type("sans ouvrir");
                await Keys(Enter);
                Check(!notesStore.Find(courses.Id)!.IsDeleted && noteWindows.Opened.Count == 0, "« Restaurer sans ouvrir » ramène la note depuis la corbeille");

                await Keys(Control, A);
                await Keys(Back);
                await Type("courses");
                await Select("Courses du samedi");
                await Keys(Control, K);
                Check(window.ActionMenuOpen, "La note restaurée a de nouveau son menu");
                await Keys(Escape);
                Check(window.IsVisible && !window.ActionMenuOpen, "Échap revient d’abord du menu aux résultats");
                await Keys(Escape);
                await WaitUntil(() => !window.IsVisible);
                Check(!window.IsVisible, "Échap ferme ensuite le lanceur");

                // B. Snippets, keyboard only.
                await OpenAsync();
                await Type("signature");
                await Select("Signature du bureau");
                await Keys(Control, D);
                Check(snippetStore.Get(signature.Id)!.IsFavorite && window.IsVisible, "Ctrl + D ajoute l’extrait aux favoris");
                Check(SelectedName() == "Signature du bureau", "L’extrait reste sélectionné après l’action");
                await Keys(Control, E);
                await WaitUntil(() => snippets.ManagerWindow is { IsVisible: true });
                Check(!window.IsVisible && snippets.ManagerWindow is { IsVisible: true }, "Ctrl + E ouvre l’extrait dans sa fenêtre de modification");
                snippets.ManagerWindow!.Close();

                // C. Quicklinks, mouse only.
                await OpenAsync();
                await Type("youtube");
                await Select("YouTube");
                var youtube = quicklinks.Store.Links.Single(link => link.Name == "YouTube");
                await Click(RowElement(window.Results.SelectedItem!), right: true);
                Check(window.ActionMenuOpen, "Clic droit sur le résultat : le menu d’actions s’ouvre");
                Capture("menu-quicklink");
                await Click(EntryElement("Ajouter aux favoris"));
                Check(quicklinks.Store.Find(youtube.Id)!.Favorite && !window.ActionMenuOpen && window.IsVisible, "Un clic sur « Ajouter aux favoris » met le lien en favori");
                await Click(window.ActionsButton);
                Check(window.ActionMenuOpen, "Le bouton « Actions » du bas ouvre le menu");
                await Click(EntryElement("Supprimer le lien rapide"));
                Check(window.Confirming, "Un clic sur « Supprimer » demande confirmation");
                Capture("confirm-quicklink");
                await Click(window.ConfirmCancel);
                Check(!window.Confirming && quicklinks.Store.Find(youtube.Id) is not null, "Un clic sur « Annuler » ne supprime rien");
                await Click(window.ActionsButton);
                await Click(EntryElement("Supprimer le lien rapide"));
                await Click(window.ConfirmAccept);
                Check(quicklinks.Store.Find(youtube.Id) is null && window.IsVisible, "Un clic sur « Supprimer » supprime le lien rapide");

                // The shortcut button's own menu (a Separator among Pley.MenuItem rows) still opens beside the action menu.
                await Click(window.Shortcut);
                var shortcutMenu = (ContextMenu)typeof(LauncherWindow).GetField("shortcutMenu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                Check(shortcutMenu.IsOpen && !window.ActionMenuOpen, "Le bouton du raccourci global ouvre toujours son propre menu");
                shortcutMenu.IsOpen = false;
                window.Query.Focus();
                await Idle();

                await Keys(Control, A);
                await Keys(Back);
                await Type("wiki");
                await Select("Wikipédia");
                await Keys(Control, E);
                await WaitUntil(() => app.Windows.OfType<QuicklinksWindow>().Any(w => w.IsVisible));
                Check(!window.IsVisible && app.Windows.OfType<QuicklinksWindow>().Any(w => w.IsVisible), "Ctrl + E ouvre le lien rapide dans sa fenêtre de modification");
                foreach (var editor in app.Windows.OfType<QuicklinksWindow>().ToList()) editor.Close();

                File.WriteAllLines(Path.Combine(folder, "results.txt"), results);
                window.Close();
                app.Shutdown(0);
            }
            catch (Exception e)
            {
                File.WriteAllLines(Path.Combine(folder, "results.txt"), results);
                File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString());
                window?.Close();
                app.Shutdown(1);
            }

            void Check(bool passed, string label)
            {
                if (!passed) throw new InvalidOperationException("Échec : " + label);
                results.Add("✓ " + label);
            }

            IEnumerable<string> Titles() => window!.ActionList.Items.Cast<LauncherMenuEntry>().Select(entry => entry.Title);
            IEnumerable<string> Labels() => window!.ActionList.Items.Cast<LauncherMenuEntry>().Select(entry => entry.ShortcutLabel);
            string? SelectedName() => window!.Results.SelectedItem is { } row ? Property(row, "Name") : null;

            async Task OpenAsync()
            {
                var launcher = window!;
                var handle = new WindowInteropHelper(launcher).Handle;
                if (!launcher.IsVisible && launcher.HasShortcut)
                {
                    // The real Alt + Espace: Windows then lets the launcher take the foreground.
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
                for (var step = 0; step < 20 && SelectedName() != name; step++) await Keys(Down);
                Check(SelectedName() == name, $"« {name} » est sélectionné au clavier");
            }

            async Task Settle()
            {
                var field = typeof(LauncherWindow).GetField("pending", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var timer = Stopwatch.StartNew();
                while (field.GetValue(window) != null && timer.Elapsed < TimeSpan.FromSeconds(15)) await Task.Delay(20);
                await Idle();
            }

            async Task Keys(params int[] chord)
            {
                var inputs = chord.Select(key => NativeMethods.VirtualKeyInput(key, false))
                    .Concat(chord.Reverse().Select(key => NativeMethods.VirtualKeyInput(key, true))).ToArray();
                Send(inputs);
                await Idle();
            }

            async Task Type(string text)
            {
                var inputs = text.SelectMany(letter => new[]
                {
                    NativeMethods.KeyboardInput(0, letter, NativeMethods.KEYEVENTF_UNICODE),
                    NativeMethods.KeyboardInput(0, letter, NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP),
                }).ToArray();
                Send(inputs);
                await Idle();
                await Settle();
            }

            async Task Click(FrameworkElement element, bool right = false)
            {
                element.UpdateLayout();
                var center = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
                Send(NativeMethods.AbsoluteMoveInput((int)Math.Round(center.X), (int)Math.Round(center.Y)));
                await Task.Delay(60);
                Send(NativeMethods.MouseInput(right ? RightDown : NativeMethods.MOUSEEVENTF_LEFTDOWN),
                    NativeMethods.MouseInput(right ? RightUp : NativeMethods.MOUSEEVENTF_LEFTUP));
                await Idle();
            }

            FrameworkElement RowElement(object row)
            {
                var item = (ListBoxItem)window!.Results.ItemContainerGenerator.ContainerFromItem(row);
                return item.Template.FindName("Row", item) as FrameworkElement ?? item;
            }

            FrameworkElement EntryElement(string title)
            {
                var list = window!.ActionList;
                var entry = list.Items.Cast<LauncherMenuEntry>().FirstOrDefault(candidate => candidate.Title == title)
                    ?? throw new InvalidOperationException($"Échec : le menu ne propose pas « {title} » ({string.Join(", ", Titles())}).");
                list.ScrollIntoView(entry);
                list.UpdateLayout();
                return (FrameworkElement)list.ItemContainerGenerator.ContainerFromItem(entry);
            }

            async Task Idle()
            {
                await Task.Delay(110);
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }

            async Task WaitUntil(Func<bool> condition)
            {
                var timer = Stopwatch.StartNew();
                while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(4)) await Task.Delay(40);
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

    private static void Send(params NativeMethods.INPUT[] inputs)
    {
        if (NativeMethods.Send(inputs) != inputs.Length) throw new InvalidOperationException($"SendInput n’a pas injecté les {inputs.Length} évènements (erreur {Marshal.GetLastWin32Error()}).");
    }

    private static string? Property(object row, string name) => row.GetType().GetProperty(name)?.GetValue(row) as string;

    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
}
