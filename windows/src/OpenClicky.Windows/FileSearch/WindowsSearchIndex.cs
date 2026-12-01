// The Windows index (Windows Search, the "SystemIndex" catalogue) seen through its OLE DB provider, Search.CollatorDSO.
// PleyCompanion indexes nothing itself: it asks the indexer Windows already runs, which answers in tens of milliseconds.
//
// ADO is an apartment-threaded COM library, so every call runs on one STA thread of our own, started on the first
// search (never at startup). The connection stays open between keystrokes and is closed after two idle minutes.
// A search cancelled while waiting is skipped; one already running finishes (Search.CollatorDSO has no reliable
// cancel) but its rows are dropped by the caller. Any COM failure returns null, so the provider falls back to the
// folder scan and tries the index again a minute later.

using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.FileSearch;

namespace OpenClicky.Windows.FileSearch;

internal sealed class WindowsSearchIndex : IFileIndex, IDisposable
{
    private const string ConnectionString = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";
    private static readonly TimeSpan IdleClose = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan IdleCheck = TimeSpan.FromSeconds(30);

    private sealed record Job(string Sql, CancellationToken Token, TaskCompletionSource<IReadOnlyList<FileHit>?> Result);

    private readonly BlockingCollection<Job> jobs = new();
    private readonly object gate = new();
    private Thread? thread;
    private dynamic? connection;
    private DateTime lastUse;
    private bool disposed;

    /// <summary>Time spent opening the connection the last time it was opened, for the probe.</summary>
    public TimeSpan LastConnect { get; private set; }

    public Task<IReadOnlyList<FileHit>?> QueryAsync(string sql, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var job = new Job(sql, token, new TaskCompletionSource<IReadOnlyList<FileHit>?>(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (gate)
        {
            if (disposed) return Task.FromResult<IReadOnlyList<FileHit>?>(null);
            if (thread is null)
            {
                thread = new Thread(Loop) { IsBackground = true, Name = "PleyCompanion Windows Search" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            jobs.Add(job);
        }
        return job.Result.Task.WaitAsync(token);
    }

    private void Loop()
    {
        try
        {
            while (!jobs.IsCompleted)
            {
                if (!jobs.TryTake(out var job, IdleCheck))
                {
                    if (connection is not null && DateTime.UtcNow - lastUse > IdleClose) Close();
                    continue;
                }
                if (job.Token.IsCancellationRequested) { job.Result.TrySetCanceled(job.Token); continue; }
                try { job.Result.TrySetResult(Run(job.Sql)); }
                catch (Exception error) when (error is COMException or InvalidCastException or ArgumentException
                    or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or TypeLoadException or InvalidOperationException)
                {
                    AppLog.Write($"files: Windows Search unavailable ({error.GetType().Name}, 0x{error.HResult:X8})");
                    Close();
                    job.Result.TrySetResult(null);
                }
                catch (Exception error)
                {
                    Close();
                    job.Result.TrySetException(error);
                }
                lastUse = DateTime.UtcNow;
            }
        }
        finally
        {
            Close();
            while (jobs.TryTake(out var left)) left.Result.TrySetResult(null);
        }
    }

    private List<FileHit> Run(string sql)
    {
        if (connection is null)
        {
            var started = DateTime.UtcNow;
            var type = Type.GetTypeFromProgID("ADODB.Connection", throwOnError: false)
                ?? throw new InvalidOperationException("ADODB is not registered.");
            dynamic opened = Activator.CreateInstance(type)!;
            try
            {
                opened.ConnectionTimeout = 3;
                opened.CommandTimeout = 3;
                opened.Open(ConnectionString);
            }
            catch
            {
                Marshal.FinalReleaseComObject(opened);
                throw;
            }
            connection = opened;
            LastConnect = DateTime.UtcNow - started;
        }
        dynamic? records = null;
        try
        {
            records = connection.Execute(sql);
            var hits = new List<FileHit>();
            while (!(bool)records.EOF)
            {
                var fields = records.Fields;
                if (fields.Item(0).Value is string path && Path.IsPathFullyQualified(path))
                {
                    hits.Add(new FileHit(
                        path,
                        fields.Item(1).Value as string ?? "",
                        Number(fields.Item(2).Value),
                        Date(fields.Item(3).Value),
                        (uint)(Number(fields.Item(4).Value) ?? 0)));
                }
                records.MoveNext();
            }
            return hits;
        }
        finally
        {
            if (records is not null)
            {
                try { if ((int)records.State != 0) records.Close(); } catch (COMException) { }
                Marshal.FinalReleaseComObject(records);
            }
        }
    }

    private static long? Number(object? value)
    {
        if (value is null or DBNull) return null;
        try { return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture); }
        catch (Exception error) when (error is FormatException or InvalidCastException or OverflowException) { return null; }
    }

    // Windows Search returns dates in UTC.
    private static DateTimeOffset? Date(object? value) =>
        value is DateTime date ? new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc)) : null;

    private void Close()
    {
        if (connection is null) return;
        var closing = connection;
        connection = null;
        try { if ((int)closing.State != 0) closing.Close(); }
        catch (COMException) { }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        finally { Marshal.FinalReleaseComObject(closing); }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            jobs.CompleteAdding();
        }
    }
}
