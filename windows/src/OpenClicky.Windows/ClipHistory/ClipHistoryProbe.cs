//
//  ClipHistoryProbe.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  A CI check of the clipboard history on a real Windows clipboard: run with
//  "--pley-smoke-clipboard-history <folder>". The history lives in <folder> (encrypted with DPAPI as in the
//  app); nothing is pasted anywhere (the module is detached: copies only). It checks that an ordinary
//  copy is recorded by the real clipboard listener; that a copy marked private by Windows, a token, a
//  copy from an ignored app and any copy while the history is off are not; that images get a
//  thumbnail and files are kept; that the file on disk does not show the copied text and reads back;
//  that « pp » finds the copies in the launcher and the ordinary search never shows them; and it
//  captures the window at 100, 125, 150 and 200 % and measures a search over 1 000 copies.
//  Results: <folder>\results.txt (one line per check), clipboard-report.json, PNG files, or error.txt.
//

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.ClipHistory;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.ClipHistory;

internal static class ClipHistoryProbe
{
    internal const string Argument = "--pley-smoke-clipboard-history";

    private const string Ordinary = "Compte rendu de la réunion du mardi : budget validé, prochaine étape le 12.";
    private const string Token = "ghp_ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef0123456789";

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
            Win32Clipboard? clipboard = null;
            ClipHistoryModule? module = null;
            try
            {
                clipboard = new Win32Clipboard();
                var inserter = new ProbeInserter(clipboard);
                var directory = Path.Combine(folder, "clipboard");
                var store = new ClipHistoryStore(new FileClipHistoryStorage(directory, new DpapiClipProtector()));
                var preferences = new Preferences(Path.Combine(folder, "probe-preferences.json"));
                module = ClipHistoryModule.CreateDetached(store, preferences, Dispatcher.CurrentDispatcher, clipboard, inserter);
                var loaded = await Until(() => module.IsLoaded && module.Watcher?.IsRunning == true, TimeSpan.FromSeconds(5));
                Check("historique chargé et écoute du presse-papiers active", loaded);
                Check("réglages par défaut : activé, 1 mois, 200 copies, secrets ignorés",
                    module.Settings is { Enabled: true, RetentionDays: 30, MaxItems: 200, SkipSecrets: true, KeepImages: true });

                // 1. An ordinary copy, through the real listener and the watcher's own thread.
                var listening = Stopwatch.StartNew();
                Clipboard.SetText(Ordinary);
                var recorded = await Until(() => store.Items.Any(item => item.Text == Ordinary), TimeSpan.FromSeconds(4));
                Check("une copie ordinaire est enregistrée par l’écoute", recorded, $"{listening.ElapsedMilliseconds} ms");
                report["listenerMilliseconds"] = listening.ElapsedMilliseconds;
                module.Watcher!.SetEnabled(false);
                await Settle();

                // 2. What must not be kept.
                clipboard.SetText("mot de passe très secret", excludeFromHistory: true);
                Check("une copie marquée privée par Windows est ignorée", module.Watcher.CaptureNow().Reason == ClipSkipReason.MarkedPrivate);
                Clipboard.SetText(Token);
                Check("un jeton d’API est ignoré", module.Watcher.CaptureNow().Reason == ClipSkipReason.LooksLikeSecret);
                module.SaveSettings(module.Settings with { ExcludedApps = ["PleyCompanion.exe"] });
                Clipboard.SetText("copié depuis une application ignorée");
                Check("une copie d’une application ignorée est ignorée", module.Watcher.CaptureNow().Reason == ClipSkipReason.ExcludedApp);
                module.SaveSettings(module.Settings with { ExcludedApps = [], Enabled = false });
                Clipboard.SetText("copié pendant la pause");
                Check("rien n’est enregistré quand l’historique est désactivé", module.Watcher.CaptureNow().Reason == ClipSkipReason.Disabled);
                module.SaveSettings(module.Settings with { Enabled = true });
                // Each change of setting switches the listener back on (a moment later, on this thread): off again for the manual reads.
                await Settle();
                module.Watcher.SetEnabled(false);
                Check("aucun contenu sensible dans l’historique",
                    store.Items.All(item => item.Text is not (Token or "mot de passe très secret" or "copié pendant la pause" or "copié depuis une application ignorée")));

                // 3. Images and files.
                Clipboard.SetImage(SampleImage());
                var (imageReason, image) = module.Watcher.CaptureNow();
                Check("une image copiée est gardée avec sa miniature", imageReason == ClipSkipReason.None && image is { Kind: ClipKind.Image }
                    && store.Storage.ThumbnailPath(image.Id) is { } thumbnail && File.Exists(thumbnail), image?.Title ?? imageReason.ToString());
                var sample = Path.Combine(folder, "exemple.txt");
                File.WriteAllText(sample, "fichier d’exemple");
                Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { sample });
                var (fileReason, files) = module.Watcher.CaptureNow();
                Check("des fichiers copiés sont gardés", fileReason == ClipSkipReason.None && files is { Kind: ClipKind.Files }, files?.Title ?? fileReason.ToString());
                Clipboard.SetText("https://www.exemple.fr/facture/42");
                module.Watcher.CaptureNow();
                Clipboard.SetText("Liste de courses :\n- pain\n- café\n- tomates");
                module.Watcher.CaptureNow();

