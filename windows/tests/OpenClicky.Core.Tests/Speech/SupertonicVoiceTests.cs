// Supertonic 3 (0.15): ten presets through sherpa-onnx, French and 30 other languages. The download, the presets, the
// language handed to the engine, the stored choice, the licence, and the catalog engine's checks.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Tests.Speech;

public class SupertonicVoiceTests
{
    [Fact]
    public void TheVoiceIsOfferedBesideTheExistingOnesAndKeepsItsStoredValue()
    {
        Assert.Same(SupertonicVoice.Model, VoiceModelCatalog.Supertonic);
        Assert.Contains(SupertonicVoice.Model, VoiceModelCatalog.Synthesis);
        Assert.Same(SupertonicVoice.Model, VoiceModelCatalog.FindVoice(SpeechVoiceChoice.Supertonic));
        Assert.Equal("supertonic-3", SpeechVoiceChoice.Supertonic.StoredValue());
        Assert.Equal(SpeechVoiceChoice.Supertonic, SpeechVoiceChoices.FromStored("supertonic-3"));
        Assert.Equal("Supertonic 3", SpeechVoiceChoice.Supertonic.Title());
        Assert.True(SpeechVoiceChoices.IsDownloadedVoice(SpeechVoiceChoice.Supertonic));
        Assert.Equal("--pley-supertonic-3-helper", SupertonicVoice.Model.HelperFlag);
        // Estelle stays the only recommended voice.
        Assert.False(SupertonicVoice.Model.Info.IsRecommended);
        Assert.Equal(["pocket-estelle"], VoiceModelCatalog.Synthesis.Where(model => model.Info.IsRecommended).Select(model => model.Info.Id));
    }

    [Fact]
    public void TheDownloadIsSherpaOnnxsPinnedArchiveAndUnpacksOnlyTheEngineFiles()
    {
        var package = SupertonicVoice.Model.Package;
        Assert.Equal("Supertonic3", package.StorageFolder);
        Assert.Equal("sherpa-onnx-supertonic-3-tts-int8-2026-05-11", package.ArchiveFolder);
        Assert.Equal("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/sherpa-onnx-supertonic-3-tts-int8-2026-05-11.tar.bz2",
            package.Download.Url.ToString());
        Assert.Equal("82fa96f91c4ef8abaae3a14a3f4153facf88bed821d1f7331cec2700f432c427", package.Download.Sha256);
        Assert.Equal(128_774_318, package.Download.Bytes);
        Assert.Equal(SupertonicVoice.Files.Select(file => $"{package.ArchiveFolder}/{file}"), package.Download.Members);
        Assert.Equal(7, SupertonicVoice.Files.Count);
        Assert.DoesNotContain(SupertonicVoice.Files, file => file.EndsWith(".exe", StringComparison.Ordinal) || file.EndsWith(".dll", StringComparison.Ordinal));
        // Its own folder: never one of the other voices' or recognisers'.
        var others = VoiceModelCatalog.Synthesis.Where(model => model != SupertonicVoice.Model).Select(model => model.Package.StorageFolder)
            .Concat(VoiceModelCatalog.Recognition.Select(model => model.Package.StorageFolder));
        Assert.DoesNotContain(package.StorageFolder, others);
    }

