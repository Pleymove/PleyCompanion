// The wider choice of local models (0.14): Whisper, Canary, Parakeet V2 and Moonshine Base for recognition, five more Piper
// voices for speech. The catalog's contracts (folders, downloads, languages), the engine's language, and how a picked voice
// resolves.

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech;

public class VoiceModelChoiceTests
{
    private static readonly string[] NewPiperIds = ["piper-tom", "piper-gilles", "piper-miro", "piper-upmc", "piper-lessac"];

    private static IEnumerable<VoiceModelPackage> AllPackages =>
        VoiceModelCatalog.Recognition.Select(model => model.Package).Concat(VoiceModelCatalog.Synthesis.Select(model => model.Package));

    [Fact]
    public void TheManagerOffersMoreRecognitionModelsAndKeepsTheExistingOnes()
    {
        var ids = VoiceModelCatalog.Recognition.Select(model => model.Info.Id).ToList();
        Assert.Equal(["parakeet-v3", "parakeet-ultra", "canary-180m-flash", "whisper-turbo", "whisper-small", "whisper-base",
            "whisper-tiny", "parakeet-v2-en", "moonshine-base-en",
            "voxtral-mini-4b-realtime-2602-gguf--q5-k-m", "voxtral-mini-4b-realtime-2602-gguf--q4-k-m", "voxtral-small-24b-2507-gguf--q4-k-m"], ids);
        // Parakeet V3 stays the default and Ultra the recommended one (Pierre's setup).
        Assert.Same(VoiceModelCatalog.ParakeetV3, VoiceModelCatalog.SelectedParakeet(null));
        Assert.Same(VoiceModelCatalog.ParakeetV3, VoiceModelCatalog.SelectedParakeet("unknown-model"));
        Assert.Same(VoiceModelCatalog.WhisperSmall, VoiceModelCatalog.SelectedParakeet("whisper-small"));
        Assert.Equal(["parakeet-ultra"], VoiceModelCatalog.Recognition.Where(model => model.Info.IsRecommended).Select(model => model.Info.Id));
    }

    [Fact]
    public void TheManagerOffersMorePiperVoicesAndKeepsTheExistingOnes()
    {
        var ids = VoiceModelCatalog.Synthesis.Select(model => model.Info.Id).ToList();
        Assert.Equal(["kokoro", "piper-siwis", .. NewPiperIds, "pocket-estelle"], ids);
        Assert.Equal(["pocket-estelle"], VoiceModelCatalog.Synthesis.Where(model => model.Info.IsRecommended).Select(model => model.Info.Id));
    }

