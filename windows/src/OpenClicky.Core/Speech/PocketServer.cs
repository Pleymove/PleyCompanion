// Estelle kept ready (0.13.0): the official Pocket TTS binary's own `serve` command, started once and
// asked for each spoken piece over 127.0.0.1, instead of one `generate` process per piece that loads
// the whole model again every time. Same binary, same configuration, same voice file and the same
// generation settings as `generate` (LoadOptions::default() in the Rust port): only the model stays
// in memory between pieces.
//
// Opt-in (shell.json "localVoiceKeepReady": "listening" or "always"): the official server has no access token, no
// Host check and allows a few kyutai.org origins, so any program on this PC can ask it for speech while it runs.
// The server listens on the loopback address only, on a port Windows picks (--port 0), which it
// prints on stderr once the model and the voice are loaded. It ends after a quiet spell, when the
// voice is changed or removed, under memory pressure, and with the app (the process runs in the
// app's kill-on-close job: ProcessLaunchRequest.EndsWithApp). A server that cannot start or answer
// is set aside for a while and every piece goes back to the validated one-process-per-piece path.

using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Speech;

/// <summary>
/// When the local voice's engine is loaded ahead of the answer and how long it stays (shell.json "localVoiceKeepReady").
/// Off by default: the official server has no access token and answers any program on this PC, so keeping it running
/// is the person's choice, not the app's.
/// </summary>
public enum LocalVoiceKeepReady
{
    /// <summary>The 0.12.5 behaviour: one process per spoken piece, nothing kept in memory (default).</summary>
    Off,
    /// <summary>Loaded when the person starts talking, kept a few minutes after the last piece ("listening").</summary>
    WhileTalking,
    /// <summary>Kept loaded once used, until the voice changes or memory runs low ("always").</summary>
    Always,
}

public static class LocalVoiceKeepReadyChoices
{
    public static LocalVoiceKeepReady FromStored(string? stored) => stored?.Trim().ToLowerInvariant() switch
    {
        "listening" => LocalVoiceKeepReady.WhileTalking,
        "always" => LocalVoiceKeepReady.Always,
        // Unset or unknown keeps the default.
        _ => LocalVoiceKeepReady.Off,
    };

    public static string? StoredValue(this LocalVoiceKeepReady choice) => choice switch
    {
        LocalVoiceKeepReady.WhileTalking => "listening",
        LocalVoiceKeepReady.Always => "always",
        _ => null,
    };

    public static LocalVoiceKeepReady Current() => FromStored(OpenClickyConfiguration.Settings.LocalVoiceKeepReady);
}

/// <summary>Whether Estelle's answers play while `generate` is still writing them (shell.json "localVoiceProgressive":
/// unset or anything but "off" plays progressively).</summary>
public static class LocalVoiceProgressiveChoice
{
    public static bool FromStored(string? stored) => !string.Equals(stored?.Trim(), "off", StringComparison.OrdinalIgnoreCase);

    public static bool Current() => FromStored(OpenClickyConfiguration.Settings.LocalVoiceProgressive);
}

