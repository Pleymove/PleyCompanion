// What a click in the notch's Tasks module or the floating widget does to a task: tick it off (or back), add one, move
// it to tomorrow, open it in the manager or in Obsidian, connect or create the base. Every change goes through the engine
// (PleyTasksHub.Service), which writes the Markdown file off the interface thread; this class only awaits it, keeps the
// way back (« Annuler », the last 10 changes) and tells the views what happened, in French, on the interface thread.
// Nothing here changes several tasks at once: the widget and the notch only ever act on the task that was clicked.

using System.Diagnostics;
using System.IO;
using System.Windows;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Windows.TaskWidget;

/// <summary>What happened, for the line under the list: a message and, when it can be taken back, how.</summary>
internal sealed record TaskActionNotice(string Message, PleyTaskUndo? Undo, bool IsProblem);

internal static class TaskActions
{
    private const int UndoDepth = 10;
    private static readonly LinkedList<PleyTaskUndo> undos = new();
    private static readonly HashSet<string> busy = new(StringComparer.Ordinal);

    /// <summary>Raised on the interface thread after each action, for the views' notice line.</summary>
    public static event Action<TaskActionNotice>? Noticed;

    /// <summary>Whether the last change can be taken back (Ctrl + Z in the widget).</summary>
    public static bool CanUndo => undos.Count > 0;

    /// <summary>A task is being written: its box ignores more clicks until the engine answers.</summary>
    public static bool IsBusy(string id) => busy.Contains(id);

    /// <summary>Ticks a task off, or back to « À faire » when it was finished.</summary>
    public static Task ToggleAsync(string id, bool isFinished)
    {
        FocusAssistant(id);
        return isFinished
        ? RunAsync(id, service => service.ReopenAsync(id), task => $"« {task} » est de nouveau à faire.")
        : RunAsync(id, service => service.CompleteAsync(id), task => $"« {task} » est terminée.");
    }

    /// <summary>The task the person just acted on here becomes « cette tâche » for the voice assistant (lot 4).</summary>
    private static void FocusAssistant(string id) => Core.TaskAssistant.TaskAssistantHub.Current?.Focus(id);

    /// <summary>Adds a task to the connected base, understood as Alt + Espace and the voice do (TaskQuickAdd: « demain
    /// 14 h », « #courses », « !haute »…); the engine picks the file.</summary>
    public static Task CreateAsync(string title, string? viewId = null)
    {
        var trimmed = title.Trim();
        if (trimmed.Length == 0) return Task.CompletedTask;
        var draft = Core.TaskAssistant.TaskQuickAdd.Parse(trimmed, DateTimeOffset.Now, TimeZoneInfo.Local) ?? new PleyTaskDraft { Title = trimmed };
        // In « Aujourd’hui », a task added here without a day of its own is for today.
        if (draft.Due is null && viewId == PleyTaskViews.Today) draft = draft with { Due = DateOnly.FromDateTime(DateTime.Now) };
        var shown = Short(draft.Title);
        return RunAsync(null, service => service.CreateAsync(draft), _ => $"« {shown} » est ajoutée.");
    }

    /// <summary>« Reporter à demain »: only this task's due day changes (its time, if any, is kept).</summary>
    public static Task PostponeAsync(string id)
    {
        if (TaskBoardSource.Snapshot.Find(id) is not { } task) return Task.CompletedTask;
        FocusAssistant(id);
        var tomorrow = DateOnly.FromDateTime(DateTime.Now).AddDays(1);
        return RunAsync(id, service => service.UpdateAsync(task with { Due = tomorrow }), title => $"« {title} » est reportée à demain.");
    }

    /// <summary>Takes back the last change made here.</summary>
    public static Task UndoAsync(PleyTaskUndo? undo = null)
    {
        undo ??= undos.Last?.Value;
        if (undo is null) return Task.CompletedTask;
        undos.Remove(undo);
        return RunAsync(null, service => service.UndoAsync(undo), _ => "Modification annulée.", keepsUndo: false);
    }

    public static void OpenManager(string? viewId = null)
    {
        if (PleyTasksHub.Window is { } window) window.Show(viewId);
        else Notice("Le gestionnaire Pley Tasks n’est pas encore prêt.", null, true);
    }

