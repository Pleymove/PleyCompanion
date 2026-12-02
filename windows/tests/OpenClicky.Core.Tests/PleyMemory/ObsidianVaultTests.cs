using OpenClicky.Core.PleyMemory;
using Xunit;

namespace OpenClicky.Core.Tests.PleyMemory;

/// <summary>A vault in a temporary folder.</summary>
internal sealed class TempVault : IDisposable
{
    public TempVault(bool withObsidianFolder = true)
    {
        Root = Path.Combine(Path.GetTempPath(), $"pley-vault-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Root);
        if (withObsidianFolder) Directory.CreateDirectory(Path.Combine(Root, ".obsidian"));
    }

    public string Root { get; }

    public string Write(string relativePath, string text)
    {
        var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public sealed class ObsidianVaultTests : IDisposable
{
    private readonly TempVault vault = new();

    public void Dispose() => vault.Dispose();

    [Fact]
    public void ChecksTheChosenFolder()
    {
        var check = ObsidianVault.Check(vault.Root);
        Assert.True(check.IsUsable);
        Assert.True(check.LooksLikeObsidian);
        using var plain = new TempVault(withObsidianFolder: false);
        Assert.True(ObsidianVault.Check(plain.Root).IsUsable);
        Assert.False(ObsidianVault.Check(plain.Root).LooksLikeObsidian);
        Assert.False(ObsidianVault.Check(Path.Combine(vault.Root, "absent")).IsUsable);
        Assert.False(ObsidianVault.Check("relatif/coffre").IsUsable);
        Assert.False(ObsidianVault.Check("").IsUsable);
        Assert.False(ObsidianVault.Check(Path.GetPathRoot(vault.Root)).IsUsable);
    }

    [Theory]
    [InlineData("PleyCompanion", "PleyCompanion")]
    [InlineData(" Assistant / Mémoire ", "Assistant/Mémoire")]
    [InlineData("Assistant\\Mémoire", "Assistant/Mémoire")]
    [InlineData("../dehors", null)]
    [InlineData(".obsidian", null)]
    [InlineData("C:/Windows", null)]
    [InlineData("/racine", null)]
    [InlineData("a/b/c/d/e", null)]
    [InlineData("nom?", null)]
    [InlineData("", null)]
    public void CleansTheFolderName(string folder, string? expected) => Assert.Equal(expected, ObsidianVault.CleanFolderName(folder));

    [Fact]
    public void TheMemoryFileStaysInsideTheVault()
    {
        var path = ObsidianVault.MemoryFilePath(vault.Root, "Assistant/Mémoire")!;
        Assert.True(ObsidianVault.IsInside(path, vault.Root));
        Assert.EndsWith(ObsidianVault.MemoryFileName, path);
        // An unsafe folder falls back to the default one, still inside.
        var fallback = ObsidianVault.MemoryFilePath(vault.Root, "../../ailleurs")!;
        Assert.Equal(Path.Combine(vault.Root, "PleyCompanion", ObsidianVault.MemoryFileName), fallback);
    }

    [Fact]
    public void IndexesNotesButNeverHiddenPrivateOrItsOwnFile()
    {
        vault.Write("Recettes/Gâteau au chocolat.md", "# Gâteau\nFarine, œufs, chocolat noir 70 %.");
        vault.Write("Voyages.md", "---\ntags: [voyage]\n---\nJapon en avril : Kyoto, Nara.");
        vault.Write("Journal.md", "---\nprivate: true\n---\nTrès personnel.");
        vault.Write("Santé.md", "Rendez-vous #prive chez le médecin.");
        vault.Write("Banque.md", "---\npley: false\n---\nComptes.");
        vault.Write(".obsidian/workspace.md", "interne");
        vault.Write(".trash/Ancienne.md", "jetée");
        vault.Write("PleyCompanion/Pley Memory.md", "- Je préfère le thé.");
        vault.Write("image.png", "pas une note");
        var index = ObsidianVault.BuildIndex(vault.Root, "PleyCompanion");
        Assert.Equal(["Recettes/Gâteau au chocolat.md", "Voyages.md"], index.Notes.Select(note => note.RelativePath).Order(StringComparer.Ordinal));
        Assert.Equal(3, index.SkippedPrivate);
        var voyages = index.Notes.Single(note => note.Title == "Voyages");
        Assert.Equal("Japon en avril : Kyoto, Nara.", voyages.Text);
    }

    [Fact]
    public void ABigFileIsSkippedAndALongNoteIsCut()
    {
        vault.Write("Énorme.md", new string('x', (int)ObsidianVault.MaximumFileBytes + 10));
        vault.Write("Longue.md", "début " + new string('y', ObsidianVault.MaximumNoteCharacters * 2));
        var index = ObsidianVault.BuildIndex(vault.Root);
        var note = Assert.Single(index.Notes);
        Assert.Equal("Longue", note.Title);
        Assert.True(note.Text.Length <= ObsidianVault.MaximumNoteCharacters);
    }

    [Fact]
    public void AnUnusableVaultGivesAnEmptyIndex()
    {
        var index = ObsidianVault.BuildIndex(Path.Combine(vault.Root, "absent"));
        Assert.Empty(index.Notes);
    }

    [Fact]
    public void FindsTheNotesThatMatchAQuestion()
    {
        vault.Write("Recettes/Gâteau au chocolat.md", "Farine, œufs, chocolat noir 70 %, cuisson 25 minutes à 180 degrés.");
        vault.Write("Voyages.md", "Japon en avril : Kyoto, Nara, Osaka.");
        vault.Write("Courses.md", "Lait, pain.");
        var index = ObsidianVault.BuildIndex(vault.Root);
        var found = ObsidianVault.Search(index, "Combien de temps faut-il pour la cuisson du gâteau au chocolat ?");
        Assert.Equal("Gâteau au chocolat", found.First().Title);
        Assert.Contains("cuisson 25 minutes", found.First().Excerpt);
        Assert.DoesNotContain(found, excerpt => excerpt.Title == "Courses");
        Assert.Empty(ObsidianVault.Search(index, "Quelle heure est-il ?"));
        Assert.Empty(ObsidianVault.Search(index, ""));
    }

    [Fact]
    public void AnExcerptIsCutAroundTheMatch()
    {
        var text = new string('a', 2000) + " Kyoto au printemps " + new string('b', 2000);
        var excerpt = ObsidianVault.Excerpt(text, ["kyoto"]);
        Assert.Contains("Kyoto", excerpt);
        Assert.StartsWith("…", excerpt);
        Assert.EndsWith("…", excerpt);
        Assert.True(excerpt.Length <= ObsidianVault.ExcerptLength + 2);
    }

    [Fact]
    public void WritesAndReadsTheMemoryFile()
    {
        Assert.Null(ObsidianVault.ReadMemoryFile(vault.Root, "PleyCompanion"));
        Assert.Null(ObsidianVault.WriteMemoryFile(vault.Root, "PleyCompanion", "# Pley Memory\n"));
        Assert.Equal("# Pley Memory\n", ObsidianVault.ReadMemoryFile(vault.Root, "PleyCompanion"));
        Assert.True(File.Exists(Path.Combine(vault.Root, "PleyCompanion", "Pley Memory.md")));
        Assert.NotNull(ObsidianVault.WriteMemoryFile(Path.Combine(vault.Root, "absent"), "PleyCompanion", "x"));
    }

    [Fact]
    public void APrivateTagInAMultilineYamlListKeepsTheNoteOut()
    {
        vault.Write("Journal.md", "---\ntags:\n  - perso\n  - prive\n---\nTrès personnel.");
        vault.Write("Carnet.md", "---\ntitle: Carnet\ntag:\n- \"Private\"\n---\nSecret.");
        vault.Write("Voyages.md", "---\ntags:\n  - voyage\naliases:\n  - prive\n---\nJapon en avril.");
        var index = ObsidianVault.BuildIndex(vault.Root, "PleyCompanion");
        Assert.Equal(["Voyages.md"], index.Notes.Select(note => note.RelativePath));
        Assert.Equal(2, index.SkippedPrivate);
        Assert.True(ObsidianVault.IsPrivate("tags:\r\n  - privé\r\n", ""));
        Assert.False(ObsidianVault.IsPrivate("tags:\n  - voyage\nprivate: false\n", ""));
    }

    [Fact]
    public void APrivateMarkFarDownTheNoteStillKeepsItOut()
    {
        vault.Write("Longue et privée.md", new string('z', ObsidianVault.MaximumNoteCharacters + 2000) + "\nfin #prive");
        vault.Write("Ouverte.md", "Rien de personnel.");
        var index = ObsidianVault.BuildIndex(vault.Root);
        Assert.Equal("Ouverte", Assert.Single(index.Notes).Title);
        Assert.Equal(1, index.SkippedPrivate);
    }

    [Fact]
    public void ALinkInTheMemoryFolderPathIsNeitherWrittenNorRead()
    {
        using var elsewhere = new TempVault(withObsidianFolder: false);
        elsewhere.Write("Pley Memory.md", "- Pas dans le coffre.");
        try { Directory.CreateSymbolicLink(Path.Combine(vault.Root, "Lien"), elsewhere.Root); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return; } // links not allowed on this machine

        Assert.Null(ObsidianVault.ReadMemoryFile(vault.Root, "Lien"));
        Assert.NotNull(ObsidianVault.WriteMemoryFile(vault.Root, "Lien", "# Pley Memory\n"));
        Assert.NotNull(ObsidianVault.WriteMemoryFile(vault.Root, "Lien/Sous-dossier", "# Pley Memory\n"));
        Assert.Equal("- Pas dans le coffre.", File.ReadAllText(Path.Combine(elsewhere.Root, "Pley Memory.md")));
        Assert.False(Directory.Exists(Path.Combine(elsewhere.Root, "Sous-dossier")));
    }

    [Fact]
    public void AFolderLinkInsideTheVaultIsNotFollowed()
    {
        using var elsewhere = new TempVault(withObsidianFolder: false);
        elsewhere.Write("Secret.md", "Hors du coffre.");
        vault.Write("Dedans.md", "Dans le coffre.");
        try { Directory.CreateSymbolicLink(Path.Combine(vault.Root, "Lien"), elsewhere.Root); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return; } // links not allowed on this machine
        var index = ObsidianVault.BuildIndex(vault.Root);
        Assert.Equal("Dedans", Assert.Single(index.Notes).Title);
    }

    [Fact]
    public void OnlyRealLinksAreLinks()
    {
        var note = vault.Write("Note.md", "x");
        Assert.False(ObsidianVault.IsLink(new FileInfo(note)));
        Assert.False(ObsidianVault.IsCloudOnly(FileAttributes.Archive | FileAttributes.ReparsePoint));
        Assert.True(ObsidianVault.IsCloudOnly((FileAttributes)0x0040_0000));
        Assert.True(ObsidianVault.IsCloudOnly(FileAttributes.Offline));
    }

    [Fact]
    public void SplitsTheFrontMatter()
    {
        Assert.Equal(("a: 1", "corps\n"), ObsidianVault.SplitFrontMatter("---\r\na: 1\r\n---\r\ncorps\r\n"));
        Assert.Equal(("", "pas de front matter"), ObsidianVault.SplitFrontMatter("pas de front matter"));
        Assert.Equal(("", "---\nnon fermé"), ObsidianVault.SplitFrontMatter("---\nnon fermé"));
    }
}
