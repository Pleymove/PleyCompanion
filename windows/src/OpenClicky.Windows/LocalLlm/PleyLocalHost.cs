// Pley Local : la part Windows de l’assistant local. Le superviseur de llama-server (Core) reçoit ici le lanceur de
// processus de l’application et le dossier des modèles ; la disponibilité est relue hors du fil de l’interface, et le
// serveur s’arrête avec l’application (il appartient de toute façon à son groupe de processus).

using System.IO;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.LocalLlm;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Windows.LocalLlm;

internal static class PleyLocalHost
{
    private static LocalHardware? hardware;
    private static Task<LocalHardware>? detecting;
    private static CatalogOnboardingVoiceModels? voices;

    /// <summary>Le matériel lu (null tant qu’il ne l’a pas été).</summary>
    public static LocalHardware? Hardware => hardware;

    public static string ModelsFolder => ModelStorage.CurrentFolder;

    public static int Threads => hardware?.SuggestedThreads ?? LocalHardware.ThreadsFor(Environment.ProcessorCount);

    /// <summary>Appelé une fois au démarrage, après le choix du dossier des modèles. Rien de lent ici.</summary>
    public static void Start(IProcessRunner processes)
    {
        if (PleyLocalRuntime.Supervisor is not null) return;
        // Pendant un déplacement du dossier des modèles, rien ne démarre : les fichiers changent de place.
        PleyLocalRuntime.Supervisor = new LlamaServerSupervisor(processes, () => ModelStorage.IsMoving ? null : LocalLlmSettings.Current.Plan(ModelsFolder, Threads),
            idleTimeout: TimeSpan.FromMinutes(LocalLlmSettings.Current.IdleMinutes));
        _ = RefreshReadinessAsync();
    }

    /// <summary>Relit si le moteur et le modèle choisis sont installés (après une installation, une suppression ou un
    /// changement de dossier des modèles), hors du fil de l’interface.</summary>
    public static Task RefreshReadinessAsync() => Task.Run(() =>
    {
        try
        {
            PleyLocalReadiness.Refresh(ModelsFolder, Threads);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"pley local: readiness unreadable ({error.GetType().Name})");
        }
    });

    /// <summary>Le matériel de ce PC, lu une seule fois (registre et mémoire, quelques millisecondes).</summary>
    public static Task<LocalHardware> DetectAsync()
    {
        detecting ??= Task.Run(async () =>
        {
            var detected = await WindowsLocalHardware.DetectAsync(ModelsFolder).ConfigureAwait(false);
            hardware = detected;
            AppLog.Write($"pley local: hardware {detected.LogicalProcessors} threads, ram {detected.RamBytes / 1_073_741_824} GiB, "
                + $"gpu {(detected.DedicatedGpu is { } gpu ? $"{gpu.Vendor} {gpu.DedicatedBytes / 1_073_741_824} GiB" : "none")}, avx2 {detected.HasAvx2}");
            return detected;
        });
        return detecting;
    }

    /// <summary>
    /// Les voix locales recommandées que « Installer mon assistant gratuit » ajoute quand elles manquent : Parakeet Ultra
    /// pour la dictée et l’écoute, Estelle pour la voix des réponses (seulement si le processeur a AVX2, qu’elle exige).
    /// </summary>
    public static IReadOnlyList<OnboardingVoiceModel> MissingVoices(DictationSettings settings) =>
        Voices(settings).Recommended()
            .Where(model => !model.IsInstalled && model.Phase is not (OnboardingModelPhase.Downloading or OnboardingModelPhase.Unpacking))
            .Where(model => !model.NeedsAvx2 || hardware?.HasAvx2 != false)
            .ToList();

    /// <summary>Télécharge les voix manquantes ; chacune devient la voix utilisée dès qu’elle est installée.</summary>
    public static void InstallVoices(DictationSettings settings)
    {
        foreach (var model in MissingVoices(settings))
        {
            AppLog.Write($"pley local: voice {model.Id} download started");
            Voices(settings).Download(model.Id);
        }
    }

    private static CatalogOnboardingVoiceModels Voices(DictationSettings settings) =>
        voices ??= new CatalogOnboardingVoiceModels(Core.Speech.VoiceModelRuntime.Shared, settings,
            action => System.Windows.Application.Current?.Dispatcher.BeginInvoke(action));

    /// <summary>Applique un nouveau délai d’inactivité au serveur déjà créé.</summary>
    public static void ApplyIdleMinutes(int minutes)
    {
        if (PleyLocalRuntime.Supervisor is { } supervisor) supervisor.IdleTimeout = TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 120));
    }

    /// <summary>À la fermeture : l’arrêt du processus part tout de suite (Kill synchrone quand aucun démarrage n’est en cours).</summary>
    public static void Dispose()
    {
        voices?.Dispose();
        voices = null;
        if (PleyLocalRuntime.Supervisor is not { } supervisor) return;
        PleyLocalRuntime.Supervisor = null;
        _ = supervisor.DisposeAsync().AsTask().ContinueWith(task => AppLog.Write($"pley local: stop at exit failed ({task.Exception?.GetBaseException().GetType().Name})"),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }
}
