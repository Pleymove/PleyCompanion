using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech;

/// <summary>
/// 0.12.9: a model download must not flood the main thread. Pocket Estelle reported progress for every chunk read,
/// one post each, and the settings window froze until the download ended.
/// </summary>
public class DownloadProgressCoalescingTests
{
    private sealed class CountingMainThread(bool runsPostsAtOnce) : IMainThread
    {
        private readonly object gate = new();
        private readonly List<Action> queued = [];
        public int PostCount;

        public bool IsMainThread => false;

        public void Post(Action action)
        {
            Interlocked.Increment(ref PostCount);
            if (runsPostsAtOnce) { action(); return; }
            lock (gate) queued.Add(action);
        }

        public int Drain()
        {
            Action[] actions;
            lock (gate) { actions = [.. queued]; queued.Clear(); }
            foreach (var action in actions) action();
            return actions.Length;
        }

        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task<T> InvokeAsync<T>(Func<T> function) => Task.FromResult(function());
        public Task InvokeAsync(Func<Task> function) => function();
    }

    private sealed class NoProcesses : IProcessRunner
    {
        public string? ResolveExecutable(string command) => command;
        public IRunningProcess Start(ProcessLaunchRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProcessRunResult> RunAsync(ProcessLaunchRequest request, string? standardInput = null, TimeSpan? timeout = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>A voice whose install reports <paramref name="reports"/> progress values, then waits for <paramref name="release"/>.</summary>
    private static LocalSpeechVoice Voice(IMainThread mainThread, int reports, Task release)
    {
        var installed = false;
        var package = new VoiceModelPackage("CoalescingTest-" + Guid.NewGuid().ToString("N"), "model",
            new ModelDownload(new Uri("https://example.invalid/model.tar.bz2"), new string('0', 64), 1), _ => installed)
        {
            InstallOverride = async (_, progress, _) =>
            {
                for (var index = 1; index <= reports; index++) progress(index / (double)(reports + 1));
                await release.ConfigureAwait(false);
                installed = true;
            },
        };
        var model = VoiceModelCatalog.Kokoro with { Package = package };
        return new LocalSpeechVoice(model, new NoProcesses(), "PleyCompanion.exe", mainThread);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 400 && !condition(); attempt++) await Task.Delay(10);
        Assert.True(condition());
    }

    [Fact]
    public async Task TwentyThousandProgressReportsPostAtMostOncePerPercent()
    {
        var mainThread = new CountingMainThread(runsPostsAtOnce: true);
        var release = new TaskCompletionSource();
        var voice = Voice(mainThread, 20_000, release.Task);

        voice.Download();
        await WaitUntil(() => voice.State is ModelInstallState.DownloadingState { Fraction: > 0.98 });
        // 100 whole percents at most, plus the first Downloading(0).
        Assert.InRange(mainThread.PostCount, 2, 102);

        release.SetResult();
        await WaitUntil(() => voice.State is ModelInstallState.InstalledState);
    }

    [Fact]
    public async Task AtMostOnePostWaitsAndItCarriesTheLatestState()
    {
        var mainThread = new CountingMainThread(runsPostsAtOnce: false);
        var release = new TaskCompletionSource();
        var voice = Voice(mainThread, 5_000, release.Task);

        voice.Download();
        await Task.Delay(200);
        // Nothing ran on the main thread yet: one post is queued however many reports came in.
        Assert.Equal(1, mainThread.PostCount);
        Assert.Equal(1, mainThread.Drain());
        var shown = Assert.IsType<ModelInstallState.DownloadingState>(voice.State);
        Assert.True(shown.Fraction > 0.98, $"the latest progress shows ({shown.Fraction})");

        release.SetResult();
        await WaitUntil(() => mainThread.PostCount == 2);
        mainThread.Drain();
        Assert.IsType<ModelInstallState.InstalledState>(voice.State);
    }

    [Theory]
    [InlineData(0.101, 0.109, true)]
    [InlineData(0.109, 0.111, false)]
    [InlineData(0.995, 1.0, false)]
    public void SameStepComparesWholePercents(double before, double after, bool same) =>
        Assert.Equal(same, ModelInstallState.IsSameStep(ModelInstallState.Downloading(before), ModelInstallState.Downloading(after)));

    [Fact]
    public void AnyOtherChangeOfStateAlwaysCounts()
    {
        Assert.False(ModelInstallState.IsSameStep(ModelInstallState.Downloading(0.5), ModelInstallState.Unpacking));
        Assert.False(ModelInstallState.IsSameStep(null, ModelInstallState.Downloading(0)));
        Assert.False(ModelInstallState.IsSameStep(ModelInstallState.Installed, ModelInstallState.Installed));
    }
}
