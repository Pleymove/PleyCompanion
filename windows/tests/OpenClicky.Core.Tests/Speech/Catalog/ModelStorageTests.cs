using OpenClicky.Core.Configuration;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Tests.Speech.Catalog;

public sealed class ModelStorageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "pley-storage-" + Guid.NewGuid().ToString("N"));

    public ModelStorageTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    private string Models()
    {
        var models = Path.Combine(root, "Models");
        Directory.CreateDirectory(Path.Combine(models, "ParakeetUltra", "sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8"));
        File.WriteAllBytes(Path.Combine(models, "ParakeetUltra", "sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8", "encoder.int8.onnx"), new byte[300_000]);
        File.WriteAllText(Path.Combine(models, "ParakeetUltra", "sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8", "tokens.txt"), "a 1");
        Directory.CreateDirectory(Path.Combine(models, "PocketEstelle", "french"));
        File.WriteAllText(Path.Combine(models, "PocketEstelle", "french", "verified-v1"), "v4");
        File.WriteAllBytes(Path.Combine(models, "WhisperTurbo.partial"), [1, 2]);
        return models;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryModelArrivesVerifiedAndTheOldFolderIsLeftUntilRemoved(bool copy)
    {
        var current = Models();
        var target = ModelStorage.TargetFor(Path.Combine(root, "D"));
        Assert.Null(ModelStorage.CheckTarget(current, target, ModelStorage.SizeOf(current)));

        await ModelStorage.MoveAsync(current, target, null, CancellationToken.None, forceCopy: copy);

        Assert.Equal(300_000, new FileInfo(Path.Combine(target, "ParakeetUltra", "sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8", "encoder.int8.onnx")).Length);
        Assert.Equal("v4", File.ReadAllText(Path.Combine(target, "PocketEstelle", "french", "verified-v1")));
        Assert.False(File.Exists(Path.Combine(target, "WhisperTurbo.partial")) && copy);
        if (copy) Assert.True(File.Exists(Path.Combine(current, "PocketEstelle", "french", "verified-v1")));
        Assert.True(ModelStorage.RemoveOld(current));
        Assert.False(Directory.Exists(current));
    }

    [Fact]
    public void ThePickedFolderGetsItsOwnSubfolder()
    {
        Assert.Equal(Path.Combine(root, "D", ModelStorage.FolderName), ModelStorage.TargetFor(Path.Combine(root, "D")));
        Assert.Equal(Path.Combine(root, "D", ModelStorage.FolderName), ModelStorage.TargetFor(Path.Combine(root, "D", ModelStorage.FolderName)));
    }

    [Fact]
    public void ATargetInsideTheModelsOrNotEmptyIsRefused()
    {
        var current = Models();
        var busy = Path.Combine(root, "Busy");
        Directory.CreateDirectory(busy);
        File.WriteAllText(Path.Combine(busy, "mine.txt"), "x");

        Assert.NotNull(ModelStorage.CheckTarget(current, Path.Combine(current, "Inside"), 1));
        Assert.NotNull(ModelStorage.CheckTarget(current, current, 1));
        Assert.NotNull(ModelStorage.CheckTarget(current, busy, 1));
        Assert.NotNull(ModelStorage.CheckTarget(current, "relative/path", 1));
    }

    [Fact]
    public void SizeCountsEveryFile()
    {
        var current = Models();

        Assert.Equal(300_000 + 3 + 2 + 2, ModelStorage.SizeOf(current));
        Assert.Equal(0, ModelStorage.SizeOf(Path.Combine(root, "absent")));
    }

    [Fact]
    public void AStoredFolderMovesTheModelsDirectoryAndResetRestoresTheDefault()
    {
        try
        {
            OpenClickyPaths.UseModelsDirectory(ModelStorage.StoredFolder(Path.Combine(root, "E")));
            Assert.Equal(Path.Combine(root, "E"), OpenClickyPaths.ModelsDirectory);
            Assert.Null(ModelStorage.StoredFolder("   "));
        }
        finally
        {
            OpenClickyPaths.UseModelsDirectory(null);
        }
        Assert.Equal(OpenClickyPaths.DefaultModelsDirectory, OpenClickyPaths.ModelsDirectory);
    }
}
