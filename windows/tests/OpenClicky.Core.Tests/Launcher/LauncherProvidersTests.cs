using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Tests.Launcher;

public sealed class LauncherProvidersTests
{
    private sealed class Provider(string id, int order, Func<LauncherQuery, IEnumerable<LauncherItem>> search) : ILauncherProvider
    {
        public string Id => id;
        public int Order => order;
        public IEnumerable<LauncherItem> Search(LauncherQuery query) => search(query);
    }

    private static LauncherItem Item(string id, string category, int score) =>
        new(id, id, "", "", category, score, new LauncherAction("Ouvrir", _ => { }));

    [Fact]
    public void QueriesSplitIntoKeywordAndArgument()
    {
        var query = new LauncherQuery("  g  météo paris ");
        Assert.Equal("g  météo paris", query.Trimmed);
        Assert.Equal("g", query.Keyword);
        Assert.Equal("météo paris", query.Argument);
        Assert.Equal("", new LauncherQuery("youtube").Argument);
        Assert.True(new LauncherQuery("   ").IsEmpty);
    }

    [Fact]
    public void ProvidersAreAskedInOrderAndLimited()
    {
        var registry = new LauncherProviderRegistry();
        registry.Register(new Provider("b", 40, _ => Enumerable.Range(1, 20).Select(i => Item($"b{i}", "B", i))));
        registry.Register(new Provider("a", 20, _ => [Item("a0", "A", 0), Item("a1", "A", 5)]));
        var rows = registry.Search(new LauncherQuery("x"));
        Assert.Equal("a1", rows[0].Id);
        Assert.DoesNotContain(rows, row => row.Id == "a0");
        Assert.Equal(1 + LauncherProviderRegistry.MaxPerProvider, rows.Count);
        Assert.Equal("b20", rows[1].Id);
        Assert.Equal(1 + LauncherProviderRegistry.MaxPerProviderEmpty, registry.Search(new LauncherQuery("")).Count);
        Assert.Throws<InvalidOperationException>(() => registry.Register(new Provider("a", 1, _ => [])));
    }

    [Fact]
    public void AFailingProviderIsLoggedAndSkipped()
    {
        var registry = new LauncherProviderRegistry();
        registry.Register(new Provider("broken", 1, _ => throw new InvalidOperationException("boom")));
        registry.Register(new Provider("ok", 2, _ => [Item("ok", "OK", 50)]));
        var log = new List<string>();
        Assert.Equal("ok", Assert.Single(registry.Search(new LauncherQuery("x"), log.Add)).Id);
        Assert.Contains("broken", Assert.Single(log));
    }

    [Fact]
    public void StrongMatchesComeBeforeApplicationsAndWeakOnesAfter()
    {
        var items = new[] { Item("n1", "Notes", 85), Item("n2", "Notes", 20), Item("q1", "Liens rapides", 50) };
        var query = new LauncherQuery("cour");
        var (before, after) = LauncherArrangement.Split(items, query, bestApplicationScore: 70);
        Assert.Equal(["n1", "n2"], before.Select(item => item.Id));
        Assert.Equal(["q1"], after.Select(item => item.Id));

        var (noAppBefore, _) = LauncherArrangement.Split(items, query, bestApplicationScore: 0);
        Assert.Equal(3, noAppBefore.Count);
        var (emptyBefore, emptyAfter) = LauncherArrangement.Split(items, new LauncherQuery(""), 1);
        Assert.Empty(emptyBefore);
        Assert.Equal(3, emptyAfter.Count);
    }
}
