// The app's side of the transcribe.cpp helper (0.14, Mission 2): starts it on the first request, keeps the model loaded
// between takes (a 3 GB model is never reloaded for each sentence), and ends it after a quiet spell, on removal or when
// memory runs low. Requests go one at a time; "abort" alone goes out at once, to stop a computation in progress.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Speech.Transcribe;

public sealed class TranscribeCppException(string message) : Exception(message);

/// <summary>What a streaming session needs from the engine (tests give a fake).</summary>
public interface ITranscribeCppStream
{
    /// <summary>Loads <paramref name="model"/> if needed and starts a stream.</summary>
    Task<TranscribeCppReply> BeginAsync(TranscribeCppModelFile model, int? delayTokens, CancellationToken cancellationToken);

    Task<TranscribeCppReply> FeedAsync(byte[] pcm16, CancellationToken cancellationToken);

    Task<TranscribeCppReply> FinalizeAsync(byte[] pcm16, CancellationToken cancellationToken);

    /// <summary>Stops the computation in progress (its request then fails) and drops the stream.</summary>
    Task CancelAsync();
}

/// <summary>A model file the engine can load: where it is, and how it must be loaded.</summary>
public sealed record TranscribeCppModelFile(string Path, TranscribeCppSpec Spec);

public sealed class TranscribeCppEngine : ITranscribeCppStream, IAsyncDisposable
{
    public static TranscribeCppEngine? Shared { get; set; }

    /// <summary>A loaded model stays in memory this long after its last use (DictationKeepReady « always » keeps it longer).</summary>
    public static readonly TimeSpan IdleUnloadDelay = TimeSpan.FromMinutes(10);

    private readonly IProcessRunner processes;
    private readonly string executablePath;
    private readonly SemaphoreSlim exchange = new(1, 1);
    private readonly SemaphoreSlim writing = new(1, 1);
    private readonly object stateLock = new();
    private IRunningProcess? process;
    private string? loadedPath;
    private TranscribeCppReply? lastLoad;
    private TranscribeCppReply? info;
    private CancellationTokenSource? idleTimer;
    private bool streamActive;

    public TranscribeCppEngine(IProcessRunner processes, string executablePath)
    {
        this.processes = processes;
        this.executablePath = executablePath;
    }

    /// <summary>The backend asked for: "auto" (GPU first, the processor if the model does not load there), "gpu" or "cpu".</summary>
    public string BackendPreference { get; set; } = "auto";

    /// <summary>The last successful load: the device the model runs on and how long it took.</summary>
    public TranscribeCppReply? LastLoad
    {
        get { lock (stateLock) return lastLoad; }
    }

    public bool IsRunning
    {
        get { lock (stateLock) return process is not null; }
    }

    public int? ProcessId
    {
        get { lock (stateLock) return process?.ProcessId; }
    }

    public string? LoadedModelPath
    {
        get { lock (stateLock) return loadedPath; }
    }

    /// <summary>The engine's version and devices (starts the helper, loads no model). Cached after the first answer.</summary>
    public async Task<TranscribeCppReply> InfoAsync(CancellationToken cancellationToken = default)
    {
        lock (stateLock) if (info is not null) return info;
        var reply = await SendAsync(new(TranscribeCppOps.Info), cancellationToken).ConfigureAwait(false);
        lock (stateLock) info = reply;
        return reply;
    }

    /// <summary>Loads <paramref name="model"/> (nothing to do when it is the loaded one).</summary>
    public async Task<TranscribeCppReply> LoadAsync(TranscribeCppModelFile model, CancellationToken cancellationToken = default)
    {
        var reply = await SendAsync(new(TranscribeCppOps.Load, ModelPath: model.Path, Backend: BackendPreference,
            ContextTokens: model.Spec.ContextTokens), cancellationToken).ConfigureAwait(false);
        lock (stateLock)
        {
            loadedPath = model.Path;
            if (!reply.Reused) lastLoad = reply;
        }
        if (!reply.Reused)
            AppLog.Write(FormattableString.Invariant($"transcribe.cpp: {Path.GetFileName(model.Path)} loaded on {reply.DeviceKind} ({reply.Device}) in {reply.LoadMs:F0} ms"));
        return reply;
    }

