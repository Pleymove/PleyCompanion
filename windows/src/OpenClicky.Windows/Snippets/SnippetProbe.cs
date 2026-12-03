//
//  SnippetProbe.cs
//  PleyCompanion (Extraits de texte)
//
//  A CI check for the snippets window, in the spirit of LauncherProbe: run with
//  "--pley-smoke-snippets <folder>". Everything happens in <folder> (data, preferences, captures);
//  nothing is typed or pasted anywhere (the module is detached from the keyboard and the clipboard).
//  It proves the XAML loads, captures the window in its main states at 100, 125, 150 and 200 %, and
//  measures the launcher search over 1 000 snippets. Results: <folder>\snippets-report.json, PNG
//  files, or error.txt with the exception.
//

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Snippets;

namespace OpenClicky.Windows.Snippets;

internal static class SnippetProbe
{
    internal static int Run(string folder)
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
            try
            {
                var store = new SnippetStore(Path.Combine(folder, "snippets", "snippets.json"));
                foreach (var draft in Demo) store.Add(draft);
                var preferences = new Preferences(Path.Combine(folder, "probe-preferences.json"));
                using var module = SnippetsModule.CreateDetached(store, preferences, Dispatcher.CurrentDispatcher);

                var opening = Stopwatch.StartNew();
                module.OpenManager();
                var window = module.ManagerWindow ?? throw new InvalidOperationException("La fenêtre des extraits ne s’est pas ouverte.");
                await Settle();
                report["openMilliseconds"] = opening.Elapsed.TotalMilliseconds;
                report["expansionOffByDefault"] = !module.ExpansionEnabled;
                Capture(window, folder, "liste");

                window.Search.Text = "relance";
                await Settle();
                report["searchRows"] = window.SnippetList.Items.Count;
                Capture(window, folder, "recherche");
                window.Search.Text = "";

                window.StartNew();
                window.TitleBox.Text = "Signature courte";
                window.AbbreviationBox.Text = ";si";
                window.ContentBox.Text = "PB";
                window.SaveButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Settle();
                report["conflictRefused"] = window.Errors.Visibility == Visibility.Visible && store.Count == Demo.Length;
                Capture(window, folder, "erreur");
                window.AbbreviationBox.Text = "";
                window.SaveButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Settle();
                report["created"] = store.Count == Demo.Length + 1;

                window.DeleteButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Settle();
                Capture(window, folder, "suppression");
                window.UndoButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Settle();
                report["undoRestored"] = store.Count == Demo.Length + 1;
                window.Close();

                report["launcherSearch"] = MeasureLauncherSearch(folder, preferences);
                report["files"] = Directory.GetFiles(folder, "*.png").Select(Path.GetFileName).Order().ToArray();
                File.WriteAllText(Path.Combine(folder, "snippets-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                exitCode = 0;
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                exitCode = 1;
            }
            finally { app.Shutdown(exitCode); }
        };
        app.Run();
        return exitCode;
    }

    /// <summary>1 000 snippets: how long the store takes to load and one launcher search takes (median of 50).</summary>
    private static object MeasureLauncherSearch(string folder, Preferences preferences)
    {
        var path = Path.Combine(folder, "volume", "snippets.json");
        var big = new SnippetStore(path);
        big.Import(Enumerable.Range(1, 1000).Select(i =>
            new SnippetDraft($"Modèle de réponse {i}", $"Bonjour,\nVoici la réponse type numéro {i} pour votre demande.\nCordialement", [$"type{i}", "support"],
                Category: i % 3 == 0 ? "Support" : "Travail", IsFavorite: i % 50 == 0)));
        var loading = Stopwatch.StartNew();
        var reloaded = new SnippetStore(path);
        var loadMilliseconds = loading.Elapsed.TotalMilliseconds;
        using var module = SnippetsModule.CreateDetached(reloaded, preferences, Dispatcher.CurrentDispatcher);
        var provider = module.LauncherProvider;
        provider.Search(new LauncherQuery("échauffement")).ToList();
        var timings = new List<double>();
        foreach (var query in Enumerable.Repeat(new[] { "rép", "reponse 99", "support", "type7", "cordialement", "zzz" }, 9).SelectMany(q => q).Take(50))
        {
            var timer = Stopwatch.StartNew();
            provider.Search(new LauncherQuery(query)).ToList();
            timings.Add(timer.Elapsed.TotalMilliseconds);
        }
        timings.Sort();
        return new { snippets = reloaded.Count, loadMilliseconds, medianSearchMilliseconds = timings[timings.Count / 2], maxSearchMilliseconds = timings[^1] };
    }

    private static readonly SnippetDraft[] Demo =
    [
        new("Signature professionnelle", "Cordialement,\nCamille Martin\nService client", ["mail", "fin"], ";sig", "Travail", true),
        new("Relance de facture", "Bonjour,\n\nSauf erreur de notre part, la facture du {date} reste impayée.\nMerci de nous indiquer la date de règlement prévue.\n\nBien cordialement,", ["facture", "paiement"], ";relance", "Comptabilité"),
        new("Adresse de livraison", "12 rue des Lilas\n75000 Paris\nFrance", ["adresse", "colis"], ";adr", "Personnel", true),
        new("Réponse support : délai", "Bonjour,\nMerci pour votre message. Nous revenons vers vous sous 48 heures ouvrées.", ["support", "client"], null, "Support"),
        new("Rendez-vous", "Je vous propose un rendez-vous le {jour} à {heure}. Cela vous convient-il ?", ["agenda"], ";rdv", "Travail"),
    ];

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
            using var output = File.Create(Path.Combine(folder, $"extraits-{state}-{dpi * 100 / 96}.png"));
            png.Save(output);
        }
    }
}
