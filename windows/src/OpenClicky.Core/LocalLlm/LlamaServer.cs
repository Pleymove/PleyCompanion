// Pley Local : le serveur llama.cpp (llama-server) que PleyCompanion démarre lui-même, à la demande, et arrête après un
// moment d’inactivité pour rendre la mémoire. Il n’écoute que sur 127.0.0.1, sur un port libre choisi au démarrage, et
// refuse toute requête sans la clé aléatoire tirée à chaque lancement (passée par l’environnement, jamais en argument).
// Aucune adresse réseau n’est jamais acceptée : le serveur n’est pas joignable depuis un autre appareil.

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.LocalLlm;

/// <summary>Où placer les couches du modèle.</summary>
public enum GpuOffload
{
    /// <summary>Tout sur le processeur (-ngl 0).</summary>
    None,
    /// <summary>llama.cpp place ce qui tient dans la mémoire vidéo (-ngl auto, --fit on).</summary>
    Auto,
}

/// <summary>Ce qu’il faut pour démarrer le serveur : des fichiers déjà installés et vérifiés.</summary>
/// <param name="ServerPath">llama-server.exe du paquet installé.</param>
/// <param name="ModelPath">Le fichier .gguf du modèle.</param>
/// <param name="ProjectorPath">Le projecteur d’images (mmproj), null pour un modèle sans vision.</param>
/// <param name="ModelId">L’identifiant annoncé dans les requêtes (alias du modèle).</param>
public sealed record LlamaServerPlan(
    string ServerPath,
    string ModelPath,
    string? ProjectorPath,
    string ModelId,
    int ContextTokens,
    int Threads,
    GpuOffload Offload,
    int? ImageMaxTokens = null,
    IReadOnlyList<string>? ModelArguments = null,
    bool MixtureOfExperts = false,
    int? MoeCacheMib = null)
{
    /// <summary>
    /// Les options propres au modèle (<see cref="LocalLlmModel.ServerArguments"/>). La liste est celle du catalogue,
    /// toujours la même instance : deux plans du même modèle restent égaux et le serveur n’est pas relancé.
    /// </summary>
    public IReadOnlyList<string> ModelArguments { get; init; } = ModelArguments ?? [];
}

/// <summary>La ligne de commande, construite ici seulement.</summary>
public static class LlamaServerCommand
{
    /// <summary>La seule adresse d’écoute acceptée.</summary>
    public const string LoopbackHost = "127.0.0.1";

    /// <summary>La variable d’environnement qui porte la clé (lue par llama-server, invisible dans la liste des processus).</summary>
    public const string ApiKeyVariable = "LLAMA_API_KEY";

