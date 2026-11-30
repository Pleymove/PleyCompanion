using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Speech;

/// <summary>One native CPU process per spoken chunk; cancellation kills that process and its children.</summary>
public sealed class PocketVoice(IProcessRunner processes, string executablePath, IMainThread? mainThread)
    : LocalSpeechVoice(VoiceModelCatalog.Pocket, processes, executablePath, mainThread)
{
    private readonly IProcessRunner runner = processes;

    public override Task<byte[]> AudioAsync(string text, string? languageCode = null, CancellationToken cancellationToken = default)
    {
        if ((languageCode ?? ReplyLanguage.CurrentCode) != "fr") throw new InvalidOperationException("Estelle prend en charge le français.");
        return WithInstalledModelAsync(async () =>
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
        }, cancellationToken);
    }
}
