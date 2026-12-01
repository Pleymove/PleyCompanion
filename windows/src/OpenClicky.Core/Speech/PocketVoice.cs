using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Speech;

/// <summary>
/// Estelle through the official Pocket TTS binary. By default each piece runs one native CPU process (the 0.12.5 path),
/// and cancellation kills that process and its children. When the person opts in ("localVoiceKeepReady"), the model is
/// kept ready in the binary's own server (<see cref="PocketServer"/>), loaded while they are still talking; a failed
/// server is set aside and the pieces go back to the one-process path.
/// </summary>
public sealed class PocketVoice : LocalSpeechVoice
{
    private readonly IProcessRunner runner;

    public PocketVoice(IProcessRunner processes, string executablePath, IMainThread? mainThread, PocketServer? server = null)
        : base(VoiceModelCatalog.Pocket, processes, executablePath, mainThread)
    {
        runner = processes;
        Server = server ?? new PocketServer(processes, () => Package.ModelFolder);
    }

    public PocketServer Server { get; }

    /// <summary>How the engine is kept ready; injectable for tests and the latency probe.</summary>
    public Func<LocalVoiceKeepReady> KeepReady { get; set; } = LocalVoiceKeepReadyChoices.Current;

    private bool UsesServer => KeepReady() != LocalVoiceKeepReady.Off && !Server.IsSetAside;

    public override void PrepareForAnswer()
    {
        if (SpeechVoiceChoices.Current() != SpeechVoiceChoice.Pocket) return;
        Preload();
    }

    /// <summary>Starts the kept-ready server in the background when the settings allow it and it is not already running.</summary>
    public void Preload()
    {
        if (!UsesServer || !IsModelInstalled || Server.IsRunning || ReplyLanguage.CurrentCode != "fr") return;
        _ = Task.Run(async () =>
        {
            try { await Server.EnsureStartedAsync().ConfigureAwait(false); }
            catch (Exception error) when (error is not OperationCanceledException and not ObjectDisposedException)
            {
                await Server.SetAsideAsync(error).ConfigureAwait(false);
            }
        });
    }

    public override Task<byte[]> AudioAsync(string text, string? languageCode = null, CancellationToken cancellationToken = default)
    {
        if ((languageCode ?? ReplyLanguage.CurrentCode) != "fr") throw new InvalidOperationException("Estelle prend en charge le français.");
        return WithInstalledModelAsync(async () =>
        {
            if (UsesServer)
            {
                try
                {
                    return await Server.SynthesizeAsync(text, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception error) when (error is PocketServerException or ObjectDisposedException)
                {
                    // Never a silent answer: this piece, and the next ones for a while, take the validated path.
                    await Server.SetAsideAsync(error).ConfigureAwait(false);
                }
            }
            return await OneShotAudioAsync(text, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>
    /// Audio buffered before a progressive piece starts playing. Pocket pauses its output at each sentence it starts
    /// inside a piece (Windows runner, run 46758984172: 174 ms short with 300 ms buffered on a two-sentence piece, none on
    /// a one-sentence piece), so a piece of several sentences, or a long one Pocket cuts in two, waits for more.
    /// </summary>
    public static TimeSpan StartBufferFor(string text) => IsOneShortSentence(text) ? ShortStartBuffer : LongStartBuffer;

    public static readonly TimeSpan ShortStartBuffer = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan LongStartBuffer = TimeSpan.FromMilliseconds(600);

    /// <summary>One sentence Pocket generates in one go: no sentence end before its last characters, and short.</summary>
    public static bool IsOneShortSentence(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length > 160) return false;
        var body = trimmed.TrimEnd('.', '!', '?', '…', ' ', '»', '"');
        return body.IndexOfAny(['.', '!', '?', '…', ';', '\n']) < 0;
    }

    public const int SampleRate = 24_000;

    /// <summary>Whether answers play Estelle's samples as `generate` writes them (shell.json "localVoiceProgressive").</summary>
    public Func<bool> PlaysProgressively { get; set; } = LocalVoiceProgressiveChoice.Current;

    /// <summary>
    /// One answer piece for the speech queue. Progressive (default): the same `generate` process as before, its WAV read
    /// while it is written, and the piece handed over after <see cref="StartBufferFor"/> of audio, so the voice starts while
    /// the rest of the sentence is still being generated. The inference turn is held until the process ends. A
    /// progressive start that fails before any sample falls back to the whole-piece path once.
    /// </summary>
    public async Task<SpokenAudio> SpokenAudioAsync(string text, CancellationToken cancellationToken = default)
    {
        if (ReplyLanguage.CurrentCode != "fr") throw new InvalidOperationException("Estelle prend en charge le français.");
        if (UsesServer || !PlaysProgressively()) return SpokenAudio.Whole(await AudioAsync(text, "fr", cancellationToken).ConfigureAwait(false));
        var audio = await StartProgressiveAsync(text, cancellationToken).ConfigureAwait(false);
        try
        {
            await audio.WaitForAsync((long)(StartBufferFor(text).TotalSeconds * SampleRate * ProgressiveAudio.BytesPerSample), cancellationToken).ConfigureAwait(false);
            return SpokenAudio.Streaming(audio);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested && audio.Length == 0)
        {
            AppLog.Write($"pocket-estelle: progressive start failed ({error.GetType().Name}); whole piece instead");
            return SpokenAudio.Whole(await AudioAsync(text, "fr", cancellationToken).ConfigureAwait(false));
        }
    }

    /// <summary>Starts one `generate` process whose samples arrive in the returned audio as they are written.</summary>
    public async Task<ProgressiveAudio> StartProgressiveAsync(string text, CancellationToken cancellationToken)
    {
        var turn = await HoldInstalledModelAsync(cancellationToken).ConfigureAwait(false);
        var audio = new ProgressiveAudio(SampleRate);
        var output = Path.Combine(Path.GetTempPath(), "pley-pocket-" + Guid.NewGuid().ToString("N") + ".wav");
        var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        IRunningProcess process;
        try
        {
            process = runner.Start(GenerateRequest(output), limit.Token);
        }
        catch (Exception)
        {
            limit.Dispose();
            turn.Dispose();
            throw;
        }
        _ = ProduceAsync(process, text, output, audio, turn, limit, cancellationToken);
        return audio;
    }

    /// <summary>Feeds <paramref name="audio"/> from the WAV the process writes, then ends it; internal for the tests.</summary>
    internal static async Task ProduceAsync(IRunningProcess process, string text, string output, ProgressiveAudio audio,
        IDisposable turn, CancellationTokenSource limit, CancellationToken cancellationToken)
    {
        FileStream? file = null;
        try
        {
            _ = DrainAsync(process.StandardOutputLines);
            _ = DrainAsync(process.StandardErrorLines);
            await process.WriteLineAsync(text, limit.Token).ConfigureAwait(false);
            process.CloseStandardInput();
            var exit = process.WaitForExitAsync(limit.Token);
            var buffer = new byte[32 * 1024];
            long offset = PocketServer.WavHeaderLength;
            while (true)
            {
                var finished = exit.IsCompleted;
                file ??= TryOpenShared(output);
                if (file is not null)
                {
                    // The header is rewritten at the end; the samples are only ever appended after it.
                    while (file.Length > offset)
                    {
                        file.Position = offset;
                        var read = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, file.Length - offset)), limit.Token).ConfigureAwait(false);
                        if (read <= 0) break;
                        audio.Append(buffer.AsSpan(0, read));
                        offset += read;
                    }
                }
                if (finished) break;
                await Task.WhenAny(exit, Task.Delay(40, limit.Token)).ConfigureAwait(false);
            }
            var exitCode = await exit.ConfigureAwait(false);
            if (exitCode != 0) throw new InvalidOperationException("Pocket TTS n’a pas pu générer la voix (code " + exitCode + ").");
            if (audio.Length == 0) throw new InvalidOperationException("Pocket TTS a renvoyé un audio invalide.");
            audio.Complete();
        }
        catch (Exception error)
        {
            audio.Fail(cancellationToken.IsCancellationRequested ? new OperationCanceledException(cancellationToken)
                : limit.IsCancellationRequested ? new TimeoutException("Pocket TTS n’a pas répondu à temps.") : error);
        }
        finally
        {
            if (file is not null) await file.DisposeAsync().ConfigureAwait(false);
            try { process.Kill(); } catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException) { }
            await process.DisposeAsync().ConfigureAwait(false);
            limit.Dispose();
            turn.Dispose();
            await DeleteAsync(output).ConfigureAwait(false);
        }
    }

