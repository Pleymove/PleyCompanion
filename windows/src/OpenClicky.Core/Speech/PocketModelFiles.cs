using System.IO.Compression;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Speech;

/// <summary>The validated official Windows runtime and French files, installed atomically.</summary>
public static class PocketModelFiles
{
    public const string BinaryUrl = "https://github.com/kyutai-labs/pocket-tts/releases/download/v4.0.1/pocket-tts-3.3.0-x86_64-pc-windows-msvc.zip";
    public const string BinaryHash = "98753041f2e65744b989776f87bccb93f1f574a08afe1890c5427ec94cd6309c";
    private const string BaseUrl = "https://huggingface.co/kyutai/pocket-tts-without-voice-cloning/resolve/";
    internal static readonly (string Name, string Url, string Hash)[] Files =
    [
        ("runtime.zip", BinaryUrl, BinaryHash),
        ("model.safetensors", BaseUrl + "1e08e6a23401048648a9fdcfde2f89348215c2a7/languages/french/model.safetensors", "56366cfed6c25bfcd3bf4c61e66e06efaf52e78a5d06e1dcade1c588495bc699"),
        ("tokenizer.json", BaseUrl + "8843db76457a91db32077edf8dfcd1c0e3e755fd/languages/french/tokenizer.json", "6211acffe9cb95172f71f0051f18e26ea305b2b32ea00b331ee976551c70887f"),
        ("estelle.safetensors", BaseUrl + "a3055dcb533cf2ec90458008a01e7cef550bae2a/languages/french/embeddings/estelle.safetensors", "d9efd55657f74ba9483caec23f9fd1d155e121b058feef86af3760d54ea8aa15")
    ];
    private static readonly string[] Required = ["pocket-tts.exe", "model.safetensors", "tokenizer.json", "estelle.safetensors", "french.yaml", "verified-v1"];
    public static bool CpuSupported => OperatingSystem.IsWindows() && Environment.Is64BitProcess && Avx2.IsSupported;
    public static bool IsInstalledIn(string folder) => CpuSupported && Required.All(name => File.Exists(Path.Combine(folder, name)));

    public static async Task InstallAsync(string folder, Action<double> progress, CancellationToken cancellationToken)
    {
        if (!CpuSupported) throw new InvalidOperationException("Pocket TTS nécessite Windows x64 et un processeur compatible AVX2.");
        Directory.CreateDirectory(folder);
        var staging = Path.Combine(folder, ".installing");
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        try
        {
            for (int i = 0; i < Files.Length; i++)
            {
                var file = Files[i];
                using var response = await HttpClients.Shared.GetAsync(file.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                var destination = Path.Combine(staging, file.Name);
                await using (var target = File.Create(destination))
                {
                    var buffer = new byte[65536];
                    long total = 0;
                    long lastReported = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        total += read;
                        if (total > 1_000_000_000) throw new IOException("Le fichier dépasse la taille autorisée.");
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        // A report per megabyte is plenty for a progress bar (a report per chunk froze the settings window).
                        if (total - lastReported < 1 << 20) continue;
                        lastReported = total;
                        var length = response.Content.Headers.ContentLength;
                        progress((i + (length is > 0 ? Math.Min(.99, total / (double)length.Value) : 0)) / Files.Length);
                    }
                }
                if (!string.Equals(ModelDownload.Sha256Of(destination), file.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Somme SHA-256 incorrecte : " + file.Name);
            }
            progress(1);
            var unpacked = Path.Combine(staging, "runtime");
            ZipFile.ExtractToDirectory(Path.Combine(staging, "runtime.zip"), unpacked);
            var runtime = Path.Combine(unpacked, "pocket-tts-3.3.0-x86_64-pc-windows-msvc");
            File.Move(Path.Combine(runtime, "pocket-tts.exe"), Path.Combine(staging, "pocket-tts.exe"));
            File.Move(Path.Combine(runtime, "LICENSE"), Path.Combine(staging, "LICENSE-runtime.txt"));
            Directory.Delete(unpacked, true);
            File.Delete(Path.Combine(staging, "runtime.zip"));
            using var resource = typeof(PocketModelFiles).Assembly.GetManifestResourceStream("OpenClicky.Core.Speech.PocketFrench.yaml")!;
            using var reader = new StreamReader(resource);
            await File.WriteAllTextAsync(Path.Combine(staging, "french.yaml"), await reader.ReadToEndAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(staging, "NOTICE.txt"), "Pocket TTS — Kyutai. Runtime MIT (LICENSE-runtime.txt). French weights and embeddings: https://huggingface.co/kyutai/pocket-tts-without-voice-cloning — CC BY 4.0 https://creativecommons.org/licenses/by/4.0/ . Estelle source recording: Kyutai unmute-prod-website/developpeuse-3.wav, CC0. Configuration adapted to local paths. No voice cloning.", cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(staging, "verified-v1"), "v4.0.1 / CLI 3.3.0", cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var final = Path.Combine(folder, "french");
            if (Directory.Exists(final)) Directory.Delete(final, true);
            Directory.Move(staging, final);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }
}
