// The local conversation history (Mission 2, 2 December 2026): off by default, and when it is on, every question and
// its answer are kept on this PC only, in %LOCALAPPDATA%\PleyCompanion\conversations.json. Nothing is sent anywhere.
//
// Safe from any thread; Changed is raised outside the lock. Limits: MaximumConversations (oldest go first),
// MaximumExchanges per conversation, MaximumTextLength per question or answer, and the retention chosen in the settings
// (Prune). A file that cannot be read is set aside before the history starts empty; a file written by a newer
// PleyCompanion is read and never written; when the file cannot be set aside, nothing is written at all.

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Conversations;

public sealed record ConversationExchange(
    [property: JsonPropertyName("at")] DateTimeOffset At,
    [property: JsonPropertyName("question")] string Question,
    [property: JsonPropertyName("answer")] string Answer);

public sealed record Conversation(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("startedAt")] DateTimeOffset StartedAt,
    [property: JsonPropertyName("updatedAt")] DateTimeOffset UpdatedAt,
    [property: JsonPropertyName("exchanges")] IReadOnlyList<ConversationExchange> Exchanges)
{
    /// <summary>The first question, shortened: the title shown in the history and the launcher.</summary>
    [JsonIgnore]
    public string Title => Exchanges.Count == 0 ? "Conversation vide" : ConversationText.Shorten(Exchanges[0].Question, 70);
}

/// <summary>Where the history is read from and written to; a file in the app, memory in tests.</summary>
public interface IConversationStorage
{
    /// <summary>The saved text, or null when there is none yet.</summary>
    string? Read();
    void Write(string text);
    /// <summary>Moves an unreadable file out of the way; false when it could not be.</summary>
    bool SetAside();
    void Delete();
}

public sealed class ConversationFileStorage(string path) : IConversationStorage
{
    public static string DefaultPath => Path.Combine(OpenClickyPaths.AppDataDirectory, "conversations.json");

    public string FilePath { get; } = path;

    public string? Read() => File.Exists(FilePath) ? File.ReadAllText(FilePath) : null;

    public void Write(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        AtomicFile.WriteAllBytes(FilePath, System.Text.Encoding.UTF8.GetBytes(text));
    }

    public bool SetAside()
    {
        try
        {
            if (!File.Exists(FilePath)) return true;
            File.Move(FilePath, FilePath + $".illisible-{DateTimeOffset.Now:yyyyMMdd-HHmmss}", overwrite: false);
            return true;
        }
        catch (Exception) { return false; }
    }

    public void Delete()
    {
        if (File.Exists(FilePath)) File.Delete(FilePath);
    }
}

public sealed class InMemoryConversationStorage : IConversationStorage
{
    public string? Text { get; set; }
    public int Writes { get; private set; }
    public bool CanSetAside { get; set; } = true;
    public string? Read() => Text;
    public void Write(string text) { Text = text; Writes++; }
    public bool SetAside() { if (CanSetAside) Text = null; return CanSetAside; }
    public void Delete() => Text = null;
}

public enum ConversationStoreProblem
{
    None,
    Unreadable,
    UnreadableNotSetAside,
    NewerFormat,
}

