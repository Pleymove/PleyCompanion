using CommunityToolkit.Mvvm.ComponentModel;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Speech;

/// <summary>Download, removal and inference lifecycle shared by the local CPU models.</summary>
public abstract partial class DownloadableVoiceModel : ObservableObject
{
    private readonly IProcessRunner processes;
    private readonly IMainThread? mainThread;
    private readonly SherpaHelperClient helper;
    private readonly SemaphoreSlim inference = new(1, 1);
    private readonly object installationLock = new();
    private CancellationTokenSource? downloadCancellation;
    private volatile bool removing;
    private int warming;

    [ObservableProperty]
    private ModelInstallState state;

    protected DownloadableVoiceModel(VoiceModelInfo info, VoiceModelPackage package, string flag,
        IProcessRunner processes, string executablePath, IMainThread? mainThread)
    {
        Info = info;
        Package = package;
        this.processes = processes;
        this.mainThread = mainThread;
        helper = new SherpaHelperClient(flag, info.Id, processes, executablePath);
        state = package.IsInstalled ? ModelInstallState.Installed : ModelInstallState.NotInstalled;
    }

    public VoiceModelInfo Info { get; }
    public VoiceModelPackage Package { get; }

    public bool IsModelInstalled => !removing && Package.IsInstalled;

    private readonly object stateLock = new();
    /// <summary>The state waiting for the main thread (null: nothing queued).</summary>
    private ModelInstallState? pendingState;
    /// <summary>The last state handed to the main thread, to drop progress that would not move the bar.</summary>
    private ModelInstallState? lastSentState;

    /// <summary>
    /// Hands a state to the main thread, coalesced (0.12.9). A download reports progress for every chunk read: Pocket
    /// Estelle sent thousands of posts a second at normal priority, ahead of input and rendering, so the settings window
    /// froze until the download ended. Now a progress report goes through only when the whole percent changes, and at
    /// most one post waits on the main thread at a time, carrying the latest state.
    /// </summary>
    private void SetState(ModelInstallState value)
    {
        if (mainThread is null || mainThread.IsMainThread)
        {
            lock (stateLock) lastSentState = value;
            State = value;
            return;
        }
        lock (stateLock)
        {
            if (ModelInstallState.IsSameStep(lastSentState, value)) return;
            lastSentState = value;
            var alreadyQueued = pendingState is not null;
            pendingState = value;
            if (alreadyQueued) return;
        }
        mainThread.Post(ApplyPendingState);
    }

    private void ApplyPendingState()
    {
        ModelInstallState? value;
        lock (stateLock)
        {
            value = pendingState;
            pendingState = null;
        }
        if (value is not null) State = value;
    }

    public void Download()
    {
        lock (installationLock)
        {
            if (removing || downloadCancellation is not null || IsModelInstalled) return;
            if (!Catalog.ModelStorage.TryBeginModelWork())
            {
                // The models folder is moving: a file written now would land in the folder being left.
                SetState(ModelInstallState.Failed(Catalog.ModelStorage.MovingMessage));
                return;
            }
            var cancellation = new CancellationTokenSource();
            downloadCancellation = cancellation;
            SetState(ModelInstallState.Downloading(0));
            _ = Task.Run(() => InstallAsync(cancellation));
        }
    }

    private async Task InstallAsync(CancellationTokenSource cancellation)
    {
        var outcome = ModelInstallState.Installed;
        try
        {
            if (Package.InstallOverride is { } install)
            {
                await install(Package.Folder, fraction => SetState(fraction >= 1 ? ModelInstallState.Unpacking : ModelInstallState.Downloading(fraction)), cancellation.Token).ConfigureAwait(false);
            }
            else await Package.Download.InstallAsync(Package.Folder,
                fraction => SetState(fraction >= 1 ? ModelInstallState.Unpacking : ModelInstallState.Downloading(fraction)),
                processes, cancellation.Token,
                staging => Package.HasRequiredFiles(Path.Combine(staging, Package.ArchiveFolder))).ConfigureAwait(false);
            Catalog.CatalogModels.OnInstalled(Info.Id);
            // Le modèle recommandé, sur un profil qui n'a encore rien choisi, devient celui de la dictée (jamais sur un profil existant).
            RecommendedDictation.OnModelInstalled(Info.Id, mainThread);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // « Annuler » discards what was downloaded; after a failure the partial file stays so the next try resumes.
            if (Package.InstallOverride is null) Package.Download.DiscardPartial(Package.Folder);
            outcome = ModelInstallState.NotInstalled;
        }
        catch (Exception error)
        {
            AppLog.Write($"{Info.Id}: install failed ({error.Message})");
            outcome = ModelInstallState.Failed(error.Message);
        }
        finally
        {
            lock (installationLock)
            {
                downloadCancellation = null;
                cancellation.Dispose();
                SetState(outcome);
            }
            Catalog.ModelStorage.EndModelWork();
        }
    }

    /// <summary>Reads again whether the model's files are on disk (after the models folder moved). Skipped while busy.</summary>
    public void RefreshInstalledState()
    {
        lock (installationLock)
        {
            if (removing || downloadCancellation is not null) return;
            SetState(Package.IsInstalled ? ModelInstallState.Installed : ModelInstallState.NotInstalled);
        }
    }

