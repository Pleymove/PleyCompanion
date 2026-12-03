using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Tests.Speech.Catalog;

[Collection("VoiceCatalogKeys")]
public sealed class VoiceCatalogTests : IDisposable
{
    private const string AppVersion = "0.14.0";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-catalog-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public VoiceCatalogTests()
    {
        Directory.CreateDirectory(folder);
        VoiceCatalogSignature.UseKeysForTests(new Dictionary<string, string> { ["test-key"] = VoiceCatalogSignature.PublicPoint(key) });
    }

    public void Dispose()
    {
        VoiceCatalogSignature.UseKeysForTests(null);
        key.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    // MARK: The embedded catalog

    [Fact]
    public void EmbeddedCatalogIsValidAndKeepsEveryExistingModel()
    {
        var snapshot = VoiceCatalogStore.Parse(VoiceCatalogStore.ReadEmbedded(), VoiceCatalogSource.Embedded, AppVersion);

        Assert.NotNull(snapshot);
        Assert.Empty(snapshot!.Refused);
        foreach (var model in VoiceModelCatalog.Recognition)
        {
            var entry = snapshot.Find(model.Info.Id);
            Assert.NotNull(entry);
            Assert.Equal(VoiceModelKind.Stt, entry!.Kind);
            Assert.Equal(model.Package.StorageFolder, entry.Download!.StorageFolder);
            Assert.Equal(model.Package.ArchiveFolder, entry.Download.ArchiveFolder);
            Assert.Equal(model.Package.Download.Sha256, entry.Download.Archive!.Sha256);
            Assert.Equal(model.Package.Download.Bytes, entry.Download.Archive.Bytes);
            Assert.Equal(model.Package.Download.Url.AbsoluteUri, entry.Download.Archive.Url);
        }
        foreach (var model in VoiceModelCatalog.Synthesis)
        {
            var entry = snapshot.Find(model.Info.Id);
            Assert.NotNull(entry);
            Assert.Equal(VoiceModelKind.Tts, entry!.Kind);
            Assert.Equal(model.Package.StorageFolder, entry.Download!.StorageFolder);
            if (model.Choice != SpeechVoiceChoice.Pocket) Assert.Equal(model.Package.Download.Sha256, entry.Download.Archive!.Sha256);
        }
    }

    [Fact]
    public void EmbeddedCatalogRecommendsOnlyModelsAllowedAtWork()
    {
        var snapshot = VoiceCatalogStore.Parse(VoiceCatalogStore.ReadEmbedded(), VoiceCatalogSource.Embedded, AppVersion)!;

        var recommended = snapshot.Models.Where(model => model.Tier == VoiceModelTier.Recommended).ToList();
        Assert.InRange(recommended.Count, 4, 8);
        Assert.All(recommended, model => Assert.Equal(CommercialUse.Allowed, model.License.CommercialUse));
        Assert.Contains(recommended, model => model.Id == "parakeet-ultra");
        Assert.Contains(recommended, model => model.Id == "pocket-estelle");
        Assert.Equal("parakeet-v3", Assert.Single(snapshot.Models, model => model.Kind == VoiceModelKind.Stt && model.IsDefault).Id);
    }

    [Fact]
    public void EveryEmbeddedEntryIsRunnableByAnEngineOfThisApp()
    {
        var snapshot = VoiceCatalogStore.Parse(VoiceCatalogStore.ReadEmbedded(), VoiceCatalogSource.Embedded, AppVersion)!;
        KokoroVoice.EngineIsAvailable = () => true;

        foreach (var model in snapshot.Models)
        {
            var support = InferenceEngineRegistry.Check(model, AppVersion);
            Assert.True(support.Support is EngineSupport.Supported or EngineSupport.Unavailable, $"{model.Id}: {support.Reason}");
        }
    }

    [Fact]
    public void EveryBenchmarkNamesItsSource()
    {
        var snapshot = VoiceCatalogStore.Parse(VoiceCatalogStore.ReadEmbedded(), VoiceCatalogSource.Embedded, AppVersion)!;

        Assert.All(snapshot.Models.SelectMany(model => model.Benchmarks), benchmark =>
        {
            Assert.StartsWith("https://", benchmark.Source);
            Assert.False(string.IsNullOrWhiteSpace(benchmark.Hardware ?? benchmark.Conditions ?? benchmark.Dataset));
        });
    }

    // MARK: Validation

    [Theory]
    [InlineData("https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/x.tar.bz2", true)]
    [InlineData("https://huggingface.co/mistralai/Voxtral/resolve/0123456789abcdef0123456789abcdef01234567/model.gguf", true)]
    [InlineData("https://huggingface.co/mistralai/Voxtral/resolve/main/model.gguf", false)]
    [InlineData("http://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/x.tar.bz2", false)]
    [InlineData("https://github.com:8443/k2-fsa/sherpa-onnx/releases/download/asr-models/x.tar.bz2", false)]
    [InlineData("https://user:pw@github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/x.tar.bz2", false)]
    [InlineData("https://github.com/k2-fsa/sherpa-onnx/raw/master/x.tar.bz2", false)]
    [InlineData("https://evil.example/x.tar.bz2", false)]
    [InlineData("https://raw.githubusercontent.com/Pleymove/PleyCompanion/voice-catalog/samples/tom.wav", true)]
    [InlineData("https://raw.githubusercontent.com/someone/else/main/tom.wav", false)]
    [InlineData("https://huggingface.co/a/b/resolve/0123456789abcdef0123456789abcdef01234567/x.gguf?download=1", false)]
    [InlineData("file:///C:/Windows/x.tar.bz2", false)]
    public void OnlyOfficialImmutableSourcesAreAllowed(string url, bool allowed) =>
        Assert.Equal(allowed, VoiceCatalogValidator.IsAllowedDownloadUrl(url));

    [Theory]
    [InlineData("model.gguf", true, true)]
    [InlineData("sub/model.gguf", true, true)]
    [InlineData("sub/model.gguf", false, false)]
    [InlineData("../model.gguf", true, false)]
    [InlineData("/model.gguf", true, false)]
    [InlineData("C:/model.gguf", true, false)]
    [InlineData("sub\\model.gguf", true, false)]
    [InlineData("CON", true, false)]
    [InlineData("nul.txt", true, false)]
    [InlineData("a//b", true, false)]
    [InlineData("trailing.", true, false)]
    public void PathsStayInsideTheModelFolder(string path, bool subfolders, bool safe) =>
        Assert.Equal(safe, VoiceCatalogValidator.IsSafeRelativePath(path, subfolders));

    [Fact]
    public void AnExecutableIsNeverDownloaded()
    {
        var model = FilesModel("bad-model") with
        {
            Download = FilesModel("bad-model").Download! with
            {
                Files = [new VoiceModelFile { Path = "run.exe", Url = HfUrl("run.exe"), Sha256 = new string('a', 64), Bytes = 10 }],
            },
        };

        Assert.NotNull(VoiceCatalogValidator.Check(model));
    }

    [Fact]
    public void AnExecutableArchiveMemberIsRefused()
    {
        var model = ArchiveModel("bad-archive") with { Download = ArchiveModel("bad-archive").Download! with { Members = ["folder/setup.ps1"] } };

        Assert.NotNull(VoiceCatalogValidator.Check(model));
    }

    [Fact]
    public void ACatalogCannotGivePocketItsOwnUrls()
    {
        var model = ArchiveModel("pocket-estelle") with
        {
            Engine = InferenceEngineRegistry.PocketTts,
            Kind = VoiceModelKind.Tts,
            Download = ArchiveModel("x").Download! with { Format = BuiltInEngines.AppManagedFormat },
        };

        Assert.Equal("téléchargement géré par l’application", VoiceCatalogValidator.Check(model));
    }

    [Fact]
    public void ARestrictedLicenceIsNeverRecommended()
    {
        var model = ArchiveModel("nc-voice") with
        {
            Tier = VoiceModelTier.Recommended,
            Rank = 1,
            License = new VoiceModelLicense { Name = "CC BY-NC 4.0", CommercialUse = CommercialUse.Forbidden },
        };

        var result = VoiceCatalogValidator.Validate([model]);

        Assert.Equal(VoiceModelTier.Restricted, Assert.Single(result.Accepted).Tier);
    }

    [Fact]
    public void ADuplicateIdOrStorageFolderIsRefusedButTheRestIsKept()
    {
        var first = ArchiveModel("model-one");
        var sameId = ArchiveModel("model-one") with { Download = ArchiveModel("other").Download! with { StorageFolder = "Other" } };
        var sameFolder = ArchiveModel("model-two") with { Download = ArchiveModel("model-two").Download! with { StorageFolder = "Foldermodelone" } };

        var result = VoiceCatalogValidator.Validate([first, sameId, sameFolder]);

        Assert.Equal("model-one", Assert.Single(result.Accepted).Id);
        Assert.Equal(2, result.Refused.Count);
    }

    [Fact]
    public void AMeasurementWithoutSourceIsRefused()
    {
        var model = ArchiveModel("no-source") with { Benchmarks = [new VoiceModelBenchmark { Metric = "wer", Value = 5, Source = "" }] };

        Assert.Equal("mesure sans source", VoiceCatalogValidator.Check(model));
    }

    [Fact]
    public void EngineOptionsCannotCarryPathsOrUrls()
    {
        var model = ArchiveModel("whisper-x") with
        {
            Engine = InferenceEngineRegistry.SherpaWhisper,
            EngineOptions = new Dictionary<string, string> { ["filePrefix"] = "../../evil" },
        };

        Assert.Equal("option de moteur invalide", VoiceCatalogValidator.Check(model));
    }

    // MARK: Engines and versions

    [Fact]
    public void AnUnknownOrNewerEngineNeedsAnAppUpdate()
    {
        var unknown = FilesModel("future") with { Engine = "future-engine" };
        var newer = ArchiveModel("newer") with { Engine = InferenceEngineRegistry.SherpaTransducer, MinEngineVersion = "99.0" };

        Assert.Equal(EngineSupport.UnknownEngine, InferenceEngineRegistry.Check(unknown, AppVersion).Support);
        Assert.Equal(EngineSupport.EngineTooOld, InferenceEngineRegistry.Check(newer, AppVersion).Support);
    }

    [Theory]
    [InlineData("0.14.0", "0.14.0", true)]
    [InlineData("0.14.1", "0.14.0", true)]
    [InlineData("0.13.9", "0.14.0", false)]
    [InlineData("0.14.0-beta.2", "0.14.0", true)]
    [InlineData("1.13.8", "1.13.10", false)]
    [InlineData("1.13.8", null, true)]
    [InlineData(null, "0.1", false)]
    public void VersionsCompareNumerically(string? have, string? need, bool expected) =>
        Assert.Equal(expected, VersionText.IsAtLeast(have, need));

    // MARK: Signature

    [Fact]
    public void ASignedManifestVerifiesAndAnyChangedByteDoesNot()
    {
        var manifest = Encoding.UTF8.GetBytes("{\"schemaVersion\":1}");
        var signature = Encoding.UTF8.GetBytes(VoiceCatalogSignature.Sign(manifest, key, "test-key"));

        Assert.True(VoiceCatalogSignature.Verify(manifest, signature));
        manifest[^2] = (byte)'2';
        Assert.False(VoiceCatalogSignature.Verify(manifest, signature));
    }

    [Fact]
    public void AnotherKeyOrAnUnknownKeyIdIsRefused()
    {
        var manifest = Encoding.UTF8.GetBytes("{}");
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.False(VoiceCatalogSignature.Verify(manifest, Encoding.UTF8.GetBytes(VoiceCatalogSignature.Sign(manifest, stranger, "test-key"))));
        Assert.False(VoiceCatalogSignature.Verify(manifest, Encoding.UTF8.GetBytes(VoiceCatalogSignature.Sign(manifest, key, "other-key"))));
        Assert.False(VoiceCatalogSignature.Verify(manifest, "not json"u8));
    }

    // MARK: Store: cache, rollback, refresh

    [Fact]
    public async Task ANewerSignedCatalogReplacesTheEmbeddedOneAndIsCached()
    {
        var embedded = Manifest(100, ArchiveModel("model-one"));
        var remote = Manifest(200, ArchiveModel("model-one"), FilesModel("model-two"));
        var store = Store(embedded, Serve(remote, Sign(remote)));

        Assert.Equal(VoiceCatalogRefreshOutcome.Updated, await store.RefreshAsync());
        Assert.Equal(200, store.Current.Version);
        Assert.Equal(VoiceCatalogSource.Remote, store.Current.Source);
        Assert.NotNull(store.RefreshState.LastUpdated);

        var restarted = Store(embedded, Serve(null, null));
        Assert.Equal(200, restarted.Current.Version);
        Assert.Equal(VoiceCatalogSource.Cache, restarted.Current.Source);
    }

    [Fact]
    public async Task AnOlderOrEqualCatalogIsNeverInstalled()
    {
        var embedded = Manifest(300, ArchiveModel("model-one"));
        var older = Manifest(200, ArchiveModel("model-one"));
        var store = Store(embedded, Serve(older, Sign(older)));

        Assert.Equal(VoiceCatalogRefreshOutcome.UpToDate, await store.RefreshAsync());
        Assert.Equal(300, store.Current.Version);
    }

    [Fact]
    public async Task ABadSignatureKeepsTheCurrentCatalog()
    {
        var embedded = Manifest(100, ArchiveModel("model-one"));
        var remote = Manifest(200, ArchiveModel("model-one"));
        var tampered = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(remote).Replace("model-one", "model-two"));
        var store = Store(embedded, Serve(tampered, Sign(remote)));

        Assert.Equal(VoiceCatalogRefreshOutcome.Rejected, await store.RefreshAsync());
        Assert.Equal(100, store.Current.Version);
        Assert.Equal(VoiceCatalogSource.Embedded, store.Current.Source);
    }