    /// <summary>Loads the model ahead of a take, in the background (the take itself waits for it).</summary>
    public void Prepare(TranscribeCppModelFile model)
    {
        _ = Task.Run(async () =>
        {
            try { await LoadAsync(model).ConfigureAwait(false); }
            catch (Exception error) { AppLog.Write($"transcribe.cpp: warm-up failed ({error.Message})"); }
        });
    }

    public async Task<TranscribeCppReply> BeginAsync(TranscribeCppModelFile model, int? delayTokens, CancellationToken cancellationToken)
    {
        await LoadAsync(model, cancellationToken).ConfigureAwait(false);
        var reply = await SendAsync(new(TranscribeCppOps.Begin, DelayTokens: delayTokens), cancellationToken).ConfigureAwait(false);
        lock (stateLock) streamActive = true;
        return reply;
    }

    public Task<TranscribeCppReply> FeedAsync(byte[] pcm16, CancellationToken cancellationToken) =>
        SendAsync(new(TranscribeCppOps.Feed, Pcm16Base64: Convert.ToBase64String(pcm16)), cancellationToken);

    public async Task<TranscribeCppReply> FinalizeAsync(byte[] pcm16, CancellationToken cancellationToken)
    {
        try
        {
            return await SendAsync(new(TranscribeCppOps.Finalize, Pcm16Base64: pcm16.Length == 0 ? null : Convert.ToBase64String(pcm16)),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (stateLock) streamActive = false;
        }
    }

    public async Task CancelAsync()
    {
        bool active;
        lock (stateLock) active = streamActive;
        if (!active) return;
        await AbortAsync().ConfigureAwait(false);
        try { await SendAsync(new(TranscribeCppOps.Reset), CancellationToken.None).ConfigureAwait(false); }
        catch (Exception error) when (error is TranscribeCppException or OperationCanceledException) { }
        lock (stateLock) streamActive = false;
    }

    /// <summary>Reads a whole take (offline models; the microphone test of a streaming one).</summary>
    public async Task<TranscribeCppReply> RunAsync(TranscribeCppModelFile model, byte[] pcm16, string? language, CancellationToken cancellationToken)
    {
        await LoadAsync(model, cancellationToken).ConfigureAwait(false);
        using var registration = cancellationToken.Register(() => _ = AbortAsync());
        return await SendAsync(new(TranscribeCppOps.Run, Pcm16Base64: Convert.ToBase64String(pcm16), Language: language),
            CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Stops the computation in progress, if any. The helper reads this line at once and never answers it.</summary>
    public async Task AbortAsync()
    {
        IRunningProcess? running;
        lock (stateLock) running = process;
        if (running is null) return;
        await writing.WaitAsync().ConfigureAwait(false);
        try { await running.WriteLineAsync(TranscribeCppProtocol.Serialize(new TranscribeCppRequest(TranscribeCppOps.Abort))).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
        finally { writing.Release(); }
    }

    /// <summary>Keeps the loaded model past its quiet spell (or loads it), without queueing ahead of a take.</summary>
    public void KeepReady(TranscribeCppModelFile model)
    {
        if (exchange.CurrentCount == 0) return;
        Prepare(model);
    }

    /// <summary>Ends the helper: the model leaves memory. The next request starts a new one.</summary>
    public async Task UnloadAsync()
    {
        await exchange.WaitAsync().ConfigureAwait(false);
        try { Stop("unloaded"); }
        finally { exchange.Release(); }
    }

    public async ValueTask DisposeAsync() => await UnloadAsync().ConfigureAwait(false);

    private async Task<TranscribeCppReply> SendAsync(TranscribeCppRequest request, CancellationToken cancellationToken)
    {
        await exchange.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            CancelIdleTimer();
            var running = StartIfNeeded();
            await writing.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { await running.WriteLineAsync(TranscribeCppProtocol.Serialize(request), cancellationToken).ConfigureAwait(false); }
            catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
            {
                Stop("stopped listening");
                throw new TranscribeCppException("Le moteur de transcription s’est arrêté.");
            }
            finally { writing.Release(); }

            string? line = null;
            try
            {
                if (await running.StandardOutputLines.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                    running.StandardOutputLines.TryRead(out line);
            }
            catch (OperationCanceledException)
            {
                // The reply to this request would answer the next one: the helper goes (the model with it).
                Stop("cancelled mid-request");
                throw;
            }
            if (line is null)
            {
                Stop("exited");
                throw new TranscribeCppException("Le moteur de transcription s’est arrêté (mémoire insuffisante ou pilote graphique).");
            }
            var reply = TranscribeCppProtocol.ReadReply(line);
            if (reply.Error is { } message) throw new TranscribeCppException(message);
            return reply;
        }
        finally
        {
            ArmIdleTimer();
            exchange.Release();
        }
    }

    private IRunningProcess StartIfNeeded()
    {
        lock (stateLock) if (process is not null) return process;
        IRunningProcess started;
        try
        {
            // EndsWithApp: a helper holding gigabytes never outlives the app, even after a crash.
            started = processes.Start(new ProcessLaunchRequest
            {
                Command = executablePath,
                Arguments = [TranscribeCppEngineFacts.HelperFlag],
                EndsWithApp = true,
            });
        }
        catch (ProcessRunnerException error)
        {
            throw new TranscribeCppException("Le moteur de transcription n’a pas pu démarrer : " + error.Message);
        }
        lock (stateLock)
        {
            process = started;
            loadedPath = null;
        }
        _ = WatchExitAsync(started);
        _ = ForwardStandardErrorAsync(started);
        AppLog.Write($"transcribe.cpp: helper started (pid {started.ProcessId})");
        return started;
    }

    private async Task WatchExitAsync(IRunningProcess running)
    {
        try { await running.WaitForExitAsync().ConfigureAwait(false); }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException) { }
        lock (stateLock)
        {
            if (!ReferenceEquals(process, running)) return;
            process = null;
            loadedPath = null;
            streamActive = false;
        }
        AppLog.Write("transcribe.cpp: helper exited");
    }

    /// <summary>The engine's own diagnostics (device summary, load errors) go to the app log; never audio or text.</summary>
    private static async Task ForwardStandardErrorAsync(IRunningProcess running)
    {
        try
        {
            await foreach (var line in running.StandardErrorLines.ReadAllAsync().ConfigureAwait(false))
                if (line.Length > 0) AppLog.Write("transcribe.cpp: " + (line.Length > 300 ? line[..300] : line));
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException) { }
    }

    private void ArmIdleTimer()
    {
        CancellationTokenSource timer;
        lock (stateLock)
        {
            if (process is null) return;
            idleTimer?.Cancel();
            idleTimer = timer = new CancellationTokenSource();
        }
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(IdleUnloadDelay, timer.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            if (!await exchange.WaitAsync(0).ConfigureAwait(false)) return;
            try
            {
                if (!timer.IsCancellationRequested) Stop("idle");
            }
            finally { exchange.Release(); }
        });
    }

    private void CancelIdleTimer()
    {
        lock (stateLock)
        {
            idleTimer?.Cancel();
            idleTimer = null;
        }
    }

    private void Stop(string why)
    {
        IRunningProcess? running;
        lock (stateLock)
        {
            running = process;
            process = null;
            loadedPath = null;
            streamActive = false;
            idleTimer?.Cancel();
            idleTimer = null;
        }
        if (running is null) return;
        AppLog.Write($"transcribe.cpp: helper ended ({why})");
        try { running.CloseStandardInput(); } catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException) { }
        try { running.Kill(); } catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException) { }
        _ = running.DisposeAsync().AsTask();
    }

    /// <summary>The engine folder of the running app (beside PleyCompanion.exe).</summary>
    public static string BundleFolder => TranscribeCppEngineFacts.FolderIn(AppContext.BaseDirectory);

    /// <summary>Where the models of this mission are stored (one folder per model, like the other local models).</summary>
    public static string ModelFolder(string storageFolder) => Path.Combine(OpenClickyPaths.ModelsDirectory, storageFolder);
}
