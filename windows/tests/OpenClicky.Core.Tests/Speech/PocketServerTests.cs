// Estelle kept ready: the official Pocket TTS server started once on the loopback address, its streamed WAV made
// whole, and every way it can fail handing the piece back to the one-process-per-piece path.

using System.Net;
using System.Threading.Channels;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech;

public class PocketServerTests
{
    [Theory]
    [InlineData("INFO: Server running on http://127.0.0.1:53817 (Press CTRL+C to quit)", 53817)]
    [InlineData("INFO: Server running on http://127.0.0.1:8000 (Press CTRL+C to quit)", 8000)]
    [InlineData("INFO: Server running on http://localhost:8000 (Press CTRL+C to quit)", null)]
    [InlineData("INFO: Server running on http://0.0.0.0:8000 (Press CTRL+C to quit)", null)]
    [InlineData("INFO: Server running on http://127.0.0.1:99999 (Press CTRL+C to quit)", null)]
    [InlineData("INFO: Started server process [1234]", null)]
    public void ThePortComesOnlyFromTheLoopbackLine(string line, int? port) => Assert.Equal(port, PocketServer.PortFromLogLine(line));

    [Fact]
    public void TheServerListensOnLoopbackWithTheSameConfigAndVoiceAsGenerate()
    {
        var arguments = PocketServer.ServeArguments;
        Assert.Equal("serve", arguments[0]);
        Assert.Equal("127.0.0.1", arguments[arguments.ToList().IndexOf("--host") + 1]);
        Assert.Equal("0", arguments[arguments.ToList().IndexOf("--port") + 1]);
        Assert.Equal("french.yaml", arguments[arguments.ToList().IndexOf("--config") + 1]);
        Assert.Equal("estelle.safetensors", arguments[arguments.ToList().IndexOf("--default-voice") + 1]);
        Assert.DoesNotContain("--quantize", arguments);
    }

    [Fact]
    public void AStreamedHeaderGetsItsRealSizes()
    {
        var wav = StreamedWav(sampleCount: 100);
        Assert.True(PocketServer.FixStreamedWavSizes(wav));
        Assert.Equal(36 + 200, BitConverter.ToInt32(wav, 4));
        Assert.Equal(200, BitConverter.ToInt32(wav, 40));
    }

    [Fact]
    public void AnythingButACanonicalPcmWavIsRefused()
    {
        Assert.False(PocketServer.FixStreamedWavSizes(new byte[10]));
        Assert.False(PocketServer.FixStreamedWavSizes(StreamedWav(sampleCount: 0)));
        var notWav = StreamedWav(sampleCount: 4);
        notWav[0] = (byte)'X';
        Assert.False(PocketServer.FixStreamedWavSizes(notWav));
        var odd = StreamedWav(sampleCount: 4).Append((byte)1).ToArray();
        Assert.True(PocketServer.FixStreamedWavSizes(odd));
        Assert.Equal(8, BitConverter.ToInt32(odd, 40));
    }

    [Fact]
    public async Task OneServerAnswersEveryPieceAndTheTextGoesInTheForm()
    {
        var runner = new FakeServerRunner();
        var handler = new FakeTts();
        using var server = new PocketServer(runner, () => @"C:\models\french", handler) { IdleLimit = () => null };
        var firstAudio = 0;
        var first = await server.SynthesizeAsync("Bonjour Pierre.", () => firstAudio++);
        var second = await server.SynthesizeAsync("Deuxième phrase, avec « guillemets » & symboles.");
        Assert.Equal(1, runner.StartCount);
        Assert.True(runner.LastRequest!.EndsWithApp);
        Assert.Equal(@"C:\models\french", runner.LastRequest.WorkingDirectory);
        Assert.Equal(Path.Combine(@"C:\models\french", "pocket-tts.exe"), runner.LastRequest.Command);
        Assert.Equal(1, firstAudio);
        Assert.Equal(["Bonjour Pierre.", "Deuxième phrase, avec « guillemets » & symboles."], handler.Texts);
        Assert.Equal(new Uri("http://127.0.0.1:53817/tts"), handler.LastUri);
        Assert.Equal(first.Length - 44, BitConverter.ToInt32(first, 40));
        Assert.True(server.IsRunning);
        Assert.True(await server.StopAsync());
        Assert.False(server.IsRunning);
        Assert.False(await server.StopAsync());
        await server.SynthesizeAsync("Encore.");
        Assert.Equal(2, runner.StartCount);
        _ = second;
    }

