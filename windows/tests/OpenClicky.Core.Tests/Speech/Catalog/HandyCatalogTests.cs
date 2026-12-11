using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Tests.Speech.Catalog;

public sealed class HandyCatalogTests : IDisposable
{
    private const string AppVersion = "0.14.0";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-handy-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa registryKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public HandyCatalogTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        registryKey.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private static HandyCatalog.Data Embedded => HandyCatalog.Parse(HandyCatalog.ReadEmbedded())!;

    // MARK: The embedded copy of Handy's catalog

    [Fact]
    public void TheEmbeddedHandyCatalogBecomesValidEntries()
    {
        var entries = HandyCatalog.ToEntries(Embedded, HandyCatalog.EmbeddedVersion);
        var validation = VoiceCatalogValidator.Validate(entries);

        Assert.True(entries.Count > 40);
        Assert.Empty(validation.Refused);
        Assert.All(entries, entry =>
        {
            Assert.EndsWith("-gguf", entry.Id);
            Assert.Equal(InferenceEngineRegistry.TranscribeCpp, entry.Engine);
            Assert.Equal(VoiceCatalogModel.Origins.Handy, entry.Origin);
        });
    }

    [Fact]
    public void VoxtralMiniKeepsHandysPinnedFilesAndMeasurements()
    {
        var voxtral = HandyCatalog.ToEntries(Embedded, HandyCatalog.EmbeddedVersion).Single(entry => entry.Id == "voxtral-mini-4b-realtime-2602-gguf");

        // PleyCompanion's recommended model (Pierre, 4 December 2026): offered in Q4_K_M, about 2.83 GB, first of the recommendations.
        var file = Assert.Single(voxtral.Download!.Files!);
        Assert.Equal("Voxtral-Mini-4B-Realtime-2602-Q4_K_M.gguf", file.Path);
        Assert.Equal("39dc1f65539373a406edea7490505822d77c12edff521744678717eef4da4723", file.Sha256);
        Assert.Equal(2_830_493_984, file.Bytes);
        Assert.Equal("https://huggingface.co/handy-computer/Voxtral-Mini-4B-Realtime-2602-gguf/resolve/b3e1c979e3775cbd0a49a65878a0ec7f06789ed7/Voxtral-Mini-4B-Realtime-2602-Q4_K_M.gguf", file.Url);
        Assert.Equal("transcribe-voxtral-mini-4b-realtime-2602-gguf--q4-k-m", voxtral.Download.StorageFolder);
        Assert.Equal("Q4_K_M", voxtral.EngineOptions!["quant"]);
        Assert.Equal(VoiceModelTier.Recommended, voxtral.Tier);
        Assert.Equal(0, voxtral.Rank);
        Assert.Equal(RecommendedDictation.ModelId, CatalogModels.DefaultRunnableId(voxtral));
        Assert.Equal(VoiceStreaming.Native, voxtral.Streaming);
        Assert.Equal(6.29, VoiceRecommendations.FrenchError(voxtral)!.Value);
        // The other quantizations stay available, Q5_K_M (the one Handy offers first) included.
        Assert.Contains(voxtral.Variants!, variant => variant.Name == "Q5_K_M" && variant.File.Bytes == 3_281_439_008);
    }

    [Fact]
    public void VoxtralSmallIsExperimentalAndStartsAtQ4()
    {
        var small = HandyCatalog.ToEntries(Embedded, HandyCatalog.EmbeddedVersion).Single(entry => entry.Id == "voxtral-small-24b-2507-gguf");

        Assert.Equal(VoiceModelTier.Experimental, small.Tier);
        Assert.Equal("Voxtral-Small-24B-2507-Q4_K_M.gguf", small.Download!.Files![0].Path);
        Assert.Equal("0da1b866c0eb2ce805678c18a7fb1e413320e4ad3ccbef7160707b65bae937a3", small.Download.Files[0].Sha256);
        Assert.Equal(VoiceStreaming.None, small.Streaming);
        Assert.NotNull(small.Notice);
    }

