// Downloads one GGUF model file (3 to 15 GB) so that an interrupted download resumes where it stopped (HTTP Range), checks
// the free space first, and installs nothing that is not exactly the pinned file: its size and SHA-256 are checked on the
// whole file before it takes its final name. Only a plain .gguf file name, an immutable Hugging Face commit and the
// huggingface.co host are accepted: no archive is unpacked and no path comes from the server.
//
// A file pinned with a ModelScope mirror (the same file published by its author, same commit-pinned bytes) is fetched there
// only when Hugging Face refuses or cannot be reached; it goes through the same checks. PleyCompanion never works around a
// network filter: when both official sources are refused, the message says so and names what to ask the IT department.
//
// The download takes the same road as the rest of the app (the proxy of Windows or the one set in Réseau, with the Windows
// session when the person turned it on, followed when it changes) and says who it is with an honest User-Agent. A refusal
// names the refused address, the road taken and what the refusing page said, so the person can show it to their IT
// department.
//
// A file already in place with the right size is checked and kept: a compatible model is never downloaded twice.

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.Speech.Transcribe;

public sealed class GgufDownloadException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>True when the source itself refused or could not be reached (before any byte), so another source may be tried.</summary>
    public bool SourceRefused { get; init; }

    /// <summary>The HTTP status of the refusal, null when the connection itself failed.</summary>
    public int? Status { get; init; }

    /// <summary>The network filter that answered, when its headers name it.</summary>
    public string? Filter { get; init; }

    /// <summary>The address that refused, without its query (« https://modelscope.cn/models/… »), null before any answer.</summary>
    public string? RefusedAddress { get; init; }

    /// <summary>The road taken: « par le proxy de Windows » or « en direct ».</summary>
    public string? Route { get; init; }

    /// <summary>What the refusing page said (its title and first words), cleaned of addresses' queries and e-mail addresses.</summary>
    public string? PageExcerpt { get; init; }
}

public sealed partial class GgufDownload
{
    /// <summary>Space kept free beyond the file itself, so the download never fills the disk.</summary>
    public const long SpareSpaceBytes = 1_000_000_000;

    /// <summary>A download that receives nothing for this long stops (and resumes on the next attempt).</summary>
    public static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    public const string PartialSuffix = ".partial";

    private static readonly object ClientLock = new();
    private static IWebProxy? clientProxy;
    private static HttpClient? client;

    /// <summary>Who asks, honestly: the app and its version (never a browser's name).</summary>
    public static string UserAgent =>
        $"PleyCompanion-Windows/{OpenClicky.Core.Configuration.AppBundleConfiguration.ShortVersionString.Replace(' ', '-')} (model download)";

