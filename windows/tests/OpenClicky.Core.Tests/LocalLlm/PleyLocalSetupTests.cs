// Pley Local : l’installation complète (moteur, poids, projecteur) avant tout choix, puis la suppression qui oublie le choix.

using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using OpenClicky.Core.LocalLlm;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Tests.LocalLlm;

public sealed class PleyLocalSetupTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-local-setup-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] engine;
    private readonly byte[] weights = Enumerable.Range(0, 300_000).Select(index => (byte)(index % 251)).ToArray();
    private readonly byte[] projector = Enumerable.Range(0, 50_000).Select(index => (byte)(index % 13)).ToArray();

    public PleyLocalSetupTests()
    {
        Directory.CreateDirectory(folder);
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("llama-server.exe").Open());
            writer.Write("server");
        }
        engine = memory.ToArray();
    }

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private string Models => Path.Combine(folder, "models");
    private string SettingsPath => Path.Combine(folder, "pley-local.json");

    [Fact]
    public async Task EverythingIsInstalledThenChosenAndRemovingTheModelForgetsTheChoice()
    {
        var package = new LlamaCppPackage("test-x64", LlamaBackend.Cpu, CpuArchitecture.X64, "Test", [new EngineArchive("llama-test.zip", engine.Length, Sha(engine))]);
        var model = Model();
        var steps = new List<PleyLocalProgress>();
        using var client = new HttpClient(new Serve(this));

        await PleyLocalSetup.InstallAsync(package, model, Models, steps.Add, engineClient: client, gguf: new GgufDownload(client, _ => long.MaxValue),
            freeSpace: _ => long.MaxValue, settingsPath: SettingsPath);

        Assert.True(LlamaCppInstaller.IsInstalled(package, Models));
        Assert.True(model.IsInstalledIn(Models));
        Assert.Equal(weights, File.ReadAllBytes(model.WeightsPath(Models)));
        var saved = LocalLlmSettings.Load(SettingsPath);
        Assert.Equal(("test-x64", "test-model"), (saved.Package, saved.Model));
        Assert.Equal(("Prêt", 1.0), (steps[^1].Step, steps[^1].Fraction));
        Assert.All(steps, step => Assert.InRange(step.Fraction, 0, 1));
        Assert.Contains(steps, step => step.Step == "Vision du modèle");

        Assert.True(PleyLocalSetup.RemoveModel(model, Models, SettingsPath));
        Assert.False(model.IsInstalledIn(Models));
        Assert.Null(LocalLlmSettings.Load(SettingsPath).Model);
        Assert.Equal("test-x64", LocalLlmSettings.Load(SettingsPath).Package);
    }

    [Fact]
    public async Task ACorruptModelIsNeverChosen()
    {
        var package = new LlamaCppPackage("test-x64", LlamaBackend.Cpu, CpuArchitecture.X64, "Test", [new EngineArchive("llama-test.zip", engine.Length, Sha(engine))]);
        var model = Model() with { Weights = Model().Weights with { Sha256 = new string('d', 64) } };
        using var client = new HttpClient(new Serve(this));

        var error = await Assert.ThrowsAsync<LlamaCppInstallException>(() => PleyLocalSetup.InstallAsync(package, model, Models, _ => { },
            engineClient: client, gguf: new GgufDownload(client, _ => long.MaxValue), freeSpace: _ => long.MaxValue, settingsPath: SettingsPath));

        Assert.Contains("SHA-256", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(SettingsPath));
    }

    private LocalLlmModel Model() => new("test-model", "Modèle test", "Test", 1,
        new GgufFile("test/model", new string('a', 40), "model-Q4_K_M.gguf", Sha(weights), weights.Length, "Q4_K_M"),
        new GgufFile("test/model", new string('a', 40), "mmproj-model.gguf", Sha(projector), projector.Length, "F16"),
        "Apache 2.0", false, true, LocalLlmTier.Light, null, "Test");

    private static string Sha(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    private sealed class Serve(PleyLocalSetupTests test) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!;
            byte[] content = url.Host switch
            {
                "github.com" => test.engine,
                "huggingface.co" when url.AbsolutePath.EndsWith("/mmproj-model.gguf", StringComparison.Ordinal) => test.projector,
                "huggingface.co" => test.weights,
                _ => throw new InvalidOperationException("hôte inattendu " + url.Host),
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
        }
    }
}