    [Fact]
    public void ANonCommercialModelIsRestrictedAndAnUnknownLicenceIsToCheck()
    {
        var entries = HandyCatalog.ToEntries(Embedded, HandyCatalog.EmbeddedVersion);

        var canary = entries.Single(entry => entry.Id == "canary-1b-gguf");
        Assert.Equal(CommercialUse.Forbidden, canary.License.CommercialUse);
        Assert.Equal(VoiceModelTier.Restricted, canary.Tier);
        Assert.Contains(entries, entry => entry.License.CommercialUse == CommercialUse.Unclear && entry.Tier == VoiceModelTier.Restricted);
    }

    [Fact]
    public void AVariantIdNamesItsOwnFileAndFolder()
    {
        var snapshot = new VoiceCatalogSnapshot(HandyCatalog.ToEntries(Embedded, HandyCatalog.EmbeddedVersion), [], []);

        var q4 = CatalogModels.FindEntry("voxtral-mini-4b-realtime-2602-gguf--q4-k-m", snapshot);

        Assert.NotNull(q4);
        Assert.Equal("voxtral-mini-4b-realtime-2602-gguf--q4-k-m", q4!.Id);
        Assert.Equal("Voxtral-Mini-4B-Realtime-2602-Q4_K_M.gguf", q4.Download!.Files![0].Path);
        Assert.Equal("transcribe-voxtral-mini-4b-realtime-2602-gguf--q4-k-m", q4.Download.StorageFolder);
        Assert.Equal("Q4_K_M", q4.EngineOptions!["quant"]);
        Assert.Null(CatalogModels.FindEntry("voxtral-mini-4b-realtime-2602-gguf--q9", snapshot));
    }

    [Fact]
    public void AModelOutsideHandysOrganisationIsShownButNotDownloadable()
    {
        var model = Embedded.Models.First(m => m.Role == "asr") with { Repository = "someone/else-gguf" };

        var entry = HandyCatalog.ToEntry(model, null, "0.4.0", "0.3.0")!;

        Assert.Null(entry.Download);
        Assert.NotNull(entry.Blocked);
    }

    [Theory]
    [InlineData("Voxtral-Mini-4B-Realtime-2602", "voxtral-mini-4b-realtime-2602-gguf")]
    [InlineData("parakeet-tdt_ctc-110m", "parakeet-tdt-ctc-110m-gguf")]
    [InlineData("Qwen3-ASR-1.7B", "qwen3-asr-1-7b-gguf")]
    [InlineData("whisper-base.en", "whisper-base-en-gguf")]
    public void IdsAreLowerCaseAndNeverClashWithBuiltInOnes(string handy, string expected) =>
        Assert.Equal(expected, HandyCatalog.ModelId(handy));

    // MARK: Recommendations for French

    [Fact]
    public void VoxtralRealtimeComesFirstAndParakeetUltraIsTheLighterAlternative()
    {
        var builtIn = VoiceCatalogStore.ParseBuiltIn(VoiceCatalogStore.ReadEmbedded(), AppVersion)!.Models;
        var all = builtIn.Concat(HandyCatalog.ToEntries(Embedded, HandyCatalog.EmbeddedVersion)).ToList();

        var withoutEngine = VoiceRecommendations.Recognition(all, model => model.Origin != VoiceCatalogModel.Origins.Handy);
        var withEngine = VoiceRecommendations.Recognition(all, _ => true);

        // Without the transcribe.cpp engine (or on a PC too small for it), Parakeet Ultra is the recommended model.
        Assert.Equal("parakeet-ultra", withoutEngine[0].Model.Id);
        Assert.Equal([RecommendationRole.Preferred], withoutEngine[0].Roles);
        Assert.All(withoutEngine, pick => Assert.Equal(VoiceCatalogModel.Origins.BuiltIn, pick.Model.Origin));
        // With it, Voxtral Realtime comes first and Parakeet Ultra is offered as the lighter alternative.
        Assert.Equal(RecommendedDictation.CatalogEntryId, withEngine[0].Model.Id);
        Assert.Equal([RecommendationRole.Preferred], withEngine[0].Roles);
        Assert.Equal("parakeet-ultra", withEngine[1].Model.Id);
        Assert.Equal([RecommendationRole.Lighter], withEngine[1].Roles);
        Assert.Equal("Alternative plus légère", withEngine[1].Label);
        Assert.InRange(withEngine.Count, 4, VoiceRecommendations.MaxRecognition);
        Assert.All(withEngine, pick => Assert.Equal(CommercialUse.Allowed, pick.Model.License.CommercialUse));
        Assert.DoesNotContain(withEngine, pick => pick.Model.Tier == VoiceModelTier.Experimental);
    }

