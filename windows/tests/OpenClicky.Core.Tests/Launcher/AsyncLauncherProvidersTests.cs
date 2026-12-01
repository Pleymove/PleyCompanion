using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Tests.Launcher;

public sealed class AsyncLauncherProvidersTests
{
    private sealed class Quick(string id, Func<LauncherQuery, bool>? claims = null, int count = 60) : ILauncherProvider
    {
        public string Id => id;
        public int Order => 10;
        public IEnumerable<LauncherItem> Search(LauncherQuery query) =>
            Enumerable.Range(1, count).Select(i => Item($"{id}:{i}", i));
        public bool ClaimsQuery(LauncherQuery query) => claims?.Invoke(query) ?? false;
    }

    private sealed class Plain(string id) : ILauncherProvider
    {
        public string Id => id;
        public int Order => 0;
        public IEnumerable<LauncherItem> Search(LauncherQuery query) => [];
    }

    private sealed class Slow(string id, Func<LauncherQuery, CancellationToken, Task<IReadOnlyList<LauncherItem>>> search,
        int minimum = 2, int debounceMs = 0) : IAsyncLauncherProvider
    {
        public int Calls;
        public string Id => id;
        public int Order => 0;
        public int MinimumQueryLength => minimum;
        public TimeSpan Debounce => TimeSpan.FromMilliseconds(debounceMs);
        public Task<IReadOnlyList<LauncherItem>> SearchAsync(LauncherQuery query, CancellationToken cancellation)
        {
            Interlocked.Increment(ref Calls);
            return search(query, cancellation);
        }
    }

    private static LauncherItem Item(string id, int score) =>
        new(id, id, "", "", "Test", score, new LauncherAction("Ouvrir", _ => { }));

    [Fact]
    public void QuickAndSlowProvidersShareOneSetOfIds()
    {
        var registry = new LauncherProviderRegistry();
        registry.Register(new Quick("clipboard"));
        registry.Register(new Slow(LauncherProviderIds.Files, (_, _) => Task.FromResult<IReadOnlyList<LauncherItem>>([])));
        Assert.True(registry.Has(LauncherProviderIds.Files));
        Assert.True(registry.Has("clipboard"));
        Assert.False(registry.Has(LauncherProviderIds.Calculator));
        Assert.Single(registry.AsyncProviders);
        Assert.Throws<InvalidOperationException>(() => registry.Register(new Quick(LauncherProviderIds.Files)));
        Assert.Throws<InvalidOperationException>(() =>
            registry.Register(new Slow("clipboard", (_, _) => Task.FromResult<IReadOnlyList<LauncherItem>>([]))));
    }

    [Fact]
    public void AProviderClaimsItsOwnKeywordAndThenShowsUpToFiftyRows()
    {
        var registry = new LauncherProviderRegistry();
        registry.Register(new Plain("notes"));
        var clipboard = new Quick("clipboard", query => query.Keyword == "pp");
        registry.Register(clipboard);
        Assert.Null(registry.Claimant(new LauncherQuery("facture")));
        Assert.Same(clipboard, registry.Claimant(new LauncherQuery("pp facture")));
        var scoped = LauncherProviderRegistry.SearchScoped(clipboard, new LauncherQuery("pp"));
        Assert.Equal(LauncherProviderRegistry.MaxPerScope, scoped.Count);
        Assert.Equal(60, scoped[0].Score);
        // Outside its keyword it keeps the usual limit.
        Assert.Equal(LauncherProviderRegistry.MaxPerProvider, registry.Search(new LauncherQuery("facture")).Count);
    }

    [Fact]
    public void AFailingClaimOrSearchIsLoggedAndSkipped()
    {
        var registry = new LauncherProviderRegistry();
        registry.Register(new Quick("broken", _ => throw new InvalidDataException("boom")));
        var log = new List<string>();
        Assert.Null(registry.Claimant(new LauncherQuery("pp"), log.Add));
        Assert.Contains(log, line => line.Contains("broken") && line.Contains("boom"));
        Assert.Empty(LauncherProviderRegistry.SearchScoped(new ThrowingProvider(), new LauncherQuery("a"), log.Add));
    }