    [Fact]
    public async Task ACacheEditedOnDiskIsIgnored()
    {
        var embedded = Manifest(100, ArchiveModel("model-one"));
        var remote = Manifest(200, ArchiveModel("model-one"));
        await Store(embedded, Serve(remote, Sign(remote))).RefreshAsync();
        var cached = Path.Combine(folder, "voice-models.json");
        File.WriteAllText(cached, File.ReadAllText(cached).Replace("model-one", "model-two"));

        Assert.Equal(100, Store(embedded, Serve(null, null)).Current.Version);
    }

    [Fact]
    public async Task ANewerSchemaIsRefused()
    {
        var embedded = Manifest(100, ArchiveModel("model-one"));
        var remote = Manifest(200, [ArchiveModel("model-one")], 2);
        var store = Store(embedded, Serve(remote, Sign(remote)));

        Assert.Equal(VoiceCatalogRefreshOutcome.Rejected, await store.RefreshAsync());
    }

    [Fact]
    public async Task OfflineKeepsTheCatalogAndRecordsTheCheck()
    {
        var store = Store(Manifest(100, ArchiveModel("model-one")), Serve(null, null));

        Assert.Equal(VoiceCatalogRefreshOutcome.Unreachable, await store.RefreshAsync());
        Assert.Equal(100, store.Current.Version);
        Assert.NotNull(store.RefreshState.LastChecked);
        Assert.Null(store.RefreshState.LastUpdated);
    }