    // MARK: npm registry checks

    [Fact]
    public void TheRealRegistrySignatureOfVersion030Verifies()
    {
        var document = new NpmPackage.VersionDocument
        {
            Name = "@handy-computer/models",
            Version = "0.3.0",
            Dist = new NpmPackage.Distribution
            {
                Tarball = "https://registry.npmjs.org/@handy-computer/models/-/models-0.3.0.tgz",
                Integrity = "sha512-99wPr/rNcxiYPKdYDP1IZNc1n8MQ2cWAe3KrDU2A3GkZOfrIEbXOR99+HGq8zO8DKUUehSkPYMfyoD6Haj5gpw==",
                Signatures = [new NpmPackage.RegistrySignature
                {
                    KeyId = "SHA256:DhQ8wR5APBvFHLF/+Tc+AYvPOdTpcIDqOhxsBHRwC7U",
                    Sig = "MEUCIFBA1GipixeUpvnMfSm3mNNWuGHfahDCh6hTyS0Dar5EAiEAnlZpQkJjx1BOGAwKYPshxnVSqjRQ7zijb1CxLZAv8A4=",
                }],
            },
        };

        Assert.Null(NpmPackage.Check(document, HandyCatalog.PackageName, NpmPackage.KnownKeys));
        Assert.NotNull(NpmPackage.Check(document with { Version = "0.3.1" }, HandyCatalog.PackageName, NpmPackage.KnownKeys));
        Assert.NotNull(NpmPackage.Check(document with { Name = "@evil/models" }, HandyCatalog.PackageName, NpmPackage.KnownKeys));
        Assert.NotNull(NpmPackage.Check(document with { Dist = document.Dist with { Tarball = "https://evil.example/@handy-computer/models/-/x.tgz" } },
            HandyCatalog.PackageName, NpmPackage.KnownKeys));
    }

    // MARK: Store: download, cache, offline

    [Fact]
    public async Task ANewerSignedHandyCatalogIsUsedCachedAndKeptOffline()
    {
        var registry = new FakeRegistry(registryKey, "0.4.0", WithOneExtraModel());
        var store = Store(registry.Fetch);

        Assert.Equal(VoiceCatalogRefreshOutcome.Updated, await store.RefreshAsync());
        Assert.NotNull(store.Current.Find("brand-new-asr-gguf"));
        Assert.Equal("0.4.0", store.Current.Sources.Single(source => source.Name == "Handy").Version);

        var offline = Store((_, _, _) => Task.FromResult<byte[]?>(null));
        Assert.NotNull(offline.Current.Find("brand-new-asr-gguf"));
        Assert.Equal(VoiceCatalogRefreshOutcome.Unreachable, await offline.RefreshAsync());
        Assert.NotNull(offline.Current.Find("brand-new-asr-gguf"));
    }

    [Fact]
    public async Task AnUnsignedOrTamperedPackageIsRefused()
    {
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var unsigned = new FakeRegistry(stranger, "0.4.0", WithOneExtraModel()) { PublishKey = false };
        Assert.Equal(VoiceCatalogRefreshOutcome.Rejected, await Store(unsigned.Fetch).RefreshAsync());

        var tampered = new FakeRegistry(registryKey, "0.4.0", WithOneExtraModel()) { TamperTarball = true };
        var store = Store(tampered.Fetch);
        Assert.Equal(VoiceCatalogRefreshOutcome.Rejected, await store.RefreshAsync());
        Assert.Null(store.Current.Find("brand-new-asr-gguf"));
    }

