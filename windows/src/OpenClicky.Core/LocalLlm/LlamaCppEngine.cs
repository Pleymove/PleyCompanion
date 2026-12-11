// Pley Local : le moteur llama.cpp, téléchargé par l’application après accord de la personne (aucun Python, Docker,
// Ollama ni LM Studio). Une seule version épinglée, publiée par ggml-org sur GitHub ; chaque archive est vérifiée par sa
// taille et son SHA-256 avant d’être ouverte, et rien n’est extrait hors du dossier du paquet. Le paquet dépend du
// matériel : processeur seul (x64 ou ARM64), Vulkan (cartes AMD, Intel Arc et NVIDIA) ou CUDA (NVIDIA, plus lourd).

using System.IO.Compression;
using System.Text.Json;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.LocalLlm;

/// <summary>Comment le moteur calcule.</summary>
public enum LlamaBackend
{
    Cpu,
    Vulkan,
    Cuda,
}

/// <summary>Une archive de la release llama.cpp, telle que mesurée par le banc (taille et SHA-256 publiés par GitHub).</summary>
public sealed record EngineArchive(string FileName, long Bytes, string Sha256)
{
    public Uri Url => new($"https://github.com/ggml-org/llama.cpp/releases/download/{LlamaCppRelease.Tag}/{FileName}");
}

/// <summary>Un paquet installable : une ou deux archives (CUDA ajoute ses bibliothèques d’exécution).</summary>
public sealed record LlamaCppPackage(string Id, LlamaBackend Backend, CpuArchitecture Architecture, string Label, IReadOnlyList<EngineArchive> Archives)
{
    public long DownloadBytes => Archives.Sum(archive => archive.Bytes);
}

public static class LlamaCppRelease
{
    /// <summary>La version épinglée (release ggml-org/llama.cpp). Changer de version : relancer le banc, puis mettre à jour
    /// le tag, les tailles et les SHA-256 ensemble.</summary>
    public const string Tag = LlamaCppPins.Tag;

    public static IReadOnlyList<LlamaCppPackage> Packages => LlamaCppPins.Packages;

    public static LlamaCppPackage? Find(string? id) => Packages.FirstOrDefault(package => package.Id == id);

    /// <summary>Le paquet processeur de cette architecture, toujours présent : c’est le repli de tous les autres.</summary>
    public static LlamaCppPackage ProcessorPackage(CpuArchitecture architecture) =>
        Packages.First(package => package.Backend == LlamaBackend.Cpu && package.Architecture == (architecture == CpuArchitecture.Arm64 ? CpuArchitecture.Arm64 : CpuArchitecture.X64));
}

public sealed class LlamaCppInstallException(string sentence, Exception? inner = null) : Exception(sentence, inner);

/// <summary>Installe, retrouve et supprime un paquet llama.cpp dans le dossier des modèles.</summary>
public static class LlamaCppInstaller
{
    public const string MarkerFile = "pley-engine.json";

    /// <summary>Le dossier d’un paquet : « llama.cpp/b12939-vulkan-x64 » dans le dossier des modèles.</summary>
    public static string FolderFor(LlamaCppPackage package, string modelsFolder) =>
        Path.Combine(modelsFolder, "llama.cpp", $"{LlamaCppRelease.Tag}-{package.Id}");

