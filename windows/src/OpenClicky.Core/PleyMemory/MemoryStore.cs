// The memories, on this PC only (%LOCALAPPDATA%\PleyCompanion\memory.json). Safe from any thread; Changed is raised
// outside the lock. At most MaximumFacts memories of MemoryText.MaximumLength characters; the same sentence twice is
// kept once. A file that cannot be read is set aside before the memory starts empty; a file written by a newer
// PleyCompanion is read and never written; when an unreadable file cannot be set aside, nothing is written at all.
// Writes are atomic (AtomicFile) and ordered: a save never writes an older list over a newer one.

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.PleyMemory;

/// <summary>Where the memories are read from and written to: a file in the app, memory in tests.</summary>
public interface IMemoryStorage
{
    /// <summary>The saved text, or null when there is none yet.</summary>
    string? Read();
    void Write(string text);
    /// <summary>Moves an unreadable file out of the way; false when it could not be.</summary>
    bool SetAside();
}

public sealed class MemoryFileStorage(string path) : IMemoryStorage
{
    public static string DefaultPath => Path.Combine(OpenClickyPaths.AppDataDirectory, "memory.json");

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
}

public sealed class InMemoryMemoryStorage : IMemoryStorage
{
    public string? Text { get; set; }
    public int Writes { get; private set; }
    public bool CanSetAside { get; set; } = true;
    public string? Read() => Text;
    public void Write(string text) { Text = text; Writes++; }
    public bool SetAside() { if (CanSetAside) Text = null; return CanSetAside; }
}

public enum MemoryStoreProblem
{
    None,
    Unreadable,
    UnreadableNotSetAside,
    NewerFormat,
}

/// <summary>What adding or changing a memory did.</summary>
public enum MemoryChange
{
    Added,
    Updated,
    /// <summary>The same sentence was already there: nothing changed.</summary>
    AlreadyKnown,
    Empty,
    /// <summary>It looks like a password, a key or a card number: never kept.</summary>
    LooksLikeSecret,
    Full,
    NotFound,
    /// <summary>The file is read-only (newer format, or unreadable and not set aside).</summary>
    ReadOnly,
}

public sealed record MemoryChangeResult(MemoryChange Change, MemoryFact? Fact = null)
{
    public bool Succeeded => Change is MemoryChange.Added or MemoryChange.Updated;
}

