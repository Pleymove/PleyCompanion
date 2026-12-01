using OpenClicky.Core.FileSearch;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Tests.FileSearch;

public sealed class FileSearchProviderTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 22, 0, 0, TimeSpan.FromHours(1));
    private readonly string root = Path.Combine(Path.GetTempPath(), "pley-files-" + Guid.NewGuid().ToString("N"));

    public FileSearchProviderTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    private sealed class Index(Func<string, IReadOnlyList<FileHit>?> answer) : IFileIndex
    {
        public List<string> Queries { get; } = [];

        public Task<IReadOnlyList<FileHit>?> QueryAsync(string sql, CancellationToken token)
        {
            Queries.Add(sql);
            return Task.FromResult(answer(sql));
        }
    }

    private sealed class Actions : IFileActions
    {
        public List<string> Done { get; } = [];
        public void Open(string path) => Done.Add("open " + path);
        public void OpenWith(string path) => Done.Add("with " + path);
        public void Reveal(string path) => Done.Add("reveal " + path);
    }

    private sealed class Store
    {
        public string[]? Saved { get; set; }
    }

    private (FileSearchProvider Provider, Actions Actions, Store Store) Make(IFileIndex index, Func<DateTimeOffset>? clock = null, bool enabled = true,
        bool defaultExclusions = false)
    {
        // The temporary folder is under AppData on Windows, which the default exclusions hide: the scans here keep
        // node_modules only, unless a test is about the defaults.
        var store = new Store { Saved = defaultExclusions ? null : ["node_modules"] };
        var actions = new Actions();
        var provider = new FileSearchProvider(index,
            new FolderScan(() => [root], () => FileExclusions.FromPreferences(store.Saved)),
            actions, () => store.Saved, saved => store.Saved = saved, () => enabled, home: null, clock: clock ?? (() => Now));
        return (provider, actions, store);
    }

    private static FileHit Hit(string path, uint attributes = 0x20) => new(path, "", 2048, Now.AddDays(-2), attributes);

    [Fact]
    public async Task IndexedHitsBecomeRankedRowsWithEveryAction()
    {
        var index = new Index(_ => [Hit(@"C:\D\mon budget.xlsx"), Hit(@"C:\D\budget.xlsx"), Hit(@"C:\D\Budgets", FileHit.Directory)]);
        var (provider, actions, _) = Make(index);
        var rows = await provider.SearchAsync(new LauncherQuery("budget"), CancellationToken.None);

        Assert.Equal("files", provider.Id);
        Assert.Equal(["budget.xlsx", "Budgets", "mon budget.xlsx"], rows.Select(r => r.Title));
        Assert.All(rows, row => Assert.Equal(FileSearchProvider.Category, row.Category));
        Assert.Equal(@"files:C:\D\budget.xlsx", rows[0].Id);
        Assert.Equal(FileSearchSource.Index, provider.Last!.Source);
        Assert.Equal(3, provider.Last.Shown);

        var file = rows[0];
        Assert.Equal("Ouvrir", file.Primary.Hint);
        Assert.Null(file.Primary.Confirm);
        Assert.Equal("Ouvrir le dossier", file.Secondary!.Hint);
        var copied = new List<string>();
        var invocation = new LauncherInvocation(0, new LauncherQuery("budget")) { CopyText = copied.Add };
        file.Primary.Run(invocation);
        file.Secondary.Run(invocation);
        file.Actions.Single(a => a.Shortcut == LauncherShortcut.CopyMore).Run(invocation);
        file.Actions.Single(a => a.Hint == "Ouvrir avec…").Run(invocation);
        Assert.Equal([@"open C:\D\budget.xlsx", @"reveal C:\D\budget.xlsx", @"with C:\D\budget.xlsx"], actions.Done);
        Assert.Equal([@"C:\D\budget.xlsx"], copied);
        Assert.NotNull(file.LoadPreview);

        // A folder has no « Ouvrir avec… ».
        Assert.DoesNotContain(rows[1].Actions, a => a.Hint == "Ouvrir avec…");
    }

    [Fact]
    public async Task ProgramsAreConfirmedBeforeTheyStart()
    {
        var (provider, _, _) = Make(new Index(_ => [Hit(@"C:\D\installer.exe")]));
        var row = Assert.Single(await provider.SearchAsync(new LauncherQuery("install"), CancellationToken.None));
        Assert.Equal("Lancer", row.Primary.Confirm!.Accept);
        Assert.False(row.Primary.IsDestructive);
        // The menu keeps the question on Enter.
        Assert.NotNull(LauncherActions.Menu(row)[0].Confirm);
    }

    [Fact]
    public async Task ShortQueriesAndADisabledSearchGiveNothing()
    {
        var index = new Index(_ => [Hit(@"C:\D\a.txt")]);
        Assert.Empty(await Make(index).Provider.SearchAsync(new LauncherQuery("a"), CancellationToken.None));
        Assert.Empty(await Make(index, enabled: false).Provider.SearchAsync(new LauncherQuery("abc"), CancellationToken.None));
        Assert.Empty(index.Queries);
    }

    [Fact]
    public async Task WithoutTheIndexTheUsualFoldersAreScannedAndTheIndexIsRetriedLater()
    {
        Directory.CreateDirectory(Path.Combine(root, "Factures", "2026"));
        await File.WriteAllTextAsync(Path.Combine(root, "Factures", "2026", "facture mars.pdf"), "x");
        await File.WriteAllTextAsync(Path.Combine(root, "autre.txt"), "x");
        Directory.CreateDirectory(Path.Combine(root, "node_modules"));
        await File.WriteAllTextAsync(Path.Combine(root, "node_modules", "facture.js"), "x");

        var now = Now;
        var index = new Index(_ => null);
        var (provider, _, _) = Make(index, () => now);
        var rows = await provider.SearchAsync(new LauncherQuery("factur"), CancellationToken.None);
        Assert.Equal(["Factures", "facture mars.pdf"], rows.Select(r => r.Title).Order(StringComparer.Ordinal));
        Assert.Equal(FileSearchSource.Folders, provider.Last!.Source);
        Assert.Single(index.Queries);

        // Within the retry delay, the index is not asked again.
        await provider.SearchAsync(new LauncherQuery("autre"), CancellationToken.None);
        Assert.Single(index.Queries);
        now += FileSearchProvider.IndexRetryDelay;
        await provider.SearchAsync(new LauncherQuery("autre"), CancellationToken.None);
        Assert.Equal(2, index.Queries.Count);
    }

    [Fact]
    public async Task ExcludingAFolderSavesItAndHidesItsFiles()
    {
        var (provider, _, store) = Make(new Index(_ => [Hit(@"C:\Users\Léa\Archives\vieux plan.txt")]), defaultExclusions: true);
        var row = Assert.Single(await provider.SearchAsync(new LauncherQuery("vieux"), CancellationToken.None));

        var exclude = row.Actions.Single(a => a.Hint.StartsWith("Exclure", StringComparison.Ordinal));
        Assert.True(exclude.KeepOpen);
        Assert.Equal("Exclure « Archives » de la recherche", exclude.Hint);
        exclude.Run(new LauncherInvocation(0, new LauncherQuery("vieux")));
        Assert.Equal([.. FileExclusions.Defaults, @"C:\Users\Léa\Archives"], store.Saved);
        Assert.Empty(await provider.SearchAsync(new LauncherQuery("vieux"), CancellationToken.None));
    }

    [Fact]
    public async Task TypingExclusListsTheExcludedFoldersAndRestoresThem()
    {
        var (provider, _, store) = Make(new Index(_ => [Hit(@"C:\Users\Léa\Archives\vieux plan.txt")]), defaultExclusions: true);
        provider.Exclude(@"C:\Users\Léa\Archives");
        Assert.Empty(await provider.SearchAsync(new LauncherQuery("vieux"), CancellationToken.None));

        var rows = await provider.SearchAsync(new LauncherQuery("dossiers exclus"), CancellationToken.None);
        var archives = rows.Single(row => row.Id == FileSearchProvider.ExclusionIdPrefix + @"C:\Users\Léa\Archives");
        Assert.Equal("Exclu de la recherche : Archives", archives.Title);
        Assert.Equal("Rétablir dans la recherche", archives.Primary.Hint);
        Assert.True(archives.Primary.KeepOpen);
        Assert.Contains(rows, row => row.Title == "Exclu de la recherche : node_modules" && row.Subtitle == "Tous les dossiers de ce nom");

        archives.Primary.Run(new LauncherInvocation(0, new LauncherQuery("exclus")));
        Assert.Equal(FileExclusions.Defaults, store.Saved);
        Assert.Equal("vieux plan.txt", Assert.Single(await provider.SearchAsync(new LauncherQuery("vieux"), CancellationToken.None)).Title);
        // An ordinary search shows no exclusion rows.
        Assert.DoesNotContain(await provider.SearchAsync(new LauncherQuery("vieux"), CancellationToken.None),
            row => row.Id.StartsWith(FileSearchProvider.ExclusionIdPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExclusionsReachTheIndexQuery()
    {
        var index = new Index(_ => []);
        var (provider, _, store) = Make(index);
        store.Saved = [@"C:\Privé"];
        await provider.SearchAsync(new LauncherQuery("contrat"), CancellationToken.None);
        Assert.Contains(@"NOT System.ItemPathDisplay LIKE 'C:\Privé\%'", index.Queries.Single());
        Assert.DoesNotContain("node[_]modules", index.Queries.Single());
    }

    [Fact]
    public async Task AFailingIndexFallsBackInsteadOfFailing()
    {
        var (provider, _, _) = Make(new Index(_ => throw new InvalidOperationException("COM")));
        await File.WriteAllTextAsync(Path.Combine(root, "secours.txt"), "x");
        var row = Assert.Single(await provider.SearchAsync(new LauncherQuery("secours"), CancellationToken.None));
        Assert.Equal("secours.txt", row.Title);
    }

    [Fact]
    public async Task ARememberedFileIsFoundAgainByItsIdWhileItExists()
    {
        var path = Path.Combine(root, "favori.txt");
        await File.WriteAllTextAsync(path, "x");
        var (provider, _, store) = Make(new Index(_ => null));
        store.Saved = [root];
        var found = await provider.FindAsync(FileSearchProvider.IdPrefix + path, CancellationToken.None);
        Assert.Equal(FileSearchProvider.IdPrefix + path, found!.Id);
        Assert.Equal("favori.txt", found.Title);

        File.Delete(path);
        Assert.Null(await provider.FindAsync(FileSearchProvider.IdPrefix + path, CancellationToken.None));
        Assert.Null(await provider.FindAsync("notes:" + path, CancellationToken.None));
        Assert.Null(await provider.FindAsync(FileSearchProvider.IdPrefix + "relatif.txt", CancellationToken.None));
    }

    [Fact]
    public async Task CancellationIsPassedThrough()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var (provider, _, _) = Make(new Index(_ => null));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.SearchAsync(new LauncherQuery("abc"), cancelled.Token));
    }
}

