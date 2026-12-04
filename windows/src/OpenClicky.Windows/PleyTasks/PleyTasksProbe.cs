//
//  PleyTasksProbe.cs
//  PleyCompanion (Pley Tasks, gestionnaire)
//
//  A CI check of the Pley Tasks manager window, like DataLibraryProbe: run with a folder. The tasks are demonstration
//  tasks in the engine's in-memory service (InMemoryPleyTaskService, lot 1): no vault, no real data of the person is
//  read or written (OpenClickyPaths is pointed at <folder>). The clock is fixed (Friday 4 December 2026, 10:00) so the
//  captures are stable. It proves the window builds in every layout, then drives it: quick add, completing a repeating
//  task and undoing it, a conflict with a change « made in Obsidian », deleting and undoing, the empty state without a
//  base and the « Connecter une base » screen. Captures at 100, 125, 150 and 200 %. Results:
//  <folder>\pley-tasks-report.json and PNG files, or error.txt.
//

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Windows.PleyTasks;

internal static class PleyTasksProbe
{
    internal const string Argument = "--pley-smoke-tasks";

    private static readonly DateTime Now = new(2026, 12, 4, 10, 0, 0);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    public static int Run(string folder)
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
        var checks = new List<string>();
        var failures = new List<string>();
        void Check(bool condition, string what)
        {
            checks.Add(what);
            if (!condition) failures.Add(what);
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            PleyTasksWindow? window = null;
            PleyTasksWindow? empty = null;
            try
            {
                var preferences = new Preferences(Path.Combine(folder, "preferences.json"));
                var service = new InMemoryPleyTaskService(DemoTasks(), () => new DateTimeOffset(Now));
                window = new PleyTasksWindow(service, preferences, () => Now);
                var opening = Stopwatch.StartNew();
                window.Present();
                window.ShowView(PleyTaskViews.Today);
                await Settle();
                report["openMilliseconds"] = opening.Elapsed.TotalMilliseconds;
                report["quickAddUnderstandsFrench"] = PleyTaskQuickAdd.UnderstandsFrench;
                report["todayCount"] = window.VisibleCount;
                Check(window.VisibleCount >= 5, "La vue Aujourd’hui montre les tâches du jour et en retard");
                Capture(window, folder, "aujourdhui-liste");

                window.SetView(PleyTaskViews.Overdue);
                await Settle();
                report["overdueCount"] = window.VisibleCount;
                Check(window.VisibleCount == 2, "La vue En retard montre 2 tâches");
                Capture(window, folder, "en-retard");

                var meeting = Find(service, "Préparer la réunion d’équipe");
                await window.SelectAsync(meeting.Id, openDetails: true);
                window.SetView(PleyTaskViews.Today);
                await Settle();
                Check(window.DetailsOpen, "Les détails s’ouvrent sur la tâche choisie");
                Capture(window, folder, "details");
                // Clicking the same task again keeps what was typed in its details (nothing lost, nothing written).
                window.Details.TitleBox.Text = "Préparer la réunion d’équipe (ordre du jour)";
                await window.SelectAsync(meeting.Id, openDetails: true);
                await Settle();
                Check(window.Details.TitleBox.Text == "Préparer la réunion d’équipe (ordre du jour)" && window.Details.IsDirty
                    && service.Snapshot.Find(meeting.Id)?.Title == "Préparer la réunion d’équipe",
                    "Recliquer sur la tâche ouverte garde la saisie en cours");
                window.Details.TitleBox.Text = "Préparer la réunion d’équipe";
                window.Details.Show(service.Snapshot.Find(meeting.Id)!, service.Snapshot);

                window.SetView(PleyTaskViews.All);
                await window.CloseDetailsAsync();
                window.SetLayout(PleyTasksLayout.Table);
                await Settle();
                report["allCount"] = window.VisibleCount;
                Capture(window, folder, "tableau");

                window.SetLayout(PleyTasksLayout.Board);
                await Settle();
                Capture(window, folder, "kanban");

                // Kanban move: « Réserver le train » to « En cours ».
                var train = Find(service, "Réserver le train pour Lyon");
                await window.MoveAsync(train, Core.TaskManager.TaskBoardColumn.InProgress);
                await Settle();
                Check(service.Snapshot.Find(train.Id)?.Status == PleyTaskStatus.InProgress, "Glisser une carte vers « En cours » change son statut");
                await window.UndoAsync();
                await Settle();
                Check(service.Snapshot.Find(train.Id)?.Status == PleyTaskStatus.Todo, "Annuler remet la carte dans « À faire »");

                // Quick add.
                window.SetLayout(PleyTasksLayout.List);
                window.SetView(PleyTaskViews.Today);
                var before = service.Snapshot.Tasks.Count;
                window.SetQuickAddText("Appeler Marc demain 14h #perso !haute");
                await Settle();
                Capture(window, folder, "ajout-rapide");
                await window.QuickAddAsync();
                await Settle();
                var added = service.Snapshot.Tasks.FirstOrDefault(task => task.Title.StartsWith("Appeler Marc", StringComparison.Ordinal));
                report["quickAdd"] = added is null ? null : new { added.Title, due = added.Due?.ToString("yyyy-MM-dd"), time = added.DueTime?.ToString("HH:mm"), priority = added.Priority.ToString(), added.Tags };
                report["quickAddStatus"] = window.StatusText;
                Check(service.Snapshot.Tasks.Count == before + 1 && added is not null, "L’ajout rapide crée une tâche");
                Check(added is { Title: "Appeler Marc", Priority: PleyTaskPriority.High, DueTime: { Hour: 14, Minute: 0 } }
                    && added.Due == DateOnly.FromDateTime(Now).AddDays(1)
                    && added.Tags.Contains("perso", StringComparer.OrdinalIgnoreCase),
                    "L’ajout rapide comprend « demain 14h #perso !haute »");

                // Completing a repeating task creates the next one; undo takes both back.
                var shopping = Find(service, "Faire les courses");
                var count = service.Snapshot.Tasks.Count;
                await window.ToggleAsync(shopping);
                await Settle();
                var next = service.Snapshot.Tasks.FirstOrDefault(task => task.Title == shopping.Title && !task.IsFinished && task.Id != shopping.Id);
                report["recurringStatus"] = window.StatusText;
                report["recurringNextDue"] = next?.Due?.ToString("yyyy-MM-dd");
                Check(service.Snapshot.Find(shopping.Id)?.Status == PleyTaskStatus.Done, "Cocher termine la tâche");
                Check(next?.Due == Today.AddDays(7), "Une tâche hebdomadaire terminée crée la suivante dans 7 jours");
                Capture(window, folder, "terminee");
                await window.UndoAsync();
                await Settle();
                Check(service.Snapshot.Find(shopping.Id)?.Status == PleyTaskStatus.Todo && service.Snapshot.Tasks.Count == count,
                    "Annuler rouvre la tâche et retire l’occurrence suivante");

                // Conflict: the details are open, the same task changes « in Obsidian », then the person saves.
                var bill = Find(service, "Payer la facture d’électricité");
                await window.SelectAsync(bill.Id, openDetails: true);
                window.Details.TitleBox.Text = "Payer la facture d’électricité de décembre";
                await service.UpdateAsync(bill with { Priority = PleyTaskPriority.Highest });
                await Settle();
                var saved = await window.SaveDetailsAsync();
                await Settle();
                report["conflictStatus"] = window.StatusText;
                Check(!saved && service.Snapshot.Find(bill.Id)?.Title == bill.Title, "Un conflit n’écrit rien et le signale");
                Capture(window, folder, "conflit");
                // « Réappliquer mes changements »: the new title goes on Obsidian's version, whose new priority stays.
                await window.ReapplyAsync(service.Snapshot.Find(bill.Id)!);
                await Settle();
                var merged = service.Snapshot.Find(bill.Id);
                Check(merged is { Title: "Payer la facture d’électricité de décembre", Priority: PleyTaskPriority.Highest },
                    "Réappliquer garde les changements faits dans Obsidian sur les autres champs");
                await window.CloseDetailsAsync();
                await window.CloseDetailsAsync();

                // Delete and undo.
                var book = Find(service, "Lire le chapitre 4");
                await window.DeleteAsync(book);
                await Settle();
                Check(service.Snapshot.Find(book.Id) is null, "Supprimer retire la tâche");
                report["deleteStatus"] = window.StatusText;
                await window.UndoAsync();
                await Settle();
                Check(service.Snapshot.Tasks.Any(task => task.Title == book.Title), "Annuler remet la tâche supprimée");
                report["undoLeft"] = window.UndoCount;
                window.Close();
                window = null;

                // No base yet: the empty state, then « Connecter une base ».
                var noBase = new InMemoryPleyTaskService(now: () => new DateTimeOffset(Now), connected: false);
                empty = new PleyTasksWindow(noBase, new Preferences(Path.Combine(folder, "preferences-vide.json")), () => Now);
                empty.Present();
                await Settle();
                Capture(empty, folder, "aucune-base");
                empty.ShowConnectBase();
                await WaitUntil(() => empty.ConnectPanel.BaseCount > 0, TimeSpan.FromSeconds(5));
                await Settle();
                report["basesFound"] = empty.ConnectPanel.BaseCount;
                Check(empty.ConnectPanel.BaseCount == 1, "« Connecter une base » liste les bases du coffre");
                Capture(empty, folder, "connecter-base");
                empty.Close();
                empty = null;

                report["checks"] = checks;
                report["failures"] = failures;
                report["files"] = Directory.GetFiles(folder, "*.png").Select(Path.GetFileName).Order().ToArray();
                File.WriteAllText(Path.Combine(folder, "pley-tasks-report.json"),
                    JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                if (failures.Count > 0) throw new InvalidOperationException("Vérifications échouées : " + string.Join(" ; ", failures));
                exitCode = 0;
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
                exitCode = 1;
            }
            finally
            {
                window?.Close();
                empty?.Close();
                app.Shutdown(exitCode);
            }
        };
        app.Run();
        return exitCode;
    }

