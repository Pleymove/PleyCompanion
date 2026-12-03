// The transcribe.cpp models as the voice catalog offers them (0.14, Mission 2): the engine « transcribe-cpp » is known
// from the start, Handy's entries for the families checked on Windows (Voxtral) bind to runnable models with the pinned
// files, the other families are refused with their reason, and a file that is not a plain GGUF pinned to a commit on
// huggingface.co is never accepted.

using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Tests.Speech.Transcribe;

public class TranscribeCppCatalogTests
{
    private const string AppVersion = "0.14.0";

    private static readonly IReadOnlyList<VoiceCatalogModel> Handy =
        HandyCatalog.ToEntries(HandyCatalog.Parse(HandyCatalog.ReadEmbedded())!, HandyCatalog.EmbeddedVersion);

    private static VoiceCatalogModel Runnable(string runnableId)
    {
        var (modelId, variant) = HandyCatalog.SplitVariantId(runnableId);
        return CatalogModels.WithVariant(Handy.Single(entry => entry.Id == modelId), variant!)!;
    }

    [Fact]
    public void TheEngineIsKnownBeforeAnyEntryIsRead()
    {
        var engine = InferenceEngineRegistry.Find(InferenceEngineRegistry.TranscribeCpp);
        Assert.Same(TranscribeCppCatalog.Engine, engine);
        Assert.Equal(TranscribeCppEngineFacts.Version, engine!.Version);
        Assert.Equal(VoiceModelKind.Stt, engine.Kind);
        Assert.Equal(["vulkan"], engine.GpuBackends);
        Assert.NotNull(engine.BindStt);
        Assert.NotNull(engine.HardwareSummary);
    }

    [Theory]
    [InlineData(TranscribeCppCatalog.VoxtralMiniRealtimeId, "Voxtral-Mini-4B-Realtime-2602-Q5_K_M.gguf", TranscribeCppMode.Streaming)]
    [InlineData(TranscribeCppCatalog.VoxtralMiniRealtimeLightId, "Voxtral-Mini-4B-Realtime-2602-Q4_K_M.gguf", TranscribeCppMode.Streaming)]
    [InlineData(TranscribeCppCatalog.VoxtralSmallId, "Voxtral-Small-24B-2507-Q4_K_M.gguf", TranscribeCppMode.Offline)]
    public void HandysVoxtralEntriesBindToTheModelsCheckedOnWindows(string id, string fileName, TranscribeCppMode mode)
    {
        var entry = Runnable(id);
        var support = InferenceEngineRegistry.Check(entry, AppVersion);
        // Unavailable only because the tests have no helper process; the entry itself is accepted.
        Assert.True(support.Support is EngineSupport.Supported or EngineSupport.Unavailable, $"{support.Support} {support.Reason}");

        var model = TranscribeCppCatalog.Bind(entry)!;
        Assert.Equal(id, model.Info.Id);
        Assert.Equal(LocalSttEngine.TranscribeCpp, model.Engine);
        Assert.Equal(mode, model.Gguf!.Mode);
        Assert.Equal(fileName, model.Gguf.File.FileName);
        Assert.Equal([fileName], model.Files);
        Assert.Equal("transcribe-" + id, model.Package.StorageFolder);
        Assert.True(model.Hears("fr"));
        // Same bytes as the files pinned in the code and checked by the windows-voxtral workflow.
        var pinned = TranscribeCppModels.All.Single(spec => spec.File.FileName == fileName);
        Assert.Equal((pinned.File.Sha256, pinned.File.Bytes, pinned.WorkingBytes), (model.Gguf.File.Sha256, model.Gguf.File.Bytes, model.Gguf.WorkingBytes));
        Assert.Equal(model.Gguf.File.Url, model.Package.Download.Url);
        Assert.StartsWith("https://huggingface.co/handy-computer/", model.Package.Download.Url.AbsoluteUri);
    }

    [Fact]
    public void VoxtralSmallStaysExperimentalWithItsCappedContext()
    {
        var model = TranscribeCppCatalog.Bind(Runnable(TranscribeCppCatalog.VoxtralSmallId))!;
        Assert.True(model.Gguf!.IsExperimental);
        Assert.Equal(TranscribeCppModels.SmallContextTokens, model.Gguf.ContextTokens);
        Assert.Equal(VoiceModelTier.Experimental, Handy.Single(entry => entry.Id == "voxtral-small-24b-2507-gguf").Tier);
    }

    [Fact]
    public void FamiliesNotYetCheckedOnWindowsAreRefusedWithTheirReason()
    {
        var parakeet = Handy.First(entry => BuiltInEngines.Option(entry, "family") == "parakeet");
        var support = InferenceEngineRegistry.Check(parakeet, AppVersion);
        Assert.Equal(EngineSupport.Rejected, support.Support);
        Assert.Contains("Famille", support.Reason);
        Assert.Null(CatalogModels.Bind(parakeet));
    }

    [Theory]
    [InlineData("https://example.com/handy-computer/Voxtral-gguf/resolve/0123456789abcdef0123456789abcdef01234567/m.gguf", "m.gguf")]
    [InlineData("https://huggingface.co/handy-computer/Voxtral-gguf/resolve/main/m.gguf", "m.gguf")]
    [InlineData("https://huggingface.co/handy-computer/Voxtral-gguf/resolve/0123456789abcdef0123456789abcdef01234567/m.gguf?download=1", "m.gguf")]
    [InlineData("https://huggingface.co/handy-computer/Voxtral-gguf/resolve/0123456789abcdef0123456789abcdef01234567/m.gguf", "autre.gguf")]
    [InlineData("https://huggingface.co/handy-computer/Voxtral-gguf/resolve/0123456789abcdef0123456789abcdef01234567/m.bin", "m.bin")]
    [InlineData("http://huggingface.co/handy-computer/Voxtral-gguf/resolve/0123456789abcdef0123456789abcdef01234567/m.gguf", "m.gguf")]
    public void OnlyAPlainGgufPinnedToACommitOnHuggingFaceIsAccepted(string url, string path)
    {
        var entry = Runnable(TranscribeCppCatalog.VoxtralMiniRealtimeId);
        var refused = entry with
        {
            Download = entry.Download! with { Files = [new VoiceModelFile { Path = path, Url = url, Sha256 = new string('a', 64), Bytes = 1000 }] },
        };
        Assert.Null(TranscribeCppCatalog.GgufOf(refused));
        Assert.Null(TranscribeCppCatalog.Bind(refused));
        Assert.Equal(EngineSupport.Rejected, InferenceEngineRegistry.Check(refused, AppVersion).Support);
    }

    [Fact]
    public void AnEntryWithSeveralFilesIsRefused()
    {
        var entry = Runnable(TranscribeCppCatalog.VoxtralMiniRealtimeId);
        var file = entry.Download!.Files![0];
        Assert.NotNull(TranscribeCppCatalog.GgufOf(entry));
        Assert.Null(TranscribeCppCatalog.GgufOf(entry with { Download = entry.Download with { Files = [file, file] } }));
    }
}
