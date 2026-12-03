//
//  BackupArchive.cs
//  PleyCompanion (Mes données)
//
//  The backup file (« .pleysauvegarde »): a ZIP archive with a manifest.json and one folder per category. The
//  manifest lists every entry with its size and SHA-256, so a backup is read only if it is whole and nothing was
//  slipped into it.
//
//  Reading treats the file as hostile: it is refused before anything is restored when it is too big, has too many
//  entries, an entry whose name could leave its folder (« .. », a drive, a root, a backslash, a control character),
//  a duplicate name, an entry the manifest doesn't list, a size or SHA-256 that doesn't match, a compression ratio
//  of a ZIP bomb, or a manifest of a newer major format. Entries are read into memory only within their limits,
//  never extracted to disk by name: a category gets bytes, not paths.
//

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.DataLibrary;

/// <summary>The format and its limits.</summary>
public static partial class BackupFormat
{
    public const string Name = "pleycompanion-backup";

    /// <summary>The format this version writes. A backup with a higher number is refused (its meaning could differ);
    /// a lower one is read: each category accepts its older shapes.</summary>
    public const int Version = 1;

    public const string Extension = ".pleysauvegarde";
    public const string ManifestEntry = "manifest.json";

    /// <summary>The largest backup file read (drawings' videos make most of it).</summary>
    public const long MaxArchiveBytes = 4L * 1024 * 1024 * 1024;

    /// <summary>The most entries in one backup.</summary>
    public const int MaxEntries = 20_000;

    /// <summary>The most bytes all entries may hold once read.</summary>
    public const long MaxTotalBytes = 8L * 1024 * 1024 * 1024;

    /// <summary>The largest single entry (a long drawing's video).</summary>
    public const long MaxEntryBytes = 1L * 1024 * 1024 * 1024;

    /// <summary>The largest manifest or JSON entry a category reads whole.</summary>
    public const long MaxJsonBytes = 64L * 1024 * 1024;

    /// <summary>Above this compression ratio an entry is a ZIP bomb, not data (text compresses about 10:1).</summary>
    public const double MaxCompressionRatio = 200;

    /// <summary>Entries this small are exempt from the ratio (an empty JSON array compresses absurdly well).</summary>
    public const long RatioExemptBytes = 64 * 1024;

    /// <summary>« notes/notes.json », « drawings/Le moteur 2026-12-01 21.30.00.mp4 »: a category folder, then a
    /// name of letters, digits, spaces and a few signs, without « .. », drive, root, backslash or control character.</summary>
    public static bool IsSafeEntryName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 260) return false;
        if (name == ManifestEntry) return true;
        if (!EntryName().IsMatch(name)) return false;
        foreach (var segment in name.Split('/'))
        {
            if (segment.Length == 0 || segment == "." || segment == "..") return false;
            if (segment.EndsWith('.') || segment.EndsWith(' ') || segment.StartsWith(' ')) return false;
            // Windows device names can't be file names, even with an extension.
            var stem = segment.Split('.')[0].ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
                return false;
        }
        return true;
    }

    /// <summary>Whether <paramref name="id"/> can name a category (and its folder).</summary>
    public static bool IsSafeCategoryId(string id) => CategoryId().IsMatch(id);

    // A category folder, then one or two path segments of ordinary characters; no ':', '\\', '*', '?', '"', '<', '>', '|'.
    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,39}/[^\\/:*?""<>|\x00-\x1F]{1,200}(/[^\\/:*?""<>|\x00-\x1F]{1,200})?$", RegexOptions.CultureInvariant)]
    private static partial Regex EntryName();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex CategoryId();

    /// <summary>« Sauvegarde PleyCompanion 2026-12-02 07.15.pleysauvegarde ».</summary>
    public static string SuggestedFileName(DateTime when) =>
        $"Sauvegarde PleyCompanion {when:yyyy-MM-dd HH.mm}{Extension}";
}

/// <summary>The manifest: what the backup holds, written last, read first.</summary>
public sealed class BackupManifest
{
    [JsonPropertyName("format")] public string? Format { get; set; }
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("createdAt")] public DateTimeOffset CreatedAt { get; set; }
    [JsonPropertyName("appVersion")] public string? AppVersion { get; set; }
    /// <summary>Always true: written so a reader of the file knows keys and tokens were left out.</summary>
    [JsonPropertyName("secretsExcluded")] public bool SecretsExcluded { get; set; } = true;
    [JsonPropertyName("categories")] public List<BackupManifestCategory> Categories { get; set; } = [];
    [JsonPropertyName("entries")] public List<BackupManifestEntry> Entries { get; set; } = [];
}