    private static PleyTask Find(IPleyTaskService service, string title) =>
        service.Snapshot.Tasks.FirstOrDefault(task => task.Title == title) ?? throw new InvalidOperationException($"Tâche de démonstration absente : {title}");

    /// <summary>Demonstration tasks only: nothing personal. The first one is « memoire-1 » (parent of two sub-tasks).</summary>
    private static IEnumerable<PleyTaskDraft> DemoTasks() =>
    [
        new() { Title = "Préparer la réunion d’équipe", Due = Today, DueTime = new TimeOnly(14, 0), Priority = PleyTaskPriority.High, Project = "Travail", Tags = ["réunion"],
            Description = "Ordre du jour, chiffres du mois et questions ouvertes.", Reminder = new DateTimeOffset(Today.ToDateTime(new TimeOnly(13, 45))) },
        new() { Title = "Relire l’ordre du jour", Status = PleyTaskStatus.Done, ParentId = "memoire-1", Project = "Travail" },
        new() { Title = "Envoyer l’invitation", ParentId = "memoire-1", Due = Today, Project = "Travail" },
        new() { Title = "Appeler le plombier", Due = Today.AddDays(-1), Priority = PleyTaskPriority.Highest, Project = "Maison", Tags = ["perso"] },
        new() { Title = "Payer la facture d’électricité", Due = Today.AddDays(-2), Priority = PleyTaskPriority.Medium, Project = "Maison" },
        new() { Title = "Faire les courses", Due = Today, Project = "Maison", Tags = ["courses"], Recurrence = PleyTaskRecurrence.Weekly(1, DayOfWeek.Friday) },
        new() { Title = "Arroser les plantes", Due = Today, Recurrence = PleyTaskRecurrence.Daily(3), Tags = ["maison"] },
        new() { Title = "Rédiger le compte rendu", Status = PleyTaskStatus.InProgress, Due = Today.AddDays(1), Project = "Travail" },
        new() { Title = "Réserver le train pour Lyon", Due = Today.AddDays(5), Project = "Voyages", Priority = PleyTaskPriority.Low },
        new() { Title = "Mettre à jour le site", Due = Today.AddDays(8), Project = "Travail", Tags = ["web"] },
        new() { Title = "Lire le chapitre 4", Priority = PleyTaskPriority.Low, Tags = ["lecture"] },
        new() { Title = "Envoyer les vœux", Status = PleyTaskStatus.Done, Project = "Perso" },
        new() { Title = "Renouveler le passeport", Status = PleyTaskStatus.Cancelled, Project = "Perso" },
    ];

    private static async Task WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < timeout) await Task.Delay(30);
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(150);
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
            using var output = File.Create(Path.Combine(folder, $"taches-{state}-{dpi * 100 / 96}.png"));
            png.Save(output);
        }
    }
}