    private sealed class ThrowingProvider : ILauncherProvider
    {
        public string Id => "throwing";
        public int Order => 0;
        public IEnumerable<LauncherItem> Search(LauncherQuery query) => throw new IOException("disk");
    }

    [Fact]
    public async Task ASlowProviderIsNotAskedForShortQueriesAndKeepsItsBestRows()
    {
        var slow = new Slow("files", (_, _) => Task.FromResult<IReadOnlyList<LauncherItem>>(
            [Item("a", 10), Item("hidden", 0), Item("b", 90), .. Enumerable.Range(1, 20).Select(i => Item($"n{i}", 5))]));
        Assert.Null(await AsyncLauncherSearch.RunAsync(slow, new LauncherQuery(" f "), CancellationToken.None));
        Assert.Equal(0, slow.Calls);
        var rows = await AsyncLauncherSearch.RunAsync(slow, new LauncherQuery("fa"), CancellationToken.None);
        Assert.NotNull(rows);
        Assert.Equal(LauncherProviderRegistry.MaxPerProvider, rows!.Count);
        Assert.Equal(["b", "a"], rows.Take(2).Select(row => row.Id));
        Assert.DoesNotContain(rows, row => row.Id == "hidden");
        var all = await AsyncLauncherSearch.RunAsync(slow, new LauncherQuery("fa"), CancellationToken.None, LauncherProviderRegistry.MaxPerScope);
        Assert.Equal(22, all!.Count);
    }

