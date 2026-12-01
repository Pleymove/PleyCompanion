//
//  ClipHistoryStorage.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  Where the history lives on this PC: %LOCALAPPDATA%\PleyCompanion\clipboard\
//      history.dat            the list (JSON), protected
//      images\<id>.dat        each image's PNG, protected
//      thumbnails\<id>.png    a small copy of each image (at most 320 px) for the launcher's preview
//  "Protected" is Windows' DPAPI for the current user (OpenClicky.Windows/ClipHistory/DpapiProtector):
//  the files cannot be read by another account or on another PC. Files are written whole or not
//  at all (AtomicFile). Nothing here leaves the PC.
//

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.ClipHistory;

/// <summary>Encrypts the history at rest. Windows: DPAPI, current user. Tests: nothing.</summary>
public interface IClipDataProtector
{
    byte[] Protect(byte[] data);

    /// <summary>Throws when the data cannot be decrypted (another account, a damaged file).</summary>
    byte[] Unprotect(byte[] data);
}

/// <summary>No encryption (tests and the CI probe only).</summary>
public sealed class PlainClipDataProtector : IClipDataProtector
{
    public static readonly PlainClipDataProtector Instance = new();

    public byte[] Protect(byte[] data) => data;

    public byte[] Unprotect(byte[] data) => data;
}

public interface IClipHistoryStorage
{
    /// <summary>The list as written by <see cref="WriteIndex"/>, or null when there is none yet.</summary>
    byte[]? ReadIndex();

    void WriteIndex(byte[] json);

    /// <summary>Keeps an unreadable list aside (history.illisible-…​.dat) so it is never overwritten.</summary>
    void SetIndexAside();

    byte[]? ReadImage(Guid id);

    void WriteImage(Guid id, byte[] png);

    /// <summary>The thumbnail's path for the launcher, or null when there is none.</summary>
    string? ThumbnailPath(Guid id);

    void WriteThumbnail(Guid id, byte[] png);

    /// <summary>Removes an image and its thumbnail (nothing when absent).</summary>
    void DeleteImage(Guid id);

    /// <summary>The ids of every image file present (to remove those no item refers to).</summary>
    IReadOnlyCollection<Guid> StoredImages();
}

public sealed class FileClipHistoryStorage(string directory, IClipDataProtector protector) : IClipHistoryStorage
{
    /// <summary>%LOCALAPPDATA%\PleyCompanion\clipboard</summary>
    public static string DefaultDirectory => Path.Combine(OpenClickyPaths.AppDataDirectory, "clipboard");

    public string Directory { get; } = directory;

    private string IndexPath => Path.Combine(Directory, "history.dat");
    private string ImagesDirectory => Path.Combine(Directory, "images");
    private string ThumbnailsDirectory => Path.Combine(Directory, "thumbnails");

    public byte[]? ReadIndex() => File.Exists(IndexPath) ? protector.Unprotect(File.ReadAllBytes(IndexPath)) : null;

    public void WriteIndex(byte[] json) => AtomicFile.WriteAllBytes(IndexPath, protector.Protect(json));

    public void SetIndexAside()
    {
        if (!File.Exists(IndexPath)) return;
        var aside = Path.Combine(Directory, $"history.illisible-{DateTime.Now:yyyyMMdd-HHmmss}.dat");
        File.Copy(IndexPath, aside, overwrite: false);
    }

    public byte[]? ReadImage(Guid id)
    {
        var path = ImagePath(id);
        return File.Exists(path) ? protector.Unprotect(File.ReadAllBytes(path)) : null;
    }

    public void WriteImage(Guid id, byte[] png) => AtomicFile.WriteAllBytes(ImagePath(id), protector.Protect(png));

    public string? ThumbnailPath(Guid id)
    {
        var path = Path.Combine(ThumbnailsDirectory, $"{id:N}.png");
        return File.Exists(path) ? path : null;
    }

    public void WriteThumbnail(Guid id, byte[] png) => AtomicFile.WriteAllBytes(Path.Combine(ThumbnailsDirectory, $"{id:N}.png"), png);

    public void DeleteImage(Guid id)
    {
        TryDelete(ImagePath(id));
        TryDelete(Path.Combine(ThumbnailsDirectory, $"{id:N}.png"));
    }

    public IReadOnlyCollection<Guid> StoredImages()
    {
        var ids = new HashSet<Guid>();
        foreach (var folder in new[] { ImagesDirectory, ThumbnailsDirectory })
        {
            if (!System.IO.Directory.Exists(folder)) continue;
            foreach (var file in System.IO.Directory.EnumerateFiles(folder))
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id)) ids.Add(id);
        }
        return ids;
    }

    private string ImagePath(Guid id) => Path.Combine(ImagesDirectory, $"{id:N}.dat");

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"clipboard history: could not delete a file ({error.GetType().Name})");
        }
    }
}

/// <summary>Everything in memory (tests).</summary>
public sealed class MemoryClipHistoryStorage : IClipHistoryStorage
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, byte[]> images = [];
    private readonly Dictionary<Guid, byte[]> thumbnails = [];

    public byte[]? Index { get; set; }

    public int IndexWrites { get; private set; }

    public int SetAsideCount { get; private set; }

    public byte[]? ReadIndex() { lock (gate) return Index; }

    public void WriteIndex(byte[] json) { lock (gate) { Index = json; IndexWrites++; } }

    public void SetIndexAside() { lock (gate) SetAsideCount++; }

    public byte[]? ReadImage(Guid id) { lock (gate) return images.TryGetValue(id, out var png) ? png : null; }

    public void WriteImage(Guid id, byte[] png) { lock (gate) images[id] = png; }

    public string? ThumbnailPath(Guid id) { lock (gate) return thumbnails.ContainsKey(id) ? $"memory:{id:N}.png" : null; }

    public void WriteThumbnail(Guid id, byte[] png) { lock (gate) thumbnails[id] = png; }

    public void DeleteImage(Guid id) { lock (gate) { images.Remove(id); thumbnails.Remove(id); } }

    public IReadOnlyCollection<Guid> StoredImages() { lock (gate) return images.Keys.Concat(thumbnails.Keys).ToHashSet(); }
}
