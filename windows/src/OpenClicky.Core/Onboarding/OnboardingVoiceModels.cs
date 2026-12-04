// Les modèles vocaux tels que l’accueil les montre (0.14, mission D) : Voxtral Mini 4B Realtime Q4_K_M, le modèle de
// dictée recommandé (les mots s’écrivent pendant qu’on parle), Parakeet Ultra comme alternative plus légère pour un PC
// sans carte graphique, et Pocket TTS Estelle, la voix recommandée des réponses. L’accueil ne télécharge rien sans un
// clic de la personne, et ne remplace jamais en silence le modèle qu’elle a choisi.
//
// L’interface isole l’accueil du gestionnaire de modèles. CatalogOnboardingVoiceModels s’appuie sur le catalogue
// dynamique (CatalogModels), VoiceModelRuntime et l’avis matériel de transcribe.cpp (HardwareFit). Les membres ajoutés
// pour l’étape vocale ont une implémentation par défaut, pour que les doublures de test existantes restent valables.

using System.ComponentModel;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Onboarding.Voice;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Onboarding;

public enum OnboardingModelRole
{
    Dictation,
    Voice,
}

public enum OnboardingModelPhase
{
    NotInstalled,
    Downloading,
    Unpacking,
    Installed,
    Failed,
}

/// <summary>Un modèle proposé, avec son état du moment.</summary>
public sealed record OnboardingVoiceModel(
    string Id,
    string Name,
    OnboardingModelRole Role,
    string Detail,
    string SizeLabel,
    long? DownloadBytes,
    bool NeedsAvx2,
    bool IsInstalled,
    bool IsSelected,
    OnboardingModelPhase Phase,
    double Progress,
    string? Error,
    bool IsStreaming = false);

public interface IOnboardingVoiceModels
{
    /// <summary>Un modèle a changé d’état (progression, fin, échec). Peut arriver sur n’importe quel fil.</summary>
    event Action? Changed;

    /// <summary>Les modèles recommandés pour le français, dictée d’abord.</summary>
    IReadOnlyList<OnboardingVoiceModel> Recommended();

    /// <summary>
    /// Télécharge le modèle à la demande de la personne, puis en fait le modèle utilisé dès qu’il est installé, même si
    /// l’étape ou la visite a été quittée entre-temps.
    /// </summary>
    void Download(string id);

    /// <summary>Arrête le téléchargement : le modèle ne sera pas choisi.</summary>
    void Cancel(string id);

    /// <summary>En fait le modèle utilisé (dictée ou voix des réponses). Sans effet s’il n’est pas installé.</summary>
    void Select(string id);

    /// <summary>Le dossier des modèles, affiché dans l’étape.</summary>
    string ModelsFolder { get; }

    /// <summary>Le modèle de dictée recommandé (Voxtral Mini 4B Realtime Q4_K_M) ; null s’il n’est pas disponible.</summary>
    OnboardingVoiceModel? RecommendedDictation() => Recommended().FirstOrDefault(model => model.Role == OnboardingModelRole.Dictation);

    /// <summary>Le modèle de dictée plus léger proposé quand le PC est trop juste (Parakeet Ultra).</summary>
    OnboardingVoiceModel? LighterDictation() => null;

    /// <summary>La dictée telle qu’elle est réglée maintenant.</summary>
    CurrentDictation CurrentDictation() => new(null, "Aucun modèle", IsLocal: false, IsReady: false, HearsFrench: false, IsStreaming: false);

    /// <summary>L’avis sur le matériel pour ce modèle (mémoire, carte graphique, disque) ; null quand il ne s’évalue pas.</summary>
    Task<VoiceHardwareAdvice?> AssessAsync(string id, CancellationToken cancellationToken) => Task.FromResult<VoiceHardwareAdvice?>(null);

    /// <summary>Ce qui a déjà été reçu d’un téléchargement interrompu (il reprend à partir de là).</summary>
    long PartialBytes(string id) => 0;
}

/// <summary>L’implémentation de l’application, sur le catalogue de modèles et VoiceModelRuntime.Shared.</summary>
public sealed class CatalogOnboardingVoiceModels : IOnboardingVoiceModels, IDisposable
{
    /// <summary>Le modèle de dictée recommandé (même identifiant que la dictée par défaut des nouveaux profils).</summary>
    public const string RecommendedDictationId = Speech.RecommendedDictation.ModelId;

    /// <summary>Taille approximative des téléchargements, quand le catalogue ne la donne pas (calcul de place).</summary>
    private const long ParakeetUltraBytes = 487_000_000;
    private const long EstelleBytes = 250_000_000;

