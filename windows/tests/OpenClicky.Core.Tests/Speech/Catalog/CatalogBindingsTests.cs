using OpenClicky.Core.Configuration;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Tests.Speech.Catalog;

[Collection("VoiceCatalogKeys")]
public sealed class CatalogBindingsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "pley-bindings-" + Guid.NewGuid().ToString("N"));
    private readonly VoiceCatalogStore? previous = VoiceCatalogStore.Shared;

    public CatalogBindingsTests()
    {
        OpenClickyPaths.OverrideRoots(root, root);
        CatalogModels.Reset();
    }

    public void Dispose()
    {
        VoiceCatalogStore.Shared = previous;
        CatalogModels.Reset();
        OpenClickyPaths.ResetOverrides();
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    private static VoiceCatalogModel NewWhisper() => VoiceCatalogTests.ArchiveModel("whisper-medium") with
    {
        Engine = InferenceEngineRegistry.SherpaWhisper,
        EngineOptions = new Dictionary<string, string> { ["filePrefix"] = "medium" },
        Languages = ["fr", "en"],
    };

    [Fact]
    public void ANewEntryForAKnownEngineBecomesARunnableModel()
    {
        var model = CatalogBindings.Stt(NewWhisper(), LocalSttEngine.Whisper);

        Assert.NotNull(model);
        Assert.Equal(LocalSttEngine.Whisper, model!.Engine);
        Assert.Equal(["medium-encoder.int8.onnx", "medium-decoder.int8.onnx", "medium-tokens.txt"], model.Files);
        Assert.Equal("Folderwhispermedium", model.Package.StorageFolder);
        Assert.True(model.Hears("fr"));
        Assert.False(model.Hears("de"));
        Assert.False(VoiceModelCatalog.IsBuiltIn(model));
    }

    [Fact]
    public void BuiltInIdsKeepTheirOwnObjects()
    {
        var entry = VoiceCatalogStore.Parse(VoiceCatalogStore.ReadEmbedded(), VoiceCatalogSource.Embedded, "0.14.0")!.Find("parakeet-ultra")!;

        Assert.Same(VoiceModelCatalog.ParakeetUltra, CatalogModels.Bind(entry));
    }

    [Fact]
    public void ANewModelStaysUsableAfterLeavingTheCatalog()
    {
        var entry = NewWhisper();
        CatalogModels.RememberInstalled(entry);
        CatalogModels.Reset();
        VoiceCatalogStore.Shared = null;

        var found = CatalogModels.FindStt("whisper-medium");

        Assert.NotNull(found);
        Assert.Contains(CatalogModels.AllStt(), model => model.Info.Id == "whisper-medium");
        Assert.Same(VoiceModelCatalog.ParakeetV3, VoiceModelCatalog.SelectedParakeet("unknown-model"));
        Assert.Equal("whisper-medium", VoiceModelCatalog.SelectedParakeet("whisper-medium").Info.Id);

        CatalogModels.ForgetInstalled("whisper-medium");
        CatalogModels.Reset();
        Assert.Null(CatalogModels.FindStt("whisper-medium"));
    }

    [Fact]
    public void BuiltInModelsAreNeverWrittenToTheInstalledRecord()
    {
        CatalogModels.RememberInstalled(VoiceCatalogTests.ArchiveModel("parakeet-ultra"));

        Assert.False(File.Exists(CatalogModels.InstalledRecordFile));
    }

    [Fact]
    public void TheHelperOnlyRunsSafeFileNamesForAKnownEngine()
    {
        var good = new ParakeetEngineRequest("", root, "whisper-medium", "fr", "Whisper", ["medium-encoder.int8.onnx", "medium-decoder.int8.onnx", "medium-tokens.txt"]);
        Assert.Equal(LocalSttEngine.Whisper, CatalogBindings.FromHelperRequest(good)!.Engine);

        Assert.Null(CatalogBindings.FromHelperRequest(good with { Files = ["../encoder.onnx", "b", "c"] }));
        Assert.Null(CatalogBindings.FromHelperRequest(good with { Engine = "Shell" }));
        Assert.Null(CatalogBindings.FromHelperRequest(good with { Engine = "7" }));
        Assert.Null(CatalogBindings.FromHelperRequest(good with { Files = ["a", "b"] }));
        Assert.Null(CatalogBindings.FromHelperRequest(good with { Engine = null }));
    }
}
