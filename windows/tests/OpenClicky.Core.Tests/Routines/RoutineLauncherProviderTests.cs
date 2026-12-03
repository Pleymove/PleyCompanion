using OpenClicky.Core.Launcher;
using OpenClicky.Core.Routines;
using Xunit;

namespace OpenClicky.Core.Tests.Routines;

public sealed class RoutineLauncherProviderTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly FakeActions actions = new();
    private readonly RoutineStore store;
    private readonly List<string> launched = [];
    private readonly List<string> edited = [];
    private readonly List<string> created = [];
    private readonly RoutineLauncherProvider provider;
    private readonly Routine work;

    public RoutineLauncherProviderTests()
    {
        var clock = new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
        store = new RoutineStore(folder.File("routines.json"), () => clock = clock.AddMinutes(1));
        work = store.Save(FakeActions.Routine("Mode Travail",
            FakeActions.Step("apps.open", args: ("app", "Outlook")),
            FakeActions.Step("files.open", args: ("path", @"C:\Docs\plan.pdf"))) with { Alias = "tr", Description = "Le matin" }).Routine!;
        store.Save(FakeActions.Routine("Création", FakeActions.Step("test.ok")));
        provider = new RoutineLauncherProvider(store, actions.Registry,
            routine => launched.Add(routine.Id), routine => edited.Add(routine.Id), name => created.Add(name));
    }

    public void Dispose() => folder.Dispose();

    private static LauncherInvocation Invocation(string text = "") => new(0, new LauncherQuery(text));

    [Fact]
    public void IdentityOfTheProvider()
    {
        Assert.Equal("routines", provider.Id);
        Assert.Equal(35, provider.Order);
    }

    [Fact]
    public void FindsByNameWithoutAccents()
    {
        var rows = provider.Search(new LauncherQuery("creat")).ToList();
        var row = Assert.Single(rows);
        Assert.Equal("Création", row.Title);
        Assert.Equal("Routines", row.Category);
        Assert.Equal(85, row.Score);
        Assert.StartsWith("routines:", row.Id);
    }

    [Fact]
    public void ExactAliasScoresOneHundred()
    {
        var row = provider.Search(new LauncherQuery("TR")).First(r => r.Title == "Mode Travail");
        Assert.Equal(100, row.Score);
        Assert.Equal($"routines:{work.Id}", row.Id);
        Assert.Contains("« tr »", row.Subtitle);
        Assert.Contains("2 étapes", row.Subtitle);
        Assert.Contains("confirmation demandée", row.Subtitle);
    }

    [Fact]
    public void EmptyQueryShowsAFewRowsWithALowScore()
    {
        for (var i = 0; i < 5; i++) store.Save(FakeActions.Routine($"R{i}", FakeActions.Step("test.ok")));
        var rows = provider.Search(new LauncherQuery("")).ToList();
        Assert.Equal(4, rows.Count);
        Assert.All(rows, row => Assert.Equal(2, row.Score));
        Assert.Equal("R4", rows[0].Title);
        Assert.Empty(provider.Search(new LauncherQuery("zzzz")));
    }

    [Fact]
    public void RoutineKeywordClaimsTheLauncherAndOffersCreation()
    {
        Assert.True(provider.ClaimsQuery(new LauncherQuery("routine")));
        Assert.True(provider.ClaimsQuery(new LauncherQuery("Routines travail")));
        Assert.False(provider.ClaimsQuery(new LauncherQuery("travail")));

        var all = provider.Search(new LauncherQuery("routines")).ToList();
        Assert.Equal(["Mode Travail", "Création", "Créer une routine"], all.Select(r => r.Title));
        Assert.False(all[2].IsPrivate);

        var some = provider.Search(new LauncherQuery("routine travail")).ToList();
        Assert.Equal(["Mode Travail", "Créer la routine « travail »"], some.Select(r => r.Title));
        Assert.True(some[1].IsPrivate);
        some[1].Primary.Run(Invocation("routine travail"));
        all[2].Primary.Run(Invocation("routines"));
        Assert.Equal(["travail", ""], created);
    }

    [Fact]
    public void CreateCommandShowsForAFittingQuery()
    {
        Assert.Contains(provider.Search(new LauncherQuery("nouvelle routine")), r => r.Title == "Créer une routine");
        Assert.DoesNotContain(provider.Search(new LauncherQuery("mode")), r => r.Title == "Créer une routine");
        var withoutCreate = new RoutineLauncherProvider(store, actions.Registry, _ => { });
        Assert.DoesNotContain(withoutCreate.Search(new LauncherQuery("routine")), r => r.Title.StartsWith("Créer"));
    }

    [Fact]
    public void EnterLaunchesTheCurrentRoutine()
    {
        var row = provider.Search(new LauncherQuery("tr")).First();
        Assert.Equal("Lancer", row.Primary.Hint);
        row.Primary.Run(Invocation("tr"));
        Assert.Equal([work.Id], launched);
        Assert.Empty(actions.Ran);
    }

    [Fact]
    public void ActionsMenuEditsPreviewsDuplicatesAndDeletes()
    {
        var row = provider.Find($"routines:{work.Id}")!;
        var menu = LauncherActions.Menu(row);

        LauncherActions.Find(menu, LauncherShortcut.Edit)!.Action.Run(Invocation());
        Assert.Equal([work.Id], edited);

        var preview = LauncherActions.Find(menu, LauncherShortcut.Preview);
        Assert.NotNull(preview);
        Assert.Equal("Prévisualiser", preview!.Title);
        Assert.NotNull(row.Preview);
        Assert.Equal("Mode Travail", row.Preview!.Title);
        Assert.Contains("1. Ouvrir une application : Outlook", row.Preview.Text);
        Assert.Contains("(demande une confirmation)", row.Preview.Text);
        Assert.Contains(row.Preview.Facts, f => f.Label == "Étapes" && f.Value == "2");

        row.Actions.Single(a => a.Hint == "Dupliquer").Run(Invocation());
        Assert.Contains(store.All, r => r.Name == "Mode Travail (copie)");

        var delete = LauncherActions.Find(menu, LauncherShortcut.Delete)!;
        Assert.True(delete.IsDestructive);
        Assert.NotNull(delete.Confirm);
        Assert.Contains("Mode Travail", delete.Confirm!.Question);
        delete.Action.Run(Invocation());
        Assert.Null(store.Find(work.Id));
        Assert.Null(provider.Find($"routines:{work.Id}"));
    }

    [Fact]
    public void FindKeepsTheIdAfterARename()
    {
        store.Save(work with { Name = "Bureau" });
        var row = provider.Find($"routines:{work.Id}");
        Assert.Equal("Bureau", row!.Title);
        Assert.Null(provider.Find("notes:abc"));
        Assert.Null(provider.Find("routines:inconnue"));
    }

    [Fact]
    public void WorksThroughTheLauncherRegistry()
    {
        var registry = new LauncherProviderRegistry();
        registry.Register(provider);
        Assert.Same(provider, registry.Claimant(new LauncherQuery("routine")));
        var recalled = registry.Recall($"routines:{work.Id}", "Mode Travail");
        Assert.Equal("Mode Travail", recalled!.Title);
    }
}