    private readonly VoiceModelRuntime? runtime;
    private readonly DictationSettings settings;
    private readonly List<DownloadableVoiceModel> observed = [];
    private readonly Action<Action> post;
    private readonly HashSet<string> selectWhenInstalled = new(StringComparer.Ordinal);

    /// <param name="post">Où appliquer le choix d’un modèle qui finit de s’installer (le fil de l’interface dans l’application).</param>
    public CatalogOnboardingVoiceModels(VoiceModelRuntime? runtime, DictationSettings settings, Action<Action>? post = null)
    {
        this.runtime = runtime;
        this.settings = settings;
        this.post = post ?? (action => action());
        Observe();
        LoadBuiltInCatalog();
    }

    /// <summary>
    /// Voxtral est décrit par le catalogue embarqué. Le magasin partagé n’est créé qu’au démarrage (si les actualisations
    /// automatiques sont permises) ou à l’ouverture des paramètres : sans lui, l’accueil croirait Voxtral indisponible.
    /// Il est donc créé ici, hors du fil de l’interface, sans aucune requête réseau (seuls le manifeste et le cache sont lus).
    /// </summary>
    private void LoadBuiltInCatalog()
    {
        if (runtime is null || VoiceCatalogStore.Shared is not null) return;
        _ = Task.Run(() =>
        {
            try
            {
                VoiceCatalogStore.EnsureShared();
                Observe();
                Changed?.Invoke();
            }
            catch (Exception error) { AppLog.Write($"onboarding: voice catalog not loaded ({error.GetType().Name})"); }
        });
    }

    public event Action? Changed;

    public string ModelsFolder => OpenClickyPaths.ModelsDirectory;

    /// <summary>Voxtral vient du catalogue téléchargé : il peut arriver après la création de l’accueil.</summary>
    private static LocalSttModel? Voxtral() => CatalogModels.FindStt(RecommendedDictationId);

    private IEnumerable<DownloadableVoiceModel> Models()
    {
        if (Voxtral() is { } voxtral && runtime?.FindRecognizer(voxtral) is { } recommended) yield return recommended;
        if (runtime?.FindRecognizer(VoiceModelCatalog.ParakeetUltra) is { } parakeet) yield return parakeet;
        if (runtime?.FindVoice(VoiceModelCatalog.Pocket.Choice) is { } estelle) yield return estelle;
    }

    /// <summary>Suit les modèles pas encore suivis (Voxtral quand le catalogue arrive).</summary>
    private void Observe()
    {
        lock (observed)
        {
            foreach (var model in Models())
            {
                if (observed.Contains(model)) continue;
                model.PropertyChanged += OnModelChanged;
                observed.Add(model);
            }
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName != nameof(DownloadableVoiceModel.State)) return;
        if (sender is DownloadableVoiceModel model)
        {
            var id = model.Info.Id;
            if (model.State is ModelInstallState.InstalledState && Forget(id)) post(() => Select(id));
            else if (model.State is ModelInstallState.FailedState) Forget(id);
        }
        Changed?.Invoke();
    }

    private bool Forget(string id)
    {
        lock (selectWhenInstalled) return selectWhenInstalled.Remove(id);
    }

    /// <summary>Le modèle de dictée recommandé (Voxtral, sinon Parakeet Ultra), puis la voix Estelle.</summary>
    public IReadOnlyList<OnboardingVoiceModel> Recommended()
    {
        var estelle = VoiceModelCatalog.Pocket;
        var estelleRuntime = runtime?.FindVoice(estelle.Choice);
        return
        [
            RecommendedDictation() ?? LighterDictation()!,
            Describe(estelle.Info, OnboardingModelRole.Voice, "Voix naturelle française des réponses, en local", EstelleBytes, needsAvx2: true,
                estelleRuntime, isSelected: SpeechVoiceChoices.Current() == estelle.Choice),
        ];
    }

    public OnboardingVoiceModel? RecommendedDictation()
    {
        Observe();
        if (Voxtral() is not { } voxtral) return null;
        return DescribeRecognizer(voxtral, "Dictée en temps réel et écoute de l’assistant, en local");
    }

    public OnboardingVoiceModel LighterDictation() =>
        DescribeRecognizer(VoiceModelCatalog.ParakeetUltra, "Dictée locale plus légère, sur le processeur") with { DownloadBytes = ParakeetUltraBytes };

    private OnboardingVoiceModel DescribeRecognizer(LocalSttModel model, string detail)
    {
        var recognizer = runtime?.FindRecognizer(model);
        var selected = recognizer is { IsModelInstalled: true } && settings.Engine == DictationEngineChoice.Parakeet
            && ParakeetDictation.SelectedModel.Info.Id == model.Info.Id;
        var bytes = model.Gguf?.File.Bytes ?? model.Package.Download.Bytes;
        return Describe(model.Info, OnboardingModelRole.Dictation, detail, bytes, needsAvx2: false, recognizer, selected)
            with { IsStreaming = model.Gguf?.Mode == TranscribeCppMode.Streaming };
    }