    /// <summary>llama-server.exe du paquet installé, null quand il ne l’est pas (ou pas entièrement).</summary>
    public static string? ServerPath(LlamaCppPackage package, string modelsFolder)
    {
        var folder = FolderFor(package, modelsFolder);
        if (!File.Exists(Path.Combine(folder, MarkerFile))) return null;
        try
        {
            using var stream = File.OpenRead(Path.Combine(folder, MarkerFile));
            var marker = JsonSerializer.Deserialize<EngineMarker>(stream);
            if (marker?.Tag != LlamaCppRelease.Tag || marker.Package != package.Id || marker.Server is null) return null;
            var server = Path.GetFullPath(Path.Combine(folder, marker.Server));
            return IsInside(server, folder) && File.Exists(server) ? server : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static bool IsInstalled(LlamaCppPackage package, string modelsFolder) => ServerPath(package, modelsFolder) is not null;

    /// <summary>
    /// Télécharge et extrait le paquet. <paramref name="progress"/> reçoit la part faite (0 à 1). Un téléchargement
    /// interrompu reprend où il s’était arrêté ; une archive dont la somme ne correspond pas n’est jamais ouverte.
    /// </summary>
    public static async Task<string> InstallAsync(LlamaCppPackage package, string modelsFolder, Action<double> progress,
                                                  CancellationToken cancellationToken = default, HttpClient? client = null,
                                                  Func<string, long>? freeSpace = null)
    {
        if (ServerPath(package, modelsFolder) is { } already)
        {
            progress(1);
            return already;
        }
        var folder = FolderFor(package, modelsFolder);
        var downloads = Path.Combine(modelsFolder, "llama.cpp", "_downloads");
        var staging = folder + ".installing";
        var total = Math.Max(1, package.DownloadBytes);
        long done = 0;
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);
            foreach (var archive in package.Archives)
            {
                if (archive.Url.Host != "github.com" || !archive.Url.AbsolutePath.StartsWith("/ggml-org/llama.cpp/releases/download/", StringComparison.Ordinal))
                    throw new LlamaCppInstallException("Source du moteur refusée.");
                var path = Path.Combine(downloads, archive.FileName);
                var before = done;
                // Le client partagé coupe au bout de 5 minutes : un gros paquet sur une connexion lente reprend où il s’était arrêté.
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        await ResumableDownload.FetchAsync(archive.Url, archive.Sha256, archive.Bytes, path,
                            bytes => progress(Math.Min(0.95, (before + bytes) * 0.95 / total)), cancellationToken,
                            extraSpace: archive.Bytes * 3, freeSpace: freeSpace, client: client).ConfigureAwait(false);
                        break;
                    }
                    catch (Exception retryable) when (attempt < 4 && !cancellationToken.IsCancellationRequested
                                                      && (retryable is TaskCanceledException or HttpRequestException
                                                          || retryable is Speech.ModelDownloadException && File.Exists(ResumableDownload.PartialPath(path))))
                    {
                        await Task.Delay(TimeSpan.FromSeconds(2 * attempt), cancellationToken).ConfigureAwait(false);
                    }
                }
                done += archive.Bytes;
                ExtractSafely(path, staging);
            }
            var server = FindServer(staging) ?? throw new LlamaCppInstallException("Le paquet du moteur ne contient pas llama-server.");
            var relative = Path.GetRelativePath(staging, server);
            await File.WriteAllTextAsync(Path.Combine(staging, MarkerFile),
                JsonSerializer.Serialize(new EngineMarker(LlamaCppRelease.Tag, package.Id, relative, DateTimeOffset.UtcNow)), cancellationToken).ConfigureAwait(false);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Directory.Move(staging, folder);
            foreach (var archive in package.Archives) TryDelete(Path.Combine(downloads, archive.FileName));
            progress(1);
            return Path.Combine(folder, relative);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or HttpRequestException
                                               or Speech.ModelDownloadException)
        {
            TryDeleteFolder(staging);
            throw new LlamaCppInstallException(error switch
            {
                IOException { HResult: unchecked((int)0x80070070) } => "Espace disque insuffisant pour installer le moteur local.",
                // Ses phrases sont déjà en français (« Espace disque insuffisant… », « Échec du téléchargement… »).
                Speech.ModelDownloadException download => download.Message,
                _ => "Le moteur local n’a pas pu être installé. Vérifiez la connexion et réessayez.",
            }, error);
        }
        catch
        {
            TryDeleteFolder(staging);
            throw;
        }
    }

    /// <summary>Extrait une archive zip ou tar.gz dans <paramref name="destination"/> en refusant tout chemin qui en sortirait.</summary>
    public static void ExtractSafely(string archivePath, string destination)
    {
        var root = Path.GetFullPath(destination);
        if (!archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new LlamaCppInstallException("Format d’archive du moteur inattendu.");
        using var zip = ZipFile.OpenRead(archivePath);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.Length == 0) continue;
            var name = entry.FullName.Replace('\\', '/');
            if (Path.IsPathRooted(name) || name.Split('/').Any(part => part == "..") || name.Contains(':'))
                throw new LlamaCppInstallException("Le paquet du moteur contient un chemin refusé.");
            var target = Path.GetFullPath(Path.Combine(root, name));
            if (!IsInside(target, root)) throw new LlamaCppInstallException("Le paquet du moteur contient un chemin refusé.");
            if (name.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static string? FindServer(string folder) =>
        Directory.EnumerateFiles(folder, "llama-server*", SearchOption.AllDirectories)
            .Where(file => Path.GetFileNameWithoutExtension(file).Equals("llama-server", StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file.Length).FirstOrDefault();

    /// <summary>Supprime le paquet (le serveur doit être arrêté avant).</summary>
    public static bool Remove(LlamaCppPackage package, string modelsFolder)
    {
        var folder = FolderFor(package, modelsFolder);
        return TryDeleteFolder(folder);
    }

    /// <summary>Les paquets d’autres versions de llama.cpp, laissés par une mise à jour de l’application.</summary>
    public static IReadOnlyList<string> StaleFolders(string modelsFolder)
    {
        var root = Path.Combine(modelsFolder, "llama.cpp");
        if (!Directory.Exists(root)) return [];
        return Directory.EnumerateDirectories(root)
            .Where(folder => !Path.GetFileName(folder).StartsWith(LlamaCppRelease.Tag + "-", StringComparison.Ordinal) && Path.GetFileName(folder) != "_downloads")
            .ToList();
    }

    internal static bool IsInside(string path, string folder)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static bool TryDeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed record EngineMarker(string Tag, string Package, string? Server, DateTimeOffset InstalledAt);
}
