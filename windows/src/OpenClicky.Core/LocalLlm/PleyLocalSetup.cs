// Pley Local : installer et retirer l’assistant local (moteur llama.cpp, poids du modèle, projecteur d’images) après
// l’accord de la personne. Tout passe par le verrou du dossier des modèles (pas pendant un déplacement), chaque fichier
// est vérifié par sa taille et son SHA-256, et les réglages ne sont écrits qu’une fois tout installé : une installation
// interrompue reprend où elle s’était arrêtée et ne laisse jamais un assistant à moitié prêt.

using OpenClicky.Core.Speech.Catalog;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.LocalLlm;

/// <summary>Où en est l’installation : l’étape en français et la part faite (0 à 1).</summary>
public sealed record PleyLocalProgress(string Step, double Fraction);

public static class PleyLocalSetup
{
    /// <summary>
    /// Installe <paramref name="package"/> et <paramref name="model"/> dans <paramref name="modelsFolder"/>, puis les
    /// choisit. Les téléchargements déjà faits ne sont pas refaits. Lève <see cref="LlamaCppInstallException"/> avec une
    /// phrase à montrer.
    /// </summary>
    public static async Task InstallAsync(LlamaCppPackage package, LocalLlmModel model, string modelsFolder, Action<PleyLocalProgress> progress,
                                          CancellationToken cancellationToken = default, HttpClient? engineClient = null,
                                          GgufDownload? gguf = null, Func<string, long>? freeSpace = null, string? settingsPath = null,
                                          int? moeCacheMib = null)
    {
        if (!ModelStorage.TryBeginModelWork()) throw new LlamaCppInstallException(ModelStorage.MovingMessage);
        try
        {
            gguf ??= new GgufDownload(freeSpace: freeSpace);
            var total = (double)Math.Max(1, package.DownloadBytes + model.DownloadBytes);
            var done = 0L;
            void Report(string step, long partBytes, double fraction) =>
                progress(new PleyLocalProgress(step, Math.Clamp((done + partBytes * fraction) / total, 0, 1)));

            await LlamaCppInstaller.InstallAsync(package, modelsFolder, fraction => Report("Moteur llama.cpp", package.DownloadBytes, fraction),
                cancellationToken, engineClient, freeSpace).ConfigureAwait(false);
            done += package.DownloadBytes;

            var folder = model.FolderIn(modelsFolder);
            try
            {
                await gguf.InstallAsync(model.Weights, folder, fraction => Report(model.DisplayName, model.Weights.Bytes, fraction), cancellationToken).ConfigureAwait(false);
                done += model.Weights.Bytes;
                foreach (var part in model.ExtraParts)
                {
                    await gguf.InstallAsync(part, folder, fraction => Report(model.DisplayName + " (2e partie)", part.Bytes, fraction), cancellationToken).ConfigureAwait(false);
                    done += part.Bytes;
                }
                if (model.Projector is { } projector)
                {
                    await gguf.InstallAsync(projector, folder, fraction => Report("Vision du modèle", projector.Bytes, fraction), cancellationToken).ConfigureAwait(false);
                    done += projector.Bytes;
                }
            }
            catch (GgufDownloadException error)
            {
                throw new LlamaCppInstallException(error.Message, error);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or HttpRequestException)
            {
                throw new LlamaCppInstallException("Le modèle local n’a pas pu être téléchargé. Vérifiez la connexion et réessayez : le téléchargement reprendra où il s’est arrêté.", error);
            }

            if (!LocalLlmSettings.Save(Read(settingsPath) with { Package = package.Id, Model = model.Id, MoeCacheMib = moeCacheMib }, settingsPath))
                throw new LlamaCppInstallException("L’assistant local est installé, mais son réglage n’a pas pu être enregistré. Vérifiez les droits du dossier %LOCALAPPDATA%\\PleyCompanion.");
            progress(new PleyLocalProgress("Prêt", 1));
        }
        finally
        {
            ModelStorage.EndModelWork();
        }
    }

    /// <summary>
    /// Supprime un modèle (le serveur doit être arrêté avant). S’il était choisi, le réglage est retiré et l’assistant
    /// local ne répond plus jusqu’au prochain choix. Faux quand le dossier est en déplacement ou n’a pas pu être supprimé.
    /// </summary>
    public static bool RemoveModel(LocalLlmModel model, string modelsFolder, string? settingsPath = null)
    {
        if (!ModelStorage.TryBeginModelWork()) return false;
        try
        {
            var folder = model.FolderIn(modelsFolder);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            if (Read(settingsPath) is { } settings && settings.Model == model.Id) LocalLlmSettings.Save(settings with { Model = null }, settingsPath);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Configuration.AppLog.Write($"pley local: model not removed ({error.GetType().Name})");
            return false;
        }
        finally
        {
            ModelStorage.EndModelWork();
        }
    }

    /// <summary>Supprime le moteur et tous les modèles locaux, puis oublie le choix (le serveur doit être arrêté avant).</summary>
    public static bool RemoveEverything(string modelsFolder, string? settingsPath = null)
    {
        if (!ModelStorage.TryBeginModelWork()) return false;
        try
        {
            var removed = true;
            var engines = Path.Combine(modelsFolder, "llama.cpp");
            foreach (var folder in LocalLlmCatalog.Models.Select(model => model.FolderIn(modelsFolder)).Append(engines))
            {
                try
                {
                    if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Configuration.AppLog.Write($"pley local: folder not removed ({error.GetType().Name})");
                    removed = false;
                }
            }
            LocalLlmSettings.Save(Read(settingsPath) with { Package = null, Model = null }, settingsPath);
            return removed;
        }
        finally
        {
            ModelStorage.EndModelWork();
        }
    }

    private static LocalLlmSettings Read(string? settingsPath) => settingsPath is null ? LocalLlmSettings.Current : LocalLlmSettings.Load(settingsPath);

    /// <summary>Les octets qu’occupent le moteur et les modèles locaux installés (pour la page « Mes données »).</summary>
    public static long InstalledBytes(string modelsFolder)
    {
        long total = 0;
        foreach (var folder in LocalLlmCatalog.Models.Select(model => model.FolderIn(modelsFolder)).Append(Path.Combine(modelsFolder, "llama.cpp")))
        {
            try
            {
                if (Directory.Exists(folder))
                    total += Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }
        return total;
    }
}
