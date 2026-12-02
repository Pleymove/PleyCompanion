using OpenClicky.Core.PleyMemory;
using Xunit;

namespace OpenClicky.Core.Tests.PleyMemory;

public sealed class KnowledgeSearchTests : IDisposable
{
    private readonly TempVault vault = new();

    public void Dispose() => vault.Dispose();

    [Theory]
    [InlineData("voyages", "voyag")]
    [InlineData("chats", "chat")]
    [InlineData("chat", "chat")]
    [InlineData("gaz", "gaz")]
    [InlineData("prix", "pri")]
    public void RootsMatchAFamily(string word, string root) => Assert.Equal(root, KnowledgeSearch.Root(word));

    [Fact]
    public void ARareWordCountsMoreThanACommonOne()
    {
        // « projet » is in every note, « Atlas » only in one: the question about Atlas finds that one first.
        vault.Write("Projet Hermès.md", "Notes du projet. Le projet avance, projet projet.");
        vault.Write("Projet Atlas.md", "Notes du projet Atlas : maquette livrée.");
        vault.Write("Projet Iris.md", "Notes du projet Iris.");
        var index = ObsidianVault.BuildIndex(vault.Root);
        var found = ObsidianVault.Search(index, "Où en est le projet Atlas ?");
        Assert.Equal("Projet Atlas", found.First().Title);
    }

    [Fact]
    public void TheTitleAndTheTagsCount()
    {
        vault.Write("Divers.md", "On a parlé de cuisine japonaise une fois.");
        vault.Write("Ramen.md", "Bouillon, nouilles, œuf mollet.");
        vault.Write("Recette du soir.md", "---\ntags: [cuisine, japonaise]\naliases:\n  - dîner\n---\nBouillon de poulet.");
        var index = ObsidianVault.BuildIndex(vault.Root);
        Assert.Equal(["cuisine", "japonaise", "dîner"], index.Notes.Single(note => note.Title == "Recette du soir").Keywords);
        Assert.Equal("Ramen", ObsidianVault.Search(index, "ramen").First().Title);
        Assert.Equal("Recette du soir", ObsidianVault.Search(index, "cuisine japonaise").First().Title);
        Assert.Equal("Recette du soir", ObsidianVault.Search(index, "dîner").First().Title);
    }

    [Fact]
    public void ANoteWithEveryWordGoesFirstAndPluralsMatch()
    {
        vault.Write("Chats.md", "Nos chats dorment beaucoup.");
        vault.Write("Vétérinaire des chats.md", "Rendez-vous chez le vétérinaire pour le chat le 12.");
        var index = ObsidianVault.BuildIndex(vault.Root);
        var found = ObsidianVault.Search(index, "vétérinaire du chat");
        Assert.Equal("Vétérinaire des chats", found.First().Title);
        Assert.Equal(2, found.Count);
    }

    [Fact]
    public void ReadsTheTagsAndAliases()
    {
        Assert.Equal(["voyage", "japon", "Kyoto", "été 2026"],
            KnowledgeSearch.Keywords("tags:\n  - voyage\n  - japon\naliases: [Kyoto]\ntitle: x", "Texte #été_2026 et #prive-ignoré? non: #2026 seul"
                .Replace(" et #prive-ignoré? non: #2026 seul", "")));
        Assert.Empty(KnowledgeSearch.Keywords("", "Le numéro #2 n'est pas un tag."));
    }

    [Fact]
    public void TheExcerptIsWhereTheWordsGather()
    {
        var text = "Kyoto. " + new string('a', 1500) + " Le voyage à Kyoto en avril, puis Nara. " + new string('b', 1500);
        var excerpt = KnowledgeSearch.Excerpt(text, KnowledgeSearch.QueryRoots("voyage Kyoto Nara"), 300);
        Assert.Contains("Le voyage à Kyoto en avril, puis Nara", excerpt);
        Assert.StartsWith("…", excerpt);
    }

    [Fact]
    public void TheMemoriesThatMatterAreChosenWhenTheyDontAllFit()
    {
        var now = DateTimeOffset.Now;
        var facts = new List<MemoryFact>
        {
            new("a", "Je préfère le thé au café.", MemoryKind.Preference, now, now, MemorySources.Manual),
            new("b", "Mon chat s’appelle Pixel.", MemoryKind.Fact, now, now, MemorySources.Manual),
            new("c", "Je travaille sur le projet Atlas.", MemoryKind.Context, now, now, MemorySources.Manual),
        };
        var chosen = MemoryPrompt.Choose(facts, "Comment va mon chat ?", budget: 50);
        Assert.Equal("b", Assert.Single(chosen).Id);
        Assert.Equal("a", MemoryPrompt.Rank(facts, "du thé ?").OrderByDescending(entry => entry.Score).First().Fact.Id);
    }

    [Fact]
    public void ACommonWordAloneDoesNotPullInALongQuestion()
    {
        vault.Write("Réunion.md", "Réunion lundi.");
        var index = ObsidianVault.BuildIndex(vault.Root);
        Assert.Empty(ObsidianVault.Search(index, "Quelle est la capitale de l'Australie et sa population lundi ?"));
    }
}
