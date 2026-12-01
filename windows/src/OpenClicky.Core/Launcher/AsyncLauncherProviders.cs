// Slow launcher sources (Windows Search, an index on disk), through the same rows and actions as the quick ones.
//
// The launcher shows the quick providers' rows first, then asks each slow provider once the person has paused for
// its Debounce, off the UI thread, and appends its rows under its category as soon as they arrive. A newer
// keystroke cancels the token: stop early and never touch the UI. Rows are ordinary LauncherItem values, so
// Ctrl + K, Enter, Ctrl + Enter and the preview work without any code in the window.
//
// Rules: honour the token; no network unless the person chose a remote service; no blocking indexing at startup;
// titles in French; the same Score scale as LauncherSearch (0 = hidden).

namespace OpenClicky.Core.Launcher;

/// <summary>A source of launcher rows that needs disk or system calls, registered in <see cref="LauncherProviderRegistry"/>.</summary>
public interface IAsyncLauncherProvider
{
    /// <summary>Short and unique; <see cref="LauncherProviderIds.Files"/> replaces the built-in file search.</summary>
    string Id { get; }

    /// <summary>Where its rows appear among the other slow providers' rows: lower comes first.</summary>
    int Order { get; }

    /// <summary>Not asked for shorter queries (trimmed length). 2 for file search.</summary>
    int MinimumQueryLength { get; }

    /// <summary>How long the person must pause before it is asked (140 ms for the built-in file search).</summary>
    TimeSpan Debounce { get; }

    /// <summary>The rows for this query. Runs on a worker thread; throw OperationCanceledException or return early when cancelled.</summary>
    Task<IReadOnlyList<LauncherItem>> SearchAsync(LauncherQuery query, CancellationToken cancellation);
}

public static class AsyncLauncherSearch
{
    /// <summary>
    /// Waits for the provider's pause, asks it on a worker thread, and keeps its best rows (up to <paramref name="limit"/>).
    /// Returns null when the provider does not apply to this query; a failure is logged and gives no rows.
    /// Cancellation is passed through as OperationCanceledException.
    /// </summary>
    public static async Task<IReadOnlyList<LauncherItem>?> RunAsync(IAsyncLauncherProvider provider, LauncherQuery query,
        CancellationToken cancellation, int limit = LauncherProviderRegistry.MaxPerProvider, Action<string>? log = null)
    {
        if (query.Trimmed.Length < Math.Max(0, provider.MinimumQueryLength)) return null;
        if (provider.Debounce > TimeSpan.Zero) await Task.Delay(provider.Debounce, cancellation).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        try
        {
            var items = await Task.Run(() => provider.SearchAsync(query, cancellation), cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            return (items ?? []).Where(item => item is not null && item.Score > 0).OrderByDescending(item => item.Score).Take(limit).ToList();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            log?.Invoke($"launcher provider {provider.Id} failed: {error.GetType().Name}: {error.Message}");
            return [];
        }
    }
}