    public void CancelDownload()
    {
        lock (installationLock) downloadCancellation?.Cancel();
    }

    public Task RemoveAsync()
    {
        lock (installationLock)
        {
            if (removing || downloadCancellation is not null) return Task.CompletedTask;
            // The models folder is moving: the model stays as it is (the page shows the move until it ends).
            if (!Catalog.ModelStorage.TryBeginModelWork()) return Task.CompletedTask;
            removing = true;
            SetState(ModelInstallState.Removing);
            return Task.Run(RemoveFilesAsync);
        }
    }

    private async Task RemoveFilesAsync()
    {
        var outcome = ModelInstallState.NotInstalled;
        await inference.WaitAsync().ConfigureAwait(false);
        try
        {
            await UnloadEnginesAsync().ConfigureAwait(false);
            if (Package.OwnedFiles is { } owned)
            {
                foreach (var file in owned)
                {
                    var path = Path.Combine(Package.ModelFolder, file);
                    if (File.Exists(path)) File.Delete(path);
                    if (File.Exists(path + ".partial")) File.Delete(path + ".partial");
                }
                if (Directory.Exists(Package.Folder) && !Directory.EnumerateFileSystemEntries(Package.Folder, "*", SearchOption.AllDirectories).Any(File.Exists))
                    Directory.Delete(Package.Folder, recursive: true);
            }
            else if (Directory.Exists(Package.Folder)) Directory.Delete(Package.Folder, recursive: true);
            Catalog.CatalogModels.ForgetInstalled(Info.Id);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"{Info.Id}: removal failed ({error.Message})");
            outcome = ModelInstallState.Failed("Suppression impossible. " + error.Message);
        }
        finally
        {
            inference.Release();
            lock (installationLock)
            {
                removing = false;
                SetState(outcome);
            }
            Catalog.ModelStorage.EndModelWork();
        }
    }

    protected async Task<TReply> RunAsync<TRequest, TReply>(TRequest request, Exception missingError, CancellationToken cancellationToken)
    {
        await inference.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsModelInstalled) throw missingError;
            return await helper.SendAsync<TRequest, TReply>(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            inference.Release();
        }
    }

    protected async Task<T> WithInstalledModelAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await inference.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsModelInstalled) throw new InvalidOperationException("Téléchargez " + Info.Name + " dans les paramètres de synthèse vocale.");
            return await action().ConfigureAwait(false);
        }
        finally { inference.Release(); }
    }

    /// <summary>
    /// The model's inference turn for work that outlives the call (a piece still generating while it plays): the turn is
    /// held until the returned handle is disposed, so removal and the next piece wait for it.
    /// </summary>
    protected async Task<IDisposable> HoldInstalledModelAsync(CancellationToken cancellationToken)
    {
        await inference.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (IsModelInstalled) return new InferenceTurn(inference);
        inference.Release();
        throw new InvalidOperationException("Téléchargez " + Info.Name + " dans les paramètres de synthèse vocale.");
    }

    private sealed class InferenceTurn(SemaphoreSlim inference) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0) inference.Release();
        }
    }

    // The helper exits after 180 seconds without a request. A later request restarts it on demand.
    public Task UnloadAsync() => UnloadEnginesAsync();

    /// <summary>Ends whatever keeps the model in memory (the helper; Pocket's kept-ready server too).</summary>
    protected virtual Task UnloadEnginesAsync() => helper.UnloadAsync();

    public void UnloadForMemoryPressure()
    {
        UnloadedForMemoryPressure = true;
        _ = UnloadAsync();
    }

    /// <summary>Freed because memory ran low: nothing reloads it on its own until a person uses it again.</summary>
    public bool UnloadedForMemoryPressure { get; protected set; }

    /// <summary>Whether the engine is in memory now (its helper runs).</summary>
    public bool IsEngineLoaded => helper.IsRunning;

    /// <summary>The engine's helper process, while it runs (for memory measurements).</summary>
    public int? EngineProcessId => helper.ProcessId;

    /// <summary>
    /// Keeps a loaded engine from ending after its quiet spell, or loads it, in the background. Skipped while the model
    /// is busy (in use, so loaded) or already loading, so it never queues ahead of a person's request.
    /// </summary>
    protected void KeepEngineLoaded(Func<Task> touch)
    {
        if (!IsModelInstalled || inference.CurrentCount == 0 || Interlocked.Exchange(ref warming, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try { await touch().ConfigureAwait(false); }
            catch (Exception error) { AppLog.Write($"{Info.Id}: keeping ready failed ({error.Message})"); }
            finally { Interlocked.Exchange(ref warming, 0); }
        });
    }

    protected void WarmUp(Func<Task> load)
    {
        if (!IsModelInstalled || helper.IsRunning || Interlocked.Exchange(ref warming, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try { await load().ConfigureAwait(false); }
            catch (Exception error) { AppLog.Write($"{Info.Id}: warm-up failed ({error.Message})"); }
            finally { Interlocked.Exchange(ref warming, 0); }
        });
    }
}
