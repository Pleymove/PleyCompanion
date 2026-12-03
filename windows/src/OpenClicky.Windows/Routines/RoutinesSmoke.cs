// --pley-smoke-routines <folder>: routines on a throwaway routines.json with the real built-in actions over fake
// services (nothing is launched or opened on the runner). Drives the editor like a person (a forbidden address is
// refused, a routine is saved, previewed and run), checks the run window's progress, a refused sensitive step and a
// cancellation, saves captures at 100, 125, 150 and 200 %, writes report.txt and exits 0 only when all passed.

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Extensions;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Routines;

namespace OpenClicky.Windows.Routines;

internal static class RoutinesSmoke
{
    private static readonly double[] Scales = [1.0, 1.25, 1.5, 2.0];

    private sealed class FakeDesktop : IDesktopActionExecutor
    {
        public readonly List<string> Done = [];
        public DesktopAppTarget? FindApplication(string name) => name == "Bloc-notes" ? new DesktopAppTarget("Bloc-notes", DesktopAppTargetKind.Shortcut, "notepad") : null;
        public bool LaunchApplication(DesktopAppTarget target) { Done.Add("app:" + target.DisplayName); return true; }
        public bool OpenUrl(Uri url) { Done.Add("url:" + url.Host); return true; }
        public string? KnownFolderPath(string location) => null;
        public bool RevealInExplorer(string path) => false;
        public bool SetVolume(int percent) => false;
        public int? GetVolume() => null;
        public bool SendMediaKey(string action) => false;
        public bool OpenFolder(string path) { Done.Add("folder"); return true; }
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
            var work = Path.Combine(Path.GetTempPath(), $"pley-routines-smoke-{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(work);
                var desktop = new FakeDesktop();
                var notes = new List<string>();
                var host = new ExtensionHost(new ExtensionStateStore(""), new ActionRegistry(), "0.13.0");
                BuiltInExtensions.AddAll(host, new BuiltInServices
                {
                    Desktop = desktop,
                    CreateNote = (title, text) => { notes.Add(title); return Task.FromResult(true); },
                });
                host.AddBuiltIn(BuiltInExtensions.RoutinesManifest);
                var store = new RoutineStore(Path.Combine(work, "routines.json"));
                var runner = new RoutineRunner();
                var preferences = Preferences.InMemory();
                Routine? toRun = null;
                var editor = new RoutinesWindow(store, host.Actions, preferences, r => toRun = r)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false,
                };
                editor.Show();
                await Idle();

                Dictionary<string, string> Args(params (string, string)[] pairs) => pairs.ToDictionary(p => p.Item1, p => p.Item2);
                editor.Fill("Piège", "piege", ("web.open", Args(("url", "javascript:alert(1)"))));
                Check(editor.Save() is null && editor.Problems.Contains("http"), "adresse javascript: refusée : " + editor.Problems.Replace('\n', ' '));
                await Capture(editor, folder, "1-refusee");
                Check(store.All.Count == 0, "rien n’est enregistré pour une routine invalide");

                editor.Fill("Mode Travail", "travail",
                    ("apps.open", Args(("app", "Bloc-notes"))),
                    ("web.open", Args(("url", "https://exemple.fr/tableau"))),
                    ("notes.create", Args(("title", "Journal"), ("text", "Début de journée"))));
                editor.ShowPreview();
                Check(editor.PreviewText.Contains("1. Ouvrir l’application « Bloc-notes »"), "aperçu des étapes");
                var saved = editor.Save();
                Check(saved is not null && store.All.Count == 1, "routine enregistrée");
                await Capture(editor, folder, "2-editeur");
                Check(new RoutineStore(Path.Combine(work, "routines.json")).All.SingleOrDefault()?.Alias == "travail", "routine relue depuis le disque avec son alias");

                var provider = new RoutineLauncherProvider(store, host.Actions, r => toRun = r);
                var row = provider.Search(new OpenClicky.Core.Launcher.LauncherQuery("travail")).FirstOrDefault();
                Check(row?.Score == 100 && row.Title == "Mode Travail", $"Alt + Espace : l’alias trouve la routine ({row?.Title})");

                var run = new RoutineRunWindow(saved!, host.Actions, runner, preferences, (_, _) => Task.FromResult(false), null)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, Topmost = false,
                };
                run.Show();
                await run.Finished;
                await Capture(run, folder, "3-execution");
                Check(run.Result?.Succeeded == true && run.Result.SucceededCount == 3, $"exécution : {run.Result?.Message}");
                Check(desktop.Done.SequenceEqual(["app:Bloc-notes", "url:exemple.fr"]) && notes.SequenceEqual(["Journal"]), "étapes exécutées dans l’ordre (simulées)");
                run.Close();

                var sensitive = new Routine
                {
                    Name = "Ouvrir un document",
                    Steps = [new RoutineStep("files.open", Args(("path", @"C:\Docs\plan.pdf"))), new RoutineStep("web.open", Args(("url", "https://exemple.fr")))],
                };
                var refused = await runner.RunAsync(sensitive, host.Actions, null, (_, _) => Task.FromResult(false));
                Check(!refused.Succeeded && refused.Steps[0].State == RoutineStepState.Failed && refused.Steps[1].State == RoutineStepState.Skipped,
                    "étape sensible refusée sans confirmation, la suite n’est pas exécutée");
                var executable = new Routine { Name = "Piège", Steps = [new RoutineStep("files.open", Args(("path", @"C:\Docs\outil.exe")))] };
                Check(!(await runner.RunAsync(executable, host.Actions, null, (_, _) => Task.FromResult(true))).Started, "un programme n’est jamais ouvert, même confirmé");

                var slow = new Routine
                {
                    Name = "Attente",
                    Steps = [new RoutineStep("routine.wait", Args(("seconds", "30"))), new RoutineStep("web.open", Args(("url", "https://exemple.fr")))],
                };
                using (var cancel = new CancellationTokenSource(300))
                {
                    var stopped = await runner.RunAsync(slow, host.Actions, null, (_, _) => Task.FromResult(true), cancel.Token);
                    Check(stopped.Cancelled && stopped.Steps.All(s => s.State == RoutineStepState.Cancelled), $"annulation : {stopped.Message}");
                }
                editor.Close();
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

    private static async Task Capture(Window window, string folder, string name)
    {
        await Idle();
        var frame = (FrameworkElement)window.Content;
        frame.UpdateLayout();
        foreach (var scale in Scales)
        {
            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling(frame.ActualWidth * scale), (int)Math.Ceiling(frame.ActualHeight * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(frame);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            await using var file = File.Create(Path.Combine(folder, $"routines-{name}-{scale * 100:0}.png"));
            encoder.Save(file);
        }
    }
}