    [Fact]
    public async Task AServerThatEndsBeforeServingIsAFailureNotAHang()
    {
        var runner = new FakeServerRunner { ExitBeforeServing = true };
        using var server = new PocketServer(runner, () => "m", new FakeTts());
        await Assert.ThrowsAsync<PocketServerException>(() => server.SynthesizeAsync("Bonjour."));
        Assert.False(server.IsRunning);
    }

    [Fact]
    public async Task ARefusedOrBrokenAnswerIsAFailure()
    {
        using var refused = new PocketServer(new FakeServerRunner(), () => "m", new FakeTts { Status = HttpStatusCode.InternalServerError });
        await Assert.ThrowsAsync<PocketServerException>(() => refused.SynthesizeAsync("Bonjour."));
        using var garbage = new PocketServer(new FakeServerRunner(), () => "m", new FakeTts { Body = new byte[100] });
        await Assert.ThrowsAsync<PocketServerException>(() => garbage.SynthesizeAsync("Bonjour."));
    }

    [Fact]
    public async Task TheCallersCancellationStaysACancellation()
    {
        using var server = new PocketServer(new FakeServerRunner(), () => "m", new FakeTts { Delay = TimeSpan.FromSeconds(30) });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => server.SynthesizeAsync("Bonjour.", cancellationToken: cancellation.Token));
        Assert.False(server.IsSetAside);
    }

    [Fact]
    public async Task AFailureSetsTheServerAsideForAWhileThenItIsTriedAgain()
    {
        var clock = DateTimeOffset.Parse("2026-12-01T22:00:00Z");
        var runner = new FakeServerRunner();
        using var server = new PocketServer(runner, () => "m", new FakeTts(), () => clock);
        await server.EnsureStartedAsync();
        await server.SetAsideAsync(new PocketServerException("test"));
        Assert.True(server.IsSetAside);
        Assert.False(server.IsRunning);
        clock += PocketServer.SetAsideAfterFailure - TimeSpan.FromSeconds(1);
        Assert.True(server.IsSetAside);
        clock += TimeSpan.FromSeconds(2);
        Assert.False(server.IsSetAside);
    }

    [Fact]
    public async Task AQuietServerEndsOnItsOwn()
    {
        var runner = new FakeServerRunner();
        using var server = new PocketServer(runner, () => "m", new FakeTts()) { IdleLimit = () => TimeSpan.FromMilliseconds(50) };
        await server.SynthesizeAsync("Bonjour.");
        for (var waited = 0; waited < 500 && server.IsRunning; waited++) await Task.Delay(20);
        Assert.False(server.IsRunning);
        Assert.True(runner.LastProcess!.WasKilled);
    }

    [Fact]
    public async Task AServerThatDiedIsReplacedOnTheNextPiece()
    {
        var runner = new FakeServerRunner();
        using var server = new PocketServer(runner, () => "m", new FakeTts()) { IdleLimit = () => null };
        await server.SynthesizeAsync("Un.");
        runner.LastProcess!.Kill();
        for (var waited = 0; waited < 1000 && server.IsRunning; waited++) await Task.Delay(10);
        Assert.False(server.IsRunning);
        await server.SynthesizeAsync("Deux.");
        Assert.Equal(2, runner.StartCount);
    }

    [Theory]
    [InlineData(null, LocalVoiceKeepReady.Off)]
    [InlineData("", LocalVoiceKeepReady.Off)]
    [InlineData("unknown", LocalVoiceKeepReady.Off)]
    [InlineData("off", LocalVoiceKeepReady.Off)]
    [InlineData("always", LocalVoiceKeepReady.Always)]
    [InlineData("Listening", LocalVoiceKeepReady.WhileTalking)]
    public void TheStoredChoiceKeepsTheDefaultWhenUnsetOrUnknown(string? stored, LocalVoiceKeepReady expected)
    {
        Assert.Equal(expected, LocalVoiceKeepReadyChoices.FromStored(stored));
        Assert.Equal(expected, LocalVoiceKeepReadyChoices.FromStored(expected.StoredValue()));
    }

    internal static byte[] StreamedWav(int sampleCount)
    {
        var header = new List<byte>();
        header.AddRange("RIFF"u8.ToArray());
        header.AddRange(BitConverter.GetBytes(36u + 2_000_000_000u));
        header.AddRange("WAVEfmt "u8.ToArray());
        header.AddRange(BitConverter.GetBytes(16));
        header.AddRange(BitConverter.GetBytes((short)1));
        header.AddRange(BitConverter.GetBytes((short)1));
        header.AddRange(BitConverter.GetBytes(24_000));
        header.AddRange(BitConverter.GetBytes(48_000));
        header.AddRange(BitConverter.GetBytes((short)2));
        header.AddRange(BitConverter.GetBytes((short)16));
        header.AddRange("data"u8.ToArray());
        header.AddRange(BitConverter.GetBytes(2_000_000_000u));
        header.AddRange(new byte[sampleCount * 2]);
        return header.ToArray();
    }

    private sealed class FakeTts : HttpMessageHandler
    {
        public readonly List<string> Texts = [];
        public Uri? LastUri;
        public HttpStatusCode Status = HttpStatusCode.OK;
        public byte[]? Body;
        public TimeSpan Delay = TimeSpan.Zero;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            var form = await request.Content!.ReadAsStringAsync(cancellationToken);
            Texts.Add(Uri.UnescapeDataString(form["text=".Length..].Replace('+', ' ')));
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
            return new HttpResponseMessage(Status) { Content = new ByteArrayContent(Body ?? StreamedWav(2400)) };
        }
    }

    private sealed class FakeServerRunner : IProcessRunner
    {
        public int StartCount;
        public ProcessLaunchRequest? LastRequest;
        public FakeServerProcess? LastProcess;
        public bool ExitBeforeServing;

        public string? ResolveExecutable(string command) => command;

        public IRunningProcess Start(ProcessLaunchRequest request, CancellationToken cancellationToken = default)
        {
            StartCount++;
            LastRequest = request;
            LastProcess = new FakeServerProcess();
            if (ExitBeforeServing)
            {
                LastProcess.Log("ERROR: cannot load the model");
                LastProcess.Kill();
            }
            else
            {
                LastProcess.Log("INFO: Started server process [42]");
                LastProcess.Log("INFO: Server running on http://127.0.0.1:53817 (Press CTRL+C to quit)");
            }
            return LastProcess;
        }

        public Task<ProcessRunResult> RunAsync(ProcessLaunchRequest request, string? standardInput = null, TimeSpan? timeout = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeServerProcess : IRunningProcess
    {
        private readonly Channel<string> output = Channel.CreateUnbounded<string>();
        private readonly Channel<string> errors = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource<int> exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool WasKilled { get; private set; }
        public int ProcessId => 42;
        public ChannelReader<string> StandardOutputLines => output.Reader;
        public ChannelReader<string> StandardErrorLines => errors.Reader;

        public void Log(string line) => errors.Writer.TryWrite(line);

        public Task WriteLineAsync(string line, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void CloseStandardInput() { }

        public void Kill()
        {
            WasKilled = true;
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