    [Fact]
    public void EveryModelHasItsOwnIdFolderAndHelper()
    {
        var ids = VoiceModelCatalog.Recognition.Select(model => model.Info.Id)
            .Concat(VoiceModelCatalog.Synthesis.Select(model => model.Info.Id)).Append(VoiceModelCatalog.Moonshine.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        // The settings row is voiceModel.stt.<id>: the page reads the id after the last dot.
        Assert.All(ids, id => Assert.DoesNotContain('.', id));
        // Removing a model deletes its folder: two models must never share one.
        var folders = AllPackages.Select(package => package.StorageFolder).ToList();
        Assert.Equal(folders.Count, folders.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var flags = VoiceModelCatalog.Synthesis.Select(model => model.HelperFlag).ToList();
        Assert.Equal(flags.Count, flags.Distinct().Count());
        Assert.DoesNotContain(ParakeetDictation.HelperFlag, flags);
        var choices = VoiceModelCatalog.Synthesis.Select(model => model.Choice).ToList();
        Assert.Equal(choices.Count, choices.Distinct().Count());
    }

    [Fact]
    public void TheExistingModelsKeepTheirFoldersSoNothingIsDownloadedAgain()
    {
        Assert.Equal("Parakeet", VoiceModelCatalog.ParakeetV3.Package.StorageFolder);
        Assert.Equal("ParakeetUltra", VoiceModelCatalog.ParakeetUltra.Package.StorageFolder);
        Assert.Equal("Kokoro", VoiceModelCatalog.Kokoro.Package.StorageFolder);
        Assert.Equal("PiperSiwis", VoiceModelCatalog.Piper.Package.StorageFolder);
        Assert.Equal("PocketEstelle", VoiceModelCatalog.Pocket.Package.StorageFolder);
        Assert.Equal("--pley-piper-helper", VoiceModelCatalog.Piper.HelperFlag);
        Assert.Equal("fr_FR-siwis-medium.onnx", VoiceModelCatalog.Piper.VitsModelFile);
        // The Parakeet archives still unpack whole, as before.
        Assert.Null(VoiceModelCatalog.ParakeetV3.Package.Download.Members);
        Assert.Null(VoiceModelCatalog.ParakeetUltra.Package.Download.Members);
    }

    [Fact]
    public void EveryDownloadIsPinnedToSherpaOnnxReleasesWithASizeAndHash()
    {
        foreach (var package in AllPackages.Where(package => package.InstallOverride is null))
        {
            var download = package.Download;
            Assert.Equal("https", download.Url.Scheme);
            Assert.Equal("github.com", download.Url.Host);
            Assert.StartsWith("/k2-fsa/sherpa-onnx/releases/download/", download.Url.AbsolutePath);
            Assert.Equal(package.ArchiveFolder + ".tar.bz2", Path.GetFileName(download.Url.AbsolutePath));
            Assert.Matches("^[0-9a-f]{64}$", download.Sha256);
            Assert.InRange(download.Bytes, 50_000_000, 700_000_000);
        }
    }

    [Theory]
    [InlineData("whisper-tiny", "sherpa-onnx-whisper-tiny/tiny-encoder.int8.onnx", "sherpa-onnx-whisper-tiny/tiny-decoder.int8.onnx", "sherpa-onnx-whisper-tiny/tiny-tokens.txt")]
    [InlineData("whisper-turbo", "sherpa-onnx-whisper-turbo/turbo-encoder.int8.onnx", "sherpa-onnx-whisper-turbo/turbo-decoder.int8.onnx", "sherpa-onnx-whisper-turbo/turbo-tokens.txt")]
    [InlineData("canary-180m-flash", "sherpa-onnx-nemo-canary-180m-flash-en-es-de-fr-int8/encoder.int8.onnx", "sherpa-onnx-nemo-canary-180m-flash-en-es-de-fr-int8/decoder.int8.onnx", "sherpa-onnx-nemo-canary-180m-flash-en-es-de-fr-int8/tokens.txt")]
    public void OnlyTheFilesTheEngineReadsAreUnpacked(string id, params string[] members)
    {
        var model = VoiceModelCatalog.SelectedParakeet(id);
        Assert.Equal(members, model.Package.Download.Members);
        var arguments = ModelDownload.TarArguments("model.tar.bz2", "staging", model.Package.Download.Members);
        Assert.Equal(["-xjf", "model.tar.bz2", "-C", "staging", .. members], arguments);
        Assert.Equal(["-xjf", "a.tar.bz2", "-C", "s"], ModelDownload.TarArguments("a.tar.bz2", "s", null));
    }

    [Fact]
    public void EachEngineReadsItsOwnFiles()
    {
        Assert.Equal(LocalSttEngine.NemoTransducer, VoiceModelCatalog.ParakeetUltra.Engine);
        Assert.Equal(ParakeetFacts.ModelFileNames, VoiceModelCatalog.ParakeetV2English.Files);
        Assert.Equal(LocalSttEngine.Whisper, VoiceModelCatalog.WhisperBase.Engine);
        Assert.Equal(["base-encoder.int8.onnx", "base-decoder.int8.onnx", "base-tokens.txt"], VoiceModelCatalog.WhisperBase.Files);
        Assert.Equal(LocalSttEngine.Canary, VoiceModelCatalog.Canary.Engine);
        Assert.Equal(LocalSttEngine.Moonshine, VoiceModelCatalog.MoonshineBase.Engine);
        Assert.Equal(5, VoiceModelCatalog.MoonshineBase.Files.Count);
    }

    [Fact]
    public void AModelIsInstalledOnlyWhenEveryFileItReadsIsThere()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pley-whisper-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var model = VoiceModelCatalog.WhisperTiny;
            Assert.False(model.Package.HasRequiredFiles(folder));
            foreach (var file in model.Files.Take(2)) File.WriteAllText(Path.Combine(folder, file), "x");
            Assert.False(model.Package.HasRequiredFiles(folder));
            File.WriteAllText(Path.Combine(folder, model.Files[2]), "x");
            Assert.True(model.Package.HasRequiredFiles(folder));
            Assert.False(VoiceModelCatalog.WhisperBase.Package.HasRequiredFiles(folder));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void EachModelHearsItsOwnLanguages()
    {
        foreach (var model in VoiceModelCatalog.Recognition) Assert.True(model.Hears(null));
        Assert.True(VoiceModelCatalog.WhisperTurbo.Hears("fr"));
        Assert.True(VoiceModelCatalog.WhisperTurbo.Hears("ja"));
        Assert.False(VoiceModelCatalog.WhisperTurbo.Hears("xx"));
        Assert.True(VoiceModelCatalog.Canary.Hears("fr"));
        Assert.True(VoiceModelCatalog.Canary.Hears("de"));
        Assert.False(VoiceModelCatalog.Canary.Hears("it"));
        Assert.True(VoiceModelCatalog.ParakeetV2English.Hears("en"));
        Assert.False(VoiceModelCatalog.ParakeetV2English.Hears("fr"));
        Assert.False(VoiceModelCatalog.MoonshineBase.Hears("fr"));
        // Parakeet V3 and Ultra keep their 25 languages.
        Assert.True(VoiceModelCatalog.ParakeetUltra.Hears("fr"));
        Assert.False(VoiceModelCatalog.ParakeetUltra.Hears("hi"));
    }

    [Theory]
    [InlineData("whisper-small", null, "fr", null)]       // auto-detect: Whisper finds the language itself
    [InlineData("whisper-small", "fr", "en", "fr")]
    [InlineData("whisper-small", "xx", "fr", null)]       // a language it doesn't know: auto-detect rather than fail to load
    [InlineData("canary-180m-flash", "de", "fr", "de")]
    [InlineData("canary-180m-flash", null, "fr", "fr")]   // Canary can't detect: the assistant's language
    [InlineData("canary-180m-flash", null, "ja", "en")]   // ... or English when it doesn't hear that either
    [InlineData("parakeet-ultra", "fr", "fr", null)]      // the transducers need no language
    [InlineData("moonshine-base-en", "en", "en", null)]
    public void TheEngineIsToldTheLanguageOnlyWhenItUsesIt(string id, string? requested, string? fallback, string? expected) =>
        Assert.Equal(expected, VoiceModelCatalog.SelectedParakeet(id).LanguageHint(requested, fallback));

    [Fact]
    public void AModelThatDoesntHearTheLanguageSaysSoInsteadOfAskingForADownload()
    {
        Assert.Equal(DictationEngineResolver.ParakeetLanguageNotHeardReason,
            DictationEngineResolver.ParakeetUnavailableReason(true, "fr", VoiceModelCatalog.ParakeetV2English));
        Assert.Null(DictationEngineResolver.ParakeetUnavailableReason(true, "ja", VoiceModelCatalog.WhisperBase));
        Assert.Null(DictationEngineResolver.ParakeetUnavailableReason(true, null, VoiceModelCatalog.Canary));
        Assert.Equal("Téléchargez Whisper Base (198 Mio) dans Reconnaissance vocale.",
            DictationEngineResolver.ParakeetUnavailableReason(false, "ja", VoiceModelCatalog.WhisperBase));
        // Parakeet V3, the default, as before.
        Assert.Equal(DictationEngineResolver.ParakeetLanguageNotHeardReason, DictationEngineResolver.ParakeetUnavailableReason(true, "hi"));
    }

    [Fact]
    public void AnOlderRequestWithoutModelOrLanguageStillReads()
    {
        var older = JsonSerializer.Deserialize<ParakeetEngineRequest>("{\"pcm16Base64\":\"\",\"modelFolder\":\"C:\\\\m\"}",
            SherpaHelperProtocol.JsonOptions)!;
        Assert.Null(older.ModelId);
        Assert.Null(older.Language);
        var line = JsonSerializer.Serialize(new ParakeetEngineRequest("", "m", "whisper-base", "fr"), SherpaHelperProtocol.JsonOptions);
        Assert.Contains("\"modelId\":\"whisper-base\"", line);
        Assert.Contains("\"language\":\"fr\"", line);
    }

    [Fact]
    public void ThePiperVoicesSpeakTheirLanguageWithTheirOwnFile()
    {
        foreach (var id in NewPiperIds)
        {
            var model = VoiceModelCatalog.Synthesis.Single(candidate => candidate.Info.Id == id);
            Assert.StartsWith("Piper · ", model.Info.Name);
            Assert.EndsWith(".onnx", model.VitsModelFile);
            Assert.Same(model, VoiceModelCatalog.FindVoice(model.Choice));
            Assert.Equal(id, model.Choice.StoredValue());
            Assert.Equal(model.Choice, SpeechVoiceChoices.FromStored(id));
            Assert.Equal(model.Info.Name, model.Choice.Title());
            Assert.True(SpeechVoiceChoices.IsDownloadedVoice(model.Choice));
        }
        Assert.NotNull(VoiceModelCatalog.PiperTom.SpeakerFor("fr", null));
        Assert.Null(VoiceModelCatalog.PiperTom.SpeakerFor("en", null));
        Assert.NotNull(VoiceModelCatalog.PiperLessac.SpeakerFor("en", null));
        Assert.Null(VoiceModelCatalog.PiperLessac.SpeakerFor("fr", null));
        Assert.Equal("en-us", VoiceModelCatalog.PiperLessac.LanguageHint("en"));
        Assert.False(SpeechVoiceChoices.IsDownloadedVoice(SpeechVoiceChoice.Kokoro));
        Assert.False(SpeechVoiceChoices.IsDownloadedVoice(SpeechVoiceChoice.OpenAI));
    }

    [Fact]
    public void APickedPiperVoiceSpeaksWhenDownloadedElseTheFastestLocalVoice()
    {
        var settings = new OpenClickyShellSettings { SpeechVoice = SpeechVoiceChoice.PiperTom.StoredValue() };
        Assert.Equal(SpeechVoiceChoice.PiperTom, SpeechVoiceChoices.Resolve(settings, false, true, "fr", localModelInstalled: _ => true));
        Assert.Equal(SpeechVoiceChoice.Kokoro, SpeechVoiceChoices.Resolve(settings, false, true, "fr", localModelInstalled: _ => false));
        Assert.Equal(SpeechVoiceChoice.Mac, SpeechVoiceChoices.Resolve(settings, false, false, "fr", localModelInstalled: _ => false));
        Assert.True(SpeechVoiceChoices.CanSpeak(SpeechVoiceChoice.PiperTom, settings, false, false, "fr", _ => true));
        Assert.False(SpeechVoiceChoices.CanSpeak(SpeechVoiceChoice.PiperTom, settings, false, false, "en", _ => true));
        Assert.False(SpeechVoiceChoices.CanSpeak(SpeechVoiceChoice.PiperTom, settings, false, false, "fr", _ => false));

        var english = new OpenClickyShellSettings { SpeechVoice = SpeechVoiceChoice.PiperLessac.StoredValue() };
        Assert.Equal(SpeechVoiceChoice.PiperLessac, SpeechVoiceChoices.Resolve(english, false, true, "en", localModelInstalled: _ => true));
        // In a language it doesn't speak, the picked voice goes on as Automatic (Kokoro speaks French here).
        Assert.Equal(SpeechVoiceChoice.Kokoro, SpeechVoiceChoices.Resolve(english, false, true, "fr", localModelInstalled: _ => true));
    }

    [Fact]
    public void TheVoicePickerListsADownloadedPiperVoiceOnlyOnceItCanSpeak()
    {
        var bare = SpeechVoiceChoices.Offered(new OpenClickyShellSettings(), false, "fr", _ => false);
        Assert.DoesNotContain(SpeechVoiceChoice.PiperTom, bare);
        var installed = SpeechVoiceChoices.Offered(new OpenClickyShellSettings(), false, "fr", choice => choice == SpeechVoiceChoice.PiperTom);
        Assert.Contains(SpeechVoiceChoice.PiperTom, installed);
        Assert.DoesNotContain(SpeechVoiceChoice.PiperLessac, installed);
    }

    [Fact]
    public void AMismatchedLanguageNamesTheLanguagesTheModelHears() =>
        Assert.Equal("Ce modèle n’entend pas la langue choisie pour l’assistant ou la dictée. Langues prises en charge : anglais.",
            VoiceModelPresentation.LanguageMismatch(VoiceModelCatalog.ParakeetV2English.Info));

    // MARK: Licences, shown on each card before the public stable release.

    private static IEnumerable<VoiceModelInfo> EveryModel =>
        VoiceModelCatalog.Recognition.Select(model => model.Info)
            .Append(VoiceModelCatalog.Moonshine)
            .Concat(VoiceModelCatalog.Synthesis.Select(model => model.Info));

    [Fact]
    public void EveryModelAndVoiceShowsItsLicence()
    {
        foreach (var model in EveryModel)
        {
            Assert.False(string.IsNullOrWhiteSpace(model.License?.Name), model.Id);
            Assert.Equal($"Licence {model.License!.Name}", VoiceModelPresentation.LicenseFact(model));
        }
    }

    [Fact]
    public void TheRecommendedSetupAllowsAnyUse()
    {
        foreach (var model in EveryModel.Where(model => model.IsRecommended))
        {
            Assert.Equal(ModelCommercialUse.Allowed, model.License!.CommercialUse);
            Assert.Null(VoiceModelPresentation.LicenseNote(model));
        }
        Assert.Equal(ModelCommercialUse.Allowed, VoiceModelCatalog.ParakeetV3.Info.License!.CommercialUse);
    }

    [Theory]
    [InlineData("piper-siwis", "CC BY 4.0 (enregistrements)", ModelCommercialUse.Unclear)]
    [InlineData("piper-tom", "AGPL v3", ModelCommercialUse.Allowed)]
    [InlineData("piper-gilles", "CC0 (enregistrements)", ModelCommercialUse.Unclear)]
    [InlineData("piper-miro", "CC BY-NC-SA 4.0", ModelCommercialUse.NonCommercial)]
    [InlineData("piper-upmc", "CC BY-SA 4.0 (enregistrements)", ModelCommercialUse.Unclear)]
    [InlineData("piper-lessac", "Blizzard 2013 (recherche)", ModelCommercialUse.NonCommercial)]
    [InlineData("kokoro", "Apache 2.0", ModelCommercialUse.Allowed)]
    [InlineData("pocket-estelle", "CC BY 4.0 · voix CC0", ModelCommercialUse.Allowed)]
    public void EachVoiceCarriesTheLicenceOfItsModelCard(string id, string name, ModelCommercialUse use)
    {
        var license = VoiceModelCatalog.Synthesis.Single(model => model.Info.Id == id).Info.License!;
        Assert.Equal(name, license.Name);
        Assert.Equal(use, license.CommercialUse);
    }

    [Fact]
    public void ARestrictedLicenceSaysWhyUnderTheFacts()
    {
        Assert.Equal("Usage non commercial uniquement.", VoiceModelPresentation.LicenseNote(VoiceModelCatalog.PiperMiro.Info));
        Assert.Equal("Usage non commercial uniquement : enregistrements réservés à la recherche.",
            VoiceModelPresentation.LicenseNote(VoiceModelCatalog.PiperLessac.Info));
        Assert.Equal("Usage commercial à vérifier : voix affinée à partir de la voix anglaise Lessac, dont les enregistrements sont réservés à la recherche.",
            VoiceModelPresentation.LicenseNote(VoiceModelCatalog.Piper.Info));
        Assert.Null(VoiceModelPresentation.LicenseNote(VoiceModelCatalog.PiperTom.Info));
        Assert.Null(VoiceModelPresentation.LicenseNote(VoiceModelCatalog.WhisperTurbo.Info));
        Assert.Null(VoiceModelPresentation.LicenseFact(new VoiceModelInfo("x", "X", "", "", "")));
        Assert.Null(VoiceModelPresentation.LicenseNote(new VoiceModelInfo("x", "X", "", "", "")));
    }

    // MARK: Warm-up language (Codex review of #65): Whisper and Canary load for one language, so the warm-up, the take and
    // keeping the model ready all send the take's language, and the helper never reloads the model between them.

    [Fact]
    public async Task TheWarmUpTheTakeAndKeepingReadyUseTheSessionLanguage()
    {
        var runner = new RecordingHelperRunner();
        var whisper = new LocalSttModel(new VoiceModelInfo("whisper-test", "Whisper test", "", "", ""),
            new VoiceModelPackage("WhisperTest", "whisper-test", new ModelDownload(new Uri("https://example.invalid/w.tar.bz2"), "00", 1), _ => true))
        { Engine = LocalSttEngine.Whisper, LanguageCodes = VoiceModelCatalog.WhisperLanguageCodes };
        var dictation = new ParakeetDictation(whisper, runner, "PleyCompanion.exe", null);
        try
        {
            var provider = new ParakeetTranscriptionProvider(() => null, () => dictation, () => "fr");
            var session = await provider.StartStreamingSessionAsync([], _ => { }, _ => { }, _ => { });
            await runner.WaitForRequestsAsync(1);
            session.Cancel();
            await dictation.TranscribeAsync([0, 0], "fr");
            dictation.KeepReady();
            await runner.WaitForRequestsAsync(3);

            Assert.All(runner.Requests, request =>
            {
                Assert.Equal("whisper-test", (string?)request["modelId"]);
                Assert.Equal("fr", (string?)request["language"]);
            });
        }
        finally
        {
            await dictation.UnloadAsync();
        }
    }

    private sealed class RecordingHelperRunner : IProcessRunner
    {
        public readonly ConcurrentQueue<JsonNode> Requests = new();

        public async Task WaitForRequestsAsync(int count)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (Requests.Count < count && DateTime.UtcNow < deadline) await Task.Delay(20);
            Assert.True(Requests.Count >= count, $"{Requests.Count} request(s) of {count}.");
        }

        public string? ResolveExecutable(string command) => command;

        public IRunningProcess Start(ProcessLaunchRequest request, CancellationToken cancellationToken = default) =>
            new RecordingHelperProcess(this);

        public Task<ProcessRunResult> RunAsync(ProcessLaunchRequest request, string? standardInput = null, TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class RecordingHelperProcess(RecordingHelperRunner runner) : IRunningProcess
    {
        private readonly Channel<string> output = Channel.CreateUnbounded<string>();
        private readonly Channel<string> errors = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource<int> exited = new();

        public int ProcessId => 42;
        public ChannelReader<string> StandardOutputLines => output.Reader;
        public ChannelReader<string> StandardErrorLines => errors.Reader;

        public Task WriteLineAsync(string line, CancellationToken cancellationToken = default)
        {
            runner.Requests.Enqueue(JsonNode.Parse(line)!);
            output.Writer.TryWrite("{\"text\":\"\"}");
            return Task.CompletedTask;
        }

        public void CloseStandardInput() { }

        public void Kill()
        {
            output.Writer.TryComplete();
            errors.Writer.TryComplete();
            exited.TrySetResult(-1);
        }

        public Task<int> WaitForExitAsync(CancellationToken cancellationToken = default) => exited.Task.WaitAsync(cancellationToken);

        public ValueTask DisposeAsync()
        {
            Kill();
            return ValueTask.CompletedTask;
        }
    }
}