public sealed class PocketServerException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One running Pocket TTS server and the requests it answers, one at a time.</summary>
public sealed partial class PocketServer : IDisposable
{
    /// <summary>Loading the model and Estelle's voice; generous for slow disks and busy CPUs.</summary>
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);
    /// <summary>A whole piece, as long as the one-shot path allowed.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(2);
    /// <summary>How long a server that failed is set aside before it is tried again.</summary>
    public static readonly TimeSpan SetAsideAfterFailure = TimeSpan.FromMinutes(10);
    /// <summary>The quiet spell after which a <see cref="LocalVoiceKeepReady.WhileTalking"/> server ends.</summary>
    public static readonly TimeSpan IdleExit = TimeSpan.FromMinutes(5);
    /// <summary>The largest answer piece accepted from the server (a 350-character piece is well under 3 MB).</summary>
    public const int MaximumAudioBytes = 64 << 20;

    private readonly IProcessRunner processes;
    private readonly Func<string> modelFolder;
    private readonly HttpMessageHandler handler;
    private readonly Func<DateTimeOffset> now;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private readonly object stateLock = new();
    private readonly Timer idleTimer;
    private Running? running;
    private DateTimeOffset? setAsideUntil;
    private int requestsInFlight;
    private bool disposed;

    public PocketServer(IProcessRunner processes, Func<string> modelFolder, HttpMessageHandler? handler = null, Func<DateTimeOffset>? now = null)
    {
        this.processes = processes;
        this.modelFolder = modelFolder;
        this.handler = handler ?? new SocketsHttpHandler
        {
            // Loopback only: a system or corporate proxy must never see the text.
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            AutomaticDecompression = DecompressionMethods.None,
        };
        this.now = now ?? (() => DateTimeOffset.UtcNow);
        idleTimer = new Timer(_ => _ = StopIfIdleAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>The quiet spell after which the server ends; null keeps it (<see cref="LocalVoiceKeepReady.Always"/>).</summary>
    public Func<TimeSpan?> IdleLimit { get; init; } = () => LocalVoiceKeepReadyChoices.Current() == LocalVoiceKeepReady.Always ? null : IdleExit;

    public bool IsRunning
    {
        get { lock (stateLock) return running is { HasExited: false }; }
    }

    /// <summary>A recent failure set the server aside: callers use the one-shot path meanwhile.</summary>
    public bool IsSetAside
    {
        get { lock (stateLock) return setAsideUntil is { } until && now() < until; }
    }

    /// <summary>Starts the server unless it runs; returns once it answers. Throws <see cref="PocketServerException"/>.</summary>
    public async Task EnsureStartedAsync(CancellationToken cancellationToken = default)
    {
        await GetRunningAsync(cancellationToken).ConfigureAwait(false);
        ArmIdleTimer();
    }

    /// <summary>
    /// The WAV for <paramref name="text"/>, read as the server streams it. <paramref name="onFirstAudio"/> runs once,
    /// when the first sample bytes arrive (measurements). Cancelling closes the request, which stops the generation.
    /// </summary>
    public async Task<byte[]> SynthesizeAsync(string text, Action? onFirstAudio = null, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref requestsInFlight);
        try
        {
            var server = await GetRunningAsync(cancellationToken).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(server.BaseUri, "tts"))
            {
                Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("text", text)]),
            };
            try
            {
                using var response = await server.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                if (response.StatusCode != HttpStatusCode.OK)
                    throw new PocketServerException("Pocket TTS a refusé la demande (HTTP " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture) + ").");
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                var wav = await ReadWavAsync(stream, onFirstAudio, timeout.Token).ConfigureAwait(false);
                return wav;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException error)
            {
                throw new PocketServerException("Pocket TTS n’a pas répondu à temps.", error);
            }
            catch (HttpRequestException error)
            {
                throw new PocketServerException("Pocket TTS ne répond plus.", error);
            }
            catch (IOException error)
            {
                throw new PocketServerException("La voix Pocket TTS a été interrompue.", error);
            }
        }
        finally
        {
            Interlocked.Decrement(ref requestsInFlight);
            ArmIdleTimer();
        }
    }

    /// <summary>A failure that is not the caller's cancellation: the server ends and is set aside for a while.</summary>
    public async Task SetAsideAsync(Exception reason)
    {
        lock (stateLock) setAsideUntil = now() + SetAsideAfterFailure;
        AppLog.Write($"pocket-estelle: kept-ready voice set aside for {SetAsideAfterFailure.TotalMinutes:0} min ({reason.Message})");
        await StopAsync().ConfigureAwait(false);
    }

    /// <summary>Ends the server, if one runs; returns whether one did.</summary>
    public async Task<bool> StopAsync()
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            Running? stopped;
            lock (stateLock)
            {
                stopped = running;
                running = null;
            }
            idleTimer.Change(Timeout.Infinite, Timeout.Infinite);
            if (stopped is null) return false;
            stopped.Dispose();
            AppLog.Write("pocket-estelle: kept-ready voice ended");
            return true;
        }
        finally
        {
            lifecycle.Release();
        }
    }

    public void Dispose()
    {
        lock (stateLock)
        {
            if (disposed) return;
            disposed = true;
        }
        idleTimer.Dispose();
        Running? stopped;
        lock (stateLock)
        {
            stopped = running;
            running = null;
        }
        stopped?.Dispose();
        handler.Dispose();
    }

    private async Task<Running> GetRunningAsync(CancellationToken cancellationToken)
    {
        lock (stateLock)
        {
            if (running is { HasExited: false } alive) return alive;
        }
        await lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (stateLock)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (running is { HasExited: false } alive) return alive;
            }
            // A server that died on its own is replaced; its handles go first.
            Running? dead;
            lock (stateLock)
            {
                dead = running;
                running = null;
            }
            dead?.Dispose();
            var started = await StartAsync(cancellationToken).ConfigureAwait(false);
            lock (stateLock)
            {
                if (disposed)
                {
                    started.Dispose();
                    throw new ObjectDisposedException(nameof(PocketServer));
                }
                running = started;
            }
            return started;
        }
        finally
        {
            lifecycle.Release();
        }
    }

    private async Task<Running> StartAsync(CancellationToken cancellationToken)
    {
        var folder = modelFolder();
        var startedAt = now();
        IRunningProcess process;
        try
        {
            process = processes.Start(new ProcessLaunchRequest
            {
                Command = Path.Combine(folder, "pocket-tts.exe"),
                WorkingDirectory = folder,
                Arguments = ServeArguments,
                EndsWithApp = true,
            });
        }
        catch (ProcessRunnerException error)
        {
            throw new PocketServerException("Pocket TTS n’a pas pu démarrer.", error);
        }
        try
        {
            var port = await WaitForPortAsync(process, cancellationToken).ConfigureAwait(false);
            var client = new HttpClient(handler, disposeHandler: false)
            {
                BaseAddress = new Uri("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/"),
                Timeout = Timeout.InfiniteTimeSpan,
            };
            var started = new Running(process, client);
            _ = WatchExitAsync(started);
            _ = DrainStandardErrorAsync(process);
            AppLog.Write(FormattableString.Invariant($"pocket-estelle: kept-ready voice loaded in {(now() - startedAt).TotalSeconds:0.0} s (pid {process.ProcessId})"));
            return started;
        }
        catch
        {
            Kill(process);
            throw;
        }
    }

    /// <summary>The official CLI's serve command, as `generate` is run: the French config and Estelle's file, loopback, any free port.</summary>
    public static IReadOnlyList<string> ServeArguments { get; } =
        ["serve", "--host", "127.0.0.1", "--port", "0", "--config", "french.yaml", "--default-voice", "estelle.safetensors"];

    /// <summary>The port in the server's "Server running on http://127.0.0.1:PORT" line; null for any other line.</summary>
    public static int? PortFromLogLine(string line)
    {
        var match = ServerRunningPattern().Match(line);
        return match.Success && int.TryParse(match.Groups["port"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and < 65536
            ? port
            : null;
    }

    [GeneratedRegex(@"Server running on http://127\.0\.0\.1:(?<port>\d{1,5})\b")]
    private static partial Regex ServerRunningPattern();

    private static async Task<int> WaitForPortAsync(IRunningProcess process, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(StartTimeout);
        string? lastError = null;
        try
        {
            while (await process.StandardErrorLines.WaitToReadAsync(timeout.Token).ConfigureAwait(false))
            {
                while (process.StandardErrorLines.TryRead(out var line))
                {
                    if (PortFromLogLine(line) is { } port) return port;
                    if (line.StartsWith("ERROR", StringComparison.Ordinal)) lastError = line;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PocketServerException("Pocket TTS n’a pas démarré à temps.");
        }
        // Stderr closed: the process ended before it served. Its error stays out of the log (it may quote paths).
        throw new PocketServerException(lastError is null ? "Pocket TTS s’est arrêté au démarrage." : "Pocket TTS s’est arrêté au démarrage avec une erreur.");
    }

    /// <summary>
    /// Reads a streamed WAV whole and fixes its sizes: an unseekable stream announces a billion frames (Python's
    /// <c>wave</c> header), which players read as a very long file.
    /// </summary>
    public static async Task<byte[]> ReadWavAsync(Stream stream, Action? onFirstAudio, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        var firstAudioSeen = false;
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaximumAudioBytes) throw new PocketServerException("Pocket TTS a renvoyé un audio trop long.");
            buffer.Write(chunk, 0, read);
            if (!firstAudioSeen && buffer.Length > WavHeaderLength)
            {
                firstAudioSeen = true;
                onFirstAudio?.Invoke();
            }
        }
        var wav = buffer.ToArray();
        return FixStreamedWavSizes(wav) ? wav : throw new PocketServerException("Pocket TTS a renvoyé un audio invalide.");
    }

    public const int WavHeaderLength = 44;

    /// <summary>Writes the real RIFF and data sizes into a canonical 44-byte PCM header; false when it is not one or holds no sample.</summary>
    public static bool FixStreamedWavSizes(byte[] wav)
    {
        if (wav.Length <= WavHeaderLength
            || !wav.AsSpan(0, 4).SequenceEqual("RIFF"u8)
            || !wav.AsSpan(8, 8).SequenceEqual("WAVEfmt "u8)
            || !wav.AsSpan(36, 4).SequenceEqual("data"u8))
        {
            return false;
        }
        var dataLength = wav.Length - WavHeaderLength;
        // 16-bit samples: an odd trailing byte is not part of the audio.
        dataLength -= dataLength % 2;
        if (dataLength == 0) return false;
        BitConverter.TryWriteBytes(wav.AsSpan(4, 4), (uint)(WavHeaderLength - 8 + dataLength));
        BitConverter.TryWriteBytes(wav.AsSpan(40, 4), (uint)dataLength);
        return true;
    }

    private void ArmIdleTimer()
    {
        lock (stateLock)
        {
            if (disposed || running is null) return;
        }
        var limit = IdleLimit();
        try { idleTimer.Change(limit ?? Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    private async Task StopIfIdleAsync()
    {
        if (Volatile.Read(ref requestsInFlight) > 0 || IdleLimit() is null) return;
        try { await StopAsync().ConfigureAwait(false); }
        catch (ObjectDisposedException) { }
    }

    private async Task WatchExitAsync(Running server)
    {
        try { await server.Process.WaitForExitAsync().ConfigureAwait(false); }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException) { }
        server.MarkExited();
        lock (stateLock)
        {
            if (!ReferenceEquals(running, server)) return;
        }
        AppLog.Write("pocket-estelle: kept-ready voice stopped on its own");
    }

    /// <summary>Stderr is read and dropped so the pipe never fills (the server may log a line per failed request).</summary>
    private static async Task DrainStandardErrorAsync(IRunningProcess process)
    {
        try
        {
            await foreach (var _ in process.StandardErrorLines.ReadAllAsync().ConfigureAwait(false)) { }
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException) { }
    }

    private static void Kill(IRunningProcess process)
    {
        try { process.Kill(); } catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException) { }
        _ = process.DisposeAsync().AsTask();
    }

    private sealed class Running(IRunningProcess process, HttpClient client) : IDisposable
    {
        private volatile bool hasExited;

        public IRunningProcess Process { get; } = process;
        public HttpClient Client { get; } = client;
        public Uri BaseUri => Client.BaseAddress!;
        public bool HasExited => hasExited;

        public void MarkExited() => hasExited = true;

        public void Dispose()
        {
            hasExited = true;
            Client.CancelPendingRequests();
            Client.Dispose();
            Kill(Process);
        }
    }
}
