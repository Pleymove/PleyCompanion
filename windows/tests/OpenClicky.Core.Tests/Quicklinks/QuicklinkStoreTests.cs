using System.Text.Json;
using OpenClicky.Core.Quicklinks;
using Xunit;

namespace OpenClicky.Core.Tests.Quicklinks;

public sealed class QuicklinkStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"quicklinks-tests-{Guid.NewGuid():N}");
    private readonly DateTimeOffset start = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));
    private int ticks;

    private string FilePath => Path.Combine(directory, "quicklinks.json");

    private QuicklinkStore NewStore(bool seed = false) => new(FilePath, () => start.AddMinutes(ticks++), seed);

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void FirstLaunchOffersTheDefaultSearchesWithoutWritingAnything()
    {
        var store = NewStore(seed: true);
        Assert.Equal(QuicklinkStore.DefaultDrafts.Count, store.Links.Count);
        Assert.All(store.Links, link => Assert.True(link.TakesQuery));
        Assert.Contains(store.Links, link => link.Keywords.Contains("yt"));
        Assert.False(File.Exists(FilePath));
        Assert.Null(store.LoadProblem);
    }

    [Fact]
    public void DeletedDefaultsDoNotComeBack()
    {
        var store = NewStore(seed: true);
        foreach (var link in store.Links) store.Remove(link.Id);
        Assert.Empty(NewStore(seed: true).Links);
    }

    [Fact]
    public void AddEditStarRemoveAndSurviveARelaunch()
    {
        var store = NewStore();
        var changes = 0;
        store.Changed += () => changes++;
        var added = store.Add(new QuicklinkDraft(" Mon dépôt ", "github.com/Pleymove/PleyCompanion", "code, PC, code"));
        Assert.True(added.Succeeded);
        Assert.Null(added.SaveError);
        var link = added.Link!;
        Assert.Equal("Mon dépôt", link.Name);
        Assert.Equal("https://github.com/Pleymove/PleyCompanion", link.Url);
        Assert.Equal(["code", "pc"], link.Keywords);
        Assert.Equal("code", link.Icon);

        var edited = store.Update(link.Id, new QuicklinkDraft("Dépôt", "https://github.com/Pleymove", "gh", "star", Favorite: true));
        Assert.True(edited.Succeeded);
        Assert.Equal(link.CreatedAt, edited.Link!.CreatedAt);
        Assert.True(edited.Link.UpdatedAt > link.UpdatedAt);
        Assert.True(store.SetFavorite(link.Id, false));
        Assert.False(store.SetFavorite(link.Id, false));
        store.RecordOpened(link.Id);

        var again = NewStore();
        var reloaded = Assert.Single(again.Links);
        Assert.Equal(store.Links[0], reloaded);
        Assert.Equal(1, reloaded.OpenCount);
        Assert.False(reloaded.Favorite);
        Assert.Equal("star", reloaded.Icon);

        Assert.True(store.Remove(link.Id));
        Assert.False(store.Remove(link.Id));
        Assert.Empty(NewStore().Links);
        Assert.Equal(5, changes);
    }

    [Fact]
    public void RefusedDraftsChangeNothing()
    {
        var store = NewStore();
        var result = store.Add(new QuicklinkDraft("", "javascript:alert(1)", string.Join(',', Enumerable.Range(0, 11).Select(i => $"k{i}"))));
        Assert.False(result.Succeeded);
        Assert.Equal([QuicklinkField.Name, QuicklinkField.Url, QuicklinkField.Keywords], result.Errors.Keys.Order());
        Assert.Empty(store.Links);
        Assert.False(File.Exists(FilePath));
        Assert.False(store.Update("absent", new QuicklinkDraft("A", "a.fr")).Succeeded);
    }

    [Fact]
    public void AnUnreadableFileIsKeptAsideBeforeAnythingIsWritten()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(FilePath, "{ ceci n’est pas du JSON");
        var store = NewStore(seed: true);
        Assert.Empty(store.Links);
        Assert.NotNull(store.LoadProblem);
        var copy = Assert.Single(Directory.GetFiles(directory, "quicklinks.illisible-*.json"));
        Assert.Equal("{ ceci n’est pas du JSON", File.ReadAllText(copy));
        Assert.True(store.Add(new QuicklinkDraft("A", "a.fr")).Succeeded);
        Assert.Single(NewStore().Links);
    }

    [Fact]
    public void DamagedEntriesAreSkippedAndTheOriginalIsKept()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(FilePath, """
            {"version":1,"links":[
              {"id":"a","name":"Bon","url":"https://bon.fr","icon":"inconnue","keywords":["B", null, "b"]},
              {"id":"a","name":"Doublon","url":"https://doublon.fr"},
              {"name":"Sans adresse"},
              null,
              {"id":"c","name":"Vieux","url":"file:///C:/x.exe","openCount":-3}
            ]}
            """);
        var store = NewStore();
        Assert.Equal(["Bon", "Doublon", "Vieux"], store.Links.Select(link => link.Name));
        Assert.Equal(3, store.Links.Select(link => link.Id).Distinct().Count());
        Assert.Equal("web", store.Links[0].Icon);
        Assert.Equal(["b"], store.Links[0].Keywords);
        Assert.Equal(0, store.Links[2].OpenCount);
        // A link refused today is still kept: opening checks it again.
        Assert.Equal("file:///C:/x.exe", store.Links[2].Url);
        Assert.NotNull(store.LoadProblem);
        Assert.Single(Directory.GetFiles(directory, "quicklinks.illisible-*.json"));
    }

    [Fact]
    public void AFileFromANewerVersionIsNeverOverwritten()
    {
        Directory.CreateDirectory(directory);
        const string newer = """{"version":2,"links":[{"id":"a","name":"Futur","url":"https://futur.fr","nouveauChamp":true}]}""";
        File.WriteAllText(FilePath, newer);
        var store = NewStore();
        Assert.False(store.CanSave);
        Assert.Equal("Futur", Assert.Single(store.Links).Name);
        var result = store.Add(new QuicklinkDraft("B", "b.fr"));
        Assert.True(result.Succeeded);
        Assert.NotNull(result.SaveError);
        Assert.Equal(newer, File.ReadAllText(FilePath));
    }

    [Fact]
    public void TheFileIsReadableJsonWithStableFieldNames()
    {
        var store = NewStore();
        store.Add(new QuicklinkDraft("Météo", "https://meteofrance.com/recherche/{query}", "météo"));
        using var document = JsonDocument.Parse(File.ReadAllText(FilePath));
        Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
        var link = document.RootElement.GetProperty("links")[0];
        foreach (var field in new[] { "id", "name", "url", "icon", "keywords", "favorite", "createdAt", "updatedAt", "openCount" })
            Assert.True(link.TryGetProperty(field, out _), field);
        Assert.Contains("Météo", File.ReadAllText(FilePath));
    }
}
