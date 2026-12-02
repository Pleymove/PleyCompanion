// --pley-smoke-quicklinks <folder>: opens the quicklinks manager on a throwaway store (never the person's
// own quicklinks.json), drives it like a person would, saves captures at 100, 125, 150 and 200 %, writes
// report.txt, and exits 0 only when every check passed. Nothing is opened in a browser.
//
//   PleyCompanion.exe --pley-smoke-quicklinks C:\temp\quicklinks
//
// Wiring (Program.cs, owned by the launcher integration):
//   if (args is ["--pley-smoke-quicklinks", var quicklinksFolder]) return Quicklinks.QuicklinksSmoke.Run(quicklinksFolder);

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Actions;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Quicklinks;

namespace OpenClicky.Windows.Quicklinks;

internal static class QuicklinksSmoke
{
    private static readonly double[] Scales = [1.0, 1.25, 1.5, 2.0];

    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        var failures = 0;
        void Check(bool condition, string what)
        {
            report.AppendLine($"{(condition ? "OK  " : "ECHEC")} {what}");
            if (!condition) failures++;
        }

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Startup += async (_, _) =>
        {
            var storeFolder = Path.Combine(Path.GetTempPath(), $"pley-quicklinks-smoke-{Guid.NewGuid():N}");
            try
            {
                var storePath = Path.Combine(storeFolder, "quicklinks.json");
                var store = new QuicklinkStore(storePath);
                var desktop = new NoBrowser();
                var preferences = new Preferences(Path.Combine(storeFolder, "preferences.json"));
                Check(store.Links.Count == QuicklinkStore.DefaultDrafts.Count, $"liens proposés au premier lancement : {store.Links.Count}");
                store.SetFavorite(store.Links[1].Id, true);

                var window = new QuicklinksWindow(store, desktop, preferences)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false,
                };
                window.Show();
                await Idle();

                // 1. A link open for editing.
                window.ShowEdit(store.Links[1].Id);
                await Capture(window, folder, "1-modifier");
                Check(window.ListedCount == store.Links.Count, $"liste affichée : {window.ListedCount} liens");

                // 2. A forbidden address is refused, nothing is written.
                window.ShowNew(null, null);
                window.Fill("Piège", "javascript:alert(1)", "piege");
                window.Save();
                await Capture(window, folder, "2-adresse-refusee");
                Check(window.UrlErrorShown, "adresse javascript: refusée avec un message");
                Check(store.Links.Count == QuicklinkStore.DefaultDrafts.Count, "aucun lien ajouté pour une adresse refusée");

                // 3. A search link is created and saved to disk.
                window.ShowNew(null, null);
                window.Fill("Météo-France", "meteofrance.com/recherche/{query}", "meteo, météo");
                window.Save();
                await Capture(window, folder, "3-cree");
                Check(store.Links.Any(link => link.Name == "Météo-France" && link.Url == "https://meteofrance.com/recherche/{query}"), "lien créé avec https:// ajouté");
                Check(File.Exists(storePath) && new QuicklinkStore(storePath).Links.Count == store.Links.Count, "liens relus depuis le disque");

                // 4. The launcher finds it with its search text.
                var provider = new QuicklinksLauncherProvider(store, desktop);
                var row = provider.Search(new LauncherQuery("meteo Lyon")).FirstOrDefault();
                Check(row?.Title == "Météo-France : Lyon", $"launcher « meteo Lyon » → {row?.Title}");

                // 5. Deleting asks for a second click.
                var count = store.Links.Count;
                window.AskDelete();
                await Capture(window, folder, "4-confirmer-suppression");
                Check(store.Links.Count == count, "un premier clic ne supprime rien");
                window.AskDelete();
                Check(store.Links.Count == count - 1, "le second clic supprime le lien");

                // 6. Raycast's « Export Quicklinks » file: web links added once, folders and app links skipped.
                var raycastFile = Path.Combine(storeFolder, "raycast-quicklinks.json");
                File.WriteAllText(raycastFile, """
                    [
                      { "link": "https://duckduckgo.com/?q={argument name=\"query\"}", "name": "DuckDuckGo" },
                      { "link": "https://www.youtube.com/results?search_query={argument}", "name": "YouTube Raycast" },
                      { "openWith": "Finder", "link": "~/Downloads", "name": "Téléchargements" }
                    ]
                    """, new UTF8Encoding(false));
                count = store.Links.Count;
                var expected = store.Links.Any(link => link.Url == "https://www.youtube.com/results?search_query={query}") ? 1 : 2;
                await window.ImportFileAsync(raycastFile);
                await Capture(window, folder, "5-import-raycast");
                Check(store.Links.Count == count + expected, $"import Raycast : {store.Links.Count - count} lien(s) ajouté(s) sur {expected} attendu(s), dossier ignoré — {window.StatusText}");
                Check(store.Links.Any(link => link.Name == "DuckDuckGo" && link.Url == "https://duckduckgo.com/?q={query}"), "argument Raycast converti en {query}");
                await window.ImportFileAsync(raycastFile);
                Check(store.Links.Count == count + expected, "un second import n’ajoute rien");
                var snippetFile = Path.Combine(storeFolder, "raycast-snippets.json");
                File.WriteAllText(snippetFile, """[{ "name": "Salut", "text": "Bonjour", "keyword": "!sa" }]""", new UTF8Encoding(false));
                await window.ImportFileAsync(snippetFile);
                Check(window.StatusText.Contains("fenêtre Extraits", StringComparison.Ordinal), $"fichier d’extraits orienté vers Extraits — {window.StatusText}");
                Check(desktop.Opened == 0, "aucun navigateur ouvert pendant le test");

                window.Close();
            }
            catch (Exception error)
            {
                Check(false, $"exception : {error}");
            }
            finally
            {
                try { Directory.Delete(storeFolder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                report.AppendLine(failures == 0 ? "Résultat : réussi" : $"Résultat : {failures} échec(s)");
                File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString(), new UTF8Encoding(false));
                application.Shutdown(failures == 0 ? 0 : 1);
            }
        };
        return application.Run();
    }

    private static Task Idle() =>
        Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    /// <summary>The window's content drawn at each scale, as Windows would at that display setting.</summary>
    private static async Task Capture(QuicklinksWindow window, string folder, string name)
    {
        await Idle();
        var frame = window.Frame;
        frame.UpdateLayout();
        foreach (var scale in Scales)
        {
            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling(frame.ActualWidth * scale), (int)Math.Ceiling(frame.ActualHeight * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(frame);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            await using var file = File.Create(Path.Combine(folder, $"quicklinks-{name}-{scale * 100:0}.png"));
            encoder.Save(file);
        }
    }

    /// <summary>Counts what would have been opened; opens nothing.</summary>
    private sealed class NoBrowser : IDesktopActionExecutor
    {
        public int Opened { get; private set; }
        public bool OpenUrl(Uri url) { Opened++; return true; }
        public DesktopAppTarget? FindApplication(string name) => null;
        public bool LaunchApplication(DesktopAppTarget target) => false;
        public string? KnownFolderPath(string location) => null;
        public bool RevealInExplorer(string path) => false;
        public bool SetVolume(int percent) => false;
        public int? GetVolume() => null;
        public bool SendMediaKey(string action) => false;
    }
}
