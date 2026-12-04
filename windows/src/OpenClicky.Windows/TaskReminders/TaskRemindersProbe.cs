// --pley-smoke-task-reminders <folder>: the reminders and proposals of Pley Tasks (lot 4) on an engine in memory and a
// throwaway log file (never the person's vault or tasks-reminders.json). Checks that a reminder that has come gets its
// card, that one missed while the app was closed is marked « manqué », that an old one is only noted, that nothing is
// shown twice (also after a restart of the module), that « Plus tard » moves the reminder by 10 minutes, that
// « Terminer » finishes the task, that a proposal of two tasks writes nothing before « Ajouter », that the launcher
// rows « taches » answer and that the log holds no title. Saves the cards at 100, 125, 150 and 200 %, writes
// report.txt and exits 0 only when every check passed.

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskAssistant;

namespace OpenClicky.Windows.TaskReminders;

internal static class TaskRemindersProbe
{
    public const string Argument = "--pley-smoke-task-reminders";

    private static readonly double[] Scales = [1.0, 1.25, 1.5, 2.0];

    private sealed class Manager : IPleyTasksWindow
    {
        public List<string> Calls { get; } = [];
        public void Show(string? viewId = null) => Calls.Add("show");
        public void ShowTask(string id) => Calls.Add("task:" + id);
        public void ShowQuickAdd() => Calls.Add("quick");
        public void ShowConnectBase() => Calls.Add("connect");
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
            var work = Path.Combine(Path.GetTempPath(), $"pley-task-reminders-smoke-{Guid.NewGuid():N}");
            var logPath = Path.Combine(work, "tasks-reminders.json");
            TaskRemindersModule? module = null;
            try
            {
                var now = DateTimeOffset.Now;
                var today = DateOnly.FromDateTime(now.LocalDateTime);
                var service = new InMemoryPleyTaskService(
                [
                    new PleyTaskDraft { Title = "Appeler Marc", Due = today, DueTime = TimeOnly.FromDateTime(now.LocalDateTime.AddMinutes(30)), Project = "Client", Reminder = now.AddHours(5) },
                    new PleyTaskDraft { Title = "Envoyer le devis", Due = today, Reminder = now.AddDays(-1) },
                    new PleyTaskDraft { Title = "Renouveler le passeport", Reminder = now.AddDays(-30) },
                    new PleyTaskDraft { Title = "Préparer la réunion", Reminder = now.AddHours(3) },
                    new PleyTaskDraft { Title = "Déjà faite", Reminder = now.AddMinutes(-5), Status = PleyTaskStatus.Done },
                ]);
                var manager = new Manager();
                var dispatcher = Dispatcher.CurrentDispatcher;
                module = TaskRemindersModule.Create(dispatcher, () => service, () => manager, logPath, () => false, start: false);
                Check(ReferenceEquals(TaskAssistantHub.Current, module.Assistant), "assistant publié pour la voix, le launcher et les routines");
                // Marc's reminder comes while the module runs (on time); yesterday's came before it started (missed).
                await ComeNow(service, "Appeler Marc");

                var due = await Task.Run(module.Look);
                await Settle();
                Check(due.Count == 2, $"rappels à montrer : {due.Count} (attendu 2 : l’échu et le manqué d’hier)");
                var cards = TaskCard.Shown.ToList();
                Check(cards.Any(card => card.Heading == "Rappel : Appeler Marc"), "carte « Rappel : Appeler Marc »");
                Check(cards.Any(card => card.Heading == "Rappel manqué : Envoyer le devis"), "carte « Rappel manqué : Envoyer le devis »");
                Check(!cards.Any(card => card.Heading.Contains("passeport", StringComparison.Ordinal)), "rappel d’il y a un mois seulement noté, pas montré");
                Check(!cards.Any(card => card.Heading.Contains("Déjà faite", StringComparison.Ordinal)), "aucune carte pour une tâche terminée");
                await Capture(cards, folder, "1-rappels");

                Check((await Task.Run(module.Look)).Count == 0, "aucun rappel montré deux fois");
                var logText = File.Exists(logPath) ? File.ReadAllText(logPath) : "";
                Check(logText.Length > 0 && !logText.Contains("Appeler", StringComparison.Ordinal) && !logText.Contains("devis", StringComparison.Ordinal),
                    "journal des rappels écrit, sans aucun titre");

                // A restart: a new module on the same log shows nothing again.
                module.Dispose();
                await Settle();
                Check(TaskCard.Shown.Count == 0, "cartes fermées à l’arrêt du module");
                module = TaskRemindersModule.Create(dispatcher, () => service, () => manager, logPath, () => false, start: false);
                Check((await Task.Run(module.Look)).Count == 0, "après un redémarrage, rien n’est montré une seconde fois");

                // « Plus tard » and « Terminer » on new cards: a changed moment is shown again.
                var marc = await ComeNow(service, "Appeler Marc");
                var devis = service.Snapshot.Tasks.Single(task => task.Title == "Envoyer le devis");
                await service.UpdateAsync(devis with { Reminder = devis.Reminder!.Value.AddSeconds(-1) });
                await Task.Run(module.Look);
                await Settle();
                Check(Card("Rappel : Appeler Marc") is not null && Card("Rappel manqué : Envoyer le devis") is not null, "un moment changé est montré de nouveau");
                var before = DateTimeOffset.Now;
                Check(Press(Card("Rappel : Appeler Marc"), "Plus tard"), "bouton « Plus tard »");
                await WaitFor(() => service.Snapshot.Tasks.Single(task => task.Id == marc.Id).Reminder > before.AddMinutes(9));
                var snoozed = service.Snapshot.Tasks.Single(task => task.Id == marc.Id).Reminder;
                Check(snoozed is { } later && later > before.AddMinutes(9) && later < before.AddMinutes(11), $"« Plus tard » : rappel déplacé de 10 minutes ({snoozed:HH:mm})");
                Check(Press(Card("Rappel manqué : Envoyer le devis"), "Terminer"), "bouton « Terminer »");
                await WaitFor(() => service.Snapshot.Tasks.Single(task => task.Id == devis.Id).IsFinished);
                Check(service.Snapshot.Tasks.Single(task => task.Id == devis.Id).IsFinished, "« Terminer » : tâche terminée dans le moteur");
                await Settle();
                Check(TaskCard.Shown.Count == 0, "les cartes répondues sont fermées");

                // Several reminders at once: three cards at most, the rest in one summary.
                foreach (var title in new[] { "Un", "Deux", "Trois", "Quatre", "Cinq" })
                    await service.CreateAsync(new PleyTaskDraft { Title = title, Reminder = DateTimeOffset.Now.AddHours(-2) });
                await Task.Run(module.Look);
                await Settle();
                Check(TaskCard.Shown.Count == TaskRemindersModule.MaximumReminderCards, $"cartes de rappel : {TaskCard.Shown.Count} au plus 3");
                Check(TaskCard.Shown.Any(card => card.Heading == "3 autres rappels"), "un résumé pour les rappels qui ne tiennent pas");
                await Capture(TaskCard.Shown.ToList(), folder, "2-resume");
                foreach (var card in TaskCard.Shown.ToList()) card.Dismiss(immediately: true);
                await Settle();

                // A proposal of two tasks: nothing is written before « Ajouter ».
                var count = service.Snapshot.Tasks.Count;
                var proposal = await module.Assistant.RequestAsync(
                [
                    new TaskChange.Create(new PleyTaskDraft { Title = "Réserver le train", Due = today.AddDays(3) }),
                    new TaskChange.Create(new PleyTaskDraft { Title = "Prévenir l’équipe" }),
                ]);
                Check(proposal.Proposal is not null && service.Snapshot.Tasks.Count == count, "deux tâches : proposées, rien d’écrit");
                if (proposal.Proposal is { } waiting) TaskAssistantHub.ShowProposal?.Invoke(waiting);
                await Settle();
                var proposalCard = TaskCard.Shown.SingleOrDefault(card => card.Key == "proposal");
                Check(proposalCard is not null, "carte de proposition affichée");
                if (proposalCard is not null) await Capture([proposalCard], folder, "3-proposition");
                Check(Press(proposalCard, "Ajouter"), "bouton « Ajouter »");
                await WaitFor(() => service.Snapshot.Tasks.Count == count + 2);
                Check(service.Snapshot.Tasks.Count == count + 2, "« Ajouter » : les deux tâches sont créées");

                // The launcher rows.
                var rows = module.LauncherProvider.Search(new LauncherQuery("taches")).ToList();
                Check(rows.Any(row => row.Title == "Ouvrir Pley Tasks"), $"launcher « taches » : {rows.Count} lignes");
                var add = module.LauncherProvider.Search(new LauncherQuery("taches Appeler le garage demain 9h #perso")).FirstOrDefault();
                Check(add?.Title == "Ajouter : « Appeler le garage »" && add.Subtitle == "demain à 9 h · #perso", $"ajout rapide : {add?.Title} / {add?.Subtitle}");
            }
            catch (Exception error)
            {
                Check(false, $"exception : {error.GetType().Name}: {error.Message}");
            }
            finally
            {
                module?.Dispose();
                foreach (var card in TaskCard.Shown.ToList()) card.Dismiss(immediately: true);
                try { Directory.Delete(work, recursive: true); } catch (Exception) { }
                report.AppendLine(failures == 0 ? "Toutes les vérifications ont réussi." : $"{failures} vérification(s) en échec.");
                File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
                application.Shutdown(failures == 0 ? 0 : 1);
            }
        };
        return application.Run();
    }

    /// <summary>Sets a task's reminder to this moment (after the module started: it is on time, not missed).</summary>
    private static async Task<PleyTask> ComeNow(InMemoryPleyTaskService service, string title)
    {
        var task = service.Snapshot.Tasks.Single(task => task.Title == title);
        await service.UpdateAsync(task with { Reminder = DateTimeOffset.Now });
        return service.Snapshot.Tasks.Single(fresh => fresh.Id == task.Id);
    }

    private static TaskCard? Card(string heading) => TaskCard.Shown.FirstOrDefault(card => card.Heading == heading);

    /// <summary>Clicks a card's button like a person.</summary>
    private static bool Press(TaskCard? card, string label)
    {
        if (card is null) return false;
        var button = Descendants(card.Card).OfType<Button>().FirstOrDefault(button => button.Content as string == label);
        if (button is null) return false;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return true;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var below in Descendants(child)) yield return below;
        }
    }

    private static async Task Settle()
    {
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
        await Task.Delay(400);
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 50 && !condition(); i++) await Task.Delay(50);
    }

    /// <summary>The cards one under the other, as the person sees them, at each scale.</summary>
    private static async Task Capture(IReadOnlyList<TaskCard> cards, string folder, string name)
    {
        await Settle();
        foreach (var scale in Scales)
        {
            var frames = cards.Select(card => Render(card.Card, scale)).ToList();
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                var top = 0.0;
                foreach (var frame in frames)
                {
                    context.DrawImage(frame, new Rect(0, top, frame.PixelWidth, frame.PixelHeight));
                    top += frame.PixelHeight + 4 * scale;
                }
            }
            var target = new RenderTargetBitmap(Math.Max(1, frames.Max(frame => frame.PixelWidth)),
                Math.Max(1, (int)Math.Ceiling(frames.Sum(frame => frame.PixelHeight + 4 * scale))), 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            await using var file = File.Create(Path.Combine(folder, $"taches-{name}-{scale * 100:0}.png"));
            encoder.Save(file);
        }
    }

    /// <summary>One card at a scale, through a brush (its margin in the window is not part of the picture).</summary>
    private static RenderTargetBitmap Render(FrameworkElement element, double scale)
    {
        element.UpdateLayout();
        var width = Math.Max(1, element.ActualWidth);
        var height = Math.Max(1, element.ActualHeight);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
            context.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None }, null, new Rect(0, 0, width, height));
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }
}
