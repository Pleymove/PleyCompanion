using System.Text;
using OpenClicky.Core.Snippets;
using Xunit;

namespace OpenClicky.Core.Tests.Snippets;

public sealed class SnippetStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "pley-snippets-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset clock = new(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(1));

    private string FilePath => Path.Combine(directory, "snippets.json");

    private SnippetStore NewStore() => new(FilePath, () => clock);

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void StartsEmptyWithoutWritingAnything()
    {
        var store = NewStore();
        Assert.Equal(0, store.Count);
        Assert.Equal(SnippetStoreProblem.None, store.Problem);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void AddedSnippetsSurviveARestart()
    {
        var store = NewStore();
        var change = store.Add(new SnippetDraft("Signature", "Cordialement,\nCamille", ["mail", "fin"], ";sig", "Travail", IsFavorite: true));
        Assert.True(change.Succeeded);

        var reloaded = NewStore().All.Single();
        Assert.Equal(change.Snippet!.Id, reloaded.Id);
        Assert.Equal("Signature", reloaded.Title);
        Assert.Equal("Cordialement,\nCamille", reloaded.Content);
        Assert.Equal(["mail", "fin"], reloaded.Keywords);
        Assert.Equal(";sig", reloaded.Abbreviation);
        Assert.Equal("Travail", reloaded.Category);
        Assert.True(reloaded.IsFavorite);
        Assert.Equal(clock, reloaded.CreatedAt);
    }

    [Fact]
    public void TheFileIsVersionedAndReadable()
    {
        NewStore().Add(new SnippetDraft("Adresse", "1 rue de la Paix"));
        var json = File.ReadAllText(FilePath, Encoding.UTF8);
        Assert.Contains("\"format\": \"pleycompanion-snippets\"", json);
        Assert.Contains("\"version\": 1", json);
        Assert.Contains("1 rue de la Paix", json);
    }

    [Fact]
    public void EveryWriteKeepsThePreviousFileAsBackup()
    {
        var store = NewStore();
        store.Add(new SnippetDraft("Un", "premier"));
        store.Add(new SnippetDraft("Deux", "second"));
        var backup = File.ReadAllText(store.BackupPath);
        Assert.Contains("premier", backup);
        Assert.DoesNotContain("second", backup);
    }

    [Fact]
    public void UpdateKeepsIdCreationDateAndUseCount()
    {
        var store = NewStore();
        var original = store.Add(new SnippetDraft("Titre", "texte")).Snippet!;
        store.RecordUse(original.Id);
        clock = clock.AddHours(1);
        var updated = store.Update(original.Id, new SnippetDraft("Nouveau titre", "nouveau texte", Category: "Perso")).Snippet!;
        Assert.Equal(original.Id, updated.Id);
        Assert.Equal(original.CreatedAt, updated.CreatedAt);
        Assert.Equal(clock, updated.UpdatedAt);
        Assert.Equal(1, updated.UseCount);
        Assert.Equal("Perso", NewStore().Get(original.Id)!.Category);
    }

    [Fact]
    public void DeleteCanBeUndone()
    {
        var store = NewStore();
        var snippet = store.Add(new SnippetDraft("Titre", "texte", Abbreviation: "tt")).Snippet!;
        var removed = store.Delete(snippet.Id);
        Assert.NotNull(removed);
        Assert.Equal(0, NewStore().Count);
        Assert.True(store.Restore(removed!));
        Assert.Equal(snippet, NewStore().All.Single() with { Keywords = snippet.Keywords });
    }

    [Fact]
    public void UndoDropsAnAbbreviationTakenMeanwhile()
    {
        var store = NewStore();
        var removed = store.Delete(store.Add(new SnippetDraft("A", "a", Abbreviation: "xx")).Snippet!.Id)!;
        store.Add(new SnippetDraft("B", "b", Abbreviation: "xx"));
        Assert.True(store.Restore(removed));
        Assert.Null(store.Get(removed.Id)!.Abbreviation);
    }

    [Fact]
    public void FavoritesAndUsesAreSaved()
    {
        var store = NewStore();
        var id = store.Add(new SnippetDraft("Titre", "texte")).Snippet!.Id;
        Assert.True(store.SetFavorite(id, true));
        Assert.False(store.SetFavorite(id, true));
        clock = clock.AddMinutes(5);
        store.RecordUse(id);
        store.RecordUse(id);
        var reloaded = NewStore().Get(id)!;
        Assert.True(reloaded.IsFavorite);
        Assert.Equal(2, reloaded.UseCount);
        Assert.Equal(clock, reloaded.LastUsedAt);
    }

    [Fact]
    public void CategoriesAreDistinctAndSorted()
    {
        var store = NewStore();
        store.Add(new SnippetDraft("1", "a", Category: "Travail"));
        store.Add(new SnippetDraft("2", "b", Category: "écoles"));
        store.Add(new SnippetDraft("3", "c", Category: "travail"));
        store.Add(new SnippetDraft("4", "d"));
        Assert.Equal(["écoles", "Travail"], store.Categories);
    }

    [Fact]
    public void ChangedIsRaisedForEachChange()
    {
        var store = NewStore();
        var raised = 0;
        store.Changed += () => raised++;
        var id = store.Add(new SnippetDraft("T", "x")).Snippet!.Id;
        store.Update(id, new SnippetDraft("T", "y"));
        store.SetFavorite(id, true);
        store.Delete(id);
        Assert.Equal(4, raised);
        store.Add(new SnippetDraft("", " "));
        Assert.Equal(4, raised);
    }

    [Fact]
    public void AnUnreadableFileIsCopiedAsideAndNeverLost()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(FilePath, "{ ceci n'est pas du JSON");
        var store = NewStore();
        Assert.Equal(SnippetStoreProblem.Unreadable, store.Problem);
        Assert.NotNull(store.SetAsidePath);
        Assert.Equal("{ ceci n'est pas du JSON", File.ReadAllText(store.SetAsidePath!));
        Assert.Contains("illisible", store.ProblemMessage);
        Assert.True(store.Add(new SnippetDraft("Nouveau", "texte")).Succeeded);
        Assert.Equal("{ ceci n'est pas du JSON", File.ReadAllText(store.SetAsidePath!));
    }

    [Fact]
    public void AFileFromANewerVersionIsReadButNeverWritten()
    {
        Directory.CreateDirectory(directory);
        var json = """
            {"format":"pleycompanion-snippets","version":2,"futureField":true,
             "snippets":[{"id":"6f1c3f9e-4a39-4d0c-9a5f-1d2e3f4a5b6c","title":"Futur","content":"texte","colour":"violet"}]}
            """;
        File.WriteAllText(FilePath, json);
        var store = NewStore();
        Assert.Equal(SnippetStoreProblem.NewerFormat, store.Problem);
        Assert.True(store.IsReadOnly);
        Assert.Equal("Futur", store.All.Single().Title);
        Assert.False(store.Add(new SnippetDraft("x", "y")).Succeeded);
        Assert.Null(store.Delete(store.All.Single().Id));
        Assert.Equal(0, store.Import([new SnippetDraft("x", "y")]).Added);
        Assert.Equal(json, File.ReadAllText(FilePath));
    }

    [Fact]
    public void LoadingRepairsMissingAndDuplicateIds()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(FilePath, """
            {"version":1,"snippets":[
              {"id":"6f1c3f9e-4a39-4d0c-9a5f-1d2e3f4a5b6c","title":"A","content":"a"},
              {"id":"6f1c3f9e-4a39-4d0c-9a5f-1d2e3f4a5b6c","title":"B","content":"b"},
              {"title":"C","content":"c","keywords":null}]}
            """);
        var all = NewStore().All;
        Assert.Equal(3, all.Select(snippet => snippet.Id).Distinct().Count());
        Assert.DoesNotContain(all, snippet => snippet.Id == Guid.Empty);
        Assert.Empty(all[2].Keywords);
    }

    [Fact]
    public void ImportNeverChangesExistingSnippets()
    {
        var store = NewStore();
        var mine = store.Add(new SnippetDraft("Signature", "Cordialement", Abbreviation: ";sig")).Snippet!;
        var report = store.Import([
            new SnippetDraft("Signature", "Cordialement"),            // duplicate
            new SnippetDraft("Autre signature", "Bien à vous", Abbreviation: ";sig"), // abbreviation taken
            new SnippetDraft("Vide", "   "),                          // invalid
            new SnippetDraft("Adresse", "1 rue de la Paix", ["adresse"], "adr", "Perso", true),
        ]);
        Assert.Equal(2, report.Added);
        Assert.Equal(1, report.Duplicates);
        Assert.Equal(1, report.AbbreviationsDropped);
        Assert.Single(report.Rejected);
        Assert.Equal("2 extraits ajoutés, 1 déjà présent, 1 abréviation retirée car déjà prise, 1 extrait ignoré.", report.Summary);
        Assert.Equal(mine, store.Get(mine.Id));
        Assert.Null(store.All.Single(snippet => snippet.Title == "Autre signature").Abbreviation);
        Assert.Equal(3, NewStore().Count);
    }
}
