// The notch's Tasks module and the floating widget read Pley Tasks through this one listener: it follows the engine's
// Changed event (raised off the interface thread) and hands each new snapshot to the views on the dispatcher, and it
// ticks once a minute so « Aujourd’hui », « En retard » and the due labels follow the clock without any file being read.
// The engine (PleyTasksHub.Service) may be set after the island starts: the listener attaches as soon as it appears.

using System.Windows;
using System.Windows.Threading;
using OpenClicky.Core.PleyTasks;

namespace OpenClicky.Windows.TaskWidget;

internal static class TaskBoardSource
{
    private static IPleyTaskService? attached;
    private static DispatcherTimer? clock;
    private static int listeners;

    /// <summary>Raised on the interface thread when the tasks, the connection or the day changed.</summary>
    public static event Action? Changed;

    /// <summary>The engine for the probes (an in-memory one); null uses PleyTasksHub.Service.</summary>
    internal static IPleyTaskService? Override { get; set; }

    /// <summary>The engine now, or null while Pley Tasks is not started.</summary>
    public static IPleyTaskService? Service
    {
        get
        {
            var service = Override ?? PleyTasksHub.Service;
            if (!ReferenceEquals(service, attached)) Attach(service);
            return service;
        }
    }

    /// <summary>The engine's last snapshot; an empty « Pley Tasks est désactivé » one before it starts.</summary>
    public static PleyTaskSnapshot Snapshot => Service?.Snapshot ?? PleyTaskSnapshot.Empty(PleyTaskConnection.Off);

    /// <summary>A view starts listening; dispose when it goes away (the clock stops with the last listener).</summary>
    public static IDisposable Listen(Action changed)
    {
        Changed += changed;
        listeners++;
        _ = Service;
        EnsureClock();
        return new Release(() =>
        {
            Changed -= changed;
            listeners = Math.Max(0, listeners - 1);
            if (listeners == 0) clock?.Stop();
        });
    }

    /// <summary>Tells every view at once (a probe that swapped the engine).</summary>
    internal static void RaiseNow() => Changed?.Invoke();

    private static void Attach(IPleyTaskService? service)
    {
        if (attached is not null) attached.Changed -= OnServiceChanged;
        attached = service;
        if (service is not null) service.Changed += OnServiceChanged;
    }

    private static void OnServiceChanged(object? sender, PleyTasksChangedEventArgs eventArgs)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() =>
        {
            // A change from a service replaced in the meantime is not this one's.
            if (!ReferenceEquals(sender, attached)) return;
            Changed?.Invoke();
        }, DispatcherPriority.Background);
    }

    private static void EnsureClock()
    {
        if (Application.Current?.Dispatcher is not { } dispatcher) return;
        clock ??= new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (_, _) => OnClock(), dispatcher);
        if (listeners > 0 && !clock.IsEnabled) clock.Start();
    }

    /// <summary>Each minute: attaches to an engine started since, and refreshes the labels (a due time just passed turns
    /// a task overdue; at midnight « Demain » becomes « Aujourd’hui »).</summary>
    private static void OnClock()
    {
        var before = attached;
        _ = Service;
        if (!ReferenceEquals(before, attached) || attached is not null) Changed?.Invoke();
    }

    private sealed class Release(Action release) : IDisposable
    {
        private Action? action = release;
        public void Dispose() => Interlocked.Exchange(ref action, null)?.Invoke();
    }
}