    [Fact]
    public void TheModelCountsAsInstalledOnlyWithEveryFile()
    {
        var folder = Directory.CreateTempSubdirectory("pley-supertonic-").FullName;
        try
        {
            foreach (var file in SupertonicVoice.Files.Skip(1)) File.WriteAllText(Path.Combine(folder, file), "x");
            Assert.False(SupertonicVoice.IsInstalledIn(folder));
            File.WriteAllText(Path.Combine(folder, SupertonicVoice.Files[0]), "x");
            Assert.True(SupertonicVoice.IsInstalledIn(folder));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void TheTenPresetsAreFiveFemaleThenFiveMaleWithFrenchNames()
    {
        Assert.Equal(Enumerable.Range(0, 10), SupertonicVoice.Presets.Select(preset => preset.Speaker));
        Assert.All(SupertonicVoice.Presets.Take(5), preset => Assert.Equal("female", preset.Gender));
        Assert.All(SupertonicVoice.Presets.Skip(5), preset => Assert.Equal("male", preset.Gender));
        Assert.Equal(["F1", "F2", "F3", "F4", "F5", "M1", "M2", "M3", "M4", "M5"], SupertonicVoice.Presets.Select(preset => preset.Style));
        Assert.Equal(10, SupertonicVoice.Presets.Select(preset => preset.Name).Distinct().Count());
        Assert.Equal("Aurore", SupertonicVoice.PresetFor(null).Name);
        Assert.Equal("Aurore", SupertonicVoice.PresetFor(42).Name);
        Assert.Equal("Côme", SupertonicVoice.PresetFor(7).Name);
    }

    [Fact]
    public void ItSpeaksFrenchAndTheOtherLanguagesOfItsModelCardOnly()
    {
        Assert.Equal(31, SupertonicVoice.LanguageCodes.Count);
        var picked = SupertonicVoice.SpeakerFor("fr", 7);
        Assert.NotNull(picked);
        Assert.Equal(7, picked!.Id);
        Assert.Equal("Côme", picked.Name);
        Assert.Equal("fr", picked.LanguageCode);
        Assert.NotNull(SupertonicVoice.SpeakerFor("de", 0));
        Assert.Null(SupertonicVoice.SpeakerFor("zh", 0));
        Assert.Null(SupertonicVoice.SpeakerFor("ur", 0));
        Assert.Null(SupertonicVoice.SpeakerFor("", 0));
        Assert.Equal("fr", SupertonicVoice.LanguageHint("fr"));
        Assert.Equal("en", SupertonicVoice.LanguageHint("zh"));
        Assert.Equal("fr", SupertonicVoice.Model.LanguageHint("fr"));
    }

    [Fact]
    public void AnAbsentStoredSpeakerIsAuroreAndAnUnknownOneIsIgnored()
    {
        var absent = System.Text.Json.JsonSerializer.Deserialize<OpenClickyShellSettings>("{}")!;
        Assert.Null(absent.SupertonicSpeaker);
        var stored = System.Text.Json.JsonSerializer.Deserialize<OpenClickyShellSettings>("{\"supertonicSpeaker\":6}")!;
        Assert.Equal(6, stored.SupertonicSpeaker);
        Assert.Contains("\"supertonicSpeaker\":6", System.Text.Json.JsonSerializer.Serialize(stored));
        Assert.Equal("Bastien", SupertonicVoice.PresetFor(stored.SupertonicSpeaker).Name);
    }

    [Fact]
    public void ItsLicenceAllowsProfessionalUse()
    {
        Assert.Equal("OpenRAIL-M", SupertonicVoice.Model.Info.License!.Name);
        Assert.Equal(ModelCommercialUse.Allowed, SupertonicVoice.Model.Info.License.CommercialUse);
        Assert.Null(VoiceModelPresentation.LicenseNote(SupertonicVoice.Model.Info));
    }

    private static VoiceCatalogModel Entry(params VoiceCatalogVoice[] voices) => new()
    {
        Id = SupertonicVoice.Id,
        Kind = VoiceModelKind.Tts,
        Name = "Supertonic 3",
        Engine = SupertonicEngine.Id,
        MinEngineVersion = "1.13.8",
        Download = new VoiceModelDownload { Format = VoiceModelDownload.TarBz2 },
        Voices = voices,
    };

    [Fact]
    public void TheCatalogEngineIsRegisteredAndChecksTheVoices()
    {
        Assert.Same(SupertonicEngine.Engine, InferenceEngineRegistry.Find("sherpa-onnx-supertonic"));
        Assert.Equal(VoiceModelKind.Tts, SupertonicEngine.Engine.Kind);
        Assert.Equal(SupertonicVoice.Files, SupertonicEngine.Engine.RequiredFiles(Entry()));

        Assert.Null(SupertonicEngine.Validate(Entry(new VoiceCatalogVoice { Id = "supertonic-3-f1", Name = "Aurore", Language = "fr-FR", Speaker = 0 },
            new VoiceCatalogVoice { Id = "supertonic-3-m5", Name = "Émile", Language = "fr-FR", Speaker = 9 })));
        Assert.NotNull(SupertonicEngine.Validate(Entry()));
        Assert.NotNull(SupertonicEngine.Validate(Entry(new VoiceCatalogVoice { Id = "x", Name = "X", Language = "fr-FR", Speaker = 10 })));
        Assert.NotNull(SupertonicEngine.Validate(Entry(new VoiceCatalogVoice { Id = "x", Name = "X", Language = "zh-CN", Speaker = 0 })));

        var engines = InferenceEngineRegistry.Check(Entry(new VoiceCatalogVoice { Id = "supertonic-3-f1", Name = "Aurore", Language = "fr-FR", Speaker = 0 }), "0.14.0");
        Assert.True(engines.IsSupported, engines.Reason);
    }

    [Fact]
    public void TheEmbeddedCatalogDescribesTheTenPresetsWithSamplesAndSourcedMeasures()
    {
        var snapshot = VoiceCatalogStore.Parse(VoiceCatalogStore.ReadEmbedded(), VoiceCatalogSource.Embedded, "0.15.0")!;
        var entry = snapshot.Find(SupertonicVoice.Id);
        Assert.NotNull(entry);
        Assert.Equal(SupertonicEngine.Id, entry!.Engine);
        Assert.Equal(CommercialUse.Allowed, entry.License.CommercialUse);
        Assert.Equal(SupertonicVoice.ArchiveSha256, entry.Download!.Archive!.Sha256);
        Assert.Equal(SupertonicVoice.ArchiveBytes, entry.Download.Archive.Bytes);
        Assert.Equal(SupertonicVoice.Model.Package.Download.Members, entry.Download.Members);
        Assert.Equal(SupertonicVoice.Presets.Select(preset => (preset.Speaker, preset.Name, preset.Gender)),
            entry.Voices!.Select(voice => (voice.Speaker, voice.Name, voice.Gender!)));
        Assert.All(entry.Voices!, voice => Assert.NotNull(voice.Sample));
        Assert.Contains(entry.Benchmarks, benchmark => benchmark.Metric == VoiceModelBenchmark.Metrics.FirstAudioMs);
        Assert.DoesNotContain(entry.Benchmarks, benchmark => benchmark.Metric == VoiceModelBenchmark.Metrics.Mos);
        Assert.Same(SupertonicVoice.Model, SupertonicEngine.Engine.BindTts!(entry));
        // Estelle stays first; voices whose professional use is forbidden have no sample and are never recommended.
        var tts = snapshot.Models.Where(model => model.Kind == VoiceModelKind.Tts && model.Tier == VoiceModelTier.Recommended).OrderBy(model => model.Rank).ToList();
        Assert.Equal("pocket-estelle", tts[0].Id);
        Assert.All(snapshot.Models.Where(model => model.License.CommercialUse == CommercialUse.Forbidden),
            model => Assert.True(model.Sample is null && model.Tier != VoiceModelTier.Recommended, model.Id));
    }
}