    /// <summary>
    /// The long-lived download client, made again when the app's proxy changes (Réseau settings): it hands the very proxy
    /// object of the app to the handler, so Windows' PAC script, its failover list and the Windows session (when turned on)
    /// apply exactly as they do to every other request.
    /// </summary>
    private static HttpClient NetworkClient()
    {
        lock (ClientLock)
        {
            var proxy = HttpClient.DefaultProxy;
            if (client is not null && ReferenceEquals(proxy, clientProxy)) return client;
            var fresh = new HttpClient(new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(30),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 5,
                UseProxy = true,
                Proxy = proxy,
            })
            {
                // Gigabytes take minutes: the stall watchdog bounds a dead connection instead of a whole-download timeout.
                Timeout = Timeout.InfiniteTimeSpan,
            };
            fresh.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
            // The previous client may still be finishing a download: it is left to end and be collected, not disposed.
            (client, clientProxy) = (fresh, proxy);
            return fresh;
        }
    }

    private readonly HttpClient? http;
    private readonly Func<string, long> freeSpace;

    /// <param name="http">The client (tests pass a fake handler); by default the app's network, without an overall timeout.</param>
    /// <param name="freeSpace">Free bytes on the drive holding a folder; by default <see cref="ModelDownload.FreeSpace"/>.</param>
    public GgufDownload(HttpClient? http = null, Func<string, long>? freeSpace = null)
    {
        this.http = http;
        this.freeSpace = freeSpace ?? (folder => ModelDownload.FreeSpace(folder));
    }

    private HttpClient Client => http ?? NetworkClient();

    /// <summary>The road a request to <paramref name="url"/> takes with the app's proxy (for the refusal message).</summary>
    public static string RouteTo(Uri url)
    {
        try
        {
            var proxy = HttpClient.DefaultProxy;
            return !proxy.IsBypassed(url) && proxy.GetProxy(url) is { } through && through != url ? "par le proxy de Windows ou de PleyCompanion" : "en direct";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return "route inconnue";
        }
    }

    /// <summary>An address without its query or fragment (a signed CDN address keeps only its host and path).</summary>
    public static string WithoutQuery(Uri url) => url.GetLeftPart(UriPartial.Path);

    [GeneratedRegex("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitlePattern();

    [GeneratedRegex("<(script|style|head)[^>]*>.*?</\\1\\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HiddenPattern();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex TagPattern();

    [GeneratedRegex("(https?://[^\\s?#\"'<>]+)[?#][^\\s\"'<>]*", RegexOptions.IgnoreCase)]
    private static partial Regex QueryPattern();

    [GeneratedRegex("[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\\.[A-Za-z]{2,}")]
    private static partial Regex MailPattern();

    [GeneratedRegex("\\s+")]
    private static partial Regex SpacePattern();

    /// <summary>Longest excerpt of a refusing page shown to the person.</summary>
    public const int ExcerptLength = 280;

    /// <summary>
    /// The title and first words of a refusing page (a web filter's block page, a server's error), as plain text: tags,
    /// scripts and styles removed, entities decoded, addresses without their query, e-mail addresses masked. Null when empty.
    /// </summary>
    public static string? PageExcerpt(string body)
    {
        var title = TitlePattern().Match(body) is { Success: true } match ? Clean(match.Groups[1].Value) : "";
        var text = Clean(TagPattern().Replace(HiddenPattern().Replace(body, " "), " "));
        if (title.Length > 0 && text.StartsWith(title, StringComparison.Ordinal)) text = text[title.Length..].TrimStart(' ', ':', '-', '|');
        var excerpt = title.Length == 0 ? text : text.Length == 0 ? title : title + " : " + text;
        if (excerpt.Length == 0) return null;
        return excerpt.Length <= ExcerptLength ? excerpt : excerpt[..ExcerptLength].TrimEnd() + "…";

        static string Clean(string value)
        {
            var decoded = WebUtility.HtmlDecode(value);
            decoded = QueryPattern().Replace(decoded, "$1");
            decoded = MailPattern().Replace(decoded, "[adresse masquée]");
            return SpacePattern().Replace(decoded, " ").Trim();
        }
    }

    /// <summary>Reads at most 32 KB of a text answer (a block page), never a binary body.</summary>
    private static async Task<string?> ReadPageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var type = response.Content.Headers.ContentType?.MediaType ?? "";
        if (!type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) && !type.Contains("json", StringComparison.OrdinalIgnoreCase)
            && !type.Contains("xml", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var buffer = new byte[32 * 1024];
            var length = 0;
            int read;
            while (length < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false)) > 0)
                length += read;
            return PageExcerpt(System.Text.Encoding.UTF8.GetString(buffer, 0, length));
        }
        catch (Exception error) when (error is IOException or HttpRequestException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>The details of one refusal, in French: the address, the road and what the page said.</summary>
    public static string Details(GgufDownloadException refusal)
    {
        var where = refusal.RefusedAddress is { } address ? $"adresse refusée {address}" : "aucune réponse du serveur";
        var details = $"{where}, connexion {refusal.Route ?? "route inconnue"}";
        return refusal.PageExcerpt is { } page ? $"{details}, réponse reçue : « {page} »" : details;
    }

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex CommitPattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*\\.gguf$")]
    private static partial Regex FileNamePattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$")]
    private static partial Regex FolderPattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]*/[A-Za-z0-9][A-Za-z0-9_.-]*$")]
    private static partial Regex RepositoryPattern();

    /// <summary>Null when <paramref name="file"/> may be downloaded, else why not (in French).</summary>
    public static string? Refusal(GgufFile file)
    {
        if (!RepositoryPattern().IsMatch(file.Repository) || file.Repository.Contains("..", StringComparison.Ordinal))
            return "dépôt Hugging Face invalide";
        if (!CommitPattern().IsMatch(file.Revision)) return "la révision doit être un commit immuable";
        if (!FileNamePattern().IsMatch(file.FileName) || file.FileName.Contains("..", StringComparison.Ordinal))
            return "nom de fichier refusé (un simple fichier .gguf est attendu)";
        if (file.RemoteFolder is { } remoteFolder && (!FolderPattern().IsMatch(remoteFolder) || remoteFolder.Contains("..", StringComparison.Ordinal)))
            return "dossier Hugging Face refusé";
        if (file.Sha256.Length != 64 || !file.Sha256.All(Uri.IsHexDigit)) return "somme SHA-256 invalide";
        if (file.Bytes <= 0) return "taille attendue invalide";
        if (file.Url.Scheme != Uri.UriSchemeHttps || file.Url.Host != "huggingface.co") return "source non autorisée";
        if (file.Mirror is { } mirror)
        {
            if (!RepositoryPattern().IsMatch(mirror.Repository) || mirror.Repository.Contains("..", StringComparison.Ordinal))
                return "dépôt ModelScope invalide";
            if (!CommitPattern().IsMatch(mirror.Revision)) return "la révision ModelScope doit être un commit immuable";
            if (file.MirrorUrl is not { } mirrorUrl || mirrorUrl.Scheme != Uri.UriSchemeHttps || mirrorUrl.Host != GgufMirror.Host)
                return "source de secours non autorisée";
        }
        return null;
    }

    private static readonly string[] KnownFilters =
        ["Zscaler", "Netskope", "FortiGate", "Fortinet", "Forcepoint", "Websense", "BlueCoat", "Symantec", "McAfee Web Gateway", "Skyhigh",
         "Palo Alto", "Cisco Umbrella", "iboss", "Squid", "Sophos", "Check Point", "Cloudflare Gateway"];

    /// <summary>
    /// The web filter that answered instead of Hugging Face, when it says so in its headers (« Server: Zscaler/6.2 »,
    /// « X-Zscaler-… »), else null. Read only to say who refused: PleyCompanion never works around a filter.
    /// </summary>
    public static string? NetworkFilterName(HttpResponseMessage response)
    {
        var names = response.Headers.Select(header => header.Key + ": " + string.Join(" ", header.Value))
            .Concat(response.Content.Headers.Select(header => header.Key + ": " + string.Join(" ", header.Value)));
        foreach (var line in names)
        {
            var known = KnownFilters.FirstOrDefault(filter => line.Contains(filter, StringComparison.OrdinalIgnoreCase)
                                                              || line.Replace(" ", "", StringComparison.Ordinal).Contains(filter.Replace(" ", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase));
            if (known is not null) return known;
        }
        return null;
    }

    private const string WindowsSessionHint = "Le proxy demande une identification (HTTP 407) : activez « Utiliser ma session Windows » dans "
        + "Paramètres › Fournisseurs IA › Fournisseurs avancés, puis réessayez.";

    /// <summary>The sentence shown when the download is refused, in French.</summary>
    public static string RefusalSentence(int status, string? filter) => (status, filter) switch
    {
        (407, _) => WindowsSessionHint,
        (_, { } name) => $"Le filtre réseau de votre entreprise ({name}) a refusé ce téléchargement (HTTP {status}). PleyCompanion ne le contourne pas : "
            + "demandez à votre service informatique d’autoriser huggingface.co et cdn.hf.co, ou placez les fichiers du modèle à la main dans son dossier.",
        (403 or 401 or 407, _) => $"Téléchargement refusé (HTTP {status}). Sur un réseau d’entreprise, un filtre peut bloquer Hugging Face : "
            + "demandez à votre service informatique d’autoriser huggingface.co et cdn.hf.co, ou placez les fichiers du modèle à la main dans son dossier.",
        _ => $"Téléchargement impossible : le serveur a répondu {status}.",
    };

    /// <summary>The sentence shown when Hugging Face and its ModelScope mirror both refused, in French.</summary>
    public static string BothRefusedSentence(GgufDownloadException huggingFace, GgufDownloadException modelScope)
    {
        static string Answer(GgufDownloadException refusal) => refusal.Status is { } status ? $"HTTP {status}" : "connexion impossible";
        var sources = $"Hugging Face ({Answer(huggingFace)}) et ModelScope ({Answer(modelScope)})";
        var filter = huggingFace.Filter ?? modelScope.Filter;
        var who = filter is null
            ? $"Les deux sources officielles du modèle ont refusé le téléchargement : {sources}. Sur un réseau d’entreprise, un filtre peut les bloquer."
            : $"Le filtre réseau de votre entreprise ({filter}) refuse les deux sources officielles du modèle : {sources}.";
        var hint = huggingFace.Status == 407 || modelScope.Status == 407 ? " " + WindowsSessionHint : "";
        return who + hint + " PleyCompanion ne le contourne pas : demandez à votre service informatique d’autoriser huggingface.co et cdn.hf.co, "
            + "ou modelscope.cn, ou placez les fichiers du modèle à la main dans son dossier (« Ouvrir le dossier du modèle »)."
            + $" Détails pour le service informatique. Hugging Face : {Details(huggingFace)}. ModelScope : {Details(modelScope)}.";
    }

    /// <summary>The installed file's path in <paramref name="folder"/>.</summary>
    public static string TargetPath(GgufFile file, string folder) => Path.Combine(folder, file.FileName);

    /// <summary>Bytes already downloaded towards <paramref name="file"/> (what a resumed download starts from).</summary>
    public static long PartialBytes(GgufFile file, string folder)
    {
        var partial = TargetPath(file, folder) + PartialSuffix;
        try { return File.Exists(partial) ? new FileInfo(partial).Length : 0; }
        catch (IOException) { return 0; }
    }

    /// <summary>Whether the file is in place at its expected size (the cheap check the model list uses).</summary>
    public static bool IsInstalledIn(GgufFile file, string folder)
    {
        var target = TargetPath(file, folder);
        try { return File.Exists(target) && new FileInfo(target).Length == file.Bytes; }
        catch (IOException) { return false; }
    }

    /// <summary>The free space this download still needs, the spare margin included.</summary>
    public static long RequiredFreeSpace(GgufFile file, long alreadyDownloaded) =>
        Math.Max(0, file.Bytes - alreadyDownloaded) + SpareSpaceBytes;

    /// <summary>
    /// Downloads (or resumes) <paramref name="file"/> into <paramref name="folder"/>, reporting the fraction received, then
    /// checks it. Cancelling keeps what was received for the next attempt; a file that fails its check is deleted.
    /// </summary>
    public async Task InstallAsync(GgufFile file, string folder, Action<double> progress, CancellationToken cancellationToken = default)
    {
        if (Refusal(file) is { } refusal) throw new GgufDownloadException("Téléchargement refusé : " + refusal + ".");
        Directory.CreateDirectory(folder);
        var target = TargetPath(file, folder);
        var partial = target + PartialSuffix;

        if (IsInstalledIn(file, folder))
        {
            // Already there (a previous install, or a copy the person put back): checked, never fetched again.
            if (await MatchesAsync(target, file, cancellationToken).ConfigureAwait(false))
            {
                progress(1);
                return;
            }
            TryDelete(target);
        }

        var have = PartialBytes(file, folder);
        if (have > file.Bytes)
        {
            TryDelete(partial);
            have = 0;
        }
        var needed = RequiredFreeSpace(file, have);
        var free = freeSpace(folder);
        if (free > 0 && free < needed)
            throw new GgufDownloadException(FormattableString.Invariant(
                $"Espace disque insuffisant : {needed / 1e9:F1} Go nécessaires, {free / 1e9:F1} Go libres."));

        if (have < file.Bytes)
        {
            try
            {
                await FetchAsync(file, file.Url, partial, have, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (GgufDownloadException refused) when (refused.SourceRefused && file.MirrorUrl is { } mirrorUrl)
            {
                // Hugging Face refused before sending anything: the same file, from its author's ModelScope copy, resumes
                // where the partial file stopped. Its bytes are checked exactly the same way below.
                OpenClicky.Core.Configuration.AppLog.Write($"gguf download: {file.Url.Host} refused, trying {mirrorUrl.Host}");
                try
                {
                    await FetchAsync(file, mirrorUrl, partial, PartialBytes(file, folder), progress, cancellationToken).ConfigureAwait(false);
                }
                catch (GgufDownloadException alsoRefused) when (alsoRefused.SourceRefused)
                {
                    throw new GgufDownloadException(BothRefusedSentence(refused, alsoRefused), alsoRefused)
                    {
                        SourceRefused = true, Status = alsoRefused.Status, Filter = alsoRefused.Filter ?? refused.Filter,
                        RefusedAddress = alsoRefused.RefusedAddress, Route = alsoRefused.Route, PageExcerpt = alsoRefused.PageExcerpt,
                    };
                }
            }
        }
        progress(1);

        if (!await MatchesAsync(partial, file, cancellationToken).ConfigureAwait(false))
        {
            TryDelete(partial);
            throw new GgufDownloadException("Le fichier téléchargé ne correspond pas à la taille ou à la somme SHA-256 attendue ; il a été supprimé.");
        }
        File.Move(partial, target, overwrite: true);
    }

    private async Task FetchAsync(GgufFile file, Uri url, string partial, long have, Action<double> progress, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stall.CancelAfter(StallTimeout);
        HttpResponseMessage response;
        try
        {
            response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GgufDownloadException("Le serveur ne répond pas ; réessayez, le téléchargement reprendra où il s’est arrêté.")
            {
                SourceRefused = true, Route = RouteTo(url),
            };
        }
        catch (HttpRequestException error)
        {
            var route = RouteTo(url);
            OpenClicky.Core.Configuration.AppLog.Write($"gguf download: no connection to {url.Host} {route} ({error.HttpRequestError})");
            throw new GgufDownloadException($"Téléchargement impossible ({url.Host}, connexion {route}) : " + error.Message, error)
            {
                SourceRefused = true, Route = route,
            };
        }
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                // The partial file is not a prefix the server can continue (changed or complete): start again.
                TryDelete(partial);
                throw new GgufDownloadException("Le téléchargement partiel n’a pas pu reprendre ; réessayez pour repartir de zéro.");
            }
            if (!response.IsSuccessStatusCode)
            {
                var filter = NetworkFilterName(response);
                var answeredBy = response.RequestMessage?.RequestUri ?? url;
                var route = RouteTo(url);
                var page = await ReadPageAsync(response, stall.Token).ConfigureAwait(false);
                var refusal = new GgufDownloadException("")
                {
                    SourceRefused = true, Status = (int)response.StatusCode, Filter = filter,
                    RefusedAddress = WithoutQuery(answeredBy), Route = route, PageExcerpt = page,
                };
                // The host, the road, the filter's name and the page's title only: never the signed address, nor the person.
                var title = page is null ? "" : $", page « {(page.Length > 80 ? page[..80] + "…" : page)} »";
                OpenClicky.Core.Configuration.AppLog.Write($"gguf download: HTTP {(int)response.StatusCode} from {answeredBy.Host} {route}"
                    + $"{(filter is null ? "" : $" (network filter: {filter})")}{title}");
                throw new GgufDownloadException(RefusalSentence((int)response.StatusCode, filter) + " Détails : " + Details(refusal) + ".")
                {
                    SourceRefused = true, Status = refusal.Status, Filter = filter,
                    RefusedAddress = refusal.RefusedAddress, Route = route, PageExcerpt = page,
                };
            }

            // 206 continues the partial file; 200 means the server sends the whole file again.
            var resumes = have > 0 && response.StatusCode == HttpStatusCode.PartialContent
                && response.Content.Headers.ContentRange is { From: { } from } && from == have;
            if (!resumes) have = 0;
            var expected = response.Content.Headers.ContentLength;
            if (expected is { } length && have + length != file.Bytes)
                throw new GgufDownloadException("Le serveur annonce une taille différente du fichier attendu.");

            await using var source = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
            await using var target = new FileStream(partial, resumes ? FileMode.Append : FileMode.Create, FileAccess.Write,
                FileShare.None, 1 << 20, useAsync: true);
            var buffer = new byte[1 << 20];
            var written = have;
            var lastReported = -1L;
            try
            {
                int read;
                while ((read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
                {
                    stall.CancelAfter(StallTimeout);
                    written += read;
                    if (written > file.Bytes) throw new GgufDownloadException("Le fichier reçu dépasse la taille attendue.");
                    await target.WriteAsync(buffer.AsMemory(0, read), stall.Token).ConfigureAwait(false);
                    // One report per 0.1 %: plenty for a progress bar, and the model card coalesces them anyway.
                    var step = written * 1000 / file.Bytes;
                    if (step != lastReported)
                    {
                        lastReported = step;
                        progress((double)written / file.Bytes);
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new GgufDownloadException("Le téléchargement s’est interrompu ; réessayez, il reprendra où il s’est arrêté.");
            }
            catch (Exception error) when (error is IOException or HttpRequestException)
            {
                throw new GgufDownloadException("Le téléchargement s’est interrompu (" + error.Message + ") ; réessayez, il reprendra où il s’est arrêté.", error);
            }
            if (written != file.Bytes)
                throw new GgufDownloadException("Le téléchargement s’est arrêté avant la fin ; réessayez, il reprendra où il s’est arrêté.");
        }
    }

    /// <summary>Whether <paramref name="path"/> is exactly <paramref name="file"/> (size, then SHA-256).</summary>
    public static async Task<bool> MatchesAsync(string path, GgufFile file, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
            if (stream.Length != file.Bytes) return false;
            var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
            return string.Equals(Convert.ToHexString(hash), file.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
