using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Speech;

/// <summary>One lazily loaded helper per installed model, reused by every consumer.</summary>
public sealed class VoiceModelRuntime(IProcessRunner processes, string executablePath, IMainThread? mainThread)
{
    public static VoiceModelRuntime? Shared { get; set; }

    // By id: a model the downloaded catalog adds gets its recognizer on first use (Catalog/CatalogModels).
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ParakeetDictation> recognition = new(
        VoiceModelCatalog.Recognition.Select(model =>
            KeyValuePair.Create(model.Info.Id, WatchInstall(new ParakeetDictation(model, processes, executablePath, mainThread)))), StringComparer.Ordinal);

    private readonly IReadOnlyDictionary<SpeechVoiceChoice, LocalSpeechVoice> synthesis =
        VoiceModelCatalog.Synthesis.ToDictionary(model => model.Choice, model => model.Choice == SpeechVoiceChoice.Kokoro
            ? new KokoroVoice(processes, executablePath, mainThread)
            : model.Choice == SpeechVoiceChoice.Pocket ? new PocketVoice(processes, executablePath, mainThread)
            : new LocalSpeechVoice(model, processes, executablePath, mainThread));

    public ParakeetDictation? FindRecognizer(LocalSttModel model) =>
        recognition.GetOrAdd(model.Info.Id, _ => WatchInstall(new ParakeetDictation(model, processes, executablePath, mainThread)));

    /// <summary>
    /// Un modèle de reconnaissance vient de s’installer, de disparaître ou d’être relu (fin d’un téléchargement, d’une
    /// suppression) : les suggestions de configuration et la ligne de raccourcis du menu se mettent à jour (Mission G).
    /// Les étapes intermédiaires (téléchargement, décompression, suppression en cours) ne le déclenchent pas.
    /// </summary>
    public static event Action<DownloadableVoiceModel>? RecognitionInstallChanged;

    internal static T WatchInstall<T>(T model) where T : DownloadableVoiceModel
    {
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(DownloadableVoiceModel.State) && !model.State.IsBusy) RecognitionInstallChanged?.Invoke(model);
        };
        return model;
    }

    /// <summary>The recognizer of a model id, built-in or from the catalog; null when no runnable model has that id.</summary>
    public ParakeetDictation? FindRecognizer(string id) =>
        recognition.TryGetValue(id, out var known) ? known
        : Catalog.CatalogModels.FindStt(id) is { } model ? FindRecognizer(model) : null;

    public LocalSpeechVoice? FindVoice(SpeechVoiceChoice voice) => synthesis.GetValueOrDefault(voice);

    public void SelectRecognizer(LocalSttModel model, DictationSettings settings)
    {
        if (FindRecognizer(model) is not { IsModelInstalled: true } next) return;
        var previous = ParakeetDictation.Current;
        OpenClickyConfiguration.Update(shell =>
        {
            shell.ParakeetModel = model == VoiceModelCatalog.ParakeetV3 ? null : model.Info.Id;
            shell.TranscriptionProvider = "parakeet";
        });
        settings.Engine = DictationEngineChoice.Parakeet;
        if (previous is not null && previous != next) _ = previous.UnloadAsync();
    }

    public async Task RemoveRecognizerAsync(LocalSttModel model)
    {
        if (FindRecognizer(model) is not { } recognizer) return;
        await recognizer.RemoveAsync();
        if (recognizer.IsModelInstalled || ParakeetDictation.SelectedModel != model) return;
        var fallback = Catalog.CatalogModels.AllStt().FirstOrDefault(candidate => FindRecognizer(candidate)?.IsModelInstalled == true);
        if (fallback is null) return;
        OpenClickyConfiguration.Update(shell => shell.ParakeetModel =
            fallback == VoiceModelCatalog.ParakeetV3 ? null : fallback.Info.Id);
    }

    public void SelectMoonshine(DictationSettings settings)
    {
        if (!MoonshineFacts.IsInstalled) return;
        OpenClickyConfiguration.Update(shell => shell.TranscriptionProvider = "moonshine");
        settings.Engine = DictationEngineChoice.Moonshine;
        _ = ParakeetDictation.Current?.UnloadAsync();
    }

    public void SelectVoice(LocalTtsModel model)
    {
        if (FindVoice(model.Choice)?.IsModelInstalled != true || model.SpeakerFor(ReplyLanguage.CurrentCode, null) is null) return;
        var previous = FindVoice(SpeechVoiceChoices.Current());
        OpenClickyConfiguration.Update(shell => shell.SpeechVoice = model.Choice.StoredValue());
        if (previous is not null && previous.Model != model) _ = previous.UnloadAsync();
    }

    public IEnumerable<DownloadableVoiceModel> Models => recognition.Values.Cast<DownloadableVoiceModel>().Concat(synthesis.Values);

    /// <summary>Frees every engine (before the models folder moves).</summary>
    public async Task UnloadAllAsync()
    {
        foreach (var model in Models.ToList()) await model.UnloadAsync().ConfigureAwait(false);
    }

    /// <summary>Whether a download, an unpack or a removal is running (the models folder cannot move meanwhile).</summary>
    public bool AnyBusy => Models.Any(model => model.State.IsBusy);

    /// <summary>Reads again which models are on disk (after the models folder moved).</summary>
    public void RefreshInstalledStates()
    {
        foreach (var model in Models.ToList()) model.RefreshInstalledState();
    }

    public void UnloadForMemoryPressure()
    {
        foreach (var model in Models) model.UnloadForMemoryPressure();
    }
}