    [Fact]
    public async Task WithoutATrustedKeyNothingIsDownloaded()
    {
        VoiceCatalogSignature.UseKeysForTests(new Dictionary<string, string>());
        var calls = 0;
        var store = new VoiceCatalogStore(folder, new Uri("https://example.test/voice-models.json"), AppVersion,
            (_, _, _) => { calls++; return Task.FromResult<byte[]?>(null); }, Manifest(100, ArchiveModel("model-one")));

        Assert.Equal(VoiceCatalogRefreshOutcome.NoTrustedKey, await store.RefreshAsync());
        Assert.Equal(0, calls);
    }

    [Fact]
    public void AnUnreadableEntryIsDroppedNotTheWholeCatalog()
    {
        var bad = ArchiveModel("bad-entry") with { Download = ArchiveModel("bad-entry").Download! with { StorageFolder = "../Windows" } };
        var snapshot = VoiceCatalogStore.Parse(Manifest(100, ArchiveModel("good-entry"), bad), VoiceCatalogSource.Remote, AppVersion);

        Assert.Equal("good-entry", Assert.Single(snapshot!.Models).Id);
        Assert.Equal("bad-entry", Assert.Single(snapshot.Refused).ModelId);
    }

    // MARK: Helpers

    private VoiceCatalogStore Store(byte[] embedded, Func<Uri, int, CancellationToken, Task<byte[]?>> fetch) =>
        new(folder, new Uri("https://example.test/voice-models.json"), AppVersion, fetch, embedded);

