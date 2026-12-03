// Les modèles vocaux tels que l’accueil les montre : Parakeet Ultra (dictée) et Pocket TTS Estelle (voix), les deux
// recommandés pour le français. L’accueil ne télécharge rien sans un clic de la personne.
//
// L’interface isole l’accueil du gestionnaire de modèles : le catalogue dynamique (fil « Créer le catalogue vocal
// dynamique ») pourra fournir sa propre implémentation sans toucher à l’accueil. CatalogOnboardingVoiceModels
// s’appuie aujourd’hui sur VoiceModelCatalog et VoiceModelRuntime.

using System.ComponentModel;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Speech;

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
    string? Error);

public interface IOnboardingVoiceModels
{
    /// <summary>Un modèle a changé d’état (progression, fin, échec). Peut arriver sur n’importe quel fil.</summary>
    event Action? Changed;

    /// <summary>Les modèles recommandés pour le français, dictée d’abord.</summary>
    IReadOnlyList<OnboardingVoiceModel> Recommended();

    void Download(string id);

    void Cancel(string id);

    /// <summary>En fait le modèle utilisé (dictée ou voix des réponses). Sans effet s’il n’est pas installé.</summary>
    void Select(string id);

    /// <summary>Le dossier des modèles, affiché dans l’étape.</summary>
    string ModelsFolder { get; }
}

/// <summary>L’implémentation actuelle, sur VoiceModelCatalog et VoiceModelRuntime.Shared.</summary>
public sealed class CatalogOnboardingVoiceModels : IOnboardingVoiceModels, IDisposable
{
    /// <summary>Taille approximative des téléchargements, pour le calcul de place (les libellés du catalogue sont affichés tels quels).</summary>
    private const long ParakeetUltraBytes = 487_000_000;
    private const long EstelleBytes = 250_000_000;

    private readonly VoiceModelRuntime? runtime;
    private readonly DictationSettings settings;
    private readonly List<DownloadableVoiceModel> observed = [];

    public CatalogOnboardingVoiceModels(VoiceModelRuntime? runtime, DictationSettings settings)
    {
        this.runtime = runtime;
        this.settings = settings;
        foreach (var model in Models())
        {
            model.PropertyChanged += OnModelChanged;
            observed.Add(model);
        }
    }

    public event Action? Changed;

    public string ModelsFolder => Configuration.OpenClickyPaths.ModelsDirectory;

    private IEnumerable<DownloadableVoiceModel> Models()
    {
        if (runtime?.FindRecognizer(VoiceModelCatalog.ParakeetUltra) is { } parakeet) yield return parakeet;
        if (runtime?.FindVoice(VoiceModelCatalog.Pocket.Choice) is { } estelle) yield return estelle;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName == nameof(DownloadableVoiceModel.State)) Changed?.Invoke();
    }

    public IReadOnlyList<OnboardingVoiceModel> Recommended()
    {
        var parakeet = VoiceModelCatalog.ParakeetUltra;
        var estelle = VoiceModelCatalog.Pocket;
        var parakeetRuntime = runtime?.FindRecognizer(parakeet);
        var estelleRuntime = runtime?.FindVoice(estelle.Choice);
        return
        [
            Describe(parakeet.Info, OnboardingModelRole.Dictation, "Dictée et écoute de l’assistant, en local", ParakeetUltraBytes, needsAvx2: false,
                parakeetRuntime, isSelected: parakeetRuntime is { IsModelInstalled: true } && settings.Engine == DictationEngineChoice.Parakeet
                    && ParakeetDictation.SelectedModel == parakeet),
            Describe(estelle.Info, OnboardingModelRole.Voice, "Voix naturelle française des réponses, en local", EstelleBytes, needsAvx2: true,
                estelleRuntime, isSelected: SpeechVoiceChoices.Current() == estelle.Choice),
        ];
    }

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

    public void Download(string id) => Find(id)?.Download();

    public void Cancel(string id) => Find(id)?.CancelDownload();

    public void Select(string id)
    {
        if (runtime is null) return;
        if (id == VoiceModelCatalog.ParakeetUltra.Info.Id) runtime.SelectRecognizer(VoiceModelCatalog.ParakeetUltra, settings);
        else if (id == VoiceModelCatalog.Pocket.Info.Id) runtime.SelectVoice(VoiceModelCatalog.Pocket);
        Changed?.Invoke();
    }

    private DownloadableVoiceModel? Find(string id) => Models().FirstOrDefault(model => model.Info.Id == id);

    public void Dispose()
    {
        foreach (var model in observed) model.PropertyChanged -= OnModelChanged;
        observed.Clear();
    }
}