                // 4. Copy back.
                var ordinary = store.Items.First(item => item.Text == Ordinary);
                Check("Copier remet la copie dans le presse-papiers", module.Copy(ordinary) && clipboard.GetText() == Ordinary);

                // 5. On disk: encrypted, and read back.
                store.Save();
                var raw = File.ReadAllBytes(Path.Combine(directory, "history.dat"));
                Check("le fichier de l’historique est chiffré (texte illisible sur le disque)", !Encoding.UTF8.GetString(raw).Contains("réunion", StringComparison.Ordinal)
                    && !Encoding.Unicode.GetString(raw).Contains("réunion", StringComparison.Ordinal));
                var reloaded = new ClipHistoryStore(new FileClipHistoryStorage(directory, new DpapiClipProtector()));
                reloaded.Load();
                Check("l’historique se relit après un redémarrage", reloaded.Count == store.Count && reloaded.Problem == ClipStoreProblem.None, $"{reloaded.Count} copies");

                // 6. The launcher.
                var provider = module.LauncherProvider;
                Check("la recherche ordinaire du lanceur ne montre aucune copie", !provider.Search(new LauncherQuery("réunion")).Any());
                var scoped = provider.Search(new LauncherQuery("pp réunion")).ToList();
                Check("« pp réunion » trouve la copie, avec son aperçu", provider.ClaimsQuery(new LauncherQuery("pp réunion")) && scoped.Count == 1
                    && scoped[0].Preview?.Text == Ordinary);
                var all = provider.Search(new LauncherQuery("pp")).ToList();
                Check("« pp » seul liste toutes les copies", all.Count == store.Count, $"{all.Count} lignes");

                // 7. The window.
                var opening = Stopwatch.StartNew();
                module.OpenWindow();
                var window = module.Window ?? throw new InvalidOperationException("La fenêtre de l’historique ne s’est pas ouverte.");
                await Settle();
                report["openMilliseconds"] = opening.Elapsed.TotalMilliseconds;
                Check("la fenêtre s’ouvre avec toutes les copies", window.RowCount == store.Count, $"{opening.ElapsedMilliseconds} ms");
                Capture(window, folder, "liste");
                window.Select(image!.Id);
                await Until(() => window.PreviewImage.Source is not null, TimeSpan.FromSeconds(3));
                Check("l’aperçu d’une image se charge", window.PreviewImage.Source is not null);
                Capture(window, folder, "image");
                window.Search.Text = "courses";
                await Settle();
                Check("la recherche de la fenêtre filtre les copies", window.RowCount == 1);
                Capture(window, folder, "recherche");
                window.Search.Text = "";
                window.SettingsToggle.IsChecked = true;
                window.SettingsToggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Settle();
                Capture(window, folder, "reglages");
                window.Close();

                // 8. Clear.
                var count = store.Count;
                Check("Tout effacer vide l’historique et ses images", store.Clear() == count && store.Count == 0
                    && store.Storage.StoredImages().Count == 0);

