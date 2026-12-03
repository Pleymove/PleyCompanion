// The helper processes for Kokoro and Parakeet (KokoroHelper.swift, ParakeetEngine.swift's
// ParakeetHelper, KokoroEngine.swift): OpenClicky.exe started with a flag, caught in Program.Main
// before any UI exists. One JSON line each way over stdin/stdout (SherpaHelperProtocol); the
// helper ends when the app closes its stdin, or after 180 s without a request (the app ends it
// sooner itself; this is so an orphan never lingers).
//
// The engines run on sherpa-onnx's .NET API (org.k2fsa.sherpa.onnx 1.13.8, the same version the
// Mac embeds), configured as the Mac configures the C API.

using System.IO;
using System.Text;
using OpenClicky.Core.Speech;
using SherpaOnnx;

namespace OpenClicky.Windows.Speech;

public static class SherpaHelperMain
{
    public const string ParakeetFlag = ParakeetDictation.HelperFlag;
    public const string MoonshineFlag = MoonshineDictation.HelperFlag;

    /// <summary>How long a helper waits for a request before it ends on its own.</summary>
    public static readonly TimeSpan IdleExit = TimeSpan.FromSeconds(180);

    public static bool IsHelperInvocation(string[] args) => args.Any(argument => argument is ParakeetFlag or MoonshineFlag)
        || VoiceModelCatalog.Synthesis.Any(model => args.Contains(model.HelperFlag));

    /// <summary>Runs the helper named in <paramref name="args"/> until stdin closes; returns the exit code.</summary>
    public static int Run(string[] args)
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };
        var idleInput = new IdleExitReader(input, IdleExit);
        if (VoiceModelCatalog.Synthesis.FirstOrDefault(model => args.Contains(model.HelperFlag)) is { } ttsModel)
        {
            using var engine = new OfflineTtsHelperEngine(ttsModel);
            SherpaHelperProtocol.Run<KokoroEngineRequest, KokoroHelperReply>(idleInput, output, request => new KokoroHelperReply(Convert.ToBase64String(engine.Generate(request))));
            return 0;
        }
        // Every downloadable recognition model (Parakeet, Whisper, Canary, Moonshine Base) runs behind the Parakeet flag, one
        // helper per model: the request names the model, so the helper builds the right engine.
        var model = args.Contains(ParakeetFlag) ? OfflineRecognizerModel.Downloadable
            : args.Contains(MoonshineFlag) ? OfflineRecognizerModel.Moonshine
            : null;
        if (model is not null)
        {
            using var engine = new OfflineRecognizerHelperEngine(model);
            SherpaHelperProtocol.Run<ParakeetEngineRequest, ParakeetEngineReply>(idleInput, output, engine.Transcribe);
            return 0;
        }
        return 2;
    }

    /// <summary>Workers for the engines: min(4, max(1, cores − 1)).</summary>
    internal static int ThreadCount => Math.Min(4, Math.Max(1, Environment.ProcessorCount - 1));

    /// <summary>A reader whose ReadLine gives up (returns null, ending the helper) after a quiet spell.</summary>
    private sealed class IdleExitReader(TextReader inner, TimeSpan idleLimit) : TextReader
    {
        public override string? ReadLine()
        {
            var read = Task.Run(inner.ReadLine);
            return read.Wait(idleLimit) ? read.Result : null;
        }
    }
}

/// <summary>Sherpa's offline synthesizer, used only inside the helper.</summary>
internal sealed class OfflineTtsHelperEngine(LocalTtsModel model) : IDisposable
{
    private OfflineTts? tts;
    private string? loadedLanguageHint;
    private string? loadedModelFolder;

    /// <summary>The text spoken, as WAV bytes; loads the model first if it isn't (about 0.8 s).</summary>
    public byte[] Generate(KokoroEngineRequest request)
    {
        // Supertonic takes the language with each request (Extra["lang"]): a new language does not reload it.
        var languageChanged = loadedLanguageHint != request.LanguageHint && !IsSupertonic;
        if (tts is null || languageChanged || loadedModelFolder != request.ModelFolder)
        {
            tts?.Dispose();
            tts = null;
            var startedAt = DateTime.UtcNow;
            // sherpa-onnx hands back a dead engine rather than an error for missing files.
            if (!model.Package.HasRequiredFiles(request.ModelFolder)) throw new KokoroException(KokoroException.ModelNotLoadedMessage);
            try
            {
                tts = new OfflineTts(Config(request));
            }
            catch (Exception)
            {
                throw new KokoroException(KokoroException.ModelNotLoadedMessage);
            }
            loadedLanguageHint = request.LanguageHint;
            loadedModelFolder = request.ModelFolder;
            Console.Error.WriteLine($"{model.Info.Id}: model loaded in {(DateTime.UtcNow - startedAt).TotalSeconds:0.0} s");
        }
        var audio = IsSupertonic ? GenerateSupertonic(tts, request) : tts.Generate(request.Text, 1.0f, request.SpeakerId);
        try
        {
            var samples = audio.Samples;
            if (samples is null || samples.Length == 0) throw new KokoroException(KokoroException.NothingGeneratedMessage);
            return KokoroEngine.Wav(samples, audio.SampleRate);
        }
        finally
        {
            audio.Dispose();
        }
    }