public sealed class MemoryStore
{
    public const string FormatName = "pleycompanion-memory";
    public const int FormatVersion = 1;
    public const int MaximumFacts = 300;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        AllowTrailingCommas = true,
    };

    private readonly IMemoryStorage storage;
    private readonly Func<DateTimeOffset> now;
    private readonly object gate = new();
    // Every read and write of the file, in order. Always taken before `gate`, never inside it.
    private readonly object storageGate = new();
    private List<MemoryFact> facts = [];
    private long version;
    private long savedVersion;

    public MemoryStore(IMemoryStorage storage, Func<DateTimeOffset>? now = null)
    {
        this.storage = storage;
        this.now = now ?? (() => DateTimeOffset.Now);
    }

    /// <summary>The file, when the storage is one (for « Mes données »).</summary>
    public string? FilePath => (storage as MemoryFileStorage)?.FilePath;

    /// <summary>Raised after any change, outside the lock.</summary>
    public event Action? Changed;

    public MemoryStoreProblem Problem { get; private set; }

    public bool CanWrite => Problem is MemoryStoreProblem.None or MemoryStoreProblem.Unreadable;

    /// <summary>True once the file was read (even empty): before that, an empty store says nothing about what is kept.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Whether Pley Sync can trust this store: read, and read well. A file that was unreadable (set aside, the
    /// store started empty) or newer is never synchronised, so its emptiness is never sent as « everything was removed ».</summary>
    public bool CanSync
    {
        get { lock (gate) return IsLoaded && Problem == MemoryStoreProblem.None && !startedEmptyAfterSetAside; }
    }

    // Set when a bad file was set aside: stays until the app restarts, even after a new file is written.
    private bool startedEmptyAfterSetAside;

    public bool HasUnsavedChanges
    {
        get { lock (gate) return version != savedVersion; }
    }

    /// <summary>Every memory, most recently changed first.</summary>
    public IReadOnlyList<MemoryFact> Facts
    {
        get { lock (gate) return facts.OrderByDescending(fact => fact.UpdatedAt).ThenBy(fact => fact.Id, StringComparer.Ordinal).ToList(); }
    }

    public int Count
    {
        get { lock (gate) return facts.Count; }
    }

    public MemoryFact? Get(string id)
    {
        lock (gate) return facts.FirstOrDefault(fact => fact.Id == id);
    }

    /// <summary>Reads the file. Call once, off the UI thread.</summary>
    public void Load()
    {
        lock (storageGate)
        {
            LoadUnderStorageGate();
            lock (gate)
            {
                IsLoaded = true;
                if (Problem is MemoryStoreProblem.Unreadable or MemoryStoreProblem.UnreadableNotSetAside) startedEmptyAfterSetAside = true;
            }
        }
        Changed?.Invoke();
    }

    private void LoadUnderStorageGate()
    {
        string? text;
        try { text = storage.Read(); }
        catch (Exception)
        {
            lock (gate) Problem = MemoryStoreProblem.UnreadableNotSetAside;
            return;
        }
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var file = JsonSerializer.Deserialize<StoredFile>(text, JsonOptions) ?? throw new JsonException("empty");
            if (file.Format != FormatName) throw new JsonException("not a memory file");
            var loaded = new List<MemoryFact>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var stored in file.Facts ?? [])
            {
                if (stored?.ToFact() is not { } fact || !seen.Add(fact.Id)) continue;
                loaded.Add(fact);
                if (loaded.Count >= MaximumFacts) break;
            }
            lock (gate)
            {
                facts = loaded;
                Problem = file.Version > FormatVersion ? MemoryStoreProblem.NewerFormat : MemoryStoreProblem.None;
                savedVersion = version;
            }
        }
        catch (Exception)
        {
            var setAside = storage.SetAside();
            lock (gate)
            {
                facts = [];
                Problem = setAside ? MemoryStoreProblem.Unreadable : MemoryStoreProblem.UnreadableNotSetAside;
            }
        }
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>Adds a memory. The same sentence already kept is not added twice.</summary>
    /// <param name="preferredId">The identity to keep (a backup's, an Obsidian line's); a new one when null or taken.</param>
    public MemoryChangeResult Add(string text, MemoryKind? kind = null, string source = MemorySources.Manual, string? preferredId = null)
    {
        var clean = MemoryText.Clean(text);
        if (clean.Length == 0) return new(MemoryChange.Empty);
        if (MemoryText.LooksLikeSecret(clean)) return new(MemoryChange.LooksLikeSecret);
        MemoryFact added;
        lock (gate)
        {
            if (!CanWrite) return new(MemoryChange.ReadOnly);
            var comparable = MemoryText.Comparable(clean);
            if (facts.FirstOrDefault(fact => MemoryText.Comparable(fact.Text) == comparable) is { } known) return new(MemoryChange.AlreadyKnown, known);
            if (facts.Count >= MaximumFacts) return new(MemoryChange.Full);
            var id = preferredId is { Length: > 0 and <= 64 } wanted && IsValidId(wanted) && facts.All(fact => fact.Id != wanted) ? wanted : NewId();
            var at = now();
            added = new MemoryFact(id, clean, kind ?? MemoryKinds.Guess(clean), at, at, MemorySources.Normalized(source));
            facts.Add(added);
            version++;
        }
        Changed?.Invoke();
        return new(MemoryChange.Added, added);
    }

    /// <summary>Changes a memory's sentence and kind.</summary>
    public MemoryChangeResult Update(string id, string text, MemoryKind kind)
    {
        var clean = MemoryText.Clean(text);
        if (clean.Length == 0) return new(MemoryChange.Empty);
        if (MemoryText.LooksLikeSecret(clean)) return new(MemoryChange.LooksLikeSecret);
        MemoryFact updated;
        lock (gate)
        {
            if (!CanWrite) return new(MemoryChange.ReadOnly);
            var index = facts.FindIndex(fact => fact.Id == id);
            if (index < 0) return new(MemoryChange.NotFound);
            var current = facts[index];
            if (current.Text == clean && current.Kind == kind) return new(MemoryChange.AlreadyKnown, current);
            var comparable = MemoryText.Comparable(clean);
            if (facts.FirstOrDefault(fact => fact.Id != id && MemoryText.Comparable(fact.Text) == comparable) is { } other)
                return new(MemoryChange.AlreadyKnown, other);
            updated = current with { Text = clean, Kind = kind, UpdatedAt = now() };
            facts[index] = updated;
            version++;
        }
        Changed?.Invoke();
        return new(MemoryChange.Updated, updated);
    }

    public bool Delete(string id)
    {
        lock (gate)
        {
            if (!CanWrite) return false;
            if (facts.RemoveAll(fact => fact.Id == id) == 0) return false;
            version++;
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>Erases every memory; returns how many went.</summary>
    public int DeleteAll()
    {
        int removed;
        lock (gate)
        {
            if (!CanWrite) return 0;
            removed = facts.Count;
            if (removed == 0) return 0;
            facts = [];
            version++;
        }
        Changed?.Invoke();
        return removed;
    }

    /// <summary>Writes the file when something changed since the last save. Off the UI thread.</summary>
    public void Save()
    {
        lock (storageGate)
        {
            string text;
            long writing;
            lock (gate)
            {
                if (!CanWrite || version == savedVersion) return;
                writing = version;
                var file = new StoredFile
                {
                    Format = FormatName,
                    Version = FormatVersion,
                    Facts = facts.Select(fact => (StoredFact?)StoredFact.From(fact)).ToList(),
                };
                text = JsonSerializer.Serialize(file, JsonOptions);
            }
            storage.Write(text);
            lock (gate)
            {
                savedVersion = Math.Max(savedVersion, writing);
                // A file that was set aside is replaced by a good one: it is readable again.
                if (Problem == MemoryStoreProblem.Unreadable) Problem = MemoryStoreProblem.None;
            }
        }
    }

    private static bool IsValidId(string id) => id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    private sealed class StoredFile
    {
        [JsonPropertyName("format")] public string? Format { get; set; }
        [JsonPropertyName("version")] public int Version { get; set; }
        [JsonPropertyName("facts")] public List<StoredFact?>? Facts { get; set; }
    }

    private sealed class StoredFact
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("text")] public string? Text { get; set; }
        [JsonPropertyName("kind")] public string? Kind { get; set; }
        [JsonPropertyName("createdAt")] public DateTimeOffset? CreatedAt { get; set; }
        [JsonPropertyName("updatedAt")] public DateTimeOffset? UpdatedAt { get; set; }
        [JsonPropertyName("source")] public string? Source { get; set; }

        public static StoredFact From(MemoryFact fact) => new()
        {
            Id = fact.Id,
            Text = fact.Text,
            Kind = MemoryKinds.Id(fact.Kind),
            CreatedAt = fact.CreatedAt,
            UpdatedAt = fact.UpdatedAt,
            Source = fact.Source,
        };

        public MemoryFact? ToFact()
        {
            if (Id is not { Length: > 0 and <= 64 } id || !IsValidId(id)) return null;
            var text = MemoryText.Clean(Text);
            if (text.Length == 0) return null;
            var created = CreatedAt ?? UpdatedAt ?? DateTimeOffset.UnixEpoch;
            return new MemoryFact(id, text, MemoryKinds.FromId(Kind), created, UpdatedAt ?? created, MemorySources.Normalized(Source));
        }
    }
}