public sealed class BackupManifestCategory
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("items")] public int Items { get; set; }
}

public sealed class BackupManifestEntry
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
}

/// <summary>Writes a backup: entries as they come, the manifest last. Dispose (or Complete) closes the file.</summary>
public sealed class BackupWriter : IDisposable
{
    private readonly ZipArchive archive;
    private readonly BackupManifest manifest;
    private readonly HashSet<string> written = new(StringComparer.OrdinalIgnoreCase);
    private bool completed;

    public BackupWriter(Stream destination, string? appVersion, DateTimeOffset createdAt)
    {
        archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
        manifest = new BackupManifest { Format = BackupFormat.Name, Version = BackupFormat.Version, CreatedAt = createdAt, AppVersion = appVersion };
    }

    /// <summary>Whether notes and snippets whose text looks like a key or a password are written anyway (the person chose
    /// so); false leaves them out and names them in the export's summary.</summary>
    public bool IncludeSecretLookingContent { get; init; }

    /// <summary>Bytes written so far (entries, before compression).</summary>
    public long BytesWritten { get; private set; }

    /// <summary>Adds an entry from bytes.</summary>
    public void Add(string path, byte[] bytes)
    {
        using var source = new MemoryStream(bytes, writable: false);
        Add(path, source);
    }

    /// <summary>Adds a UTF-8 JSON entry.</summary>
    public void AddJson<T>(string path, T value) => Add(path, JsonSerializer.SerializeToUtf8Bytes(value, BackupJson.Options));

    /// <summary>Adds an entry copied from a stream (a drawing's video), hashing it on the way.</summary>
    public void Add(string path, Stream source)
    {
        if (completed) throw new InvalidOperationException("The backup is already complete.");
        if (!BackupFormat.IsSafeEntryName(path) || path == BackupFormat.ManifestEntry)
            throw new ArgumentException($"Not a backup entry name: {path}", nameof(path));
        if (!written.Add(path)) throw new ArgumentException($"Entry written twice: {path}", nameof(path));
        var entry = archive.CreateEntry(path, LevelFor(path, source));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long size = 0;
        using (var target = entry.Open())
        {
            var buffer = new byte[81920];
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                target.Write(buffer, 0, read);
                size += read;
            }
        }
        BytesWritten += size;
        manifest.Entries.Add(new BackupManifestEntry { Path = path, Size = size, Sha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant() });
    }

    /// <summary>How an entry is stored. Videos and pictures are already compressed: storing them is as small and much
    /// faster. Anything else is compressed, unless it compresses so well (a note of one repeated character) that the
    /// reader would take it for a ZIP bomb: such an entry is stored, so that every backup written here opens again.</summary>
    private static CompressionLevel LevelFor(string path, Stream source)
    {
        if (path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return CompressionLevel.NoCompression;
        if (!source.CanSeek) return CompressionLevel.NoCompression;
        var length = source.Length - source.Position;
        if (length <= BackupFormat.RatioExemptBytes) return CompressionLevel.Optimal;
        var start = source.Position;
        var counter = new CountingStream();
        using (var deflate = new DeflateStream(counter, CompressionLevel.Optimal, leaveOpen: true)) source.CopyTo(deflate);
        source.Position = start;
        // Half the reader's limit: the ZIP's own deflate may differ slightly from this estimate.
        return counter.Length == 0 || (double)length / counter.Length > BackupFormat.MaxCompressionRatio / 2
            ? CompressionLevel.NoCompression
            : CompressionLevel.Optimal;
    }

    /// <summary>A stream that only counts what is written to it.</summary>
    private sealed class CountingStream : Stream
    {
        private long length;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => length;
        public override long Position { get => length; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => length += count;
        public override void Write(ReadOnlySpan<byte> buffer) => length += buffer.Length;
    }

    /// <summary>Records a category as present in the backup (even with no item, so a restore knows it was chosen).</summary>
    public void AddCategory(string id, string title, int items) =>
        manifest.Categories.Add(new BackupManifestCategory { Id = id, Title = title, Items = items });

    /// <summary>Writes the manifest and closes the archive.</summary>
    public void Complete()
    {
        if (completed) return;
        completed = true;
        var entry = archive.CreateEntry(BackupFormat.ManifestEntry, CompressionLevel.Optimal);
        using (var stream = entry.Open()) JsonSerializer.Serialize(stream, manifest, BackupJson.Options);
        archive.Dispose();
    }

    public void Dispose()
    {
        if (!completed) archive.Dispose();
        completed = true;
    }
}

/// <summary>Shared JSON settings for what a backup holds: indented, accents kept readable.</summary>
public static class BackupJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Reading: limited depth, comments and trailing commas refused (a backup is written by the app).</summary>
    public static JsonDocumentOptions DocumentOptions { get; } = new() { MaxDepth = 32 };

    public static JsonSerializerOptions ReadOptions { get; } = new() { MaxDepth = 32, PropertyNameCaseInsensitive = false };
}