    private bool IsSupertonic => model.Info.Id == SupertonicVoice.Id;

    /// <summary>Supertonic 3: the preset and the language go with each request (sherpa-onnx's generation config).</summary>
    private static OfflineTtsGeneratedAudio GenerateSupertonic(OfflineTts tts, KokoroEngineRequest request)
    {
        var generation = new OfflineTtsGenerationConfig { Sid = request.SpeakerId, Speed = 1.0f, SilenceScale = 0.2f };
        generation.Extra["lang"] = SupertonicVoice.LanguageHint(request.LanguageHint);
        return tts.GenerateWithConfig(request.Text, generation, (_, _, _, _) => 1);
    }

    private OfflineTtsConfig Config(KokoroEngineRequest request)
    {
        var folder = request.ModelFolder;
        var config = new OfflineTtsConfig();
        if (IsSupertonic)
        {
            string At(int index) => Path.Combine(folder, SupertonicVoice.Files[index]);
            config.Model.Supertonic.DurationPredictor = At(0);
            config.Model.Supertonic.TextEncoder = At(1);
            config.Model.Supertonic.VectorEstimator = At(2);
            config.Model.Supertonic.Vocoder = At(3);
            config.Model.Supertonic.TtsJson = At(4);
            config.Model.Supertonic.UnicodeIndexer = At(5);
            config.Model.Supertonic.VoiceStyle = At(6);
        }
        else if (model.VitsModelFile is { } vitsModel)
        {
            config.Model.Vits.Model = Path.Combine(folder, vitsModel);
            config.Model.Vits.Tokens = Path.Combine(folder, "tokens.txt");
            config.Model.Vits.DataDir = Path.Combine(folder, "espeak-ng-data");
        }
        else
        {
            config.Model.Kokoro.Model = Path.Combine(folder, "model.onnx");
            config.Model.Kokoro.Voices = Path.Combine(folder, "voices.bin");
            config.Model.Kokoro.Tokens = Path.Combine(folder, "tokens.txt");
            config.Model.Kokoro.DataDir = Path.Combine(folder, "espeak-ng-data");
            config.Model.Kokoro.DictDir = Path.Combine(folder, "dict");
            config.Model.Kokoro.LengthScale = 1.0f;
            if (request.LanguageHint is "en-us" or "zh")
            {
                config.Model.Kokoro.Lexicon = string.Join(",", new[] { "lexicon-us-en.txt", "lexicon-zh.txt" }
                    .Select(name => Path.Combine(folder, name)));
            }
            else
            {
                config.Model.Kokoro.Lang = request.LanguageHint;
            }
        }
        config.Model.NumThreads = SherpaHelperMain.ThreadCount;
        config.Model.Provider = "cpu";
        config.MaxNumSentences = 1;
        config.SilenceScale = 0.2f;
        return config;
    }

    public void Dispose() => tts?.Dispose();
}

/// <summary>A model sherpa-onnx's OfflineRecognizer runs in a helper: its log name, the check that its
/// files are there, and its configuration for a model folder, for the request's model and language.</summary>
internal sealed record OfflineRecognizerModel(Func<ParakeetEngineRequest, LocalSttModel> Resolve, Func<string, bool>? FixedCheck = null)
{
    /// <summary>The downloadable models (VoiceModelCatalog.Recognition), picked by the request's model id; a model the
    /// downloaded catalog added comes with its engine and file names (checked by CatalogBindings); a request without an
    /// id (an older app talking to this helper) is Parakeet V3's transducer, as before.</summary>
    public static readonly OfflineRecognizerModel Downloadable = new(request =>
        VoiceModelCatalog.Recognition.FirstOrDefault(model => model.Info.Id == request.ModelId)
            ?? OpenClicky.Core.Speech.Catalog.CatalogBindings.FromHelperRequest(request)
            ?? VoiceModelCatalog.ParakeetV3);

    /// <summary>Useful Sensors' Moonshine tiny (English, int8), the model that ships inside the app.</summary>
    public static readonly OfflineRecognizerModel Moonshine = new(_ => BundledMoonshine, MoonshineDictation.IsInstalledIn);

    private static readonly LocalSttModel BundledMoonshine = VoiceModelCatalog.ParakeetV3 with
    {
        Info = VoiceModelCatalog.Moonshine,
        Engine = LocalSttEngine.Moonshine,
        Files = LocalSttFiles.For(LocalSttEngine.Moonshine),
    };

