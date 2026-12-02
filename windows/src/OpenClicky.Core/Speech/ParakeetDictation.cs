using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Speech;

/// <summary>A Parakeet TDT model shared by dictation, the assistant and the microphone test.</summary>
public sealed class ParakeetDictation : DownloadableVoiceModel
{
    public static ParakeetDictation? Shared { get; set; }
    public const string HelperFlag = "--openclicky-parakeet-helper";

    public static ModelDownload ModelDownload => VoiceModelCatalog.ParakeetV3.Package.Download;
    public const string DownloadSizeText = ParakeetFacts.DownloadSizeText;
    public static IReadOnlySet<string> LanguageCodes => ParakeetFacts.LanguageCodes;
    public static bool Hears(string? language) => ParakeetFacts.Hears(language);

    /// <summary>Whether the selected model hears <paramref name="language"/>.</summary>
    public static bool SelectedModelHears(string? language) => SelectedModel.Hears(language);
    public static bool IsInstalled => ParakeetFacts.IsInstalled;
    public static bool IsInstalledIn(string folder) => ParakeetFacts.IsInstalledIn(folder);

    public static LocalSttModel SelectedModel => VoiceModelCatalog.SelectedParakeet(OpenClickyConfiguration.Settings.ParakeetModel);

    public static ParakeetDictation? Current => VoiceModelRuntime.Shared?.FindRecognizer(SelectedModel) ?? Shared;

    public static string? UnavailableReason(string? language)
    {
        var model = SelectedModel;
        var installed = VoiceModelRuntime.Shared?.FindRecognizer(model)?.IsModelInstalled
            ?? (model == VoiceModelCatalog.ParakeetV3 && ParakeetFacts.IsInstalled);
        return DictationEngineResolver.ParakeetUnavailableReason(installed, language, model);
    }

    public ParakeetDictation(IProcessRunner processes, string executablePath, IMainThread? mainThread = null)
        : this(VoiceModelCatalog.ParakeetV3, processes, executablePath, mainThread) { }

    public ParakeetDictation(LocalSttModel model, IProcessRunner processes, string executablePath, IMainThread? mainThread)
        : base(model.Info, model.Package, HelperFlag, processes, executablePath, mainThread) => Model = model;

    public void PrepareForTake()
    {
        UnloadedForMemoryPressure = false;
        WarmUp(() => TranscribeAsync([]));
    }

    /// <summary>Loads the model, or keeps it loaded past the helper's quiet spell (DictationKeepReady "always").</summary>
    public void KeepReady()
    {
        if (UnloadedForMemoryPressure) return;
        KeepEngineLoaded(() => TranscribeAsync([]));
    }

    /// <summary>The catalog entry this instance runs (its engine, files and languages).</summary>
    public LocalSttModel Model { get; }

    /// <summary>Decode 16 kHz mono PCM16 audio.</summary>
    public Task<string> TranscribeAsync(byte[] pcm16, CancellationToken cancellationToken = default) =>
        TranscribeAsync(pcm16, DictationSettings.StoredLanguage().BareCode, cancellationToken);

    /// <summary>Decode 16 kHz mono PCM16 audio heard in <paramref name="language"/> (null: auto-detect). Whisper and Canary
    /// use it; Canary, which cannot detect the language, falls back to the assistant's.</summary>
    public async Task<string> TranscribeAsync(byte[] pcm16, string? language, CancellationToken cancellationToken = default)
    {
        var request = new ParakeetEngineRequest(Convert.ToBase64String(pcm16), Package.ModelFolder, Model.Info.Id,
            Model.LanguageHint(language, ReplyLanguage.CurrentCode));
        var reply = await RunAsync<ParakeetEngineRequest, ParakeetEngineReply>(request,
            new ParakeetException(ParakeetException.NotInstalledMessage), cancellationToken).ConfigureAwait(false);
        return reply.Text;
    }
}
