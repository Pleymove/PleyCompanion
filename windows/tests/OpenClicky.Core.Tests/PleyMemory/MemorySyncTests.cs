using OpenClicky.Core.Configuration;
using OpenClicky.Core.DataLibrary;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.Sync;
using Xunit;

namespace OpenClicky.Core.Tests.PleyMemory;

/// <summary>One PC with only Pley Memory, synchronised through a shared folder.</summary>
internal sealed class MemoryPc : IDisposable
{
    public MemoryPc(string name, DateTimeOffset start, InMemoryMemoryStorage? storage = null, bool load = true)
    {
        Clock = start;
        Root = Path.Combine(Path.GetTempPath(), $"pley-memory-pc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Root);
        Preferences = Preferences.InMemory();
        Preferences.Set(SyncSettings.DeviceNameKey, name);
        Store = new MemoryStore(storage ?? new InMemoryMemoryStorage(), () => Clock);
        if (load) Store.Load();
        Category = new MemoryDataCategory(() => Store, Path.Combine(Root, "memory.json"), StoreThreads.Inline);
        Engine = new SyncEngine(Preferences, () => [Category], PlainSyncKeyProtector.Instance, Path.Combine(Root, "sync"), "0.14.0-test", () => Clock)
        { Iterations = 1_000 };
    }

    public string Root { get; }
    public Preferences Preferences { get; }
    public MemoryStore Store { get; }
    public MemoryDataCategory Category { get; }
    public SyncEngine Engine { get; }
    public DateTimeOffset Clock { get; set; }

    public SyncReport Sync()
    {
        Clock = Clock.AddMinutes(1);
        var report = Engine.SyncNow(false);
        Assert.True(report.Succeeded, report.Summary);
        return report;
    }

    public IReadOnlyList<string> Texts() => Store.Facts.Select(fact => fact.Text).Order(StringComparer.Ordinal).ToList();

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public sealed class MemorySyncTests : IDisposable
{
    private const string Passphrase = "le chat dort au soleil";
    private static readonly DateTimeOffset Start = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
    private readonly string shared = Path.Combine(Path.GetTempPath(), $"pley-memory-sync-{Guid.NewGuid():N}");
    private readonly MemoryPc a = new("PC du bureau", Start);
    private readonly MemoryPc b = new("PC portable", Start.AddSeconds(7));

    public MemorySyncTests() => Directory.CreateDirectory(shared);

    public void Dispose()
    {
        a.Dispose();
        b.Dispose();
        try { Directory.Delete(shared, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void ConnectBoth()
    {
        Assert.True(a.Engine.Connect(shared, Passphrase).Succeeded);
        a.Sync();
        Assert.True(b.Engine.Connect(shared, Passphrase).Succeeded);
        b.Sync();
        a.Sync();
    }

    [Fact]
    public void PleyMemoryIsSynchronisedByDefault()
    {
        Assert.Contains("memory", SyncSettings.DefaultCategories);
        Assert.Contains("memory", SyncSettings.OfferedCategories);
    }

    [Fact]
    public void AMemoryFileSetAsideBringsTheMemoriesBackInsteadOfRemovingThem()
    {
        // B restarted after its memory.json was found unreadable and set aside: no memory left, the copy beside it.
        a.Store.Add("Je préfère le thé.");
        a.Store.Add("J’habite à Lyon.");
        ConnectBoth();
        Assert.Equal(2, b.Store.Facts.Count);
        Assert.Empty(b.Category.SyncRecoveryMarks!);
        foreach (var fact in b.Store.Facts.ToList()) Assert.True(b.Store.Delete(fact.Id));
        File.WriteAllText(Path.Combine(b.Root, "memory.json.illisible-20261202-100000"), "{ abîmé");
        Assert.Equal(["memory.json.illisible-20261202-100000"], b.Category.SyncRecoveryMarks!);

        var report = b.Sync();
        Assert.Equal(0, report.Removed);
        Assert.Equal(2, report.Added);
        a.Sync();
        Assert.Equal(["Je préfère le thé.", "J’habite à Lyon."], a.Texts());
        Assert.Equal(["Je préfère le thé.", "J’habite à Lyon."], b.Texts());
    }

    [Fact]
    public void MemoriesTravelWithTheirKindAndRemovalsFollow()
    {
        var tea = a.Store.Add("Je préfère le thé.", MemoryKind.Preference).Fact!;
        b.Store.Add("J’habite à Lyon.");
        ConnectBoth();
        Assert.Equal(["Je préfère le thé.", "J’habite à Lyon."], a.Texts());
        Assert.Equal(["Je préfère le thé.", "J’habite à Lyon."], b.Texts());
        Assert.Equal(MemoryKind.Preference, b.Store.Get(tea.Id)!.Kind);

        Assert.True(b.Store.Update(tea.Id, "Je préfère le thé vert.", MemoryKind.Preference).Succeeded);
        b.Sync();
        a.Sync();
        Assert.Equal("Je préfère le thé vert.", a.Store.Get(tea.Id)!.Text);

        Assert.True(a.Store.Delete(tea.Id));
        a.Sync();
        b.Sync();
        Assert.Null(b.Store.Get(tea.Id));
        Assert.Equal(["J’habite à Lyon."], b.Texts());
    }

    [Fact]
    public void AMemoryChangedOnBothPcsKeepsBothSentences()
    {
        var tea = a.Store.Add("Je préfère le thé.").Fact!;
        ConnectBoth();
        Assert.True(a.Store.Update(tea.Id, "Je préfère le thé vert.", tea.Kind).Succeeded);
        Assert.True(b.Store.Update(tea.Id, "Je préfère le thé noir.", tea.Kind).Succeeded);
        for (var round = 0; round < 3; round++)
        {
            a.Sync();
            b.Sync();
        }
        Assert.Equal(["Je préfère le thé noir.", "Je préfère le thé vert."], a.Texts());
        Assert.Equal(a.Texts(), b.Texts());
    }

    [Fact]
    public void AFullMemoryNeverLosesThisPcsVersionOfAConflict()
    {
        var tea = a.Store.Add("Je préfère le thé.").Fact!;
        ConnectBoth();
        Assert.True(a.Store.Update(tea.Id, "Je préfère le thé vert.", tea.Kind).Succeeded);
        a.Sync();
        // The other PC changed it too, and its memory is full: its own sentence must not be replaced without its copy.
        Assert.True(b.Store.Update(tea.Id, "Je préfère le thé noir.", tea.Kind).Succeeded);
        for (var index = b.Store.Count; index < MemoryStore.MaximumFacts; index++) b.Store.Add($"Souvenir numéro {index} pour remplir.");
        Assert.Equal(MemoryStore.MaximumFacts, b.Store.Count);
        b.Engine.SyncNow(false);
        Assert.Equal("Je préfère le thé noir.", b.Store.Get(tea.Id)?.Text);
    }

    [Fact]
    public void AStoreNotReadOrReadBadlyIsNeverSynchronised()
    {
        using var notRead = new MemoryPc("PC lent", Start, load: false);
        Assert.False(notRead.Category.CanSync);
        notRead.Store.Load();
        Assert.True(notRead.Category.CanSync);

        using var broken = new MemoryPc("PC abîmé", Start, new InMemoryMemoryStorage { Text = "{ pas du json" });
        Assert.Equal(MemoryStoreProblem.Unreadable, broken.Store.Problem);
        Assert.False(broken.Category.CanSync);
        // A new memory writes a good file, but the store that started empty still isn't trusted until a restart.
        broken.Store.Add("Je préfère le thé.");
        broken.Store.Save();
        Assert.Equal(MemoryStoreProblem.None, broken.Store.Problem);
        Assert.False(broken.Category.CanSync);
    }
}