public sealed class FolderScanAndPreviewTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "pley-scan-" + Guid.NewGuid().ToString("N"));

    public FolderScanAndPreviewTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void TheScanIsBoundedInDepthAndEntries()
    {
        var deep = root;
        for (var level = 0; level < 5; level++)
        {
            deep = Path.Combine(deep, $"n{level}");
            Directory.CreateDirectory(deep);
            File.WriteAllText(Path.Combine(deep, $"f{level}.txt"), "x");
        }
        var shallow = FolderScan.Scan([root], FileExclusions.None, maxEntries: 1000, maxDepth: 2, CancellationToken.None);
        Assert.Equal(["f0.txt", "n0", "n1"], shallow.Select(h => h.Name).Order(StringComparer.Ordinal));
        Assert.Equal(3, FolderScan.Scan([root], FileExclusions.None, maxEntries: 3, maxDepth: 9, CancellationToken.None).Count);
        Assert.Contains(shallow, hit => hit.IsFolder && hit.Name == "n0");
        Assert.Contains(shallow, hit => !hit.IsFolder && hit.Size == 1);
    }

    [Fact]
    public async Task TheScanIsCachedThenRefreshedInTheBackground()
    {
        File.WriteAllText(Path.Combine(root, "un.txt"), "x");
        var now = DateTimeOffset.Now;
        var scan = new FolderScan(() => [root], () => FileExclusions.None, lifetime: TimeSpan.FromMinutes(1), clock: () => now);
        Assert.Single(await scan.Entries(CancellationToken.None));
        File.WriteAllText(Path.Combine(root, "deux.txt"), "x");
        Assert.Single(await scan.Entries(CancellationToken.None));
        now += TimeSpan.FromMinutes(2);
        // A stale list still answers at once; the refresh lands for the next search.
        Assert.Single(await scan.Entries(CancellationToken.None));
        for (var attempt = 0; attempt < 100 && scan.Count < 2; attempt++) await Task.Delay(20);
        Assert.Equal(2, (await scan.Entries(CancellationToken.None)).Count);
    }

    [Fact]
    public void PreviewsShowTextFoldersAndFacts()
    {
        var text = Path.Combine(root, "lisez-moi.md");
        File.WriteAllText(text, "# Titre\nbonjour");
        Directory.CreateDirectory(Path.Combine(root, "Sous-dossier"));
        var now = DateTimeOffset.Now;

        var preview = FilePreviews.Load(new FileHit(text, "", 16, now, 0x20), null, now, CancellationToken.None);
        Assert.Equal("# Titre\nbonjour", preview.Text);
        Assert.Equal("lisez-moi.md", preview.Title);
        Assert.Contains(preview.Facts, fact => fact.Label == "Type" && fact.Value == "Markdown");
        Assert.Contains(preview.Facts, fact => fact.Label == "Chemin" && fact.Value == text);

        var folder = FilePreviews.Load(new FileHit(root, "", null, now, FileHit.Directory), null, now, CancellationToken.None);
        Assert.Equal("▸ Sous-dossier\n   lisez-moi.md", folder.Text);

        var gone = FilePreviews.Load(new FileHit(Path.Combine(root, "parti.txt"), "", 1, now, 0x20), null, now, CancellationToken.None);
        Assert.Equal("Ce fichier n’existe plus à cet emplacement.", gone.Text);

        var picture = Path.Combine(root, "photo.png");
        File.WriteAllBytes(picture, [0x89, 0x50, 0x4E, 0x47]);
        Assert.Equal(picture, FilePreviews.Load(new FileHit(picture, "", 4, now, 0x20), null, now, CancellationToken.None).ImagePath);
    }

    [Fact]
    public void LargeFoldersAreCounted()
    {
        for (var i = 0; i < 35; i++) File.WriteAllText(Path.Combine(root, $"f{i:00}.txt"), "");
        var listing = FilePreviews.Listing(root, CancellationToken.None).Split('\n');
        Assert.Equal(FilePreviews.MaxFolderEntries + 1, listing.Length);
        Assert.Equal("… et 5 autres éléments", listing[^1]);
    }
}