    public CurrentDictation CurrentDictation()
    {
        switch (settings.Engine)
        {
            case DictationEngineChoice.Parakeet:
                var model = ParakeetDictation.SelectedModel;
                var installed = runtime?.FindRecognizer(model)?.IsModelInstalled == true;
                return new(model.Info.Id, model.Info.Name, IsLocal: true, IsReady: installed, HearsFrench: model.Hears("fr"),
                    IsStreaming: model.Gguf?.Mode == TranscribeCppMode.Streaming);
            case DictationEngineChoice.Moonshine:
                // Livré avec l’application, mais il n’entend que l’anglais : pas d’essai en français avec lui.
                return new(null, "Moonshine (anglais)", IsLocal: true, IsReady: true, HearsFrench: false, IsStreaming: false);
            case DictationEngineChoice.Offline:
                return new(null, DictationEngineChoice.Offline.DisplayName(), IsLocal: false, IsReady: true, HearsFrench: true, IsStreaming: false);
            default:
                // Un service en ligne : sa clé ou son compte ne se vérifient pas ici, l’essai n’est donc pas proposé avec lui.
                return new(null, settings.Engine.DisplayName(), IsLocal: false, IsReady: false, HearsFrench: true, IsStreaming: false);
        }
    }

    public async Task<VoiceHardwareAdvice?> AssessAsync(string id, CancellationToken cancellationToken)
    {
        if (CatalogModels.FindStt(id) is not { Gguf: { } spec } model) return null;
        IReadOnlyList<TranscribeCppDevice>? devices = null;
        if (TranscribeCppEngine.Shared is { } engine && TranscribeCppCatalog.UnavailableReason(model) is null)
        {
            try { devices = (await engine.InfoAsync(cancellationToken).ConfigureAwait(false)).Devices; }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                AppLog.Write($"onboarding: engine devices unreadable ({error.GetType().Name})");
            }
        }
        long freeDisk = 0;
        try { freeDisk = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(ModelsFolder))!).AvailableFreeSpace; }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException) { }
        var pc = HardwareSnapshot.From(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, devices, freeDisk);
        return VoiceHardware.Advise(spec, pc, PartialBytes(id), engineKnown: devices is not null);
    }

    public long PartialBytes(string id) =>
        CatalogModels.FindStt(id) is { Gguf: { } spec } model ? GgufDownload.PartialBytes(spec.File, model.Package.ModelFolder) : 0;

    private static OnboardingVoiceModel Describe(VoiceModelInfo info, OnboardingModelRole role, string detail, long bytes, bool needsAvx2,
        DownloadableVoiceModel? model, bool isSelected)
    {
        var state = model?.State;
        var (phase, progress, error) = state switch
        {
            null => (OnboardingModelPhase.NotInstalled, 0.0, (string?)"Gestionnaire de modèles indisponible."),
            ModelInstallState.InstalledState => (OnboardingModelPhase.Installed, 1.0, null),
            ModelInstallState.DownloadingState downloading => (OnboardingModelPhase.Downloading, downloading.Fraction, null),
            ModelInstallState.UnpackingState => (OnboardingModelPhase.Unpacking, 1.0, null),
            ModelInstallState.FailedState failed => (OnboardingModelPhase.Failed, 0.0, failed.Message),
            _ => (OnboardingModelPhase.NotInstalled, 0.0, null),
        };
        return new(info.Id, info.Name, role, detail, info.Size, bytes, needsAvx2, model?.IsModelInstalled == true, isSelected, phase, progress, error);
    }

    public void Download(string id)
    {
        Observe();
        if (Find(id) is not { } model) return;
        lock (selectWhenInstalled) selectWhenInstalled.Add(id);
        model.Download();
    }

    public void Cancel(string id)
    {
        Forget(id);
        Find(id)?.CancelDownload();
    }

    public void Select(string id)
    {
        if (runtime is null) return;
        if (id == VoiceModelCatalog.Pocket.Info.Id) runtime.SelectVoice(VoiceModelCatalog.Pocket);
        else if (CatalogModels.FindStt(id) is { } recognizer) runtime.SelectRecognizer(recognizer, settings);
        Changed?.Invoke();
    }

    private DownloadableVoiceModel? Find(string id) => Models().FirstOrDefault(model => model.Info.Id == id);

    public void Dispose()
    {
        lock (observed)
        {
            foreach (var model in observed) model.PropertyChanged -= OnModelChanged;
            observed.Clear();
        }
    }
}