    [Fact]
    public async Task ANewKeystrokeCancelsDuringThePauseWithoutAskingTheProvider()
    {
        var slow = new Slow("files", (_, _) => Task.FromResult<IReadOnlyList<LauncherItem>>([Item("a", 10)]), debounceMs: 5000);
        using var source = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AsyncLauncherSearch.RunAsync(slow, new LauncherQuery("facture"), source.Token));
        Assert.Equal(0, slow.Calls);
    }

    [Fact]
    public async Task AFailingSlowProviderGivesNoRowsAndIsLogged()
    {
        var slow = new Slow("files", (_, _) => throw new UnauthorizedAccessException("refusé"));
        var log = new List<string>();
        var rows = await AsyncLauncherSearch.RunAsync(slow, new LauncherQuery("facture"), CancellationToken.None, log: log.Add);
        Assert.NotNull(rows);
        Assert.Empty(rows!);
        Assert.Contains(log, line => line.Contains("files") && line.Contains("refusé"));
    }

    [Fact]
    public void ItemsCarryAReadyPreviewOrOneLoadedOnDemand()
    {
        var item = Item("files:1", 50) with
        {
            Preview = new LauncherPreview("Bonjour") { Facts = [new("Taille", "2,1 Mo")] },
        };
        Assert.Equal("Bonjour", item.Preview!.Text);
        Assert.Equal("Taille", item.Preview.Facts[0].Label);
        Assert.Null(Item("x", 1).Preview);
        Assert.Null(Item("x", 1).LoadPreview);
        Assert.Empty(new LauncherPreview().Facts);
    }

    // Revue Codex (PR #35): a remembered row is found again by its stable id, never by a title that changed.
    private sealed class Renaming(string id, Func<string, LauncherItem?>? find, Func<LauncherQuery, IEnumerable<LauncherItem>> search) : ILauncherProvider
    {
        public string Id => id;
        public int Order => 10;
        public IEnumerable<LauncherItem> Search(LauncherQuery query) => search(query);
        public LauncherItem? Find(string key) => find is null ? null : find(key);
    }

    private static LauncherItem Titled(string id, string title, bool isPrivate = false) =>
        new(id, title, "", "", "Notes", 50, new LauncherAction("Ouvrir", _ => { })) { IsPrivate = isPrivate };

    [Fact]
    public void ARenamedRowIsFoundAgainByItsIdThroughFind()
    {
        var registry = new LauncherProviderRegistry();
        registry.Register(new Renaming("notes", key => key == "notes:7" ? Titled("notes:7", "Courses de Noël") : null, _ => []));
        Assert.Equal("Courses de Noël", registry.Recall("notes:7", "Courses")!.Title);
        // A deleted row is not looked for by its old title.
        Assert.Null(registry.Recall("notes:8", "Courses"));
    }

    [Fact]
    public void WithoutFindOnlyTheSameIdAndTitleCountAndPrivateRowsAreNeverRecalled()
    {
        var registry = new LauncherProviderRegistry();
        registry.Register(new Renaming("notes", null, query =>
        [
            Titled("notes:new", $"Nouvelle note « {query.Trimmed} »"),
            Titled("notes:1", "Courses"),
            Titled("notes:secret", "Courses privées", isPrivate: true),
        ]));
        registry.Register(new Renaming("clipboard", key => Titled(key, "Mot de passe", isPrivate: true), _ => []));
        Assert.Equal("notes:1", registry.Recall("notes:1", "Courses")!.Id);
        // The dynamic row answers with another title for the remembered one: it is not re-created.
        Assert.Null(registry.Recall("notes:new", "Nouvelle note « liste »"));
        Assert.Null(registry.Recall("notes:secret", "Courses privées"));
        Assert.Null(registry.Recall("clipboard:1", "Mot de passe"));
        Assert.Null(registry.Recall("notes:1", ""));
    }

    [Fact]
    public void AFindThatThrowsIsLoggedAndTheTitleSearchStillWorks()
    {
        var registry = new LauncherProviderRegistry();
        registry.Register(new Renaming("notes", _ => throw new InvalidOperationException("boom"), _ => [Titled("notes:1", "Courses")]));
        var log = new List<string>();
        Assert.Equal("notes:1", registry.Recall("notes:1", "Courses", log.Add)!.Id);
        Assert.Contains("boom", Assert.Single(log));
    }

    private sealed class SlowFinder(Func<string, LauncherItem?> find, IReadOnlyList<LauncherItem> rows) : IAsyncLauncherProvider
    {
        public string Id => "files";
        public int Order => 0;
        public int MinimumQueryLength => 2;
        public TimeSpan Debounce => TimeSpan.Zero;
        public Task<IReadOnlyList<LauncherItem>> SearchAsync(LauncherQuery query, CancellationToken cancellation) => Task.FromResult(rows);
        public Task<LauncherItem?> FindAsync(string id, CancellationToken cancellation) => Task.FromResult(find(id));
    }

    [Fact]
    public async Task ASlowProvidersRememberedRowIsFoundByIdThenBySameTitle()
    {
        var moved = new SlowFinder(id => id == "files:a" ? Titled("files:a", "Rapport 2026.pdf") : null, [Titled("files:b", "Budget.xlsx")]);
        Assert.Equal("Rapport 2026.pdf", (await AsyncLauncherSearch.RecallAsync(moved, "files:a", "Rapport.pdf", CancellationToken.None))!.Title);
        Assert.Equal("files:b", (await AsyncLauncherSearch.RecallAsync(moved, "files:b", "Budget.xlsx", CancellationToken.None))!.Id);
        Assert.Null(await AsyncLauncherSearch.RecallAsync(moved, "files:b", "Ancien budget.xlsx", CancellationToken.None));
        var hidden = new SlowFinder(id => Titled(id, "Secret", isPrivate: true), []);
        Assert.Null(await AsyncLauncherSearch.RecallAsync(hidden, "files:s", "Secret", CancellationToken.None));
        // The default FindAsync answers null, so a provider without it is searched by title.
        IAsyncLauncherProvider plain = new Slow("x", (_, _) => Task.FromResult<IReadOnlyList<LauncherItem>>([]));
        Assert.Null(await plain.FindAsync("x:1", CancellationToken.None));
    }
}
