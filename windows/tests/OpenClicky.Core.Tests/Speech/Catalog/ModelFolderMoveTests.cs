using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Tests.Speech.Catalog;

// The move lease is process-wide: these tests run alone so that no other test's download meets it.
[CollectionDefinition("ModelFolderMove", DisableParallelization = true)]
public sealed class ModelFolderMoveCollection;

/// <summary>Revue Codex (PR #75): a folder move and the model downloads exclude each other, and an unsaved move is undone.</summary>
[Collection("ModelFolderMove")]
public sealed class ModelFolderMoveTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "pley-move-" + Guid.NewGuid().ToString("N"));

    public ModelFolderMoveTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    private sealed class NoProcesses : IProcessRunner
    {
        public string? ResolveExecutable(string command) => command;
        public IRunningProcess Start(ProcessLaunchRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProcessRunResult> RunAsync(ProcessLaunchRequest request, string? standardInput = null, TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static LocalSpeechVoice Voice(Task release)
    {
        var installed = false;
        var package = new VoiceModelPackage("MoveTest-" + Guid.NewGuid().ToString("N"), "model",
            new ModelDownload(new Uri("https://example.invalid/model.tar.bz2"), new string('0', 64), 1), _ => installed)
        {
            InstallOverride = async (_, _, _) =>
            {
                await release.ConfigureAwait(false);
                installed = true;
            },
        };
        return new LocalSpeechVoice(VoiceModelCatalog.Kokoro with { Package = package }, new NoProcesses(), "PleyCompanion.exe", null);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 400 && !condition(); attempt++) await Task.Delay(10);
        Assert.True(condition());
    }

    [Fact]
    public async Task NoDownloadStartsWhileTheFolderIsMoving()
    {
        var voice = Voice(Task.CompletedTask);
        using (var lease = ModelStorage.TryBeginMove())
        {
            Assert.NotNull(lease);
            Assert.True(ModelStorage.IsMoving);
            Assert.Null(ModelStorage.TryBeginMove());

            voice.Download();

            var refused = Assert.IsType<ModelInstallState.FailedState>(voice.State);
            Assert.Equal(ModelStorage.MovingMessage, refused.Message);
        }

        Assert.False(ModelStorage.IsMoving);
        voice.Download();
        await WaitUntil(() => voice.State is ModelInstallState.InstalledState);
    }

    [Fact]
    public async Task NoMoveStartsWhileADownloadRuns()
    {
        var release = new TaskCompletionSource();
        var voice = Voice(release.Task);
        voice.Download();
        Assert.IsType<ModelInstallState.DownloadingState>(voice.State);

        Assert.Null(ModelStorage.TryBeginMove());

        release.SetResult();
        await WaitUntil(() => voice.State is ModelInstallState.InstalledState);
        using var lease = ModelStorage.TryBeginMove();
        Assert.NotNull(lease);
    }

    [Fact]
    public void AFolderTheSettingsCouldNotSaveIsNotUsed()
    {
        var before = OpenClickyPaths.ModelsDirectory;
        var target = Path.Combine(root, "Elsewhere", ModelStorage.FolderName);

        Assert.False(ModelStorage.SaveFolder(target, _ => false));

        Assert.Equal(before, OpenClickyPaths.ModelsDirectory);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnsavedMoveIsUndone(bool copy)
    {
        var current = Path.Combine(root, "Models");
        Directory.CreateDirectory(Path.Combine(current, "ParakeetUltra"));
        File.WriteAllBytes(Path.Combine(current, "ParakeetUltra", "encoder.int8.onnx"), new byte[50_000]);
        var target = ModelStorage.TargetFor(Path.Combine(root, "D"));
        Assert.Null(ModelStorage.CheckTarget(current, target, ModelStorage.SizeOf(current)));
        await ModelStorage.MoveAsync(current, target, null, CancellationToken.None, forceCopy: copy);

        Assert.True(ModelStorage.UndoMove(current, target));

        Assert.Equal(50_000, new FileInfo(Path.Combine(current, "ParakeetUltra", "encoder.int8.onnx")).Length);
        Assert.False(Directory.Exists(target));
    }
}