    public static void OpenTask(string id)
    {
        FocusAssistant(id);
        if (PleyTasksHub.Window is { } window) window.ShowTask(id);
        else OpenInObsidian(id);
    }

    public static void ConnectBase()
    {
        if (PleyTasksHub.Window is { } window) window.ShowConnectBase();
        else Notice("Le gestionnaire Pley Tasks n’est pas encore prêt.", null, true);
    }

    /// <summary>« Créer ma base automatiquement »: the engine creates « Pley Tasks/Pley Tasks.base » (never replacing a
    /// file) and connects it.</summary>
    public static async Task CreateBaseAsync()
    {
        if (TaskBoardSource.Service is not { } service)
        {
            Notice("Pley Tasks n’est pas encore prêt.", null, true);
            return;
        }
        try
        {
            var connection = await service.CreateDefaultBaseAsync();
            OnUi(() => Notice(connection.IsConnected ? $"La base « {connection.BaseName ?? "Pley Tasks"} » est prête." :
                connection.Problem ?? "La base n’a pas pu être créée.", null, !connection.IsConnected));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AppLog.Write($"tasks: base not created: {error.GetType().Name}");
            OnUi(() => Notice("La base n’a pas pu être créée. Vérifiez que le coffre est accessible.", null, true));
        }
    }

    /// <summary>Opens the task's note in Obsidian (obsidian://open). Nothing opens when the path would leave the vault.</summary>
    public static void OpenInObsidian(string id)
    {
        FocusAssistant(id);
        var snapshot = TaskBoardSource.Snapshot;
        if (snapshot.Find(id) is not { } task || snapshot.Connection.VaultPath is not { Length: > 0 } vault
            || PleyTaskLinks.ObsidianUri(task, vault) is not { } uri)
        {
            Notice("Impossible d’ouvrir cette tâche dans Obsidian.", null, true);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Obsidian is not installed: the file stays a Markdown note, readable anywhere.
            AppLog.Write($"tasks: obsidian link not opened: {error.GetType().Name}");
            Notice("Obsidian n’est pas installé sur ce PC. La tâche reste un fichier Markdown de votre coffre.", null, true);
        }
    }

    private static async Task RunAsync(string? id, Func<IPleyTaskService, Task<PleyTaskResult>> change, Func<string, string> success,
                                       bool keepsUndo = true)
    {
        if (TaskBoardSource.Service is not { } service)
        {
            Notice("Pley Tasks n’est pas encore prêt.", null, true);
            return;
        }
        if (id is not null && !busy.Add(id)) return;
        try
        {
            var title = id is null ? "" : Short(service.Snapshot.Find(id)?.Title ?? "");
            var result = await change(service);
            OnUi(() =>
            {
                if (result.Succeeded)
                {
                    if (keepsUndo && result.Undo is { } undo) Remember(undo);
                    var message = success(title.Length > 0 ? title : Short(result.Task?.Title ?? ""));
                    if (result.NextOccurrence?.Due is { } next) message += $" Prochaine fois : {next.ToString("d MMMM", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"))}.";
                    Notice(message, keepsUndo ? result.Undo : null, false);
                }
                else
                {
                    Notice(result.Problem ?? Refusal(result), null, true);
                }
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException)
        {
            AppLog.Write($"tasks: change not written: {error.GetType().Name}");
            OnUi(() => Notice("La modification n’a pas pu être écrite. Le fichier n’a pas été changé.", null, true));
        }
        finally
        {
            if (id is not null) OnUi(() => busy.Remove(id));
        }
    }

    private static string Refusal(PleyTaskResult result) => result.Outcome switch
    {
        PleyTaskOutcome.Conflict => "Cette tâche a changé dans Obsidian entre-temps. Rien n’a été écrasé : ouvrez-la pour choisir.",
        PleyTaskOutcome.NotFound => "Cette tâche n’existe plus dans le coffre.",
        _ => "Cette modification n’a pas été faite.",
    };

    private static void Remember(PleyTaskUndo undo)
    {
        undos.AddLast(undo);
        while (undos.Count > UndoDepth) undos.RemoveFirst();
    }

    private static void Notice(string message, PleyTaskUndo? undo, bool isProblem) => Noticed?.Invoke(new TaskActionNotice(message, undo, isProblem));

    private static string Short(string title) => title.Length <= 48 ? title : title[..47].TrimEnd() + "…";

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }
}
