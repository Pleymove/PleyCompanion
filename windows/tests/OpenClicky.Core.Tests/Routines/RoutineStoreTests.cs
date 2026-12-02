using System.Text.Json;
using OpenClicky.Core.Routines;
using Xunit;

namespace OpenClicky.Core.Tests.Routines;

public sealed class RoutineStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 9, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void MissingFileIsEmptyAndWritable()
    {
        using var folder = new TempFolder();
        var store = new RoutineStore(folder.File("routines.json"));
        Assert.Empty(store.All);
        Assert.False(store.IsReadOnly);
        Assert.Null(store.LoadProblem);
    }

    [Fact]
    public void SavedRoutinesComeBackIdentical()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        var store = new RoutineStore(path, () => T0);
        var result = store.Save(new Routine
        {
            Name = "  Travail ",
            Alias = "tr",
            Description = "Matin",
            Glyph = "",
            Steps =
            [
                FakeActions.Step("apps.open", label: "Messagerie", args: ("app", "Outlook")),
                FakeActions.Step("web.open", continueOnError: true, args: ("url", "https://exemple.fr")),
            ],
        });
        Assert.True(result.Succeeded);
        Assert.Null(result.SaveError);
        var saved = result.Routine!;
        Assert.Equal(32, saved.Id.Length);
        Assert.Equal("Travail", saved.Name);
        Assert.Equal(T0, saved.CreatedAt);
        Assert.Equal(T0, saved.UpdatedAt);

        var reloaded = new RoutineStore(path).All.Single();
        Assert.Equal(saved.Id, reloaded.Id);
        Assert.Equal("Travail", reloaded.Name);
        Assert.Equal("tr", reloaded.Alias);
        Assert.Equal("Matin", reloaded.Description);
        Assert.Equal("", reloaded.Glyph);
        Assert.Equal(T0, reloaded.CreatedAt);
        Assert.Equal(2, reloaded.Steps.Count);
        Assert.Equal("apps.open", reloaded.Steps[0].ActionId);
        Assert.Equal("Outlook", reloaded.Steps[0].Arguments["app"]);
        Assert.Equal("Messagerie", reloaded.Steps[0].Label);
        Assert.False(reloaded.Steps[0].ContinueOnError);
        Assert.True(reloaded.Steps[1].ContinueOnError);
        Assert.Null(reloaded.Steps[1].Label);
    }

    [Fact]
    public void DeferredLoadReadsNothingUntilLoadThenAnnouncesTheRoutines()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        new RoutineStore(path).Save(FakeActions.Routine("Travail", FakeActions.Step("routine.wait", args: ("seconds", "1"))));

        var store = new RoutineStore(path, loadNow: false);
        Assert.False(store.IsLoaded);
        Assert.Empty(store.All);
        var changes = 0;
        store.Changed += () => changes++;
        store.Load();
        Assert.True(store.IsLoaded);
        Assert.Equal("Travail", store.All.Single().Name);
        Assert.Equal(1, changes);
        store.Load();
        Assert.Equal(1, changes);
    }

    [Fact]
    public void AChangeBeforeTheDeferredLoadKeepsTheSavedRoutines()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        var first = new RoutineStore(path).Save(FakeActions.Routine("Travail", FakeActions.Step("routine.wait", args: ("seconds", "1")))).Routine!;

        var store = new RoutineStore(path, loadNow: false);
        Assert.True(store.Save(FakeActions.Routine("Création", FakeActions.Step("routine.wait", args: ("seconds", "2")))).Succeeded);
        Assert.True(store.IsLoaded);
        store.Load();
        Assert.Equal(["Travail", "Création"], new RoutineStore(path).All.Select(r => r.Name));

        var other = new RoutineStore(path, loadNow: false);
        Assert.Equal(" (copie)", other.Duplicate(first.Id).Routine!.Name[^8..]);
        Assert.Equal(3, new RoutineStore(path).All.Count);
    }

    [Fact]
    public void FileUsesTheVersionedCamelCaseFormat()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        new RoutineStore(path, () => T0).Save(FakeActions.Routine("Travail", FakeActions.Step("test.ok", label: "Un")));
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        var routine = json.RootElement.GetProperty("routines")[0];
        foreach (var field in new[] { "id", "name", "glyph", "description", "steps", "createdAt", "updatedAt" })
            Assert.True(routine.TryGetProperty(field, out _), field);
        var step = routine.GetProperty("steps")[0];
        foreach (var field in new[] { "actionId", "arguments", "continueOnError", "label" })
            Assert.True(step.TryGetProperty(field, out _), field);
    }

    [Fact]
    public void SaveReplacesByIdKeepsCreatedAtAndMovesUpdatedAt()
    {
        using var folder = new TempFolder();
        var clock = T0;
        var store = new RoutineStore(folder.File("routines.json"), () => clock);
        var first = store.Save(FakeActions.Routine("Travail", FakeActions.Step("test.ok"))).Routine!;
        clock = T0.AddHours(1);
        var second = store.Save(first with { Name = "Bureau", CreatedAt = T0.AddDays(-5) }).Routine!;
        Assert.Single(store.All);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal("Bureau", store.Find(first.Id)!.Name);
        Assert.Equal(T0, second.CreatedAt);
        Assert.Equal(T0.AddHours(1), second.UpdatedAt);
    }

    [Fact]
    public void SaveRefusesABadShapeAndATakenAlias()
    {
        using var folder = new TempFolder();
        var store = new RoutineStore(folder.File("routines.json"));
        Assert.False(store.Save(FakeActions.Routine("", FakeActions.Step("test.ok"))).Succeeded);
        Assert.False(store.Save(FakeActions.Routine("Vide")).Succeeded);
        Assert.False(store.Save(FakeActions.Routine(new string('a', 61), FakeActions.Step("test.ok"))).Succeeded);
        Assert.False(store.Save(FakeActions.Routine("Trop", Enumerable.Range(0, 41).Select(_ => FakeActions.Step("test.ok")).ToArray())).Succeeded);
        Assert.False(store.Save(FakeActions.Routine("Alias", FakeActions.Step("test.ok")) with { Alias = "a b" }).Succeeded);
        Assert.False(store.Save(FakeActions.Routine("Alias", FakeActions.Step("test.ok")) with { Alias = new string('a', 21) }).Succeeded);
        Assert.True(store.Save(FakeActions.Routine("Un", FakeActions.Step("test.ok")) with { Alias = "tr" }).Succeeded);
        var taken = store.Save(FakeActions.Routine("Deux", FakeActions.Step("test.ok")) with { Alias = "TR" });
        Assert.False(taken.Succeeded);
        Assert.Contains("déjà utilisé", taken.Errors[0]);
        Assert.Single(store.All);
    }

    [Fact]
    public void DeleteAndDuplicate()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        var store = new RoutineStore(path, () => T0);
        var changes = 0;
        store.Changed += () => changes++;
        var original = store.Save(FakeActions.Routine("Travail", FakeActions.Step("web.open", args: ("url", "https://a.fr"))) with { Alias = "tr" }).Routine!;

        var copy = store.Duplicate(original.Id);
        Assert.True(copy.Succeeded);
        Assert.NotEqual(original.Id, copy.Routine!.Id);
        Assert.Equal("Travail (copie)", copy.Routine.Name);
        Assert.Null(copy.Routine.Alias);
        Assert.Equal("https://a.fr", copy.Routine.Steps[0].Arguments["url"]);
        Assert.NotSame(original.Steps[0].Arguments, copy.Routine.Steps[0].Arguments);
        Assert.Equal(2, store.All.Count);

        var longName = store.Save(FakeActions.Routine(new string('n', 60), FakeActions.Step("test.ok"))).Routine!;
        Assert.Equal(60, store.Duplicate(longName.Id).Routine!.Name.Length);
        Assert.False(store.Duplicate("inconnu").Succeeded);

        Assert.True(store.Delete(original.Id));
        Assert.False(store.Delete(original.Id));
        Assert.Null(store.Find(original.Id));
        Assert.Equal(3, new RoutineStore(path).All.Count);
        Assert.Equal(5, changes);
    }

    [Fact]
    public void BrokenFileIsKeptAsideAndNeverOverwritten()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        const string broken = "{ \"version\": 1, \"routines\": [ { \"name\": ";
        File.WriteAllText(path, broken);

        var store = new RoutineStore(path, () => T0);
        Assert.Empty(store.All);
        Assert.False(store.IsReadOnly);
        Assert.NotNull(store.LoadProblem);
        Assert.Equal(path + ".broken-20261202-090000", store.BrokenFilePath);
        Assert.Equal(broken, File.ReadAllText(store.BrokenFilePath!));
        Assert.False(File.Exists(path));

        // A second broken file in the same second gets its own name.
        File.WriteAllText(path, "pas du json");
        var again = new RoutineStore(path, () => T0);
        Assert.Equal(path + ".broken-20261202-090000-2", again.BrokenFilePath);
        Assert.Equal(broken, File.ReadAllText(store.BrokenFilePath!));

        Assert.True(again.Save(FakeActions.Routine("Nouvelle", FakeActions.Step("test.ok"))).Succeeded);
        Assert.Single(new RoutineStore(path).All);
    }

    [Fact]
    public void NewerVersionIsReadOnly()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        const string json = """
            { "version": 2, "routines": [ { "id": "abc", "name": "Future", "steps": [ { "actionId": "test.ok", "arguments": { "a": "b" } } ], "future": true } ] }
            """;
        File.WriteAllText(path, json);

        var store = new RoutineStore(path);
        Assert.True(store.IsReadOnly);
        Assert.Equal("Future", store.Find("abc")!.Name);
        Assert.Equal("b", store.Find("abc")!.Steps[0].Arguments["a"]);
        var save = store.Save(FakeActions.Routine("Autre", FakeActions.Step("test.ok")));
        Assert.False(save.Succeeded);
        Assert.Contains("plus récente", save.Errors[0]);
        Assert.False(store.Delete("abc"));
        Assert.False(store.Duplicate("abc").Succeeded);
        Assert.Equal(json, File.ReadAllText(path));
    }

    [Fact]
    public void FileOverOneMegabyteIsRefusedAndLeftUntouched()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        var big = "{ \"version\": 1, \"routines\": [], \"pad\": \"" + new string('x', 1024 * 1024) + "\" }";
        File.WriteAllText(path, big);

        var store = new RoutineStore(path);
        Assert.True(store.IsReadOnly);
        Assert.Empty(store.All);
        Assert.False(store.Save(FakeActions.Routine("Un", FakeActions.Step("test.ok"))).Succeeded);
        Assert.Equal(big.Length, new FileInfo(path).Length);
    }

    [Fact]
    public void DamagedEntriesAreSkippedAndDuplicateIdsRenewed()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        File.WriteAllText(path, """
            { "version": 1, "routines": [ null, { "id": "x" }, { "id": "a", "name": "Un", "steps": [ null, { "actionId": "test.ok" } ] }, { "id": "a", "name": "Deux" } ] }
            """);
        var store = new RoutineStore(path);
        Assert.Equal(["Un", "Deux"], store.All.Select(r => r.Name));
        Assert.Single(store.All[0].Steps);
        Assert.NotEqual(store.All[0].Id, store.All[1].Id);
    }

    [Fact]
    public async Task ConcurrentSavesAreAllKept()
    {
        using var folder = new TempFolder();
        var path = folder.File("routines.json");
        var store = new RoutineStore(path);
        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() =>
            store.Save(FakeActions.Routine($"R{i}", FakeActions.Step("test.ok"))))));
        Assert.Equal(20, store.All.Count);
        Assert.Equal(20, new RoutineStore(path).All.Count);
    }
}
