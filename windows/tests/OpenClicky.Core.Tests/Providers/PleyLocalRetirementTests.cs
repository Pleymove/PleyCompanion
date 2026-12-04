using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;
using Xunit;

namespace OpenClicky.Core.Tests.Providers;

/// <summary>Pley Local retired (4 December 2026): profiles told, never switched silently; only its own files removed.</summary>
public sealed class PleyLocalRetirementTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "pley-local-retired-" + Guid.NewGuid().ToString("N"));
    private string Models => Path.Combine(root, "Models");
    private string AppData => root;

    public PleyLocalRetirementTests() => Directory.CreateDirectory(Models);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { }
    }

    private string Write(string relative, int bytes)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public void ANeverUsedProfileHasNothingToSay()
    {
        Write(Path.Combine("Models", "parakeet-v3", "model.onnx"), 100);
        var leftovers = PleyLocalRetirement.Find(Models, AppData);
        Assert.False(leftovers.Any);
        Assert.Equal(0, leftovers.Bytes);
        Assert.Null(PleyLocalRetirement.Notice(new PleyLocalUse(false, false), leftovers));
    }

    [Fact]
    public void FindsOnlyWhatPleyLocalWrote()
    {
        Write(Path.Combine("Models", "llm-qwen3.5-4b", "model.gguf"), 1000);
        Write(Path.Combine("Models", "llm-gemma-4-e2b", "model.gguf.part"), 500);
        Write(Path.Combine("Models", "llama.cpp", "b12939-vulkan-x64", PleyLocalRetirement.EngineMarker), 10);
        Write(Path.Combine("Models", "llama.cpp", "b12939-vulkan-x64", "llama-server.exe"), 200);
        Write(Path.Combine("Models", "llama.cpp", "_downloads", "llama.zip"), 50);
        Write("pley-local.json", 20);
        // Never Pley Local's: voice models, their engines, an unknown llm folder, an engine folder without the marker.
        Write(Path.Combine("Models", "parakeet-v3", "model.onnx"), 100);
        Write(Path.Combine("Models", "voxtral-mini-4b-realtime", "model.gguf"), 100);
        Write(Path.Combine("Models", "pocket-tts-estelle", "voice.bin"), 100);
        Write(Path.Combine("Models", "llm-mine", "model.gguf"), 100);
        Write(Path.Combine("Models", "llama.cpp", "my-own-build", "llama-server.exe"), 100);
        Write("shell.json", 10);

        var leftovers = PleyLocalRetirement.Find(Models, AppData);

        Assert.Equal(4, leftovers.Folders.Count);
        Assert.Contains(Path.Combine(Models, "llm-qwen3.5-4b"), leftovers.Folders);
        Assert.Contains(Path.Combine(Models, "llm-gemma-4-e2b"), leftovers.Folders);
        Assert.Contains(Path.Combine(Models, "llama.cpp", "b12939-vulkan-x64"), leftovers.Folders);
        Assert.Contains(Path.Combine(Models, "llama.cpp", "_downloads"), leftovers.Folders);
        Assert.Equal([Path.Combine(AppData, "pley-local.json")], leftovers.Files);
        Assert.Equal(1000 + 500 + 10 + 200 + 50 + 20, leftovers.Bytes);
    }

    [Fact]
    public void RemovesItsFilesAndKeepsEverythingElse()
    {
        Write(Path.Combine("Models", "llm-qwen3.5-9b", "model.gguf"), 1000);
        Write(Path.Combine("Models", "llama.cpp", "b12939-cpu-x64", PleyLocalRetirement.EngineMarker), 10);
        Write("pley-local.json", 20);
        var parakeet = Write(Path.Combine("Models", "parakeet-v3", "model.onnx"), 100);
        var estelle = Write(Path.Combine("Models", "pocket-tts-estelle", "voice.bin"), 100);
        var shell = Write("shell.json", 10);

        var cleanup = PleyLocalRetirement.Remove(Models, AppData);

        Assert.Equal(0, cleanup.Failures);
        Assert.Equal(1030, cleanup.FreedBytes);
        Assert.False(Directory.Exists(Path.Combine(Models, "llm-qwen3.5-9b")));
        Assert.False(Directory.Exists(Path.Combine(Models, "llama.cpp")));
        Assert.False(File.Exists(Path.Combine(AppData, "pley-local.json")));
        Assert.True(File.Exists(parakeet));
        Assert.True(File.Exists(estelle));
        Assert.True(File.Exists(shell));
        Assert.False(PleyLocalRetirement.Find(Models, AppData).Any);
        Assert.Contains("libérés", PleyLocalRetirement.CleanupSentence(cleanup));
    }

    [Fact]
    public void AnEngineFolderHoldingSomethingElseIsKept()
    {
        Write(Path.Combine("Models", "llama.cpp", "b12939-cpu-x64", PleyLocalRetirement.EngineMarker), 10);
        var own = Write(Path.Combine("Models", "llama.cpp", "my-own-build", "llama-server.exe"), 100);

        PleyLocalRetirement.Remove(Models, AppData);

        Assert.False(Directory.Exists(Path.Combine(Models, "llama.cpp", "b12939-cpu-x64")));
        Assert.True(File.Exists(own));
    }

    [Fact]
    public void ShellJsonNamingPleyLocalIsReadAsUsed()
    {
        Assert.Equal(new PleyLocalUse(true, false), PleyLocalRetirement.UseIn(new OpenClickyShellSettings { AnswerSource = "pleyLocal" }));
        Assert.Equal(new PleyLocalUse(false, true), PleyLocalRetirement.UseIn(new OpenClickyShellSettings { AnswerSource = "mistral", AnswerFallbackSource = "pleyLocal" }));
        Assert.False(PleyLocalRetirement.UseIn(new OpenClickyShellSettings()).Any);
    }

    [Fact]
    public void PleyLocalIsRetiredNeverOfferedNorRouted()
    {
        Assert.Equal(AnswerSource.PleyLocal, AnswerSources.FromRawValue("pleyLocal"));
        Assert.True(AnswerSource.PleyLocal.IsRetired());
        Assert.DoesNotContain(AnswerSource.PleyLocal, ProviderCatalog.Offered);
        var credentials = new ProviderCredentials(null, "a", null, mistralKey: "m");
        Assert.False(credentials.CanAnswer(AnswerSource.PleyLocal));
        Assert.DoesNotContain(AnswerSource.PleyLocal, credentials.AnswerSourcesInOrder);
    }

    [Fact]
    public void AMainPleyLocalIsNeverReplacedSilently()
    {
        // Keys for other providers exist, but none was chosen: nothing answers, and the sentence says why.
        var credentials = new ProviderCredentials(null, "a", null, mistralKey: "m", preferredAnswerSource: AnswerSource.PleyLocal);
        var route = ProviderRouter.Route(ProviderCapability.Claude, credentials);
        Assert.Null(route.AnsweringSource);
        Assert.Equal(ProviderCatalog.PleyLocalRetiredNote, route.UnavailableSentence);
        Assert.Contains(ProviderPage.MainChoices(credentials), choice => choice.Id == "pleyLocal" && choice.Title == "Pley Local (retiré)");
    }

    [Fact]
    public void OnlyTheChosenBackupStandsIn()
    {
        var credentials = new ProviderCredentials(null, "a", null, mistralKey: "m",
            preferredAnswerSource: AnswerSource.PleyLocal, fallbackAnswerSource: AnswerSource.Mistral);
        var route = ProviderRouter.Route(ProviderCapability.Claude, credentials);
        Assert.Equal(AnswerSource.Mistral, route.AnsweringSource);
        Assert.Equal(AnswerSource.PleyLocal, route.StandsInFor);
    }

    [Fact]
    public void TheNoticeSaysWhatChangedAndOffersTheRemoval()
    {
        var leftovers = new PleyLocalLeftovers(["x"], [], 2_830_000_000);
        var main = PleyLocalRetirement.Notice(new PleyLocalUse(true, false), leftovers)!;
        Assert.Equal(PleyLocalRetirement.Title, main.Title);
        Assert.Contains("Rien n’a été changé à votre place", main.Detail);
        Assert.Contains("2,8 Go", main.Detail);
        Assert.Contains("modèles vocaux", main.Detail);
        Assert.Equal("Supprimer ses fichiers (2,8 Go)", main.RemoveLabel);

        var standingIn = PleyLocalRetirement.Notice(new PleyLocalUse(true, false), PleyLocalLeftovers.None, "Mistral")!;
        Assert.Contains("votre secours, Mistral, répond à sa place", standingIn.Detail);
        Assert.Null(standingIn.RemoveLabel);

        var backup = PleyLocalRetirement.Notice(new PleyLocalUse(false, true), PleyLocalLeftovers.None)!;
        Assert.Contains("fournisseur de secours", backup.Detail);

        var settingsOnly = PleyLocalRetirement.Notice(new PleyLocalUse(false, false), new PleyLocalLeftovers([], ["pley-local.json"], 0))!;
        Assert.Equal("Supprimer ses réglages", settingsOnly.RemoveLabel);
    }
}