    private static FileStream? TryOpenShared(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static async Task DrainAsync(System.Threading.Channels.ChannelReader<string> lines)
    {
        try { await foreach (var _ in lines.ReadAllAsync().ConfigureAwait(false)) { } }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException) { }
    }

    private ProcessLaunchRequest GenerateRequest(string output) => new()
    {
        Command = Path.Combine(Package.ModelFolder, "pocket-tts.exe"),
        WorkingDirectory = Package.ModelFolder,
        Arguments = ["generate", "--config", "french.yaml", "--voice", "estelle.safetensors", "--text", "-", "--output-path", output]
    };

    private static async Task DeleteAsync(string output)
    {
        // Process-tree termination can briefly retain the file handle on Windows.
        for (int attempt = 0; attempt < 10 && File.Exists(output); attempt++)
        {
            try { File.Delete(output); }
            catch (IOException) { await Task.Delay(20).ConfigureAwait(false); }
            catch (UnauthorizedAccessException) { break; }
        }
    }

    /// <summary>One `generate` process for <paramref name="text"/> (the 0.12.5 path, and the fallback).</summary>
    public Task<byte[]> OneShotAudioForProbeAsync(string text, CancellationToken cancellationToken) =>
        WithInstalledModelAsync(() => OneShotAudioAsync(text, cancellationToken), cancellationToken);

    protected override async Task UnloadEnginesAsync()
    {
        await base.UnloadEnginesAsync().ConfigureAwait(false);
        // The server holds pocket-tts.exe open: it must end before the files can be removed.
        await Server.StopAsync().ConfigureAwait(false);
    }

    private async Task<byte[]> OneShotAudioAsync(string text, CancellationToken cancellationToken)
    {
        var output = Path.Combine(Path.GetTempPath(), "pley-pocket-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            var result = await runner.RunAsync(GenerateRequest(output), standardInput: text, timeout: TimeSpan.FromMinutes(2), cancellationToken: cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (result.ExitCode != 0 || result.TimedOut) throw new InvalidOperationException("Pocket TTS n’a pas pu générer la voix (code " + result.ExitCode + ").");
            var wav = await File.ReadAllBytesAsync(output, cancellationToken).ConfigureAwait(false);
            if (wav.Length < 44 || !wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !wav.AsSpan(8, 4).SequenceEqual("WAVE"u8))
                throw new InvalidOperationException("Pocket TTS a renvoyé un audio invalide.");
            return wav;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            await DeleteAsync(output).ConfigureAwait(false);
        }
    }
}