                report["search"] = MeasureSearch(folder);
                report["results"] = results;
                report["files"] = Directory.GetFiles(folder, "*.png").Select(Path.GetFileName).Order().ToArray();
                File.WriteAllText(Path.Combine(folder, "clipboard-report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                exitCode = failures == 0 ? 0 : 1;
                if (failures > 0) File.WriteAllText(Path.Combine(folder, "error.txt"), string.Join(Environment.NewLine, results.Where(line => line.StartsWith("ÉCHEC"))));
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                exitCode = 1;
            }
            finally
            {
                File.WriteAllLines(Path.Combine(folder, "results.txt"), results);
                try { module?.Dispose(); } catch (Exception error) { File.AppendAllText(Path.Combine(folder, "error.txt"), error.ToString()); }
                try { Clipboard.Clear(); } catch (Exception) { }
                clipboard?.Dispose();
                app.Shutdown(exitCode);
            }
        };
        app.Run();
        return exitCode;
    }

    /// <summary>1 000 copies: how long the encrypted list takes to save and load, and one « pp … » search (median of 50).</summary>
    private static object MeasureSearch(string folder)
    {
        var directory = Path.Combine(folder, "volume");
        var store = new ClipHistoryStore(new FileClipHistoryStorage(directory, new DpapiClipProtector()));
        var settings = ClipHistorySettings.Default with { MaxItems = 1000 };
        for (var i = 1; i <= 1000; i++)
            store.Add(ClipCapture.FromText($"Copie numéro {i} : réponse au client {i % 37}, dossier {i * 7}.\nDeuxième ligne de détail {i}.", "notepad.exe", "Bloc-notes"), settings);
        var saving = Stopwatch.StartNew();
        store.Save();
        var saveMilliseconds = saving.Elapsed.TotalMilliseconds;
        var loading = Stopwatch.StartNew();
        var reloaded = new ClipHistoryStore(new FileClipHistoryStorage(directory, new DpapiClipProtector()));
        reloaded.Load();
        var loadMilliseconds = loading.Elapsed.TotalMilliseconds;
        var provider = new ClipLauncherProvider(reloaded, new ClipDelivery(new ClipDeliveryHost
        {
            ForegroundWindow = () => 0, ProcessIdOfWindow = _ => 0,
            ReadFocusedFieldAsync = _ => Task.FromResult(FocusedFieldSnapshot.Unknown),
            PutOnClipboard = _ => true, SendPaste = () => TextInsertionOutcome.LeftOnClipboard, OwnProcessId = Environment.ProcessId,
        }), _ => { });
        provider.Search(new LauncherQuery("pp échauffement")).ToList();
        var timings = new List<double>();
        foreach (var query in Enumerable.Repeat(new[] { "pp", "pp client 12", "pp dossier 700", "pp deuxieme", "pp zzz", "pp copie numero 999" }, 9).SelectMany(q => q).Take(50))
        {
            var timer = Stopwatch.StartNew();
            provider.Search(new LauncherQuery(query)).ToList();
            timings.Add(timer.Elapsed.TotalMilliseconds);
        }
        timings.Sort();
        return new
        {
            copies = reloaded.Count, saveMilliseconds, loadMilliseconds,
            fileKilobytes = new FileInfo(Path.Combine(directory, "history.dat")).Length / 1024,
            medianSearchMilliseconds = timings[timings.Count / 2], maxSearchMilliseconds = timings[^1],
        };
    }

    private static BitmapSource SampleImage()
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x1B, 0x22)), null, new Rect(0, 0, 480, 300));
            context.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x8B, 0x5C, 0xF6)), null, new Point(240, 150), 110, 110);
            context.DrawRectangle(Brushes.White, null, new Rect(60, 40, 120, 18));
        }
        var bitmap = new RenderTargetBitmap(480, 300, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static async Task<bool> Until(Func<bool> condition, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > timeout) return false;
            await Task.Delay(50);
        }
        return true;
    }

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
            using var output = File.Create(Path.Combine(folder, $"presse-papiers-{state}-{dpi * 100 / 96}.png"));
            png.Save(output);
        }
    }

    /// <summary>Copies only, through the raw clipboard; it never sends a key.</summary>
    private sealed class ProbeInserter(Win32Clipboard clipboard) : ITextInserter
    {
        public DateTimeOffset LastInsertedAt => DateTimeOffset.MinValue;

        public TextInsertionOutcome Insert(string text) => throw new NotSupportedException("The probe never pastes.");

        public void CopyToClipboard(string text) => clipboard.SetText(text);

        public bool SelectAll() => false;

        public string? CopySelection() => null;

        public bool TypeAsKeystrokes(string text) => false;
    }
}
