using OpenClicky.Core.PleyMemory;
using Xunit;

namespace OpenClicky.Core.Tests.PleyMemory;

public sealed class MemoryStoreTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(1));
    private DateTimeOffset now = Start;

    private MemoryStore NewStore(InMemoryMemoryStorage? storage = null) => new(storage ?? new InMemoryMemoryStorage(), () => now);

    [Fact]
    public void AddsCleanedTextAndGuessesTheKind()
    {
        var store = NewStore();
        var result = store.Add("  Je préfère   les réponses\ncourtes.  ", source: MemorySources.Voice);
        Assert.Equal(MemoryChange.Added, result.Change);
        Assert.Equal("Je préfère les réponses courtes.", result.Fact!.Text);
        Assert.Equal(MemoryKind.Preference, result.Fact.Kind);
        Assert.Equal(MemorySources.Voice, result.Fact.Source);
        Assert.Equal(MemoryKind.Context, store.Add("Je travaille sur le projet Pley.").Fact!.Kind);
        Assert.Equal(MemoryKind.Fact, store.Add("Mon chat s’appelle Pixel.").Fact!.Kind);
    }

    [Fact]
    public void TheSameSentenceIsKeptOnce()
    {
        var store = NewStore();
        store.Add("Mon chat s’appelle Pixel.");
        var again = store.Add("mon chat s'appelle pixel");
        Assert.Equal(MemoryChange.AlreadyKnown, again.Change);
        Assert.Equal(1, store.Count);
    }

    [Theory]
    [InlineData("Ma clé est sk-ant-api03-ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789abcdef")]
    [InlineData("Mon mot de passe Wi-Fi est Soleil2026")]
    [InlineData("Le code PIN de ma carte est 1234")]
    [InlineData("Ma carte : 4970 1012 3456 7890")]
    public void NeverKeepsSecrets(string text)
    {
        var store = NewStore();
        Assert.Equal(MemoryChange.LooksLikeSecret, store.Add(text).Change);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void APhoneNumberIsNotASecret()
    {
        var store = NewStore();
        Assert.Equal(MemoryChange.Added, store.Add("Le numéro du cabinet est le 01 23 45 67 89.").Change);
    }

    [Fact]
    public void LongTextIsCut()
    {
        var store = NewStore();
        var fact = store.Add(new string('a', 900)).Fact!;
        Assert.Equal(MemoryText.MaximumLength, fact.Text.Length);
    }

    [Fact]
    public void StopsAtTheLimit()
    {
        var store = NewStore();
        for (var i = 0; i < MemoryStore.MaximumFacts; i++) Assert.True(store.Add($"Souvenir numéro {i}").Succeeded);
        Assert.Equal(MemoryChange.Full, store.Add("Un de trop").Change);
    }

    [Fact]
    public void UpdatesDeletesAndClears()
    {
        var store = NewStore();
        var fact = store.Add("J’habite à Lyon.").Fact!;
        now = now.AddMinutes(5);
        var updated = store.Update(fact.Id, "J’habite à Grenoble.", MemoryKind.Fact);
        Assert.Equal(MemoryChange.Updated, updated.Change);
        Assert.Equal(now, updated.Fact!.UpdatedAt);
        Assert.Equal(Start, updated.Fact.CreatedAt);
        Assert.Equal(MemoryChange.NotFound, store.Update("absent", "x", MemoryKind.Fact).Change);
        store.Add("Autre chose.");
        Assert.True(store.Delete(fact.Id));
        Assert.False(store.Delete(fact.Id));
        Assert.Equal(1, store.DeleteAll());
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void SavesAndLoadsWithTheSameFields()
    {
        var storage = new InMemoryMemoryStorage();
        var store = NewStore(storage);
        var added = store.Add("Je préfère le tutoiement.", source: MemorySources.Voice, preferredId: "abc-123").Fact!;
        Assert.Equal("abc-123", added.Id);
        store.Save();
        Assert.Contains("\"format\": \"pleycompanion-memory\"", storage.Text);
        Assert.Contains("\"kind\": \"preference\"", storage.Text);
        var again = NewStore(storage);
        again.Load();
        var loaded = Assert.Single(again.Facts);
        Assert.Equal(added, loaded);
        Assert.Equal(MemoryStoreProblem.None, again.Problem);
    }

    [Fact]
    public void SavesOnlyWhenSomethingChanged()
    {
        var storage = new InMemoryMemoryStorage();
        var store = NewStore(storage);
        store.Save();
        Assert.Equal(0, storage.Writes);
        store.Add("Un souvenir.");
        store.Save();
        store.Save();
        Assert.Equal(1, storage.Writes);
    }

    [Fact]
    public void AnUnreadableFileIsSetAsideAndTheMemoryStartsEmpty()
    {
        var storage = new InMemoryMemoryStorage { Text = "{ pas du json" };
        var store = NewStore(storage);
        store.Load();
        Assert.Equal(MemoryStoreProblem.Unreadable, store.Problem);
        Assert.True(store.CanWrite);
        Assert.Null(storage.Text);
        store.Add("Nouveau départ.");
        store.Save();
        Assert.Equal(MemoryStoreProblem.None, store.Problem);
    }

    [Fact]
    public void AnUnreadableFileThatCannotBeSetAsideIsNeverWritten()
    {
        var storage = new InMemoryMemoryStorage { Text = "{ pas du json", CanSetAside = false };
        var store = NewStore(storage);
        store.Load();
        Assert.Equal(MemoryStoreProblem.UnreadableNotSetAside, store.Problem);
        Assert.Equal(MemoryChange.ReadOnly, store.Add("Rien").Change);
        store.Save();
        Assert.Equal(0, storage.Writes);
    }

    [Fact]
    public void ANewerFileIsReadButNeverWritten()
    {
        var storage = new InMemoryMemoryStorage
        {
            Text = """{"format":"pleycompanion-memory","version":9,"facts":[{"id":"a1","text":"Venu du futur.","kind":"nouveau","createdAt":"2026-12-02T10:00:00+01:00"}]}""",
        };
        var store = NewStore(storage);
        store.Load();
        Assert.Equal(MemoryStoreProblem.NewerFormat, store.Problem);
        var fact = Assert.Single(store.Facts);
        Assert.Equal(MemoryKind.Fact, fact.Kind);
        Assert.Equal(MemorySources.Manual, fact.Source);
        Assert.False(store.Delete("a1"));
        Assert.Equal(MemoryChange.ReadOnly, store.Add("x").Change);
    }

    [Fact]
    public void BadEntriesAreSkippedAndTheRestKept()
    {
        var storage = new InMemoryMemoryStorage
        {
            Text = """{"format":"pleycompanion-memory","version":1,"facts":[null,{"id":"../x","text":"a"},{"id":"ok","text":"  "},{"id":"bon","text":"Gardé."},{"id":"bon","text":"Doublon."}]}""",
        };
        var store = NewStore(storage);
        store.Load();
        Assert.Equal(["Gardé."], store.Facts.Select(fact => fact.Text));
    }

    [Fact]
    public void ChangedIsRaisedOutsideTheLock()
    {
        var store = NewStore();
        var seen = -1;
        store.Changed += () => seen = store.Count;
        store.Add("Un.");
        Assert.Equal(1, seen);
    }
}
