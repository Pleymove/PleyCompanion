// One file downloaded with resume (HTTP Range), a size cap, a free-space check and a SHA-256 check. The bytes land in
// "<destination>.partial" and only become "<destination>" once their size and SHA-256 match the catalog: a broken or
// tampered download is never used. After a failure (network, sleep, app closed) the partial file is kept, and the next
// attempt continues where it stopped; « Annuler » discards it (DiscardPartial).

using System.Net;
using System.Security.Cryptography;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Speech.Catalog;

public static class ResumableDownload
{
    /// <summary>Room kept free on the drive beyond the download itself.</summary>
    public const long SafetyMargin = 512L * 1024 * 1024;

    public static string PartialPath(string destination) => destination + ".partial";

    /// <summary>
    /// Downloads <paramref name="url"/> to <paramref name="destination"/>, resuming a partial file, then checks size and
    /// SHA-256. <paramref name="progress"/> receives the bytes on disk (at most once per megabyte).
    /// <paramref name="extraSpace"/>: more room needed afterwards (an archive's unpacked files).
    /// </summary>
    public static async Task FetchAsync(Uri url, string sha256, long bytes, string destination, Action<long> progress,
        CancellationToken cancellationToken, long extraSpace = 0, Func<string, long>? freeSpace = null, HttpClient? client = null)
    {
        if (bytes <= 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var partial = PartialPath(destination);
        if (File.Exists(destination) && new FileInfo(destination).Length == bytes && await MatchesAsync(destination, sha256, cancellationToken).ConfigureAwait(false))
        {
            progress(bytes);
            return;
        }

        var existing = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        if (existing > bytes)
        {
            File.Delete(partial);
            existing = 0;
        }
        CheckFreeSpace(destination, bytes - existing + extraSpace, freeSpace);

        if (existing < bytes)
        {
            existing = await DownloadRangeAsync(url, bytes, partial, existing, progress, client ?? HttpClients.Shared, cancellationToken).ConfigureAwait(false);
        }
        progress(existing);
        cancellationToken.ThrowIfCancellationRequested();
        if (existing != bytes || !await MatchesAsync(partial, sha256, cancellationToken).ConfigureAwait(false))
        {
            TryDelete(partial);
            throw ModelDownloadException.DownloadFailed("le fichier ne correspond pas à la taille ou à la somme SHA-256 attendue");
        }
        File.Move(partial, destination, overwrite: true);
    }

    private static async Task<long> DownloadRangeAsync(Uri url, long bytes, string partial, long existing, Action<long> progress,
        HttpClient client, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (existing > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existing, null);
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException error)
        {
            throw ModelDownloadException.DownloadFailed(error.Message);
        }
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0)
            {
                // The server has nothing past what we hold: the file is probably whole (checked by the caller).
                return existing;
            }
            if (!response.IsSuccessStatusCode) throw ModelDownloadException.DownloadFailed($"le serveur a répondu {(int)response.StatusCode}");
            var resumed = response.StatusCode == HttpStatusCode.PartialContent
                && response.Content.Headers.ContentRange is { From: { } from } && from == existing;
            if (!resumed) existing = 0; // the server sent the whole file: start over
            if (response.Content.Headers.ContentLength is { } length && existing + length > bytes)
                throw ModelDownloadException.DownloadFailed("le fichier dépasse la taille attendue");

            try
            {
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var target = new FileStream(partial, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
                var buffer = new byte[1 << 16];
                var written = existing;
                var lastReported = written;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    if (written + read > bytes) throw ModelDownloadException.DownloadFailed("le fichier dépasse la taille attendue");
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    written += read;
                    if (written - lastReported >= 1 << 20)
                    {
                        lastReported = written;
                        progress(written);
                    }
                }
                return written;
            }
            catch (Exception error) when (error is IOException or HttpRequestException)
            {
                // The partial file stays: the next attempt resumes from it.
                throw ModelDownloadException.DownloadFailed(error.Message);
            }
        }
    }

    /// <summary>Throws a French message when the drive holding <paramref name="destination"/> lacks <paramref name="needed"/> bytes.</summary>
    public static void CheckFreeSpace(string destination, long needed, Func<string, long>? freeSpace = null)
    {
        var available = (freeSpace ?? (path => ModelDownload.FreeSpace(path)))(destination);
        // 0: unknown (network drive, error). Let the download try rather than refuse it.
        if (available > 0 && available < needed + SafetyMargin)
            throw new ModelDownloadException($"Espace disque insuffisant : {SizeText.Format(needed + SafetyMargin)} nécessaires, {SizeText.Format(available)} disponibles.");
    }

    public static async Task<bool> MatchesAsync(string path, string sha256, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        return string.Equals(hash, sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>« Annuler »: removes what a cancelled download left behind.</summary>
    public static void DiscardPartial(string destination) => TryDelete(PartialPath(destination));

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Sizes as the model manager writes them: « 465 Mo », « 3,3 Go ».</summary>
public static class SizeText
{
    private static readonly System.Globalization.CultureInfo French = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    public static string Format(long bytes)
    {
        if (bytes < 0) bytes = 0;
        const double Mo = 1_000_000, Go = 1_000_000_000;
        if (bytes >= Go) return (bytes / Go).ToString(bytes >= 10 * Go ? "0" : "0.0", French) + " Go";
        if (bytes >= Mo) return Math.Max(1, Math.Round(bytes / Mo)).ToString("0", French) + " Mo";
        if (bytes >= 1000) return Math.Round(bytes / 1000.0).ToString("0", French) + " ko";
        return bytes.ToString(French) + " o";
    }
}
