// --pley-smoke-extensions <folder>: the extension host on throwaway files (never the person's extensions.json),
// with the built-in extensions, one valid local extension and one broken one. Drives the management window like a
// person (a local extension needs two clicks), checks the launcher rows, isolation and permissions, saves captures
// at 100, 125, 150 and 200 %, writes report.txt and exits 0 only when every check passed. Nothing is opened.

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Extensions;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Settings;

namespace OpenClicky.Windows.Extensions;

internal static class ExtensionsSmoke
{
    private static readonly double[] Scales = [1.0, 1.25, 1.5, 2.0];

    private const string Example = """
    {
      "schema": 1,
      "id": "exemple.wikipedia",
      "name": "Wikipédia",
      "description": "Cherche un article sur Wikipédia en français.",
      "version": "1.0.0",
      "icon": "E721",
      "author": "Exemple",
      "permissions": ["web.open", "clipboard.write"],
      "commands": [
        {
          "id": "rechercher",
          "title": "Rechercher sur Wikipédia",
          "keywords": ["wiki"],
          "run": { "type": "openUrl", "url": "https://fr.wikipedia.org/w/index.php?search={query}" },
          "actions": [ { "title": "Copier la recherche", "run": { "type": "copyText", "text": "{query}" } } ]
        }
      ]
    }
    """;

    private sealed class Failing : ILauncherProvider
    {
        public string Id => "snippets";
        public int Order => 40;
        public IEnumerable<LauncherItem> Search(LauncherQuery query) => throw new InvalidOperationException("probe");
    }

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
            var work = Path.Combine(Path.GetTempPath(), $"pley-extensions-smoke-{Guid.NewGuid():N}");
            try
            {
                var local = Path.Combine(work, "Extensions");
                Directory.CreateDirectory(Path.Combine(local, "exemple.wikipedia"));
                File.WriteAllText(Path.Combine(local, "exemple.wikipedia", ExtensionManifestReader.FileName), Example);
                Directory.CreateDirectory(Path.Combine(local, "exemple.casse"));
                File.WriteAllText(Path.Combine(local, "exemple.casse", ExtensionManifestReader.FileName), "{ \"schema\": 1, \"id\": \"exemple.casse\", \"permissions\": [\"shell.run\"] }");

                var opened = new List<Uri>();
                var host = new ExtensionHost(new ExtensionStateStore(Path.Combine(work, "extensions.json")), new ActionRegistry(), AppVersion.ShortVersion)
                {
                    OpenUrl = url => { opened.Add(url); return true; },
                };
                BuiltInExtensions.AddAll(host, new BuiltInServices());
                var modules = new LauncherProviderRegistry();
                modules.Register(new OpenClicky.Core.Calculation.CalculatorLauncherProvider());
                modules.Register(new Failing());
                var launcher = new LauncherProviderRegistry();
                host.Adopt(modules, launcher);
                host.LoadLocal(local);

                Check(host.Extensions.Count(e => e.IsBuiltIn) == 8, $"extensions intégrées : {host.Extensions.Count(e => e.IsBuiltIn)}");
                Check(host.Extensions.Where(e => e.IsBuiltIn).All(e => e.Status == ExtensionStatus.Enabled), "extensions intégrées actives sans aucune action");
                Check(host.Find("exemple.wikipedia")?.Status == ExtensionStatus.Disabled, "extension locale désactivée par défaut");
                Check(host.Find("exemple.casse")?.Status == ExtensionStatus.Invalid, "manifeste invalide refusé : " + string.Join(" / ", host.Find("exemple.casse")?.Errors ?? []));
                Check(launcher.Search(new LauncherQuery("2+3")).Any(i => i.Title.Contains('5')), "la calculatrice répond toujours à travers son extension");
                Check(!launcher.Search(new LauncherQuery("wiki paris")).Any(i => i.Id.StartsWith("extensions:", StringComparison.Ordinal)), "aucune ligne d’une extension locale non activée");

                for (var i = 0; i < ExtensionHost.MaxFailures; i++) launcher.Search(new LauncherQuery("abc"));
                Check(host.Find(BuiltInExtensions.Snippets)?.Status == ExtensionStatus.Suspended, "un fournisseur qui échoue est isolé puis suspendu");

                var window = new ExtensionsWindow(host, Preferences.InMemory(), () => { })
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false,
                };
                window.Show();
                await Idle();
                Check(window.ListedCount == host.Extensions.Count, $"extensions listées : {window.ListedCount}");
                window.SelectExtension(BuiltInExtensions.Calculator);
                await Capture(window, folder, "1-integree");

                window.SelectExtension("exemple.wikipedia");
                await Capture(window, folder, "2-locale-desactivee");
                var first = window.PressSwitch();
                await Idle();
                Check(first == "Activer" && !host.IsActive("exemple.wikipedia"), "premier clic : les permissions sont montrées, rien n’est activé");
                await Capture(window, folder, "3-confirmer-permissions");
                var second = window.PressSwitch();
                await Idle();
                Check(second.StartsWith("Autoriser", StringComparison.Ordinal) && host.IsActive("exemple.wikipedia"), "second clic : extension autorisée et activée");

                var row = launcher.Search(new LauncherQuery("wiki tour eiffel")).FirstOrDefault(i => i.Id.StartsWith("extensions:", StringComparison.Ordinal));
                Check(row?.Title == "Rechercher sur Wikipédia : tour eiffel", $"ligne du lanceur : {row?.Title}");
                row?.Primary.Run(new LauncherInvocation(0, new LauncherQuery("wiki tour eiffel")));
                for (var i = 0; i < 20 && opened.Count == 0; i++) await Task.Delay(50);
                Check(opened.SingleOrDefault()?.Host == "fr.wikipedia.org", $"adresse ouverte (simulée) : {opened.SingleOrDefault()}");

                window.SelectExtension("exemple.casse");
                await Capture(window, folder, "4-invalide");
                window.SelectExtension(BuiltInExtensions.Snippets);
                await Capture(window, folder, "5-suspendue");
                window.PressSwitch();
                Check(host.IsActive(BuiltInExtensions.Snippets), "réactivation après suspension");
                window.Close();
                Check(File.Exists(Path.Combine(work, "extensions.json")), "décisions enregistrées dans extensions.json (fichier temporaire)");
            }
            catch (Exception error)
            {
                Check(false, $"exception : {error.GetType().Name}: {error.Message}");
            }
            finally
            {
                try { Directory.Delete(work, recursive: true); } catch (Exception) { }
                File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
                application.Shutdown(failures == 0 ? 0 : 1);
            }
        };
        return application.Run();
    }

    private static Task Idle() =>
        Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    private static async Task Capture(ExtensionsWindow window, string folder, string name)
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
            await using var file = File.Create(Path.Combine(folder, $"extensions-{name}-{scale * 100:0}.png"));
            encoder.Save(file);
        }
    }
}
