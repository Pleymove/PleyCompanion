// Pley Tasks (0.14, lot 4) on Windows: the assistant that the voice, the launcher and the routines share
// (TaskAssistantHub.Current), the launcher rows « taches » and the local reminders.
//
// Reminders: the « rappel » of each task is in its Markdown file (engine of lot 1). This module looks at the engine's
// snapshot when it changes, and at least once a minute (a sleeping PC or a changed clock is noticed within a minute),
// and shows a card for each reminder that has come (TaskReminderPlanner). The reminders already shown are kept in
// %LOCALAPPDATA%\PleyCompanion\tasks-reminders.json (task ids and moments, never a title), so a restart neither repeats
// them nor forgets those that came while PleyCompanion was closed: those are shown as missed at the next start, and the
// ones older than a week are only marked. Windows and PleyCompanion must be running for a reminder to appear.
//
// A proposal of several changes (« transforme ta réponse en tâches », « décale tout à demain ») gets a card with
// « Ajouter » (or « Confirmer ») and « Annuler »: nothing is written before the person's answer, by voice or by click.
//
// Integration (AppComposition, after PleyTasksHub.Service and PleyTasksHub.Window are set, before ExtensionsModule):
//     taskReminders = TaskReminders.TaskRemindersModule.Create(dispatcher);
//     providers.Register(taskReminders.LauncherProvider);
// and taskReminders.Dispose() on quit.

using System.IO;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Core.TaskAssistant;
using OpenClicky.Windows.Theme;
using Assistant = OpenClicky.Core.TaskAssistant.TaskAssistant;

namespace OpenClicky.Windows.TaskReminders;

internal sealed class TaskRemindersModule : IDisposable
{
    /// <summary>The cards of reminders on screen at once; more become one summary card.</summary>
    public const int MaximumReminderCards = 3;

    /// <summary>« Plus tard » on a reminder.</summary>
    public static readonly TimeSpan Snooze = TimeSpan.FromMinutes(10);

    /// <summary>The first look waits a little: the engine reads the vault right after startup.</summary>
    private static readonly TimeSpan FirstLook = TimeSpan.FromSeconds(3);

    /// <summary>After a change of the tasks, the next look waits this long (several changes come together).</summary>
    private static readonly TimeSpan AfterChange = TimeSpan.FromMilliseconds(500);

    public static string LogPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PleyCompanion", "tasks-reminders.json");

    private readonly Dispatcher dispatcher;
    private readonly Func<IPleyTaskService?> service;
    private readonly Func<IPleyTasksWindow?> window;
    private readonly Func<bool> reduceMotion;
    private readonly TaskReminderLog log;
    private readonly Timer timer;
    private readonly object gate = new();
    private readonly DateTimeOffset startedAt = DateTimeOffset.Now;
    private IPleyTaskService? watched;
    private TaskCard? proposalCard;
    private DispatcherTimer? proposalWatch;
    private bool loaded;
    private bool isDisposed;

    public Assistant Assistant { get; }
    public TasksLauncherProvider LauncherProvider { get; }

