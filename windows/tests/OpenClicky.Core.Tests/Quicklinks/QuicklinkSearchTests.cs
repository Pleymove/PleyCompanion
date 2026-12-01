using OpenClicky.Core.Actions;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Quicklinks;
using Xunit;

namespace OpenClicky.Core.Tests.Quicklinks;

public sealed class QuicklinkSearchTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"quicklinks-search-{Guid.NewGuid():N}");
    private readonly QuicklinkStore store;
    private readonly Browser browser = new();
    private readonly Editor editor = new();

    public QuicklinkSearchTests()
    {
        store = new QuicklinkStore(Path.Combine(directory, "quicklinks.json"), seedDefaults: true);
        store.Add(new QuicklinkDraft("Mon dépôt GitHub", "github.com/Pleymove/PleyCompanion", "pc"));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private QuicklinksLauncherProvider Provider(IQuicklinkEditor? withEditor = null) => new(store, browser, withEditor ?? editor);

    private Quicklink Named(string name) => store.Links.Single(link => link.Name == name);

    [Theory]
    [InlineData("yt", "YouTube")]
    [InlineData("youtu", "YouTube")]
    [InlineData("wikipedia", "Wikipédia")]
    [InlineData("WIKI", "Wikipédia")]
    [InlineData("depot", "Mon dépôt GitHub")]
    [InlineData("pc", "Mon dépôt GitHub")]
    [InlineData("traduire", "Traduire avec DeepL")]
    public void FindsByNameKeywordOrSiteWhateverTheAccents(string text, string expected)
    {
        var best = QuicklinkSearch.Find(store.Links, text)[0];
        Assert.Equal(expected, best.Link.Name);
        Assert.Equal("", best.Argument);
    }

    [Theory]
    [InlineData("g météo à Paris", "Recherche Google", "météo à Paris")]
    [InlineData("yt Chats de bureau", "YouTube", "Chats de bureau")]
    [InlineData("google maps tour Eiffel", "Google Maps", "tour Eiffel")]
    [InlineData("youtube lofi", "YouTube", "lofi")]
    [InlineData("carte Lyon", "Google Maps", "Lyon")]
    public void TheWordsAfterAKeywordBecomeTheSearchText(string text, string expected, string argument)
    {
        var best = QuicklinkSearch.Find(store.Links, text)[0];
        Assert.Equal(expected, best.Link.Name);
        Assert.Equal(argument, best.Argument);
    }

    [Fact]
    public void LinksWithoutSearchTextNeverTakeOne()
    {
        Assert.DoesNotContain(QuicklinkSearch.Find(store.Links, "pc truc"), match => match.Link.Name == "Mon dépôt GitHub" && match.Argument.Length > 0);
    }

    [Fact]
    public void EmptyTextShowsOnlyFavouritesMostUsedFirst()
    {
        Assert.Empty(QuicklinkSearch.Find(store.Links, ""));
        store.SetFavorite(Named("YouTube").Id, true);
        store.SetFavorite(Named("Wikipédia").Id, true);
        store.RecordOpened(Named("Wikipédia").Id);
        var home = QuicklinkSearch.Find(store.Links, "  ");
        Assert.Equal(["Wikipédia", "YouTube"], home.Select(match => match.Link.Name));
        Assert.All(home, match => Assert.InRange(match.Score, 1, 10));
    }

    [Fact]
    public void UnrelatedTextFindsNothing() => Assert.Empty(QuicklinkSearch.Find(store.Links, "zzqx"));

    [Fact]
    public void LauncherRowsOpenTheEncodedSearchAndCountTheOpening()
    {
        var provider = Provider();
        Assert.Equal("quicklinks", provider.Id);
        var row = provider.Search(new LauncherQuery("yt chats & chiens")).First();
        Assert.Equal("Liens rapides", row.Category);
        Assert.Equal("YouTube : chats & chiens", row.Title);
        Assert.Equal("Rechercher « chats & chiens » sur youtube.com", row.Subtitle);
        Assert.Equal("Copier l’adresse", row.Secondary!.Hint);
        row.Primary.Run(new LauncherInvocation(0, new LauncherQuery("yt chats & chiens")));
        Assert.Equal("https://www.youtube.com/results?search_query=chats%20%26%20chiens", Assert.Single(browser.Opened).AbsoluteUri);
        Assert.Equal(1, Named("YouTube").OpenCount);
        var copied = new List<string>();
        row.Secondary.Run(new LauncherInvocation(0, new LauncherQuery("")) { CopyText = copied.Add });
        Assert.Equal(["https://www.youtube.com/results?search_query=chats%20%26%20chiens"], copied);
        Assert.Single(browser.Opened);
        Assert.Empty(editor.Calls);
    }

    [Fact]
    public void TheActionMenuEditsStarsAndDeletesWithTheLauncherKeys()
    {
        var provider = Provider();
        var row = provider.Search(new LauncherQuery("youtube")).First();
        var menu = LauncherActions.Menu(row);
        Assert.Equal(["Ouvrir", "Copier l’adresse", "Modifier", "Ajouter aux favoris", "Supprimer le lien rapide"], menu.Select(entry => entry.Title));
        Assert.Equal([LauncherShortcut.Primary, LauncherShortcut.Secondary, LauncherShortcut.Edit, LauncherShortcut.Favorite, LauncherShortcut.Delete],
            menu.Select(entry => entry.Shortcut));
        var invocation = new LauncherInvocation(0, new LauncherQuery("youtube"));

        LauncherActions.Find(menu, LauncherShortcut.Edit)!.Action.Run(invocation);
        Assert.Equal(["edit:" + Named("YouTube").Id], editor.Calls);

        var star = LauncherActions.Find(menu, LauncherShortcut.Favorite)!;
        Assert.True(star.Action.KeepOpen);
        star.Action.Run(invocation);
        Assert.True(Named("YouTube").Favorite);
        var starred = LauncherActions.Menu(provider.Search(new LauncherQuery("youtube")).First());
        Assert.Equal("Retirer des favoris", LauncherActions.Find(starred, LauncherShortcut.Favorite)!.Title);

        var delete = LauncherActions.Find(starred, LauncherShortcut.Delete)!;
        Assert.True(delete.IsDestructive);
        Assert.Equal("Supprimer le lien rapide « YouTube » ?", delete.Confirm!.Question);
        delete.Action.Run(invocation);
        Assert.DoesNotContain(store.Links, link => link.Name == "YouTube");
        Assert.Empty(browser.Opened);
    }

    [Fact]
    public void AForbiddenSavedAddressIsNeverHandedToTheSystem()
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "hand-edited.json");
        File.WriteAllText(path, """{"version":1,"links":[{"id":"x","name":"Invite","url":"file:///C:/Windows/System32/cmd.exe","keywords":["cmd"]}]}""");
        var handEdited = new QuicklinkStore(path);
        var provider = new QuicklinksLauncherProvider(handEdited, browser);
        var row = provider.Search(new LauncherQuery("cmd")).First();
        var error = Assert.Throws<QuicklinkOpenException>(() => row.Primary.Run(new LauncherInvocation(0, new LauncherQuery("cmd"))));
        Assert.Contains("Invite", error.Message);
        Assert.Empty(browser.Opened);
    }

    [Fact]
    public void ABrowserThatDoesNotOpenIsReported()
    {
        browser.Accept = false;
        var row = Provider().Search(new LauncherQuery("pc")).First();
        Assert.Throws<QuicklinkOpenException>(() => row.Primary.Run(new LauncherInvocation(0, new LauncherQuery("pc"))));
        Assert.Equal(0, Named("Mon dépôt GitHub").OpenCount);
    }

    [Fact]
    public void ATypedAddressCanBeOpenedOrSaved()
    {
        var rows = Provider().Search(new LauncherQuery("claude.ai/new")).ToList();
        var open = rows.Single(row => row.Id == "quicklinks:open-address");
        Assert.Equal("Ouvrir claude.ai", open.Title);
        open.Primary.Run(new LauncherInvocation(0, new LauncherQuery("claude.ai/new")));
        Assert.Equal("https://claude.ai/new", Assert.Single(browser.Opened).AbsoluteUri);
        rows.Single(row => row.Id == "quicklinks:save-address").Primary.Run(new LauncherInvocation(0, new LauncherQuery("")));
        Assert.Equal(["new:https://claude.ai/new|claude.ai"], editor.Calls);

        // Already saved: only "open" is offered.
        Assert.DoesNotContain(Provider().Search(new LauncherQuery("github.com/Pleymove/PleyCompanion")), row => row.Id == "quicklinks:save-address");
        // A file name or a forbidden scheme is not an address.
        Assert.DoesNotContain(Provider().Search(new LauncherQuery("rapport.pdf")), row => row.Id.EndsWith("-address"));
        Assert.DoesNotContain(Provider().Search(new LauncherQuery("javascript:alert(1)")), row => row.Id.EndsWith("-address"));
    }

    [Theory]
    [InlineData("créer un lien", "quicklinks:new")]
    [InlineData("liens rapides", "quicklinks:manage")]
    [InlineData("quicklink", "quicklinks:new")]
    public void CommandsOpenTheManager(string text, string id)
    {
        var row = Provider().Search(new LauncherQuery(text)).Single(item => item.Id == id);
        row.Primary.Run(new LauncherInvocation(0, new LauncherQuery(text)));
        Assert.Single(editor.Calls);
    }

    [Fact]
    public void WithoutAnEditorThereAreNoCommandsNorEditing()
    {
        var provider = new QuicklinksLauncherProvider(store, browser);
        Assert.DoesNotContain(provider.Search(new LauncherQuery("créer un lien")), row => row.Id == "quicklinks:new");
        var row = provider.Search(new LauncherQuery("yt")).First();
        Assert.Null(LauncherActions.Find(LauncherActions.Menu(row), LauncherShortcut.Edit));
        Assert.Equal("Copier l’adresse", row.Secondary!.Hint);
    }

    [Fact]
    public void WorksThroughTheSharedRegistry()
    {
        var registry = new LauncherProviderRegistry();
        registry.Register(Provider());
        var rows = registry.Search(new LauncherQuery("g météo"));
        Assert.Equal("Recherche Google : météo", rows[0].Title);
        Assert.All(rows, row => Assert.StartsWith("quicklinks:", row.Id));
        Assert.Equal(rows.Count, rows.Select(row => row.Id).Distinct().Count());
    }

    [Fact]
    public void SearchingFiveHundredLinksStaysFast()
    {
        var many = Enumerable.Range(0, QuicklinkStore.MaxLinks).Select(i => new Quicklink
        {
            Id = i.ToString(), Name = $"Lien numéro {i}", Url = $"https://site{i}.fr/?q={{query}}", Keywords = [$"k{i}", "commun"],
        }).ToList();
        QuicklinkSearch.Find(many, "commun test");
        // The fastest of three batches: a shared CI runner can stall one batch (1167 ms once, 1 December 2026)
        // without the search being slow.
        var fastest = TimeSpan.MaxValue;
        for (var batch = 0; batch < 3; batch++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 20; i++) QuicklinkSearch.Find(many, "lien numéro 42 recherche");
            if (watch.Elapsed < fastest) fastest = watch.Elapsed;
        }
        Assert.True(fastest < TimeSpan.FromSeconds(1), $"20 searches took {fastest.TotalMilliseconds:F0} ms at best");
    }

    private sealed class Browser : IDesktopActionExecutor
    {
        public List<Uri> Opened { get; } = [];
        public bool Accept { get; set; } = true;
        public bool OpenUrl(Uri url) { if (Accept) Opened.Add(url); return Accept; }
        public DesktopAppTarget? FindApplication(string name) => null;
        public bool LaunchApplication(DesktopAppTarget target) => throw new InvalidOperationException("A quicklink never launches an application.");
        public string? KnownFolderPath(string location) => null;
        public bool RevealInExplorer(string path) => throw new InvalidOperationException();
        public bool SetVolume(int percent) => false;
        public int? GetVolume() => null;
        public bool SendMediaKey(string action) => false;
    }

    private sealed class Editor : IQuicklinkEditor
    {
        public List<string> Calls { get; } = [];
        public void ShowManager() => Calls.Add("manager");
        public void ShowNew(string? url = null, string? name = null) => Calls.Add($"new:{url}|{name}");
        public void ShowEdit(string id) => Calls.Add("edit:" + id);
    }
}
