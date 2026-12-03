//
//  ClipHistoryStore.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  The history in memory, newest first, saved through IClipHistoryStorage. A copy made again moves
//  up and keeps its id and its pin. Pinned copies are never removed by the limits; the others go
//  when they are older than the retention or past the item limit (oldest first), and images also
//  when all the unpinned images together pass ImageBudgetBytes.
//
//  Safe from any thread. Changed is raised outside the lock, on the thread that made the change.
//  Saving is the caller's job (ClipHistoryModule saves in the background a moment after a change):
//  Save() writes the list only when it changed since the last save.
//
//  A list that cannot be read (another account's file, a damaged file) is set aside before the store
//  starts empty; if it cannot be set aside, the store keeps working in memory and never writes, so
//  the file is not overwritten. A list written by a newer PleyCompanion is read and never written.
//

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.ClipHistory;

public enum ClipStoreProblem
{
    None,
    Unreadable,
    UnreadableNotSetAside,
    NewerFormat,
}

public sealed class ClipHistoryStore
{
    public const string FormatName = "pleycompanion-clipboard-history";
    public const int FormatVersion = 1;

    /// <summary>All unpinned images together stay under this; the oldest go first.</summary>
    public const long ImageBudgetBytes = 300L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowTrailingCommas = true,
    };

    private readonly IClipHistoryStorage storage;
    private readonly Func<DateTimeOffset> now;
    private readonly object gate = new();
    private List<ClipItem> items = [];
    private long version;
    private long savedVersion;

    public ClipHistoryStore(IClipHistoryStorage storage, Func<DateTimeOffset>? now = null)
    {
        this.storage = storage;
        this.now = now ?? (() => DateTimeOffset.Now);
    }

    public IClipHistoryStorage Storage => storage;

    public ClipStoreProblem Problem { get; private set; }

    /// <summary>True when the list must not be written (a newer format, or an unreadable file that could not be set aside).</summary>
    public bool IsReadOnly => Problem is ClipStoreProblem.NewerFormat or ClipStoreProblem.UnreadableNotSetAside;

    /// <summary>The list changed (an add, a pin, a removal, a load).</summary>
    public event Action? Changed;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<ClipItem> Items
    {
        get { lock (gate) return items.ToArray(); }
    }

    public int Count
    {
        get { lock (gate) return items.Count; }
    }

    /// <summary>True when there are changes not saved yet.</summary>
    public bool IsDirty
    {
        get { lock (gate) return version != savedVersion && !IsReadOnly; }
    }

    public ClipItem? Get(Guid id)
    {
        lock (gate) return items.FirstOrDefault(item => item.Id == id);
    }

    /// <summary>Reads the saved list (call once, off the UI thread). Unknown or broken entries are skipped.</summary>
    public void Load()
    {
        List<ClipItem> loaded;
        try
        {
            var data = storage.ReadIndex();
            var newer = false;
            loaded = data is null ? [] : Parse(data, out newer);
            if (newer) Problem = ClipStoreProblem.NewerFormat;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"clipboard history: list unreadable ({error.GetType().Name}), starting empty");
            try
            {
                storage.SetIndexAside();
                Problem = ClipStoreProblem.Unreadable;
            }
            catch (Exception asideError) when (asideError is not OutOfMemoryException)
            {
                AppLog.Write($"clipboard history: could not set the unreadable list aside ({asideError.GetType().Name}), not writing");
                Problem = ClipStoreProblem.UnreadableNotSetAside;
            }
            loaded = [];
        }
        lock (gate)
        {
            items = loaded
                .Where(item => item.Id != Guid.Empty && item.Fingerprint.Length > 0)
                .GroupBy(item => item.Id).Select(group => group.First())
                .OrderByDescending(item => item.CopiedAt)
                .ToList();
            savedVersion = version;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Keeps a copy at the top (the policy already said yes). The same content copied again moves up, keeping its id
    /// and its pin. Then the limits are applied. Returns the kept item.
    /// </summary>
    public ClipItem Add(ClipCapture capture, ClipHistorySettings settings, byte[]? thumbnailPng = null)
    {
        // A read-only history (a newer version's, or an unreadable one kept aside) is never changed, not even its images.
        if (IsReadOnly) throw new InvalidOperationException("The clipboard history is read-only.");
        var fingerprint = capture.Fingerprint();
        var at = now();
        ClipItem kept;
        bool isNew;
        lock (gate)
        {
            var index = items.FindIndex(item => item.Fingerprint == fingerprint && item.Kind == capture.Kind);
            isNew = index < 0;
            if (!isNew)
            {
                var existing = items[index];
                items.RemoveAt(index);
                kept = existing with
                {
                    CopiedAt = at,
                    FirstCopiedAt = existing.FirstCopiedAt ?? existing.CopiedAt,
                    CopyCount = existing.CopyCount + 1,
                    SourceApp = capture.SourceApp ?? existing.SourceApp,
                    SourceName = capture.SourceName ?? existing.SourceName,
                };
            }
            else
            {
                kept = new ClipItem
                {
                    Id = Guid.NewGuid(),
                    Kind = capture.Kind,
                    Text = capture.Kind is ClipKind.Text or ClipKind.Link ? capture.Text : null,
                    Paths = capture.Kind == ClipKind.Files ? capture.Paths?.ToArray() : null,
                    ImageWidth = capture.ImageWidth,
                    ImageHeight = capture.ImageHeight,
                    ImageBytes = capture.Png?.LongLength ?? 0,
                    Fingerprint = fingerprint,
                    CopiedAt = at,
                    FirstCopiedAt = at,
                    SourceApp = capture.SourceApp,
                    SourceName = capture.SourceName,
                };
            }
            items.Insert(0, kept);
            version++;
        }
        if (isNew && capture.Kind == ClipKind.Image && capture.Png is { } png)
        {
            try
            {
                storage.WriteImage(kept.Id, png);
                if (thumbnailPng is { Length: > 0 }) storage.WriteThumbnail(kept.Id, thumbnailPng);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Write($"clipboard history: image not saved ({error.GetType().Name})");
                lock (gate)
                {
                    items.RemoveAll(item => item.Id == kept.Id);
                    version++;
                }
                storage.DeleteImage(kept.Id);
                Changed?.Invoke();
                throw;
            }
        }
        var removed = ApplyLimits(settings);
        DeleteImages(removed);
        Changed?.Invoke();
        return kept;
    }

    /// <summary>Removes what is past the retention or the limits (at start, when the settings change, once an hour).</summary>
    public int Prune(ClipHistorySettings settings)
    {
        if (IsReadOnly) return 0;
        var removed = ApplyLimits(settings);
        DeleteImages(removed);
        if (removed.Count > 0) Changed?.Invoke();
        return removed.Count;
    }

    public bool SetPinned(Guid id, bool pinned)
    {
        if (IsReadOnly) return false;
        lock (gate)
        {
            var index = items.FindIndex(item => item.Id == id);
            if (index < 0 || items[index].Pinned == pinned) return false;
            items[index] = items[index] with { Pinned = pinned };
            version++;
        }
        Changed?.Invoke();
        return true;
    }

    public bool Delete(Guid id)
    {
        if (IsReadOnly) return false;
        ClipItem? removed;
        lock (gate)
        {
            removed = items.FirstOrDefault(item => item.Id == id);
            if (removed is null) return false;
            items.Remove(removed);
            version++;
        }
        DeleteImages([removed]);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Empties the history; pinned copies too unless <paramref name="keepPinned"/>. Returns how many went.</summary>
    public int Clear(bool keepPinned = false)
    {
        if (IsReadOnly) return 0;
        List<ClipItem> removed;
        lock (gate)
        {
            removed = items.Where(item => !keepPinned || !item.Pinned).ToList();
            if (removed.Count == 0) return 0;
            items = items.Where(item => keepPinned && item.Pinned).ToList();
            version++;
        }
        DeleteImages(removed);
        if (!keepPinned) RemoveOrphanImages();
        Changed?.Invoke();
        return removed.Count;
    }

    /// <summary>Removes image files no item refers to (left by a crash between two writes).</summary>
    public void RemoveOrphanImages()
    {
        // Only for a list read as it is: a newer version's images, or those of a list set aside, are kept.
        if (Problem != ClipStoreProblem.None) return;
        HashSet<Guid> known;
        lock (gate) known = items.Where(item => item.Kind == ClipKind.Image).Select(item => item.Id).ToHashSet();
        try
        {
            foreach (var id in storage.StoredImages())
                if (!known.Contains(id)) storage.DeleteImage(id);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"clipboard history: orphan images not checked ({error.GetType().Name})");
        }
    }

    /// <summary>The image's PNG, or null when its file is missing or unreadable.</summary>
    public byte[]? ReadImage(Guid id)
    {
        try { return storage.ReadImage(id); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"clipboard history: image unreadable ({error.GetType().Name})");
            return null;
        }
    }

    /// <summary>Writes the list when it changed since the last save (any thread; never the UI thread for a long list).</summary>
    public bool Save()
    {
        byte[] json;
        long writing;
        lock (gate)
        {
            if (IsReadOnly || version == savedVersion) return false;
            writing = version;
            json = JsonSerializer.SerializeToUtf8Bytes(new ClipHistoryFile(FormatName, FormatVersion, items), JsonOptions);
        }
        storage.WriteIndex(json);
        lock (gate) if (savedVersion < writing) savedVersion = writing;
        return true;
    }

    private List<ClipItem> ApplyLimits(ClipHistorySettings settings)
    {
        var at = now();
        var removed = new List<ClipItem>();
        lock (gate)
        {
            var kept = new List<ClipItem>(items.Count);
            var unpinned = 0;
            long images = 0;
            foreach (var item in items)
            {
                if (item.Pinned)
                {
                    kept.Add(item);
                    continue;
                }
                var tooOld = settings.RetentionDays > 0 && at - item.CopiedAt > TimeSpan.FromDays(settings.RetentionDays);
                var tooMany = unpinned >= settings.MaxItems;
                var overBudget = item.Kind == ClipKind.Image && images + item.ImageBytes > ImageBudgetBytes && images > 0;
                if (tooOld || tooMany || overBudget)
                {
                    removed.Add(item);
                    continue;
                }
                unpinned++;
                if (item.Kind == ClipKind.Image) images += item.ImageBytes;
                kept.Add(item);
            }
            if (removed.Count > 0)
            {
                items = kept;
                version++;
            }
        }
        return removed;
    }

    private void DeleteImages(IEnumerable<ClipItem> removed)
    {
        foreach (var item in removed.Where(item => item.Kind == ClipKind.Image))
        {
            try { storage.DeleteImage(item.Id); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Write($"clipboard history: image not deleted ({error.GetType().Name})");
            }
        }
    }

    private static List<ClipItem> Parse(byte[] data, out bool newer)
    {
        using var document = JsonDocument.Parse(data, new JsonDocumentOptions { AllowTrailingCommas = true });
        var root = document.RootElement;
        var format = root.TryGetProperty("format", out var formatElement) ? formatElement.GetString() : null;
        if (format != FormatName) throw new InvalidDataException("not a clipboard history file");
        newer = root.TryGetProperty("version", out var versionElement) && versionElement.TryGetInt32(out var fileVersion) && fileVersion > FormatVersion;
        var list = new List<ClipItem>();
        if (!root.TryGetProperty("items", out var itemsElement) || itemsElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var element in itemsElement.EnumerateArray())
        {
            try
            {
                if (element.Deserialize<ClipItem>(JsonOptions) is { } item) list.Add(item);
            }
            catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException)
            {
                // An entry this version does not understand (a new kind): skipped, the others are kept.
            }
        }
        return list;
    }

    private sealed record ClipHistoryFile(
        [property: JsonPropertyName("format")] string Format,
        [property: JsonPropertyName("version")] int Version,
        [property: JsonPropertyName("items")] IReadOnlyList<ClipItem> Items);
}
