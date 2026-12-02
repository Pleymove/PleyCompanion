using System.Text.Json.Nodes;
using OpenClicky.Core.PleyMemory;
using Xunit;

namespace OpenClicky.Core.Tests.PleyMemory;

public sealed class ObsidianSetupTests : IDisposable
{
    private readonly TempVault home = new(withObsidianFolder: false);

    public void Dispose() => home.Dispose();

    private ObsidianEnvironment Environment(bool protocol = false, params string[] roots) =>
        new(Path.Combine(home.Root, "Roaming"), Path.Combine(home.Root, "Local"), Path.Combine(home.Root, "Programmes"), roots, protocol);

    private string Folder(string relative)
    {
        var path = Path.Combine(home.Root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void FindsNothingOnAFreshPc()
    {
        var detection = ObsidianSetup.Detect(Environment(false, Folder("Documents")));
        Assert.False(detection.IsInstalled);
        Assert.Empty(detection.Vaults);
        Assert.Contains("créer un coffre", detection.Sentence);
    }

    [Fact]
    public void FindsObsidianAndTheVaultsItKnows()
    {
        home.Write("Local/Programs/Obsidian/Obsidian.exe", "exe");
        var personal = Folder("Documents/Perso");
        var work = Folder("Travail/Notes");
        var config = new JsonObject
        {
            ["vaults"] = new JsonObject
            {
                ["a1"] = new JsonObject { ["path"] = work, ["ts"] = 1_700_000_000_000 },
                ["b2"] = new JsonObject { ["path"] = personal, ["ts"] = 1_600_000_000_000, ["open"] = true },
                ["c3"] = new JsonObject { ["path"] = Path.Combine(home.Root, "Disparu") },
                ["d4"] = new JsonObject { ["path"] = "relatif/chemin" },
            },
        };
        home.Write("Roaming/obsidian/obsidian.json", config.ToJsonString());
        var detection = ObsidianSetup.Detect(Environment());
        Assert.True(detection.IsInstalled);
        Assert.EndsWith("Obsidian.exe", detection.ExecutablePath);
        Assert.Equal(["Perso", "Notes"], detection.Vaults.Select(vault => vault.Name));
        Assert.True(detection.Vaults[0].IsOpen);
        Assert.All(detection.Vaults, vault => Assert.True(vault.KnownToObsidian));
    }

    [Fact]
    public void FindsVaultsInTheUsualFoldersButNotInHiddenOnes()
    {
        var documents = Folder("Documents");
        Folder("Documents/Coffre/.obsidian");
        Folder("Documents/Projets/Wiki/.obsidian");
        Folder("Documents/A/B/Trop profond/.obsidian");
        Folder("Documents/.cache/Caché/.obsidian");
        var detection = ObsidianSetup.Detect(Environment(true, documents));
        Assert.True(detection.IsInstalled);
        Assert.Equal(["Coffre", "Wiki"], detection.Vaults.Select(vault => vault.Name).Order(StringComparer.Ordinal));
        Assert.All(detection.Vaults, vault => Assert.False(vault.KnownToObsidian));
    }

    [Fact]
    public void ABrokenObsidianFileIsIgnored()
    {
        Assert.Empty(ObsidianSetup.ParseKnownVaults("{ pas du json"));
        Assert.Empty(ObsidianSetup.ParseKnownVaults("[1, 2]"));
        Assert.Empty(ObsidianSetup.ParseKnownVaults("{\"vaults\": {\"x\": {\"path\": 3}}}"));
    }

    [Fact]
    public void CreatesAVaultWithAWelcomeNote()
    {
        var documents = Folder("Documents");
        var created = ObsidianSetup.CreateVault(documents, "Pley Vault");
        Assert.Null(created.Problem);
        Assert.True(Directory.Exists(Path.Combine(created.Path!, ".obsidian")));
        Assert.Contains("#prive", File.ReadAllText(Path.Combine(created.Path!, ObsidianSetup.WelcomeNoteName)));
        Assert.True(ObsidianVault.Check(created.Path).LooksLikeObsidian);

        // Again: the vault is kept as it is.
        var again = ObsidianSetup.CreateVault(documents, "Pley Vault");
        Assert.True(again.AlreadyExisted);
        Assert.Equal(created.Path, again.Path);
    }

    [Fact]
    public void NeverCreatesOverAFolderInUseOrWithABadName()
    {
        var documents = Folder("Documents");
        home.Write("Documents/Factures/janvier.pdf", "x");
        Assert.NotNull(ObsidianSetup.CreateVault(documents, "Factures").Problem);
        Assert.NotNull(ObsidianSetup.CreateVault(documents, "  ").Problem);
        Assert.NotNull(ObsidianSetup.CreateVault(documents, "CON").Problem);
        Assert.NotNull(ObsidianSetup.CreateVault(Path.Combine(home.Root, "absent"), "Coffre").Problem);
        Assert.NotNull(ObsidianSetup.CreateVault("relatif", "Coffre").Problem);
        Assert.Equal("Mes notes", ObsidianSetup.CleanVaultName("../Mes notes"));
        Assert.Equal("ab", ObsidianSetup.CleanVaultName("a/b"));
    }

    [Fact]
    public void BuildsTheLinkToOpenAVaultOrANote()
    {
        var vault = Folder("Mon coffre");
        Assert.StartsWith("obsidian://open?path=", ObsidianSetup.OpenLink(vault));
        Assert.Contains(Uri.EscapeDataString(Path.Combine(vault, "Notes", "Idée.md")), ObsidianSetup.OpenLink(vault, "Notes/Idée.md"));
        home.Write("Mon coffre/Notes/Idée.md", "x");
        Assert.NotNull(ObsidianSetup.NotePath(vault, "Notes/Idée.md"));
        Assert.Null(ObsidianSetup.NotePath(vault, "../secret.md"));
        Assert.Null(ObsidianSetup.NotePath(vault, "Notes/absente.md"));
        home.Write("Mon coffre/script.bat", "x");
        Assert.Null(ObsidianSetup.NotePath(vault, "script.bat"));
    }
}