/// <summary>A backup that passed every check: its manifest and its entries' bytes on demand.</summary>
public sealed class BackupContents : IDisposable
{
    private readonly ZipArchive archive;
    private readonly Stream stream;
    private readonly Dictionary<string, (ZipArchiveEntry Entry, BackupManifestEntry Listed)> entries;

    internal BackupContents(Stream stream, ZipArchive archive, BackupManifest manifest,
                            Dictionary<string, (ZipArchiveEntry, BackupManifestEntry)> entries)
    {
        this.stream = stream;
        this.archive = archive;
        Manifest = manifest;
        this.entries = entries;
    }

    public BackupManifest Manifest { get; }

    /// <summary>The categories the backup holds, by id.</summary>
    public IReadOnlyList<BackupManifestCategory> Categories => Manifest.Categories;

    public bool HasCategory(string id) => Manifest.Categories.Any(category => category.Id == id);

    /// <summary>The entry names of one category (« notes/notes.json »).</summary>
    public IReadOnlyList<string> EntriesOf(string categoryId) =>
        entries.Keys.Where(name => name.StartsWith(categoryId + "/", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();

    public bool Contains(string path) => entries.ContainsKey(path);

    /// <summary>The size the manifest gives (checked against the archive when it was opened).</summary>
    public long SizeOf(string path) => entries.TryGetValue(path, out var found) ? found.Listed.Size : 0;

    /// <summary>An entry's bytes, read within <paramref name="maxBytes"/> and checked against its SHA-256; null when absent
    /// or wrong (a backup altered after it was opened).</summary>
    public byte[]? Read(string path, long maxBytes = BackupFormat.MaxJsonBytes)
    {
        if (!entries.TryGetValue(path, out var found) || found.Listed.Size > maxBytes) return null;
        lock (archive)
        {
            using var source = found.Entry.Open();
            using var buffer = new MemoryStream((int)Math.Min(found.Listed.Size, int.MaxValue));
            if (!BackupReader.CopyChecked(source, buffer, found.Listed)) return null;
            return buffer.ToArray();
        }
    }

    /// <summary>Copies an entry to <paramref name="destination"/>, checking its size and SHA-256; false when it didn't match
    /// (the caller then deletes what was written).</summary>
    public bool CopyTo(string path, Stream destination)
    {
        if (!entries.TryGetValue(path, out var found)) return false;
        lock (archive)
        {
            using var source = found.Entry.Open();
            return BackupReader.CopyChecked(source, destination, found.Listed);
        }
    }

    public void Dispose()
    {
        archive.Dispose();
        stream.Dispose();
    }
}

/// <summary>Opening a backup: the checks, then the contents or why it was refused.</summary>
public static class BackupReader
{
    /// <summary>Opens and checks <paramref name="path"/>; the contents, or a French reason it can't be restored.</summary>
    public static (BackupContents? Contents, string? Problem) Open(string path, CancellationToken cancellationToken = default)
    {
        FileStream stream;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return (null, "Le fichier n’existe plus.");
            if (info.Length > BackupFormat.MaxArchiveBytes) return (null, "Ce fichier est trop volumineux pour une sauvegarde PleyCompanion.");
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (null, "Le fichier n’a pas pu être ouvert.");
        }
        (BackupContents? Contents, string? Problem) opened;
        try { opened = Open(stream, cancellationToken); }
        catch
        {
            stream.Dispose();
            throw;
        }
        var (contents, problem) = opened;
        if (contents is null) stream.Dispose();
        return (contents, problem);
    }

    /// <summary>Checks a backup held in <paramref name="stream"/> (kept open by the contents, disposed with them).</summary>
    public static (BackupContents? Contents, string? Problem) Open(Stream stream, CancellationToken cancellationToken = default)
    {
        // The central directory is sized before ZipArchive reads it: a forged one could claim millions of entries.
        if (stream.CanSeek && CentralDirectoryProblem(stream) is { } tooBig) return (null, tooBig);
        ZipArchive archive;
        try
        {
            stream.Position = 0;
            archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, Encoding.UTF8);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or ArgumentException)
        {
            return (null, "Ce fichier n’est pas une sauvegarde PleyCompanion (archive illisible).");
        }
        try
        {
            var problem = Check(archive, cancellationToken, out var manifest, out var entries);
            if (problem is not null)
            {
                archive.Dispose();
                return (null, problem);
            }
            return (new BackupContents(stream, archive, manifest!, entries!), null);
        }
        catch (OperationCanceledException)
        {
            archive.Dispose();
            throw;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or JsonException or ArgumentException or OverflowException)
        {
            archive.Dispose();
            return (null, "Cette sauvegarde est abîmée : elle n’a pas pu être lue entièrement.");
        }
    }