    private static Func<Uri, int, CancellationToken, Task<byte[]?>> Serve(byte[]? manifest, byte[]? signature) =>
        (url, _, _) => Task.FromResult(url.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) ? signature : manifest);

    private byte[] Sign(byte[] manifest) => Encoding.UTF8.GetBytes(VoiceCatalogSignature.Sign(manifest, key, "test-key"));

    private static byte[] Manifest(long version, params VoiceCatalogModel[] models) => Manifest(version, models, 1);

    private static byte[] Manifest(long version, VoiceCatalogModel[] models, int schema) =>
        JsonSerializer.SerializeToUtf8Bytes(new VoiceCatalogManifest
        {
            SchemaVersion = schema,
            CatalogVersion = version,
            Published = DateTimeOffset.Parse("2026-12-03T00:00:00Z"),
            MinAppVersion = "0.14.0",
            Models = models,
        }, VoiceCatalogJson.Options);

    private static string HfUrl(string file) => $"https://huggingface.co/org/repo/resolve/0123456789abcdef0123456789abcdef01234567/{file}";

    internal static VoiceCatalogModel ArchiveModel(string id) => new()
    {
        Id = id,
        Kind = VoiceModelKind.Stt,
        Name = "Modèle " + id,
        Engine = InferenceEngineRegistry.SherpaTransducer,
        LanguagesLabel = "Français",
        Languages = ["fr"],
        License = new VoiceModelLicense { Name = "MIT", CommercialUse = CommercialUse.Allowed },
        Download = new VoiceModelDownload
        {
            Format = VoiceModelDownload.TarBz2,
            StorageFolder = "Folder" + id.Replace("-", ""),
            ArchiveFolder = "archive-" + id,
            Archive = new VoiceModelFile
            {
                Url = $"https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/archive-{id}.tar.bz2",
                Sha256 = new string('b', 64),
                Bytes = 1000,
            },
        },
    };

    internal static VoiceCatalogModel FilesModel(string id) => ArchiveModel(id) with
    {
        Engine = InferenceEngineRegistry.TranscribeCpp,
        Download = new VoiceModelDownload
        {
            Format = VoiceModelDownload.PlainFiles,
            StorageFolder = "Folder" + id.Replace("-", ""),
            Files = [new VoiceModelFile { Path = "model.gguf", Url = HfUrl("model.gguf"), Sha256 = new string('c', 64), Bytes = 2000 }],
        },
    };
}
