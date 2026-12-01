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
            var result = await runner.RunAsync(new ProcessLaunchRequest
            {
                Command = Path.Combine(Package.ModelFolder, "pocket-tts.exe"),
                WorkingDirectory = Package.ModelFolder,
                Arguments = ["generate", "--config", "french.yaml", "--voice", "estelle.safetensors", "--text", "-", "--output-path", output]
            }, standardInput: text, timeout: TimeSpan.FromMinutes(2), cancellationToken: cancellationToken).ConfigureAwait(false);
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
            // Process-tree termination can briefly retain the file handle on Windows.
            for (int attempt = 0; attempt < 10 && File.Exists(output); attempt++)
            {
                try { File.Delete(output); }
                catch (IOException) { await Task.Delay(20).ConfigureAwait(false); }
                catch (UnauthorizedAccessException) { break; }
            }
        }
    }
}