    private static string? Check(ZipArchive archive, CancellationToken cancellationToken, out BackupManifest? manifest,
                                 out Dictionary<string, (ZipArchiveEntry, BackupManifestEntry)>? checkedEntries)
    {
        manifest = null;
        checkedEntries = null;
        if (archive.Entries.Count > BackupFormat.MaxEntries + 1) return "Cette sauvegarde contient trop de fichiers.";

        var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            // A folder entry ("notes/") carries nothing; anything else must have a safe name, once.
            if (entry.FullName.EndsWith('/') && entry.Length == 0) continue;
            if (!BackupFormat.IsSafeEntryName(entry.FullName)) return $"Cette sauvegarde contient un nom de fichier refusé ({Shorten(entry.FullName)}).";
            if (!byName.TryAdd(entry.FullName, entry)) return "Cette sauvegarde contient deux fois le même fichier.";
            if (entry.Length > BackupFormat.MaxEntryBytes) return "Cette sauvegarde contient un fichier trop volumineux.";
            if (entry.Length > BackupFormat.RatioExemptBytes
                && (entry.CompressedLength <= 0 || (double)entry.Length / entry.CompressedLength > BackupFormat.MaxCompressionRatio))
                return "Cette sauvegarde contient un fichier anormalement compressé : elle est refusée par prudence.";
        }

        if (!byName.TryGetValue(BackupFormat.ManifestEntry, out var manifestEntry)) return "Ce fichier n’est pas une sauvegarde PleyCompanion (manifeste absent).";
        if (manifestEntry.Length > BackupFormat.MaxJsonBytes) return "Le manifeste de cette sauvegarde est trop volumineux.";
        using (var manifestStream = manifestEntry.Open())
        {
            var bytes = ReadAtMost(manifestStream, BackupFormat.MaxJsonBytes);
            if (bytes is null) return "Le manifeste de cette sauvegarde est trop volumineux.";
            manifest = JsonSerializer.Deserialize<BackupManifest>(bytes, BackupJson.ReadOptions);
        }
        if (manifest is null || manifest.Format != BackupFormat.Name) return "Ce fichier n’est pas une sauvegarde PleyCompanion.";
        if (manifest.Version > BackupFormat.Version)
            return "Cette sauvegarde vient d’une version plus récente de PleyCompanion. Mettez l’application à jour pour la restaurer.";
        if (manifest.Version < 1) return "Cette sauvegarde a un format inconnu.";
        manifest.Categories ??= [];
        manifest.Entries ??= [];
        if (manifest.Categories.Any(category => category is null || !BackupFormat.IsSafeCategoryId(category.Id ?? "")))
            return "Cette sauvegarde nomme une catégorie inconnue de façon incorrecte.";

