// Pley Local : ses réglages dans leur propre fichier, lus avec prudence et enregistrés sans jamais laisser un fichier à moitié écrit.

using OpenClicky.Core.LocalLlm;

namespace OpenClicky.Core.Tests.LocalLlm;

public sealed class LocalLlmSettingsTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-local-settings-" + Guid.NewGuid().ToString("N"));

    public LocalLlmSettingsTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private string File(string name) => Path.Combine(folder, name);

    [Fact]
    public void AMissingOrBrokenFileMeansNotInstalled()
    {
        Assert.Equal(new LocalLlmSettings(), LocalLlmSettings.Load(File("absent.json")));
        System.IO.File.WriteAllText(File("broken.json"), "{ pas du json");
        Assert.Equal(new LocalLlmSettings(), LocalLlmSettings.Load(File("broken.json")));
        Assert.Null(new LocalLlmSettings().Plan(folder, 4));
    }

    [Fact]
    public void ValuesSurviveASaveAndTheIdleTimeIsKeptReasonable()
    {
        var path = File("pley-local.json");
        Assert.True(LocalLlmSettings.Save(new LocalLlmSettings { Package = "cpu-x64", Model = "qwen3.5-4b", IdleMinutes = 500, Threads = 6, Offload = "none" }, path));
        var json = System.IO.File.ReadAllText(path);
        Assert.Contains("\"package\": \"cpu-x64\"", json, StringComparison.Ordinal);
        Assert.Contains("\"idleMinutes\"", json, StringComparison.Ordinal);
        Assert.False(System.IO.File.Exists(path + ".tmp"));

        var loaded = LocalLlmSettings.Load(path);
        Assert.Equal("qwen3.5-4b", loaded.Model);
        Assert.Equal(120, loaded.IdleMinutes);
        Assert.Equal(6, loaded.Threads);
        Assert.Equal(GpuOffload.None, loaded.OffloadMode);
        Assert.Equal(GpuOffload.Auto, new LocalLlmSettings { Offload = "inconnu" }.OffloadMode);
    }

    [Fact]
    public void UnknownFieldsAreIgnored()
    {
        var path = File("future.json");
        System.IO.File.WriteAllText(path, """{"package":"vulkan-x64","model":"x","idleMinutes":0,"plusTard":true}""");
        var loaded = LocalLlmSettings.Load(path);
        Assert.Equal("vulkan-x64", loaded.Package);
        Assert.Equal(1, loaded.IdleMinutes);
    }

    [Fact]
    public void NoPlanWithoutAnInstalledEngineAndModel()
    {
        Assert.Null(new LocalLlmSettings { Package = "cpu-x64", Model = "inconnu" }.Plan(folder, 4));
        Assert.Null(new LocalLlmSettings { Package = "inconnu" }.Plan(folder, 4));
    }
}
