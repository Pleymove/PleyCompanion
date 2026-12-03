// The local conversation history: kept only when asked, bounded, and never overwriting a file it cannot read.

using OpenClicky.Core.Conversations;

namespace OpenClicky.Core.Tests.Conversations;

public class ConversationStoreTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 2, 7, 0, 0, TimeSpan.FromHours(1));

    private static (ConversationStore Store, InMemoryConversationStorage Storage, Func<DateTimeOffset> Clock, Action<TimeSpan> Advance) Make()
    {
        var storage = new InMemoryConversationStorage();
        var now = Start;
        var store = new ConversationStore(storage, () => now);
        return (store, storage, () => now, by => now += by);
    }

    [Fact]
    public void AppendCreatesThenExtendsAConversation()
    {
        var (store, _, _, advance) = Make();
        store.Append("a1", "Quelle heure est-il ?", "Il est sept heures.");
        advance(TimeSpan.FromMinutes(1));
        var updated = store.Append("a1", "Et à Tokyo ?", "Quinze heures.");
        Assert.Equal(2, updated.Exchanges.Count);
        Assert.Equal(Start, updated.StartedAt);
        Assert.Equal(Start.AddMinutes(1), updated.UpdatedAt);
        Assert.Equal("Quelle heure est-il ?", updated.Title);
        Assert.Single(store.Conversations);
    }

    [Fact]
    public void SaveAndLoadKeepEverything()
    {
        var (store, storage, clock, _) = Make();
        store.Append("a1", "Bonjour « Pley »", "Bonjour ! Comment puis-je t’aider ?");
        Assert.True(store.Save());
        Assert.False(store.Save());
        Assert.Contains("pleycompanion-conversations", storage.Text);
        var reloaded = new ConversationStore(storage, clock);
        reloaded.Load();
        var conversation = Assert.Single(reloaded.Conversations);
        Assert.Equal("a1", conversation.Id);
        Assert.Equal("Bonjour ! Comment puis-je t’aider ?", conversation.Exchanges[0].Answer);
        Assert.Equal(ConversationStoreProblem.None, reloaded.Problem);
    }

    [Fact]
    public void AnUnreadableFileIsSetAsideNotOverwritten()
    {
        var storage = new InMemoryConversationStorage { Text = "{ pas du json" };
        var store = new ConversationStore(storage);
        store.Load();
        Assert.Equal(ConversationStoreProblem.Unreadable, store.Problem);
        Assert.Empty(store.Conversations);
        Assert.True(store.CanWrite);

        var stuck = new InMemoryConversationStorage { Text = "{ pas du json", CanSetAside = false };
        var stuckStore = new ConversationStore(stuck);
        stuckStore.Load();
        Assert.Equal(ConversationStoreProblem.UnreadableNotSetAside, stuckStore.Problem);
        stuckStore.Append("x", "q", "r");
        Assert.False(stuckStore.Save());
        Assert.Equal("{ pas du json", stuck.Text);
    }

    [Fact]
    public void ANewerFormatIsReadButNeverWritten()
    {
        var storage = new InMemoryConversationStorage
        {
            Text = """{"format":"pleycompanion-conversations","version":99,"conversations":[{"id":"z","startedAt":"2026-12-01T10:00:00+00:00","updatedAt":"2026-12-01T10:00:00+00:00","exchanges":[{"at":"2026-12-01T10:00:00+00:00","question":"q","answer":"r"}]}]}""",
        };
        var store = new ConversationStore(storage);
        store.Load();
        Assert.Equal(ConversationStoreProblem.NewerFormat, store.Problem);
        Assert.Single(store.Conversations);
        store.Append("y", "q2", "r2");
        Assert.False(store.Save());
        Assert.Equal(0, storage.Writes);
    }

    [Fact]
    public void AnotherFileIsNotTakenForTheHistory()
    {
        var storage = new InMemoryConversationStorage { Text = """{"format":"pleycompanion-clipboard-history","version":1}""" };
        var store = new ConversationStore(storage);
        store.Load();
        Assert.Equal(ConversationStoreProblem.Unreadable, store.Problem);
    }

    [Fact]
    public void LimitsAreKept()
    {
        var (store, _, _, advance) = Make();
        for (var index = 0; index < ConversationStore.MaximumExchanges + 5; index++) store.Append("long", $"q{index}", "r");
        Assert.Equal(ConversationStore.MaximumExchanges, store.Get("long")!.Exchanges.Count);
        Assert.Equal("q5", store.Get("long")!.Exchanges[0].Question);

        var huge = new string('x', ConversationStore.MaximumTextLength + 100);
        var bounded = store.Append("big", huge, huge);
        Assert.Equal(ConversationStore.MaximumTextLength + 1, bounded.Exchanges[0].Answer.Length);

        for (var index = 0; index < ConversationStore.MaximumConversations + 3; index++)
        {
            advance(TimeSpan.FromSeconds(1));
            store.Append($"c{index}", "q", "r");
        }
        Assert.Equal(ConversationStore.MaximumConversations, store.Conversations.Count);
        Assert.Null(store.Get("long"));
    }

    [Fact]
    public void PruneDeleteAndDeleteAll()
    {
        var (store, storage, _, advance) = Make();
        store.Append("old", "q", "r");
        advance(TimeSpan.FromDays(40));
        store.Append("new", "q", "r");
        Assert.Equal(1, store.Prune(30));
        Assert.Null(store.Get("old"));
        Assert.True(store.Delete("new"));
        Assert.False(store.Delete("new"));
        store.Append("again", "q", "r");
        store.Save();
        store.DeleteAll();
        Assert.Empty(store.Conversations);
        Assert.Null(storage.Text);
        Assert.False(store.HasUnsavedChanges);
    }

    [Fact]
    public void ChangedIsRaised()
    {
        var (store, _, _, _) = Make();
        var changes = 0;
        store.Changed += () => changes++;
        store.Append("a", "q", "r");
        store.Delete("a");
        store.Delete("a");
        Assert.Equal(2, changes);
    }

    // Revue Codex : a save that is writing an older history cannot bring it back after « Tout effacer ».
    [Fact]
    public async Task DeleteAllWaitsForASaveInProgressAndWins()
    {
        var storage = new BlockingStorage();
        var store = new ConversationStore(storage, () => Start);
        store.Append("a1", "Une question", "Une réponse");
        var saving = Task.Run(store.Save);
        Assert.True(storage.WriteStarted.Wait(TimeSpan.FromSeconds(5)));
        var deleting = Task.Run(store.DeleteAll);
        Assert.False(deleting.Wait(TimeSpan.FromMilliseconds(200)));
        storage.ReleaseWrite.Set();
        Assert.True(await saving);
        await deleting;
        Assert.Null(storage.Text);
        Assert.Empty(store.Conversations);
        Assert.False(store.HasUnsavedChanges);
        Assert.False(store.Save());
    }

    [Fact]
    public async Task TwoSavesWriteInTheOrderOfTheirSnapshots()
    {
        var storage = new BlockingStorage();
        var store = new ConversationStore(storage, () => Start);
        store.Append("a1", "Première", "Réponse 1");
        var first = Task.Run(store.Save);
        Assert.True(storage.WriteStarted.Wait(TimeSpan.FromSeconds(5)));
        store.Append("a1", "Deuxième", "Réponse 2");
        var second = Task.Run(store.Save);
        Assert.False(second.Wait(TimeSpan.FromMilliseconds(200)));
        storage.ReleaseWrite.Set();
        await Task.WhenAll(first, second);
        Assert.Contains("Deuxième", storage.Text);
        Assert.False(store.HasUnsavedChanges);
    }

    private sealed class BlockingStorage : IConversationStorage
    {
        public ManualResetEventSlim WriteStarted { get; } = new();
        public ManualResetEventSlim ReleaseWrite { get; } = new();
        public string? Text { get; private set; }
        public string? Read() => Text;
        public void Write(string text)
        {
            WriteStarted.Set();
            ReleaseWrite.Wait(TimeSpan.FromSeconds(10));
            Text = text;
        }
        public bool SetAside() { Text = null; return true; }
        public void Delete() => Text = null;
    }
}