    private TaskRemindersModule(Dispatcher dispatcher, Func<IPleyTaskService?> service, Func<IPleyTasksWindow?> window, string logPath, Func<bool> reduceMotion)
    {
        this.dispatcher = dispatcher;
        this.service = service;
        this.window = window;
        this.reduceMotion = reduceMotion;
        log = new TaskReminderLog(logPath, AppLog.Write);
        Assistant = new Assistant(service, zone: TimeZoneInfo.Local, log: AppLog.Write);
        LauncherProvider = new TasksLauncherProvider(Assistant, service, window, PleyMemory.ObsidianLauncher.OpenNote, log: AppLog.Write);
        timer = new Timer(_ => Look(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>The app's module: the engine and the manager are read from PleyTasksHub when needed.</summary>
    public static TaskRemindersModule Create(Dispatcher dispatcher) =>
        Create(dispatcher, () => PleyTasksHub.Service, () => PleyTasksHub.Window, LogPath, ReduceMotion);

    /// <summary>A module on another engine and log file (the probe).</summary>
    internal static TaskRemindersModule Create(Dispatcher dispatcher, Func<IPleyTaskService?> service, Func<IPleyTasksWindow?> window, string logPath,
        Func<bool> reduceMotion, bool start = true)
    {
        var module = new TaskRemindersModule(dispatcher, service, window, logPath, reduceMotion);
        TaskAssistantHub.Current = module.Assistant;
        TaskAssistantHub.ShowProposal = module.ShowProposal;
        if (start) module.timer.Change(FirstLook, Timeout.InfiniteTimeSpan);
        return module;
    }

    private static bool ReduceMotion() => Preferences.Shared.GetBool(OpenClicky.Core.Dictation.DictationSettings.Keys.ReduceAnimation);

    // MARK: - Reminders

    /// <summary>Looks at the reminders now (worker thread). Returns what was handed to the interface thread.</summary>
    internal IReadOnlyList<TaskReminderDue> Look()
    {
        IReadOnlyList<TaskReminderDue> due = [];
        var wait = TaskReminderPlanner.LongestWait;
        lock (gate)
        {
            if (isDisposed) return due;
            try
            {
                if (!loaded)
                {
                    log.Load();
                    loaded = true;
                }
                var current = service();
                Watch(current);
                if (current?.Snapshot is { Connection.State: PleyTaskConnectionState.Connected } snapshot)
                {
                    var now = DateTimeOffset.Now;
                    var (found, stale) = TaskReminderPlanner.Due(snapshot, log, now, startedAt);
                    foreach (var (id, at) in stale) log.MarkShown(id, at);
                    foreach (var reminder in found) log.MarkShown(reminder.Task.Id, reminder.At);
                    log.Prune(snapshot);
                    if (found.Count > 0 || stale.Count > 0) log.Save();
                    due = found;
                    var open = snapshot.Tasks.Where(task => !task.IsFinished).ToDictionary(task => task.Id, task => task.Reminder, StringComparer.Ordinal);
                    dispatcher.InvokeAsync(() => Present(found, open));
                    wait = TaskReminderPlanner.Wait(snapshot, log, now);
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Write($"tasks: reminders look failed ({error.GetType().Name})");
            }
            if (!isDisposed) timer.Change(wait, Timeout.InfiniteTimeSpan);
        }
        return due;
    }

    /// <summary>Follows the engine's changes (the engine may be created or replaced after this module).</summary>
    private void Watch(IPleyTaskService? current)
    {
        if (ReferenceEquals(current, watched)) return;
        if (watched is not null) watched.Changed -= OnTasksChanged;
        watched = current;
        if (watched is not null) watched.Changed += OnTasksChanged;
    }

    private void OnTasksChanged(object? sender, PleyTasksChangedEventArgs e)
    {
        lock (gate)
        {
            if (!isDisposed) timer.Change(AfterChange, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Shows the new reminders and closes the cards of tasks finished or moved elsewhere. UI thread.</summary>
    private void Present(IReadOnlyList<TaskReminderDue> due, IReadOnlyDictionary<string, DateTimeOffset?> open)
    {
        if (isDisposed) return;
        try
        {
            foreach (var card in TaskCard.Shown.Where(card => card.Key.StartsWith(ReminderKey, StringComparison.Ordinal)).ToList())
            {
                var (id, at) = ParseKey(card.Key);
                if (id is null) continue;
                if (!open.TryGetValue(id, out var reminder) || reminder != at) card.Dismiss();
            }
            if (due.Count == 0) return;
            var reminderCards = TaskCard.Shown.Where(card => card.Key.StartsWith(ReminderKey, StringComparison.Ordinal) || card.Key == SummaryKey).ToList();
            var free = MaximumReminderCards - reminderCards.Count;
            if (due.Count <= free)
            {
                foreach (var reminder in due) ShowReminder(reminder);
                System.Media.SystemSounds.Asterisk.Play();
                return;
            }
            // Too many at once (the PC was off for a while): the first ones that fit, then one card for the rest.
            if (free <= 0)
            {
                reminderCards[0].Dismiss(immediately: true);
                free = 1;
            }
            foreach (var reminder in due.Take(free - 1)) ShowReminder(reminder);
            ShowSummary(due.Skip(free - 1).ToList());
            System.Media.SystemSounds.Asterisk.Play();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"tasks: reminder card failed ({error.GetType().Name})");
        }
    }

    private const string ReminderKey = "reminder|";
    private const string SummaryKey = "reminders";
    private const string ProposalKey = "proposal";

    private static string KeyOf(TaskReminderDue reminder) => ReminderKey + reminder.At.UtcTicks + "|" + reminder.Task.Id;

    private static (string? Id, DateTimeOffset At) ParseKey(string key)
    {
        var parts = key.Split('|', 3);
        return parts.Length == 3 && long.TryParse(parts[1], out var ticks) ? (parts[2], new DateTimeOffset(ticks, TimeSpan.Zero)) : (null, default);
    }

    private void ShowReminder(TaskReminderDue reminder)
    {
        var task = reminder.Task;
        TaskCard.Show(KeyOf(reminder), reminder.Missed ? PleyMessageKind.Warning : PleyMessageKind.Info,
            TaskReminderPlanner.Title(reminder), TaskReminderPlanner.Detail(reminder, DateTime.Now),
            [
                new TaskCardButton("Terminer", () => Apply(new TaskChange.Complete(task.Id, task.Title)), IsPrimary: true, SpokenName: $"Terminer « {task.Title} »"),
                new TaskCardButton("Plus tard", () => Apply(new TaskChange.SetReminder(task.Id, task.Title, DateTimeOffset.Now + Snooze)),
                    SpokenName: "Me le rappeler dans 10 minutes"),
                new TaskCardButton("Ouvrir", () => OpenTask(task.Id), SpokenName: $"Ouvrir « {task.Title} » dans Pley Tasks"),
            ],
            reduceMotion: reduceMotion());
    }

    private void ShowSummary(IReadOnlyList<TaskReminderDue> reminders)
    {
        foreach (var card in TaskCard.Shown.Where(card => card.Key == SummaryKey).ToList()) card.Dismiss(immediately: true);
        var titles = reminders.Take(3).Select(reminder => reminder.Task.Title).ToList();
        var detail = OpenClicky.Core.TaskAssistant.TaskAssistant.JoinFrench(titles) + (reminders.Count > titles.Count ? $" et {reminders.Count - titles.Count} autres." : ".");
        TaskCard.Show(SummaryKey, PleyMessageKind.Warning, $"{reminders.Count} autres rappels", detail,
            [new TaskCardButton("Ouvrir Pley Tasks", () => window()?.Show(), IsPrimary: true)],
            reduceMotion: reduceMotion());
    }

    private void OpenTask(string id)
    {
        Assistant.Focus(id);
        window()?.ShowTask(id);
    }

    /// <summary>One change asked from a card (one change: made at once, through the assistant's rules).</summary>
    private void Apply(TaskChange change)
    {
        _ = Task.Run(async () =>
        {
            TaskCommandOutcome outcome;
            try { outcome = await Assistant.RequestAsync([change]).ConfigureAwait(false); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Write($"tasks: card change failed ({error.GetType().Name})");
                outcome = new TaskCommandOutcome("La tâche n’a pas pu être modifiée.", false);
            }
            await dispatcher.InvokeAsync(() => Notify(outcome));
        });
    }

    private void Notify(TaskCommandOutcome outcome)
    {
        if (isDisposed) return;
        try { PleyToast.Show(outcome.Succeeded ? PleyMessageKind.Success : PleyMessageKind.Warning, outcome.Sentence, reduceMotion: reduceMotion()); }
        catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Write($"tasks: notice failed ({error.GetType().Name})"); }
    }

    // MARK: - Proposals

    /// <summary>The card of a proposal: « Ajouter » / « Annuler », until the proposal expires or is answered by voice.</summary>
    private void ShowProposal(TaskProposal proposal)
    {
        if (!dispatcher.CheckAccess())
        {
            dispatcher.InvokeAsync(() => ShowProposal(proposal));
            return;
        }
        if (isDisposed) return;
        try
        {
            CloseProposal();
            var now = DateTime.Now;
            var lines = proposal.Changes.Take(5).Select(change => "• " + Capitalized(change.Describe(now))).ToList();
            if (proposal.Changes.Count > lines.Count) lines.Add($"et {proposal.Changes.Count - lines.Count} autres");
            var adds = proposal.Changes.All(change => change is TaskChange.Create);
            var lifetime = proposal.ExpiresAt - DateTimeOffset.Now;
            if (lifetime <= TimeSpan.Zero) return;
            proposalCard = TaskCard.Show(ProposalKey, PleyMessageKind.Info, proposal.Question, string.Join("\n", lines),
                [
                    new TaskCardButton(adds ? "Ajouter" : "Confirmer", () => Answer(proposal, confirm: true), IsPrimary: true),
                    new TaskCardButton("Annuler", () => Answer(proposal, confirm: false)),
                ],
                lifetime, reduceMotion());
            // Answered by voice (« oui », « non ») or replaced: the card goes away with the proposal.
            proposalWatch = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
            {
                if (!ReferenceEquals(Assistant.Pending, proposal)) CloseProposal();
            }, dispatcher);
            proposalWatch.Start();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"tasks: proposal card failed ({error.GetType().Name})");
        }
    }

    private static string Capitalized(string text) => text.Length == 0 ? text : char.ToUpper(text[0], System.Globalization.CultureInfo.CurrentCulture) + text[1..];

    private void CloseProposal()
    {
        proposalWatch?.Stop();
        proposalWatch = null;
        proposalCard?.Dismiss();
        proposalCard = null;
    }

    private void Answer(TaskProposal proposal, bool confirm)
    {
        CloseProposal();
        if (!ReferenceEquals(Assistant.Pending, proposal)) return;
        if (!confirm)
        {
            Assistant.Decline();
            return;
        }
        _ = Task.Run(async () =>
        {
            TaskCommandOutcome outcome;
            try { outcome = await Assistant.ConfirmAsync().ConfigureAwait(false); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Write($"tasks: proposal failed ({error.GetType().Name})");
                outcome = new TaskCommandOutcome("Les tâches n’ont pas pu être modifiées.", false);
            }
            await dispatcher.InvokeAsync(() => Notify(outcome));
        });
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (isDisposed) return;
            isDisposed = true;
            if (watched is not null) watched.Changed -= OnTasksChanged;
            watched = null;
            timer.Dispose();
            if (loaded) log.Save();
        }
        if (ReferenceEquals(TaskAssistantHub.Current, Assistant)) TaskAssistantHub.Current = null;
        TaskAssistantHub.ShowProposal = null;
        void CloseCards()
        {
            proposalWatch?.Stop();
            foreach (var card in TaskCard.Shown.ToList()) card.Dismiss(immediately: true);
        }
        if (dispatcher.CheckAccess()) CloseCards();
        else dispatcher.InvokeAsync(CloseCards);
    }
}