    public bool IsInstalledIn(LocalSttModel model, string modelFolder) =>
        FixedCheck?.Invoke(modelFolder) ?? model.Package.HasRequiredFiles(modelFolder);

    /// <summary>sherpa-onnx's configuration for <paramref name="model"/>'s files in <paramref name="modelFolder"/>.</summary>
    public static OfflineRecognizerConfig Config(LocalSttModel model, string modelFolder, string? language)
    {
        var config = BaseConfig();
        string At(int index) => Path.Combine(modelFolder, model.Files[index]);
        switch (model.Engine)
        {
            case LocalSttEngine.Whisper:
                config.ModelConfig.Whisper.Encoder = At(0);
                config.ModelConfig.Whisper.Decoder = At(1);
                config.ModelConfig.Tokens = At(2);
                // Empty: Whisper detects the language from the first seconds.
                config.ModelConfig.Whisper.Language = language ?? "";
                config.ModelConfig.Whisper.Task = "transcribe";
                break;
            case LocalSttEngine.Canary:
                config.ModelConfig.Canary.Encoder = At(0);
                config.ModelConfig.Canary.Decoder = At(1);
                config.ModelConfig.Tokens = At(2);
                config.ModelConfig.Canary.SrcLang = language ?? "en";
                config.ModelConfig.Canary.TgtLang = language ?? "en";
                config.ModelConfig.Canary.UsePnc = 1;
                break;
            case LocalSttEngine.Moonshine:
                config.ModelConfig.Moonshine.Preprocessor = At(0);
                config.ModelConfig.Moonshine.Encoder = At(1);
                config.ModelConfig.Moonshine.UncachedDecoder = At(2);
                config.ModelConfig.Moonshine.CachedDecoder = At(3);
                config.ModelConfig.Tokens = At(4);
                break;
            default:
                // NVIDIA's Parakeet TDT (int8), a transducer (ParakeetEngine.swift).
                config.ModelConfig.Transducer.Encoder = At(0);
                config.ModelConfig.Transducer.Decoder = At(1);
                config.ModelConfig.Transducer.Joiner = At(2);
                config.ModelConfig.Tokens = At(3);
                config.ModelConfig.ModelType = "nemo_transducer";
                break;
        }
        return config;
    }

    private static OfflineRecognizerConfig BaseConfig()
    {
        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = ParakeetEngine.SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.NumThreads = SherpaHelperMain.ThreadCount;
        config.ModelConfig.Provider = "cpu";
        config.DecodingMethod = "greedy_search";
        return config;
    }
}

/// <summary>A dictation model through sherpa-onnx's OfflineRecognizer: the whole take decoded at once.</summary>
internal sealed class OfflineRecognizerHelperEngine(OfflineRecognizerModel engines) : IDisposable
{
    private OfflineRecognizer? recognizer;
    /// <summary>What the loaded recognizer was built for: a different model, folder or language builds it again
    /// (Whisper and Canary take the language when they load; it changes only when the person changes it).</summary>
    private (string Id, string Folder, string? Language)? loaded;

    /// <summary>The words in the request's audio; loads the model first if it isn't. An empty request only
    /// loads it (the warm-up when the dictation key goes down).</summary>
    public ParakeetEngineReply Transcribe(ParakeetEngineRequest request)
    {
        var model = engines.Resolve(request);
        var wanted = (model.Info.Id, request.ModelFolder, request.Language);
        if (recognizer is null || loaded != wanted)
        {
            recognizer?.Dispose();
            recognizer = null;
            loaded = null;
            var startedAt = DateTime.UtcNow;
            if (!engines.IsInstalledIn(model, request.ModelFolder)) throw new ParakeetException(ParakeetException.ModelNotLoadedMessage);
            try
            {
                recognizer = new OfflineRecognizer(OfflineRecognizerModel.Config(model, request.ModelFolder, request.Language));
            }
            catch (Exception)
            {
                throw new ParakeetException(ParakeetException.ModelNotLoadedMessage);
            }
            loaded = wanted;
            Console.Error.WriteLine($"{model.Info.Id}: model loaded in {(DateTime.UtcNow - startedAt).TotalSeconds:0.0} s");
        }
        byte[] pcm16;
        try { pcm16 = Convert.FromBase64String(request.Pcm16Base64); }
        catch (FormatException) { throw new ParakeetException(ParakeetException.UnreadableAudioMessage); }
        var samples = ParakeetEngine.FloatSamples(pcm16);
        if (samples.Length == 0) return new ParakeetEngineReply("");
        using var stream = recognizer.CreateStream();
        stream.AcceptWaveform(ParakeetEngine.SampleRate, samples);
        recognizer.Decode(stream);
        return new ParakeetEngineReply((stream.Result?.Text ?? "").Trim());
    }

    public void Dispose() => recognizer?.Dispose();
}