    public static IReadOnlyList<string> Arguments(LlamaServerPlan plan, int port)
    {
        if (port is <= 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        if (plan.ContextTokens < 1024) throw new ArgumentOutOfRangeException(nameof(plan), "contexte trop court");
        var arguments = new List<string>
        {
            "--model", plan.ModelPath,
            "--alias", plan.ModelId,
            "--host", LoopbackHost,
            "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--ctx-size", plan.ContextTokens.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--threads", Math.Max(1, plan.Threads).ToString(System.Globalization.CultureInfo.InvariantCulture),
            // Une seule conversation à la fois : la mémoire du contexte n’est pas multipliée.
            "--parallel", "1",
            "--jinja",
            "--no-webui",
        };
        if (plan.Offload == GpuOffload.None)
        {
            // Processeur seul, même avec un paquet CUDA ou Vulkan : aucune carte n’est ouverte (repli après une panne du GPU).
            arguments.AddRange(["--n-gpu-layers", "0", "--device", "none"]);
        }
        else if (plan.MixtureOfExperts && plan.MoeCacheMib is > 0 and var cache)
        {
            // Experts en mémoire vive, le reste sur la carte, et un cache des experts les plus utilisés dans la mémoire vidéo libre.
            arguments.AddRange(["--n-gpu-layers", "999", "--cpu-moe", "--moe-cache-mib", cache.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        }
        else if (plan.MixtureOfExperts)
        {
            // llama.cpp place lui-même ce qui tient dans la mémoire vidéo, experts compris.
            arguments.AddRange(["--n-gpu-layers", "auto", "--fit", "on"]);
        }
        else
        {
            arguments.AddRange(["--n-gpu-layers", "auto"]);
        }
        foreach (var argument in plan.ModelArguments)
        {
            // Des options fixes du catalogue, jamais un chemin ni une adresse : l’écoute reste sur 127.0.0.1.
            if (argument is "--host" or "--port" or "--model" or "-m" or "--mmproj" or "--api-key") throw new ArgumentException("option réservée", nameof(plan));
            arguments.Add(argument);
        }
        if (plan.ProjectorPath is { } projector)
        {
            arguments.Add("--mmproj");
            arguments.Add(projector);
            if (plan.ImageMaxTokens is { } imageTokens)
            {
                arguments.Add("--image-max-tokens");
                arguments.Add(imageTokens.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        return arguments;
    }

    /// <summary>Une clé de 128 bits, différente à chaque lancement.</summary>
    public static string NewApiKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>Un port libre sur la boucle locale (le système le choisit).</summary>
    public static int FreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

/// <summary>Le serveur prêt à répondre : son adresse locale, sa clé, et s’il a été démarré avec un projecteur d’images.</summary>
public sealed record LocalLlmEndpoint(Uri BaseUrl, string ApiKey, string ModelId, bool SeesImages = true)
{
    public Uri ChatCompletionsUrl => new(BaseUrl, "/v1/chat/completions");
}

/// <summary>L’état du serveur, pour la page des paramètres et le journal.</summary>
public enum LlamaServerState
{
    Stopped,
    Starting,
    Ready,
    Failed,
}

/// <summary>Le serveur n’a pas pu démarrer ; le message est la phrase à montrer.</summary>
public sealed class LocalLlmUnavailableException(string sentence, Exception? inner = null) : Exception(sentence, inner);

/// <summary>
/// Démarre llama-server à la première demande, le garde prêt tant qu’il sert, et l’arrête après <see cref="IdleTimeout"/>
/// sans demande : le modèle et son contexte quittent alors la mémoire. Une demande suivante le redémarre (quelques
/// secondes de chargement). Le processus appartient à l’application (il se termine avec elle, même en cas de plantage).
/// </summary>
public sealed class LlamaServerSupervisor : IAsyncDisposable
{
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DefaultStartTimeout = TimeSpan.FromMinutes(4);

    private readonly IProcessRunner runner;
    private readonly Func<LlamaServerPlan?> plan;
    private readonly HttpClient http;
    private readonly Action<string> log;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly object leaseLock = new();
    private readonly Queue<string> recentOutput = new();

    private IRunningProcess? process;
    private LocalLlmEndpoint? endpoint;
    private LlamaServerPlan? runningPlan;
    private int activeLeases;
    private long lastUse;
    private CancellationTokenSource? idleWatch;
    private bool disposed;

    public LlamaServerSupervisor(IProcessRunner runner, Func<LlamaServerPlan?> plan, HttpClient? http = null, Action<string>? log = null,
                                 TimeSpan? idleTimeout = null, TimeSpan? startTimeout = null, Func<int>? freePort = null)
    {
        this.runner = runner;
        this.plan = plan;
        this.http = http ?? new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5) }) { Timeout = Timeout.InfiniteTimeSpan };
        this.log = log ?? AppLog.Write;
        IdleTimeout = idleTimeout ?? DefaultIdleTimeout;
        StartTimeout = startTimeout ?? DefaultStartTimeout;
        this.freePort = freePort ?? LlamaServerCommand.FreeLoopbackPort;
    }

    private readonly Func<int> freePort;

    /// <summary>L’inactivité après laquelle le serveur s’arrête (modifiable à chaud).</summary>
    public TimeSpan IdleTimeout { get; set; }

    public TimeSpan StartTimeout { get; }

    public LlamaServerState State { get; private set; } = LlamaServerState.Stopped;

    /// <summary>La phrase de la dernière panne, null s’il n’y en a pas.</summary>
    public string? FailureSentence { get; private set; }

    /// <summary>Le dernier chargement, pour la page des paramètres.</summary>
    public TimeSpan? LastLoadDuration { get; private set; }

    /// <summary>Vrai quand le dernier démarrage a dû renoncer au GPU.</summary>
    public bool FellBackToProcessor { get; private set; }

    public event Action<LlamaServerState>? StateChanged;

    /// <summary>
    /// Le serveur prêt, démarré au besoin. Tant que le bail n’est pas rendu, le serveur ne s’arrête pas pour inactivité.
    /// </summary>
    public async Task<LocalLlmLease> AcquireAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var wanted = plan() ?? throw new LocalLlmUnavailableException("Aucun modèle local n’est installé. Installez votre assistant gratuit dans Paramètres › Fournisseurs IA.");
            if (endpoint is not null && process is not null && runningPlan == wanted && !HasExited())
            {
                return NewLease(endpoint);
            }
            await StopCoreAsync("restart").ConfigureAwait(false);
            var ready = await StartAsync(wanted, cancellationToken).ConfigureAwait(false);
            return NewLease(ready);
        }
        finally
        {
            gate.Release();
        }
    }

    private bool HasExited()
    {
        var running = process;
        if (running is null) return true;
        var exit = running.WaitForExitAsync(CancellationToken.None);
        return exit.IsCompleted;
    }

    private LocalLlmLease NewLease(LocalLlmEndpoint ready)
    {
        lock (leaseLock)
        {
            activeLeases++;
            idleWatch?.Cancel();
            idleWatch?.Dispose();
            idleWatch = null;
        }
        return new LocalLlmLease(ready, Release);
    }

    private void Release()
    {
        CancellationTokenSource? watch = null;
        lock (leaseLock)
        {
            activeLeases = Math.Max(0, activeLeases - 1);
            Interlocked.Exchange(ref lastUse, Environment.TickCount64);
            if (activeLeases == 0 && !disposed)
            {
                idleWatch?.Cancel();
                idleWatch?.Dispose();
                watch = idleWatch = new CancellationTokenSource();
            }
        }
        if (watch is not null) _ = StopWhenIdleAsync(watch.Token);
    }

    private async Task StopWhenIdleAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(IdleTimeout, cancellationToken).ConfigureAwait(false);
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                lock (leaseLock)
                {
                    if (activeLeases > 0 || cancellationToken.IsCancellationRequested) return;
                }
                await StopCoreAsync($"idle {IdleTimeout.TotalMinutes:0} min").ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task<LocalLlmEndpoint> StartAsync(LlamaServerPlan wanted, CancellationToken cancellationToken)
    {
        try
        {
            return await StartOnceAsync(wanted, cancellationToken).ConfigureAwait(false);
        }
        catch (LocalLlmUnavailableException) when (wanted.MoeCacheMib is not null && wanted.Offload != GpuOffload.None && !cancellationToken.IsCancellationRequested)
        {
            // Le cache d’experts ne tient pas (mémoire vidéo occupée, pilote) : llama.cpp place lui-même ce qui tient.
            log("pley local: expert cache start failed, retrying with automatic placement");
            try
            {
                var ready = await StartOnceAsync(wanted with { MoeCacheMib = null }, cancellationToken).ConfigureAwait(false);
                runningPlan = wanted;
                return ready;
            }
            catch (LocalLlmUnavailableException) when (!cancellationToken.IsCancellationRequested)
            {
                return await OnProcessorAsync(wanted, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (LocalLlmUnavailableException) when (wanted.Offload != GpuOffload.None && !cancellationToken.IsCancellationRequested)
        {
            return await OnProcessorAsync(wanted, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<LocalLlmEndpoint> OnProcessorAsync(LlamaServerPlan wanted, CancellationToken cancellationToken)
    {
        // Pilote graphique absent ou trop ancien, mémoire vidéo occupée : le même modèle sur le processeur.
        log("pley local: GPU start failed, retrying on the processor");
        var onProcessor = wanted with { Offload = GpuOffload.None, MoeCacheMib = null };
        var ready = await StartOnceAsync(onProcessor, cancellationToken).ConfigureAwait(false);
        FellBackToProcessor = true;
        runningPlan = wanted;
        return ready;
    }

    private async Task<LocalLlmEndpoint> StartOnceAsync(LlamaServerPlan wanted, CancellationToken cancellationToken)
    {
        foreach (var file in new[] { wanted.ServerPath, wanted.ModelPath, wanted.ProjectorPath })
        {
            if (file is not null && !File.Exists(file))
                throw Fail($"Un fichier de l’assistant local manque ({Path.GetFileName(file)}). Réinstallez-le dans Paramètres › Fournisseurs IA.");
        }
        SetState(LlamaServerState.Starting);
        FellBackToProcessor = false;
        var port = freePort();
        var key = LlamaServerCommand.NewApiKey();
        lock (recentOutput) recentOutput.Clear();
        var started = System.Diagnostics.Stopwatch.StartNew();
        IRunningProcess running;
        try
        {
            running = runner.Start(new ProcessLaunchRequest
            {
                Command = wanted.ServerPath,
                Arguments = LlamaServerCommand.Arguments(wanted, port),
                WorkingDirectory = Path.GetDirectoryName(wanted.ServerPath),
                Environment = new Dictionary<string, string?> { [LlamaServerCommand.ApiKeyVariable] = key },
                EndsWithApp = true,
            });
        }
        catch (Exception error) when (error is ProcessRunnerException or IOException or UnauthorizedAccessException or InvalidOperationException
                                                or System.ComponentModel.Win32Exception)
        {
            throw Fail("Le moteur local n’a pas pu démarrer. Un antivirus l’a peut-être bloqué.", error);
        }
        process = running;
        _ = DrainAsync(running.StandardOutputLines);
        _ = DrainAsync(running.StandardErrorLines);
        log($"pley local: starting llama-server on 127.0.0.1:{port} ({Path.GetFileName(wanted.ModelPath)}, ctx {wanted.ContextTokens}, {wanted.Threads} threads, gpu {wanted.Offload}{(wanted.MoeCacheMib is { } cacheMib ? $", experts in RAM, cache {cacheMib} MiB" : wanted.MixtureOfExperts && wanted.Offload != GpuOffload.None ? ", fit" : "")})");

        var baseUrl = new Uri($"http://{LlamaServerCommand.LoopbackHost}:{port}");
        var exit = running.WaitForExitAsync(CancellationToken.None);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(StartTimeout);
        try
        {
            while (true)
            {
                if (exit.IsCompleted)
                {
                    process = null;
                    // Laisser les dernières lignes arriver avant de choisir la phrase.
                    await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
                    var sentence = StartFailureSentence(RecentOutput());
                    await running.DisposeAsync().ConfigureAwait(false);
                    throw Fail(sentence);
                }
                if (await IsHealthyAsync(baseUrl, deadline.Token).ConfigureAwait(false)) break;
                await Task.WhenAny(exit, Task.Delay(250, deadline.Token)).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await KillAsync(running).ConfigureAwait(false);
            throw Fail("Le modèle local met trop de temps à se charger. Essayez un modèle plus léger dans Paramètres › Fournisseurs IA.");
        }
        catch (OperationCanceledException)
        {
            await KillAsync(running).ConfigureAwait(false);
            SetState(LlamaServerState.Stopped);
            throw;
        }
        LastLoadDuration = started.Elapsed;
        endpoint = new LocalLlmEndpoint(baseUrl, key, wanted.ModelId, wanted.ProjectorPath is not null);
        runningPlan = wanted;
        FailureSentence = null;
        SetState(LlamaServerState.Ready);
        log($"pley local: ready in {started.Elapsed.TotalSeconds:0.0} s");
        return endpoint;
    }

    private async Task<bool> IsHealthyAsync(Uri baseUrl, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUrl, "/health"));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            return response.StatusCode == HttpStatusCode.OK;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task DrainAsync(System.Threading.Channels.ChannelReader<string> lines)
    {
        try
        {
            await foreach (var line in lines.ReadAllAsync().ConfigureAwait(false))
            {
                // Seulement les lignes du démarrage et des pannes, jamais une requête : rien de ce que la personne dit ou
                // montre n’entre dans le journal.
                if (!LlamaServerOutput.IsDiagnostic(line)) continue;
                lock (recentOutput)
                {
                    recentOutput.Enqueue(line.Length > 300 ? line[..300] : line);
                    while (recentOutput.Count > 30) recentOutput.Dequeue();
                }
            }
        }
        catch (Exception error) when (error is OperationCanceledException or System.Threading.Channels.ChannelClosedException or IOException)
        {
        }
    }

    private IReadOnlyList<string> RecentOutput()
    {
        lock (recentOutput) return recentOutput.ToArray();
    }

    /// <summary>La phrase à montrer quand le serveur s’arrête au démarrage, d’après ses dernières lignes.</summary>
    public static string StartFailureSentence(IReadOnlyList<string> output)
    {
        var text = string.Join("\n", output);
        if (text.Contains("out of memory", StringComparison.OrdinalIgnoreCase) || text.Contains("failed to allocate", StringComparison.OrdinalIgnoreCase))
            return "Pas assez de mémoire pour charger ce modèle. Fermez des applications ou choisissez un modèle plus léger.";
        if (text.Contains("unknown model architecture", StringComparison.OrdinalIgnoreCase) || text.Contains("failed to load model", StringComparison.OrdinalIgnoreCase))
            return "Ce modèle ne peut pas être chargé par le moteur installé. Choisissez-en un autre ou réinstallez-le.";
        if (text.Contains("address already in use", StringComparison.OrdinalIgnoreCase) || text.Contains("couldn't bind", StringComparison.OrdinalIgnoreCase))
            return "Le moteur local n’a pas pu ouvrir son port sur ce PC. Réessayez dans un instant.";
        return "Le moteur local s’est arrêté au démarrage. Réessayez, ou choisissez un modèle plus léger.";
    }

    private LocalLlmUnavailableException Fail(string sentence, Exception? inner = null)
    {
        FailureSentence = sentence;
        endpoint = null;
        runningPlan = null;
        SetState(LlamaServerState.Failed);
        var tail = RecentOutput();
        log($"pley local: start failed ({sentence}){(tail.Count > 0 ? " last lines: " + string.Join(" | ", tail.TakeLast(6)) : "")}");
        return new LocalLlmUnavailableException(sentence, inner);
    }

    /// <summary>Arrête le serveur tout de suite (changement de modèle, suppression, fermeture).</summary>
    public async Task StopAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync("requested").ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task StopCoreAsync(string why)
    {
        var running = process;
        process = null;
        endpoint = null;
        runningPlan = null;
        if (running is null) return;
        await KillAsync(running).ConfigureAwait(false);
        log($"pley local: stopped ({why})");
        if (State != LlamaServerState.Failed) SetState(LlamaServerState.Stopped);
    }

    private static async Task KillAsync(IRunningProcess running)
    {
        try
        {
            running.Kill();
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await running.WaitForExitAsync(wait.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or IOException)
        {
        }
        await running.DisposeAsync().ConfigureAwait(false);
    }

    private void SetState(LlamaServerState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(state);
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        lock (leaseLock)
        {
            idleWatch?.Cancel();
            idleWatch?.Dispose();
            idleWatch = null;
        }
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync("app closing").ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }
}

/// <summary>Le serveur prêté pour une demande ; le rendre (Dispose) relance le compte à rebours d’inactivité.</summary>
public sealed class LocalLlmLease(LocalLlmEndpoint endpoint, Action release) : IDisposable
{
    private int released;

    public LocalLlmEndpoint Endpoint { get; } = endpoint;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref released, 1) == 0) release();
    }
}

/// <summary>Le tri des lignes écrites par llama-server.</summary>
public static class LlamaServerOutput
{
    private static readonly string[] Keys =
    [
        "error", "failed", "unable", "out of memory", "cannot", "unknown model", "vulkan", "cuda", "ggml_backend", "device",
        "load_backend", "model loaded", "listening", "warning",
    ];

    private static readonly string[] Excluded = ["prompt", "slot ", "request", "tokens:", "\"content\"", "messages"];

    /// <summary>Une ligne de démarrage, de matériel ou de panne, jamais une ligne qui pourrait citer une requête.</summary>
    public static bool IsDiagnostic(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        if (Excluded.Any(excluded => line.Contains(excluded, StringComparison.OrdinalIgnoreCase))) return false;
        return Keys.Any(key => line.Contains(key, StringComparison.OrdinalIgnoreCase));
    }
}