        checkedEntries = new Dictionary<string, (ZipArchiveEntry, BackupManifestEntry)>(StringComparer.Ordinal);
        long total = 0;
        foreach (var listed in manifest.Entries)
        {
            if (listed is null || !BackupFormat.IsSafeEntryName(listed.Path) || listed.Path == BackupFormat.ManifestEntry)
                return "Le manifeste de cette sauvegarde nomme un fichier refusé.";
            if (!byName.TryGetValue(listed.Path, out var entry)) return $"Un fichier annoncé manque dans cette sauvegarde ({Shorten(listed.Path)}).";
            if (entry.Length != listed.Size || listed.Size < 0) return $"Un fichier de cette sauvegarde n’a pas la taille annoncée ({Shorten(listed.Path)}).";
            if (listed.Sha256 is not { Length: 64 } || !listed.Sha256.All(Uri.IsHexDigit)) return "Le manifeste de cette sauvegarde est incomplet.";
            var category = listed.Path[..listed.Path.IndexOf('/')];
            if (!manifest.Categories.Any(known => known.Id == category)) return "Cette sauvegarde contient un fichier hors de ses catégories.";
            if (!checkedEntries.TryAdd(listed.Path, (entry, listed))) return "Le manifeste de cette sauvegarde liste deux fois le même fichier.";
            total += listed.Size;
            if (total > BackupFormat.MaxTotalBytes) return "Cette sauvegarde est trop volumineuse une fois décompressée.";
        }
        // Nothing may be in the archive that the manifest doesn't vouch for.
        if (byName.Count != checkedEntries.Count + 1) return "Cette sauvegarde contient des fichiers que son manifeste n’annonce pas.";
        // Every entry is read once, within its announced size, and its SHA-256 compared: a backup is used whole or not at all.
        foreach (var (path, (entry, listed)) in checkedEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var source = entry.Open();
            if (!CopyChecked(source, Stream.Null, listed)) return $"Un fichier de cette sauvegarde est abîmé ({Shorten(path)}).";
        }
        return null;
    }

    /// <summary>The largest central directory read (20 000 entries of long names fit in a few megabytes).</summary>
    public const long MaxCentralDirectoryBytes = 32L * 1024 * 1024;

    /// <summary>Reads the end of central directory record (and its ZIP64 form) to refuse an archive announcing too many
    /// entries or too big a directory before it is parsed. Null when it looks sane or isn't a ZIP (ZipArchive then says so).</summary>
    internal static string? CentralDirectoryProblem(Stream stream)
    {
        try
        {
            var length = stream.Length;
            if (length < 22) return null;
            var tailLength = (int)Math.Min(length, 22 + 65535 + 20);
            var tail = new byte[tailLength];
            stream.Position = length - tailLength;
            stream.ReadExactly(tail);
            for (var i = tailLength - 22; i >= 0; i--)
            {
                if (BitConverter.ToUInt32(tail, i) != 0x06054b50) continue;
                long entries = BitConverter.ToUInt16(tail, i + 10);
                long directorySize = BitConverter.ToUInt32(tail, i + 12);
                // ZIP64: the locator just before points at the ZIP64 record, which holds the real counts.
                if ((entries == 0xFFFF || directorySize == 0xFFFFFFFF) && i >= 20 && BitConverter.ToUInt32(tail, i - 20) == 0x07064b50)
                {
                    var recordOffset = (long)BitConverter.ToUInt64(tail, i - 20 + 8);
                    if (recordOffset < 0 || recordOffset > length - 56) return "Cette sauvegarde est abîmée : elle n’a pas pu être lue entièrement.";
                    var record = new byte[56];
                    stream.Position = recordOffset;
                    stream.ReadExactly(record);
                    if (BitConverter.ToUInt32(record, 0) != 0x06064b50) return "Cette sauvegarde est abîmée : elle n’a pas pu être lue entièrement.";
                    entries = (long)Math.Min(BitConverter.ToUInt64(record, 32), long.MaxValue);
                    directorySize = (long)Math.Min(BitConverter.ToUInt64(record, 40), long.MaxValue);
                }
                if (entries > BackupFormat.MaxEntries + 1) return "Cette sauvegarde contient trop de fichiers.";
                if (directorySize > MaxCentralDirectoryBytes) return "Cette sauvegarde contient trop de fichiers.";
                return null;
            }
            return null;
        }
        catch (Exception error) when (error is IOException or EndOfStreamException or ArgumentException)
        {
            return null;
        }
        finally
        {
            stream.Position = 0;
        }
    }

    /// <summary>Copies at most the announced size and checks the SHA-256.</summary>
    internal static bool CopyChecked(Stream source, Stream destination, BackupManifestEntry listed)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long copied = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            copied += read;
            if (copied > listed.Size) return false;
            hash.AppendData(buffer, 0, read);
            destination.Write(buffer, 0, read);
        }
        return copied == listed.Size
            && string.Equals(Convert.ToHexString(hash.GetHashAndReset()), listed.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[]? ReadAtMost(Stream source, long maximum)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > maximum) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static string Shorten(string name) => name.Length <= 60 ? name : name[..57] + "…";
}