public sealed class ConversationStore
{
    public const string FormatName = "pleycompanion-conversations";
    public const int FormatVersion = 1;
    public const int MaximumConversations = 300;
    public const int MaximumExchanges = 200;
    public const int MaximumTextLength = 20_000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
        AllowTrailingCommas = true,
    };

    private readonly IConversationStorage storage;
    private readonly Func<DateTimeOffset> now;
    private readonly object gate = new();
    // Every read, write and deletion of the file, in order: a save cannot write an older history after another save or
    // after « Tout effacer ». Always taken before `gate`, never inside it.
    private readonly object storageGate = new();
    private List<Conversation> conversations = [];
    private long version;
    private long savedVersion;

    public ConversationStore(IConversationStorage storage, Func<DateTimeOffset>? now = null)
    {
        this.storage = storage;
        this.now = now ?? (() => DateTimeOffset.Now);
    }

    /// <summary>Raised after any change, outside the lock.</summary>
    public event Action? Changed;

    public ConversationStoreProblem Problem { get; private set; }

    /// <summary>False when the file must never be written (newer format, or unreadable and not set aside).</summary>
    public bool CanWrite => Problem is ConversationStoreProblem.None or ConversationStoreProblem.Unreadable;

    /// <summary>Every conversation, most recently updated first.</summary>
    public IReadOnlyList<Conversation> Conversations
    {
        get { lock (gate) return conversations.OrderByDescending(conversation => conversation.UpdatedAt).ToList(); }
    }

    public Conversation? Get(string id)
    {
        lock (gate) return conversations.FirstOrDefault(conversation => conversation.Id == id);
    }

    /// <summary>Reads the file. Call once, off the UI thread.</summary>
    public void Load()
    {
        lock (storageGate) LoadUnderStorageGate();
        Changed?.Invoke();
    }

    private void LoadUnderStorageGate()
    {
        string? text;
        try { text = storage.Read(); }
        catch (Exception)
        {
            lock (gate) Problem = ConversationStoreProblem.UnreadableNotSetAside;
            return;
        }
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var file = JsonSerializer.Deserialize<StoredFile>(text, JsonOptions) ?? throw new JsonException("empty");
            if (file.Format != FormatName) throw new JsonException("not a conversation history");
            var loaded = (file.Conversations ?? []).Where(IsValid).Select(Bounded).ToList();
            lock (gate)
            {
                conversations = loaded;
                Problem = file.Version > FormatVersion ? ConversationStoreProblem.NewerFormat : ConversationStoreProblem.None;
                savedVersion = version;
            }
        }
        catch (Exception)
        {
            var setAside = storage.SetAside();
            lock (gate)
            {
                conversations = [];
                Problem = setAside ? ConversationStoreProblem.Unreadable : ConversationStoreProblem.UnreadableNotSetAside;
            }
        }
    }

    /// <summary>A new, empty conversation id (nothing is saved until its first exchange).</summary>
    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>Adds an exchange to a conversation, creating it on its first one.</summary>
    public Conversation Append(string conversationId, string question, string answer)
    {
        var at = now();
        var exchange = new ConversationExchange(at, ConversationText.Bounded(question), ConversationText.Bounded(answer));
        Conversation updated;
        lock (gate)
        {
            var index = conversations.FindIndex(conversation => conversation.Id == conversationId);
            if (index < 0)
            {
                updated = new Conversation(conversationId, at, at, [exchange]);
                conversations.Add(updated);
            }
            else
            {
                var exchanges = conversations[index].Exchanges.Append(exchange).TakeLast(MaximumExchanges).ToList();
                updated = conversations[index] with { UpdatedAt = at, Exchanges = exchanges };
                conversations[index] = updated;
            }
            if (conversations.Count > MaximumConversations)
                conversations = conversations.OrderByDescending(conversation => conversation.UpdatedAt).Take(MaximumConversations).ToList();
            version++;
        }
        Changed?.Invoke();
        return updated;
    }

    public bool Delete(string id)
    {
        bool removed;
        lock (gate)
        {
            removed = conversations.RemoveAll(conversation => conversation.Id == id) > 0;
            if (removed) version++;
        }
        if (removed) Changed?.Invoke();
        return removed;
    }

    /// <summary>Forgets every conversation; the file goes too.</summary>
    public void DeleteAll()
    {
        lock (storageGate)
        {
            lock (gate)
            {
                conversations = [];
                version++;
            }
            if (CanWrite)
            {
                try
                {
                    storage.Delete();
                    lock (gate) savedVersion = version;
                }
                catch (Exception) { }
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Drops conversations not updated for <paramref name="retentionDays"/> days. Returns how many went.</summary>
    public int Prune(int retentionDays)
    {
        var limit = now() - TimeSpan.FromDays(Math.Max(1, retentionDays));
        int removed;
        lock (gate)
        {
            removed = conversations.RemoveAll(conversation => conversation.UpdatedAt < limit);
            if (removed > 0) version++;
        }
        if (removed > 0) Changed?.Invoke();
        return removed;
    }

    /// <summary>Writes the history when it changed since the last save. Call off the UI thread.</summary>
    public bool Save()
    {
        lock (storageGate)
        {
            string text;
            long savingVersion;
            lock (gate)
            {
                if (!CanWrite || version == savedVersion) return false;
                savingVersion = version;
                text = JsonSerializer.Serialize(new StoredFile { Format = FormatName, Version = FormatVersion, Conversations = conversations.ToList() }, JsonOptions);
            }
            storage.Write(text);
            lock (gate)
            {
                if (savedVersion < savingVersion) savedVersion = savingVersion;
                if (Problem == ConversationStoreProblem.Unreadable) Problem = ConversationStoreProblem.None;
            }
            return true;
        }
    }

    public bool HasUnsavedChanges
    {
        get { lock (gate) return CanWrite && version != savedVersion; }
    }

    private static bool IsValid(Conversation? conversation) =>
        conversation is { Id.Length: > 0 and <= 64, Exchanges: not null } && conversation.Exchanges.All(exchange => exchange is { Question: not null, Answer: not null });

    private static Conversation Bounded(Conversation conversation) => conversation with
    {
        Exchanges = conversation.Exchanges.TakeLast(MaximumExchanges)
            .Select(exchange => exchange with { Question = ConversationText.Bounded(exchange.Question), Answer = ConversationText.Bounded(exchange.Answer) })
            .ToList(),
    };

    private sealed class StoredFile
    {
        [JsonPropertyName("format")] public string? Format { get; set; }
        [JsonPropertyName("version")] public int Version { get; set; }
        [JsonPropertyName("conversations")] public List<Conversation>? Conversations { get; set; }
    }
}

public static class ConversationText
{
    public static string Bounded(string? text)
    {
        var value = text ?? "";
        return value.Length <= ConversationStore.MaximumTextLength ? value : value[..ConversationStore.MaximumTextLength] + "…";
    }

    /// <summary>One line, at most <paramref name="length"/> characters.</summary>
    public static string Shorten(string? text, int length)
    {
        var line = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= length ? line : line[..Math.Max(1, length - 1)].TrimEnd() + "…";
    }
}
