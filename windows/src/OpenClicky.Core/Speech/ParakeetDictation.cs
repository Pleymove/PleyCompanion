using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech.Transcribe;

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
        return DictationEngineResolver.ParakeetUnavailableReason(installed, language, model)
            ?? (model.Engine == LocalSttEngine.TranscribeCpp ? TranscribeCppCatalog.UnavailableReason(model) : null);
    }

    public ParakeetDictation(IProcessRunner processes, string executablePath, IMainThread? mainThread = null)
        : this(VoiceModelCatalog.ParakeetV3, processes, executablePath, mainThread) { }

    public ParakeetDictation(LocalSttModel model, IProcessRunner processes, string executablePath, IMainThread? mainThread)
        : base(model.Info, model.Package, HelperFlag, processes, executablePath, mainThread) => Model = model;

    /// <summary>Loads the model ahead of a dictation take, in the stored dictation language.</summary>
    public void PrepareForTake() => PrepareForTake(DictationSettings.StoredLanguage().BareCode);

    /// <summary>Loads the model ahead of a take heard in <paramref name="language"/> (null: auto-detect). Whisper and Canary
    /// load for one language, so warming up in another would load the model twice (Codex review of #65).</summary>
    public void PrepareForTake(string? language)
    {
        UnloadedForMemoryPressure = false;
        // transcribe.cpp models (Voxtral) run in their own engine, which keeps the model loaded between takes.
        if (Model.Engine == LocalSttEngine.TranscribeCpp)
        {
            if (IsModelInstalled) TranscribeCppEngine.Shared?.Prepare(TranscribeCppCatalog.FileOf(Model));
            return;
        }
        WarmUp(() => TranscribeAsync([], language));
    }

    /// <summary>Loads the model, or keeps it loaded past the helper's quiet spell (DictationKeepReady "always"), in the
    /// language of the last take, so keeping it ready never reloads it for another language.</summary>
    public void KeepReady()
    {
        if (UnloadedForMemoryPressure) return;
        if (Model.Engine == LocalSttEngine.TranscribeCpp)
        {
            if (IsModelInstalled) TranscribeCppEngine.Shared?.KeepReady(TranscribeCppCatalog.FileOf(Model));
            return;
        }
        var language = lastHeard is { } heard ? heard.Code : DictationSettings.StoredLanguage().BareCode;
        KeepEngineLoaded(() => TranscribeAsync([], language));
    }

    private sealed record HeardLanguage(string? Code);

    /// <summary>The language of the last request (null inside: auto-detect); null until the first one.</summary>
    private volatile HeardLanguage? lastHeard;

    /// <summary>The catalog entry this instance runs (its engine, files and languages).</summary>
    public LocalSttModel Model { get; }

    /// <summary>Decode 16 kHz mono PCM16 audio.</summary>
    public Task<string> TranscribeAsync(byte[] pcm16, CancellationToken cancellationToken = default) =>
        TranscribeAsync(pcm16, DictationSettings.StoredLanguage().BareCode, cancellationToken);

    /// <summary>Decode 16 kHz mono PCM16 audio heard in <paramref name="language"/> (null: auto-detect). Whisper and Canary
    /// use it; Canary, which cannot detect the language, falls back to the assistant's.</summary>
    public async Task<string> TranscribeAsync(byte[] pcm16, string? language, CancellationToken cancellationToken = default)
    {
        lastHeard = new HeardLanguage(language);
        if (Model.Engine == LocalSttEngine.TranscribeCpp)
        {
            if (!IsModelInstalled) throw new ParakeetException(ParakeetException.NotInstalledMessage);
            return await TranscribeCppCatalog.TranscribeAsync(Model, pcm16, language, cancellationToken).ConfigureAwait(false);
        }
        var builtIn = VoiceModelCatalog.IsBuiltIn(Model);
        var request = new ParakeetEngineRequest(Convert.ToBase64String(pcm16), Package.ModelFolder, Model.Info.Id,
            Model.LanguageHint(language, ReplyLanguage.CurrentCode),
            Engine: builtIn ? null : Model.Engine.ToString(),
            Files: builtIn ? null : Model.Files);
        var reply = await RunAsync<ParakeetEngineRequest, ParakeetEngineReply>(request,
            new ParakeetException(ParakeetException.NotInstalledMessage), cancellationToken).ConfigureAwait(false);
        return reply.Text;
    }

    /// <summary>A transcribe.cpp model leaves memory with its engine's helper (removal, low memory).</summary>
    protected override async Task UnloadEnginesAsync()
    {
        if (Model.Engine == LocalSttEngine.TranscribeCpp)
        {
            if (TranscribeCppEngine.Shared is { } engine && engine.LoadedModelPath == TranscribeCppCatalog.FileOf(Model).Path)
                await engine.UnloadAsync().ConfigureAwait(false);
            return;
        }
        await base.UnloadEnginesAsync().ConfigureAwait(false);
    }
}
