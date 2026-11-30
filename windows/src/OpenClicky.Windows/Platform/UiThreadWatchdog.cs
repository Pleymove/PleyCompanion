// Watches the UI thread for stalls (0.12.9, after the settings window froze on Pierre's PC). A background thread sends
// a heartbeat to the dispatcher four times a second at input priority, the level clicks are handled at; a heartbeat
// that takes long means the window did not answer for that long. Meanwhile the dispatcher's hooks note which operation
// is running and the input manager which input event, and posts are counted by method, so the log line says what
// held the thread. Nothing personal is logged: durations, counts and method or event names (UiStallLog).
// Cost: a few field writes per dispatcher operation and input event; the counting by name only starts in a flood.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Input;
using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Diagnostics;

namespace OpenClicky.Windows.Platform;

public sealed class UiThreadWatchdog : IDisposable
{
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);
    /// <summary>Past this many posts in one heartbeat, posts are counted by method name.</summary>
    private const int FloodCountingThreshold = 200;

    private static readonly PropertyInfo? OperationNameProperty =
        typeof(DispatcherOperation).GetProperty("Name", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly Dispatcher dispatcher;
    private readonly Thread thread;
    private readonly ManualResetEventSlim stopped = new();
    private readonly UiStallLog log = new();
    private readonly object logLock = new();
    private readonly ConcurrentDictionary<string, int> postedByName = new();
    private readonly Stack<DispatcherOperation> running = new();

    private volatile DispatcherOperation? currentOperation;
    private volatile InputEventArgs? currentInput;
    private long busySince;
    private int postedSinceHeartbeat;

    public static UiThreadWatchdog? Current { get; private set; }

    /// <summary>Starts watching <paramref name="dispatcher"/>; call on its thread.</summary>
    public static UiThreadWatchdog Start(Dispatcher dispatcher)
    {
        Current?.Dispose();
        Current = new UiThreadWatchdog(dispatcher);
        return Current;
    }

    private UiThreadWatchdog(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        dispatcher.Hooks.OperationPosted += OnPosted;
        dispatcher.Hooks.OperationStarted += OnStarted;
        dispatcher.Hooks.OperationCompleted += OnFinished;
        dispatcher.Hooks.OperationAborted += OnFinished;
        InputManager.Current.PreProcessInput += OnPreProcessInput;
        InputManager.Current.PostProcessInput += OnPostProcessInput;
        thread = new Thread(Watch) { IsBackground = true, Name = "UI watchdog", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    /// <summary>The stalls seen so far, as one line.</summary>
    public string Summary()
    {
        lock (logLock) return log.Summary();
    }

    public int StallCount
    {
        get { lock (logLock) return log.StallCount; }
    }

    public TimeSpan WorstLatency
    {
        get { lock (logLock) return log.WorstLatency; }
    }

    // MARK: - on the UI thread (and posting threads)

    private void OnPosted(object? sender, DispatcherHookEventArgs arguments)
    {
        var posted = Interlocked.Increment(ref postedSinceHeartbeat);
        if (posted > FloodCountingThreshold) postedByName.AddOrUpdate(NameOf(arguments.Operation), 1, (_, count) => count + 1);
    }

    private void OnStarted(object? sender, DispatcherHookEventArgs arguments)
    {
        running.Push(arguments.Operation);
        currentOperation = arguments.Operation;
        Interlocked.Exchange(ref busySince, Stopwatch.GetTimestamp());
    }

    private void OnFinished(object? sender, DispatcherHookEventArgs arguments)
    {
        if (running.Count > 0 && running.Peek() == arguments.Operation) running.Pop();
        currentOperation = running.Count > 0 ? running.Peek() : null;
    }

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs arguments)
    {
        if (arguments.StagingItem.Input is MouseEventArgs { RoutedEvent.Name: "PreviewMouseMove" or "MouseMove" }) return;
        currentInput = arguments.StagingItem.Input;
        Interlocked.Exchange(ref busySince, Stopwatch.GetTimestamp());
    }

    private void OnPostProcessInput(object sender, ProcessInputEventArgs arguments)
    {
        if (ReferenceEquals(currentInput, arguments.StagingItem.Input)) currentInput = null;
    }

    // MARK: - on the watchdog thread

    private void Watch()
    {
        while (!stopped.IsSet)
        {
            long answeredAt = 0;
            Interlocked.Exchange(ref postedSinceHeartbeat, 0);
            postedByName.Clear();
            var sentAt = Stopwatch.GetTimestamp();
            try
            {
                dispatcher.BeginInvoke(DispatcherPriority.Input, () => Interlocked.Exchange(ref answeredAt, Stopwatch.GetTimestamp()));
            }
            catch (Exception) { return; }

            string? longestBusy = null;
            var longestBusyFor = TimeSpan.Zero;
            while (Interlocked.Read(ref answeredAt) == 0)
            {
                if (stopped.Wait(PollInterval) || dispatcher.HasShutdownStarted) return;
                var (busyWith, busyFor) = BusyNow();
                if (busyWith is not null && busyFor >= longestBusyFor)
                {
                    longestBusy = busyWith;
                    longestBusyFor = busyFor;
                }
                string? ongoing;
                lock (logLock) ongoing = log.StillWaiting(Stopwatch.GetElapsedTime(sentAt), longestBusy);
                if (ongoing is not null) AppLog.Write(ongoing);
            }

            var latency = Stopwatch.GetElapsedTime(sentAt, Interlocked.Read(ref answeredAt));
            var queued = Interlocked.Exchange(ref postedSinceHeartbeat, 0);
            (string Name, int Count)? mostQueued = null;
            if (!postedByName.IsEmpty)
            {
                var top = postedByName.MaxBy(pair => pair.Value);
                mostQueued = (top.Key, top.Value);
            }
            string? line;
            lock (logLock) line = log.Answered(latency, longestBusy, queued, mostQueued);
            if (line is not null) AppLog.Write(line);
            if (stopped.Wait(HeartbeatInterval)) return;
        }
    }

    private (string? What, TimeSpan For) BusyNow()
    {
        var since = Interlocked.Read(ref busySince);
        var busyFor = since == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(since);
        if (currentInput is { } input)
        {
            var source = input.Source?.GetType().Name ?? "?";
            return ($"input {input.RoutedEvent?.Name ?? input.GetType().Name} on {source}", busyFor);
        }
        if (currentOperation is { } operation) return (NameOf(operation), busyFor);
        return (null, TimeSpan.Zero);
    }

    private static string NameOf(DispatcherOperation operation)
    {
        try { return OperationNameProperty?.GetValue(operation) as string ?? "?"; }
        catch (Exception) { return "?"; }
    }

    public void Dispose()
    {
        if (stopped.IsSet) return;
        stopped.Set();
        dispatcher.Hooks.OperationPosted -= OnPosted;
        dispatcher.Hooks.OperationStarted -= OnStarted;
        dispatcher.Hooks.OperationCompleted -= OnFinished;
        dispatcher.Hooks.OperationAborted -= OnFinished;
        if (dispatcher.CheckAccess())
        {
            InputManager.Current.PreProcessInput -= OnPreProcessInput;
            InputManager.Current.PostProcessInput -= OnPostProcessInput;
        }
        AppLog.Write(Summary());
        if (Current == this) Current = null;
    }
}
