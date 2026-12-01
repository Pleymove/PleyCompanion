// The file search's fallback when the Windows index doesn't answer (service stopped, indexing disabled by a policy).
// It lists the person's usual folders (Bureau, Documents, Téléchargements, Images, Musique, Vidéos) into memory:
// - only on the first search that needs it, never at startup;
// - on a background task, bounded in depth and in entries, skipping hidden, system, linked and excluded folders;
// - kept for Lifetime, then refreshed in the background while the previous list keeps answering.

using System.IO.Enumeration;

namespace OpenClicky.Core.FileSearch;

public sealed class FolderScan
{
    public const int DefaultMaxEntries = 30_000;
    public const int DefaultMaxDepth = 6;
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(30);

    private readonly Func<IReadOnlyList<string>> roots;
    private readonly Func<FileExclusions> exclusions;
    private readonly int maxEntries;
    private readonly int maxDepth;
    private readonly TimeSpan lifetime;
    private readonly Func<DateTimeOffset> clock;
    private readonly object gate = new();
    private IReadOnlyList<FileHit>? entries;
    private DateTimeOffset builtAt;
    private Task<IReadOnlyList<FileHit>>? building;

    public FolderScan(Func<IReadOnlyList<string>> roots, Func<FileExclusions> exclusions, int maxEntries = DefaultMaxEntries,
        int maxDepth = DefaultMaxDepth, TimeSpan? lifetime = null, Func<DateTimeOffset>? clock = null)
    {
        this.roots = roots;
        this.exclusions = exclusions;
        this.maxEntries = maxEntries;
        this.maxDepth = maxDepth;
        this.lifetime = lifetime ?? DefaultLifetime;
        this.clock = clock ?? (() => DateTimeOffset.Now);
    }

    /// <summary>Duration of the last complete scan, for the logs and the probe.</summary>
    public TimeSpan LastScanDuration { get; private set; }

    /// <summary>Why the last scan failed, for the logs; null when it worked.</summary>
    public string? LastError { get; private set; }

    /// <summary>Entries kept by the last complete scan.</summary>
    public int Count => entries?.Count ?? 0;

    /// <summary>Forgets the list: the next search scans again (after the exclusions changed).</summary>
    public void Invalidate()
    {
        lock (gate) builtAt = DateTimeOffset.MinValue;
    }

    /// <summary>
    /// The listed entries. The first call waits for the scan (cancelling <paramref name="token"/> stops the wait, not
    /// the scan); later calls answer at once, starting a refresh in the background once the list is older than Lifetime.
    /// </summary>
    public Task<IReadOnlyList<FileHit>> Entries(CancellationToken token)
    {
        Task<IReadOnlyList<FileHit>> scan;
        lock (gate)
        {
            var fresh = entries is not null && clock() - builtAt < lifetime;
            if (fresh) return Task.FromResult(entries!);
            building ??= Task.Run(Build);
            scan = building;
            if (entries is not null) return Task.FromResult(entries);
        }
        return scan.WaitAsync(token);
    }

    private IReadOnlyList<FileHit> Build()
    {
        var started = clock();
        try
        {
            using var timeout = new CancellationTokenSource(ScanTimeout);
            var found = Scan(roots(), exclusions(), maxEntries, maxDepth, timeout.Token);
            lock (gate)
            {
                entries = found;
                LastError = null;
                builtAt = clock();
                LastScanDuration = builtAt - started;
            }
            return found;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A refresh that fails keeps the previous list; a first scan that fails answers nothing until the next try.
            LastError = error.GetType().Name + ": " + error.Message;
            lock (gate)
            {
                builtAt = clock() - lifetime + TimeSpan.FromSeconds(30);
                entries ??= [];
                return entries;
            }
        }
        finally
        {
            lock (gate) building = null;
        }
    }

    /// <summary>Lists <paramref name="folders"/> breadth-first up to the limits. Stops early, keeping what it has, on timeout.</summary>
    public static IReadOnlyList<FileHit> Scan(IEnumerable<string> folders, FileExclusions exclusions, int maxEntries, int maxDepth,
        CancellationToken token)
    {
        var found = new List<FileHit>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            ReturnSpecialDirectories = false,
        };
        var queue = new Queue<(string Folder, int Depth)>();
        foreach (var root in folders.Where(folder => !string.IsNullOrWhiteSpace(folder)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (Directory.Exists(root) && !exclusions.Excludes(root) && seen.Add(root)) queue.Enqueue((root, 0));
        while (queue.Count > 0 && found.Count < maxEntries && !token.IsCancellationRequested)
        {
            var (folder, depth) = queue.Dequeue();
            try
            {
                var listing = new FileSystemEnumerable<FileHit>(folder, Transform, options);
                foreach (var hit in listing)
                {
                    if (token.IsCancellationRequested || found.Count >= maxEntries) break;
                    if (exclusions.Excludes(hit.Path)) continue;
                    found.Add(hit);
                    if (hit.IsFolder && depth + 1 < maxDepth && seen.Add(hit.Path)) queue.Enqueue((hit.Path, depth + 1));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return found;
    }

    private static FileHit Transform(ref FileSystemEntry entry) => new(
        entry.ToFullPath(),
        "",
        entry.IsDirectory ? null : entry.Length,
        entry.LastWriteTimeUtc,
        (uint)entry.Attributes);
}