    [Fact]
    public async Task AnOlderVersionIsNeverInstalled()
    {
        var registry = new FakeRegistry(registryKey, "0.2.0", WithOneExtraModel());
        var store = Store(registry.Fetch);

        Assert.Equal(VoiceCatalogRefreshOutcome.UpToDate, await store.RefreshAsync());
        Assert.Null(store.Current.Find("brand-new-asr-gguf"));
        Assert.Equal(1, registry.Requests);
    }

    [Fact]
    public void BuiltInModelsComeFirstAndKeepTheirIds()
    {
        var store = Store((_, _, _) => Task.FromResult<byte[]?>(null));

        Assert.Equal("parakeet-ultra", store.Current.Models[0].Id);
        Assert.NotNull(store.Current.Find("pocket-estelle"));
        Assert.NotNull(store.Current.Find("voxtral-mini-4b-realtime-2602-gguf"));
        Assert.Equal(store.Current.Models.Count, store.Current.Models.Select(model => model.Id).Distinct().Count());
    }

    private VoiceCatalogStore Store(Func<Uri, int, CancellationToken, Task<byte[]?>> fetch) =>
        new(folder, AppVersion, fetch, embeddedHandy: (HandyCatalog.ReadEmbedded(), HandyCatalog.EmbeddedVersion));

    internal static byte[] WithOneExtraModel()
    {
        var root = JsonNodeOf(HandyCatalog.ReadEmbedded());
        var models = root["models"]!.AsArray();
        var copy = System.Text.Json.Nodes.JsonNode.Parse(models[0]!.ToJsonString())!;
        copy["id"] = "brand-new-asr";
        copy["name"] = "Brand New ASR";
        models.Add(copy);
        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    private static System.Text.Json.Nodes.JsonNode JsonNodeOf(byte[] json) => System.Text.Json.Nodes.JsonNode.Parse(json)!;

    /// <summary>A registry that serves one signed version of the package (as registry.npmjs.org does).</summary>
    internal sealed class FakeRegistry(ECDsa key, string version, byte[] catalog)
    {
        public bool PublishKey { get; init; } = true;
        public bool TamperTarball { get; init; }
        public int Requests { get; private set; }
        private byte[]? archive; // built once: a tar entry carries the time it was written

        public Task<byte[]?> Fetch(Uri url, int limit, CancellationToken cancellationToken)
        {
            Requests++;
            var tarball = (archive ??= Tarball(catalog)).ToArray();
            var integrity = "sha512-" + Convert.ToBase64String(SHA512.HashData(tarball));
            var signature = Convert.ToBase64String(key.SignData(Encoding.UTF8.GetBytes($"@handy-computer/models@{version}:{integrity}"),
                HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
            if (url.AbsolutePath.EndsWith("/latest", StringComparison.Ordinal))
                return Task.FromResult<byte[]?>(JsonSerializer.SerializeToUtf8Bytes(new
                {
                    name = "@handy-computer/models",
                    version,
                    dist = new
                    {
                        tarball = $"https://registry.npmjs.org/@handy-computer/models/-/models-{version}.tgz",
                        integrity,
                        signatures = new[] { new { keyid = "SHA256:test", sig = signature } },
                    },
                }));
            if (url.AbsolutePath.EndsWith("/keys", StringComparison.Ordinal))
            {
                var spki = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
                return Task.FromResult<byte[]?>(PublishKey
                    ? JsonSerializer.SerializeToUtf8Bytes(new { keys = new[] { new { keyid = "SHA256:test", key = spki, expires = (string?)null } } })
                    : JsonSerializer.SerializeToUtf8Bytes(new { keys = Array.Empty<object>() }));
            }
            if (TamperTarball) tarball[^20] ^= 0xFF;
            return Task.FromResult<byte[]?>(tarball);
        }

        private static byte[] Tarball(byte[] catalog)
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
            using (var writer = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
            {
                var entry = new PaxTarEntry(TarEntryType.RegularFile, "package/catalog.json") { DataStream = new MemoryStream(catalog) };
                writer.WriteEntry(entry);
            }
            return output.ToArray();
        }
    }
}
