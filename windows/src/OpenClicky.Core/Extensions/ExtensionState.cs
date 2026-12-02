// What the person decided about each extension: on or off, the permissions they approved, and the extension's own
// settings. Kept in %LOCALAPPDATA%\PleyCompanion\extensions.json, apart from the preferences, so an export can
// carry it without any key or token (it never holds one).
//
// A missing or unreadable file means « nothing decided »: built-in extensions stay on, local ones stay off. A file
// written by a newer PleyCompanion is read but never overwritten.

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Extensions;

public sealed class ExtensionDecision
{
    /// <summary>Null: never decided (built-in on, local off).</summary>
    [JsonPropertyName("enabled")] public bool? Enabled { get; set; }

    /// <summary>The permissions the person approved when turning a local extension on.</summary>
    [JsonPropertyName("grantedPermissions")] public List<string> GrantedPermissions { get; set; } = [];

    [JsonPropertyName("settings")] public Dictionary<string, string> Settings { get; set; } = new(StringComparer.Ordinal);
}

public sealed class ExtensionStateStore
{
    public const int CurrentVersion = 1;
    private const int MaxBytes = 512 * 1024;

    private sealed class Shape
    {
        [JsonPropertyName("version")] public int Version { get; set; } = CurrentVersion;
        [JsonPropertyName("extensions")] public Dictionary<string, ExtensionDecision> Extensions { get; set; } = new(StringComparer.Ordinal);
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly object gate = new();
    private readonly string path;
    private Shape shape = new();
    private bool readOnly;

    private readonly Action<string>? log;
    private bool loaded;

    /// <param name="path">extensions.json; "" keeps everything in memory (tests).</param>
    /// <param name="loadNow">False leaves the file unread until <see cref="Load"/> (the app calls it on a worker thread at startup).</param>
    public ExtensionStateStore(string path, Action<string>? log = null, bool loadNow = true)
    {
        this.path = path;
        this.log = log;
        if (loadNow) Load();
    }

    /// <summary>True once the file was read (or found missing); until then every extension reads as never decided.</summary>
    public bool IsLoaded
    {
        get { lock (gate) return loaded; }
    }

    /// <summary>Reads extensions.json once; later calls do nothing. Never throws.</summary>
    public void Load()
    {
        lock (gate)
        {
            if (loaded) return;
            loaded = true;
            if (path.Length == 0 || !File.Exists(path)) return;
            try
            {
                if (new FileInfo(path).Length > MaxBytes) { readOnly = true; log?.Invoke("extensions: extensions.json is too large, ignored"); return; }
                var read = JsonSerializer.Deserialize<Shape>(File.ReadAllText(path), Json);
                if (read is null) return;
                // Decisions made before the file was read (in the first moments after startup) win over the file's.
                var earlier = shape.Extensions;
                shape = read;
                shape.Extensions = new Dictionary<string, ExtensionDecision>(shape.Extensions ?? new(), StringComparer.Ordinal);
                foreach (var (id, decision) in earlier) shape.Extensions[id] = decision;
                readOnly = shape.Version > CurrentVersion;
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Never overwrite what could not be read: the person may want it back.
                readOnly = true;
                log?.Invoke($"extensions: extensions.json does not read ({error.GetType().Name}); kept as is, decisions not saved");
            }
        }
    }

    /// <summary>True when decisions are kept for this session only (a newer or unreadable file is left untouched).</summary>
    public bool IsReadOnly => readOnly;

    public ExtensionDecision? Get(string id)
    {
        lock (gate) return shape.Extensions.TryGetValue(id, out var decision) ? Clone(decision) : null;
    }

    public void Update(string id, Action<ExtensionDecision> change)
    {
        lock (gate)
        {
            if (!shape.Extensions.TryGetValue(id, out var decision)) shape.Extensions[id] = decision = new ExtensionDecision();
            change(decision);
            // Not read yet (a change in the first moments after startup): read it first, so nothing in it is lost.
            if (!loaded) Load();
            Save();
        }
    }

    private void Save()
    {
        if (readOnly || path.Length == 0) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(shape, Json));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"extensions: could not save extensions.json: {error.Message}");
        }
    }

    private static ExtensionDecision Clone(ExtensionDecision decision) => new()
    {
        Enabled = decision.Enabled,
        GrantedPermissions = [.. decision.GrantedPermissions ?? []],
        Settings = new Dictionary<string, string>(decision.Settings ?? new(), StringComparer.Ordinal),
    };
}
