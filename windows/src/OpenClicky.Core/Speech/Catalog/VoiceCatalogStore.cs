// The catalog the model manager shows: the copy compiled into the app, replaced by a newer signed catalog from the
// cache or the network. Reading never blocks start-up: the embedded or cached catalog is ready at once, and the
// network check runs in the background (at most once a day on its own, or when a person presses « Actualiser »).

using System.Text.Json;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Speech.Catalog;

public enum VoiceCatalogSource
{
    /// <summary>The catalog compiled into this version of the app.</summary>
    Embedded,
    /// <summary>A newer signed catalog downloaded earlier, from %LOCALAPPDATA%\PleyCompanion\catalog.</summary>
    Cache,
    /// <summary>Downloaded and verified just now.</summary>
    Remote,
}

/// <summary>One catalog as the app reads it: the accepted entries, the refused ones (with why), where it came from.</summary>
public sealed record VoiceCatalogSnapshot(VoiceCatalogManifest Manifest, IReadOnlyList<VoiceCatalogModel> Models,
    IReadOnlyList<CatalogIssue> Refused, VoiceCatalogSource Source)
{
    public long Version => Manifest.CatalogVersion;
    public VoiceCatalogModel? Find(string? id) => id is null ? null : Models.FirstOrDefault(model => model.Id == id);
}

/// <summary>What the last refresh did, for the « Dernière actualisation » line.</summary>
public enum VoiceCatalogRefreshOutcome
{
    /// <summary>A newer catalog was accepted.</summary>
    Updated,
    /// <summary>The remote catalog is not newer than the one in use.</summary>
    UpToDate,
    /// <summary>No network, a server error, or no catalog published yet.</summary>
    Unreachable,
    /// <summary>The download did not pass the signature, schema or version checks: the current catalog is kept.</summary>
    Rejected,
    /// <summary>This build trusts no catalog key yet: only the embedded catalog is used.</summary>
    NoTrustedKey,
}

public sealed record VoiceCatalogRefreshState
{
    public DateTimeOffset? LastChecked { get; init; }
    public DateTimeOffset? LastUpdated { get; init; }
    public VoiceCatalogRefreshOutcome? LastOutcome { get; init; }
    public string? LastDetail { get; init; }
}

public sealed class VoiceCatalogStore
{
    /// <summary>Where the signing workflow publishes the catalog (windows/docs/voice-catalog.md, « Publication »).</summary>
    public static readonly Uri DefaultManifestUrl = new("https://raw.githubusercontent.com/Pleymove/PleyCompanion/voice-catalog/voice-models.json");

    public const string EmbeddedResourceName = "PleyCompanion.VoiceCatalog.json";

    /// <summary>How often the app checks on its own; « Actualiser » checks at once.</summary>
    public static readonly TimeSpan AutomaticInterval = TimeSpan.FromHours(20);

    public static VoiceCatalogStore? Shared { get; set; }

    private readonly object gate = new();
    private readonly string cacheDirectory;
    private readonly Uri manifestUrl;
    private readonly string appVersion;
    private readonly Func<Uri, int, CancellationToken, Task<byte[]?>> fetch;
    private readonly Func<DateTimeOffset> now;
    private readonly SemaphoreSlim refreshing = new(1, 1);
    private VoiceCatalogSnapshot current;
    private VoiceCatalogRefreshState refreshState;

    /// <param name="cacheDirectory">null: %LOCALAPPDATA%\PleyCompanion\catalog.</param>
    /// <param name="fetch">Downloads a URL with a byte limit; null on any failure (tests pass a fake).</param>
    /// <param name="embedded">The embedded manifest bytes (tests); null: the app's resource.</param>
    public VoiceCatalogStore(string? cacheDirectory = null, Uri? manifestUrl = null, string? appVersion = null,
        Func<Uri, int, CancellationToken, Task<byte[]?>>? fetch = null, byte[]? embedded = null, Func<DateTimeOffset>? now = null)
    {
        this.cacheDirectory = cacheDirectory ?? Path.Combine(OpenClickyPaths.AppDataDirectory, "catalog");
        this.manifestUrl = manifestUrl ?? DefaultManifestUrl;
        this.appVersion = appVersion ?? AppVersionText;
        this.fetch = fetch ?? FetchAsync;
        this.now = now ?? (() => DateTimeOffset.UtcNow);
        var embeddedBytes = embedded ?? ReadEmbedded();
        current = Parse(embeddedBytes, VoiceCatalogSource.Embedded, this.appVersion)
            ?? throw new InvalidOperationException("Le catalogue embarqué des modèles vocaux est illisible.");
        Embedded = current;
        refreshState = ReadState();
        if (ReadCache() is { } cached && cached.Version > current.Version) current = cached;
    }

    /// <summary>The app's version ("0.14.0"), from Directory.Build.props through the entry assembly.</summary>
    public static string AppVersionText => AppVersion.ShortVersion;

    /// <summary>The catalog compiled into this app (always valid).</summary>
    public VoiceCatalogSnapshot Embedded { get; }

    public VoiceCatalogSnapshot Current
    {
        get { lock (gate) return current; }
    }

    public VoiceCatalogRefreshState RefreshState
    {
        get { lock (gate) return refreshState; }
    }

    /// <summary>Raised (on a background thread) when a newer catalog replaces the current one, or after each check.</summary>
    public event EventHandler? Changed;

    public bool IsRefreshing => refreshing.CurrentCount == 0;

    /// <summary>Starts a background check when the last one is older than <see cref="AutomaticInterval"/>; never waits.</summary>
    public void RefreshInBackgroundIfDue(TimeSpan delay)
    {
        var last = RefreshState.LastChecked;
        if (last is { } checkedAt && now() - checkedAt < AutomaticInterval) return;
        _ = Task.Run(async () =>
        {
            try
            {
                if (delay > TimeSpan.Zero) await Task.Delay(delay).ConfigureAwait(false);
                await RefreshAsync().ConfigureAwait(false);
            }
            catch (Exception error) { AppLog.Write($"voice catalog: background refresh failed ({error.GetType().Name})"); }
        });
    }

    /// <summary>Checks the published catalog now. Never throws for network or content problems.</summary>
    public async Task<VoiceCatalogRefreshOutcome> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
        VoiceCatalogRefreshOutcome outcome;
        string? detail = null;
        try
        {
            (outcome, detail) = await CheckRemoteAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            refreshing.Release();
        }
        lock (gate)
        {
            var stamp = now();
            refreshState = refreshState with
            {
                LastChecked = stamp,
                LastUpdated = outcome == VoiceCatalogRefreshOutcome.Updated ? stamp : refreshState.LastUpdated,
                LastOutcome = outcome,
                LastDetail = detail,
            };
        }
        WriteState();
        AppLog.Write($"voice catalog: refresh {outcome}{(detail is null ? "" : $" ({detail})")}, version {Current.Version}");
        Changed?.Invoke(this, EventArgs.Empty);
        return outcome;
    }

    private async Task<(VoiceCatalogRefreshOutcome, string?)> CheckRemoteAsync(CancellationToken cancellationToken)
    {
        if (!VoiceCatalogSignature.HasTrustedKey) return (VoiceCatalogRefreshOutcome.NoTrustedKey, null);
        var manifestBytes = await fetch(manifestUrl, VoiceCatalogValidator.MaxManifestBytes, cancellationToken).ConfigureAwait(false);
        if (manifestBytes is null) return (VoiceCatalogRefreshOutcome.Unreachable, null);
        var signatureBytes = await fetch(SignatureUrl(manifestUrl), 4096, cancellationToken).ConfigureAwait(false);
        if (signatureBytes is null) return (VoiceCatalogRefreshOutcome.Unreachable, "signature absente");
        if (!VoiceCatalogSignature.Verify(manifestBytes, signatureBytes)) return (VoiceCatalogRefreshOutcome.Rejected, "signature invalide");
        if (Parse(manifestBytes, VoiceCatalogSource.Remote, appVersion) is not { } remote) return (VoiceCatalogRefreshOutcome.Rejected, "catalogue illisible ou incompatible");
        lock (gate)
        {
            if (remote.Version <= current.Version) return (VoiceCatalogRefreshOutcome.UpToDate, null);
        }
        WriteCache(manifestBytes, signatureBytes);
        lock (gate)
        {
            if (remote.Version <= current.Version) return (VoiceCatalogRefreshOutcome.UpToDate, null);
            current = remote;
        }
        return (VoiceCatalogRefreshOutcome.Updated, $"version {remote.Version}");
    }

    public static Uri SignatureUrl(Uri manifest) => new(manifest.AbsoluteUri + ".sig");

    /// <summary>Reads, checks the header and validates every entry; null when the manifest itself is unusable.</summary>
    public static VoiceCatalogSnapshot? Parse(byte[] bytes, VoiceCatalogSource source, string appVersion)
    {
        if (bytes.Length == 0 || bytes.Length > VoiceCatalogValidator.MaxManifestBytes) return null;
        VoiceCatalogManifest? manifest;
        try { manifest = JsonSerializer.Deserialize<VoiceCatalogManifest>(bytes, VoiceCatalogJson.Options); }
        catch (Exception error) when (error is JsonException or NotSupportedException or ArgumentException) { return null; }
        if (manifest is null || VoiceCatalogValidator.CheckHeader(manifest, appVersion) is not null) return null;
        var validation = VoiceCatalogValidator.Validate(manifest.Models);
        return new VoiceCatalogSnapshot(manifest, validation.Accepted, validation.Refused, source);
    }

    // MARK: Cache (the last valid signed catalog)

    private string CacheManifest => Path.Combine(cacheDirectory, "voice-models.json");
    private string CacheSignature => CacheManifest + ".sig";
    private string StateFile => Path.Combine(cacheDirectory, "refresh.json");

    private VoiceCatalogSnapshot? ReadCache()
    {
        try
        {
            if (!File.Exists(CacheManifest) || !File.Exists(CacheSignature)) return null;
            var info = new FileInfo(CacheManifest);
            if (info.Length > VoiceCatalogValidator.MaxManifestBytes) return null;
            var manifest = File.ReadAllBytes(CacheManifest);
            var signature = File.ReadAllBytes(CacheSignature);
            // Checked again on every start: a cache edited on disk is ignored, not trusted.
            return VoiceCatalogSignature.Verify(manifest, signature) ? Parse(manifest, VoiceCatalogSource.Cache, appVersion) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void WriteCache(byte[] manifest, byte[] signature)
    {
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            WriteAtomically(CacheSignature, signature);
            WriteAtomically(CacheManifest, manifest);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"voice catalog: cache not written ({error.GetType().Name})");
        }
    }

    private VoiceCatalogRefreshState ReadState()
    {
        try
        {
            if (!File.Exists(StateFile)) return new();
            return JsonSerializer.Deserialize<VoiceCatalogRefreshState>(File.ReadAllBytes(StateFile), StateOptions) ?? new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new();
        }
    }

    private void WriteState()
    {
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            WriteAtomically(StateFile, JsonSerializer.SerializeToUtf8Bytes(RefreshState, StateOptions));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"voice catalog: refresh state not written ({error.GetType().Name})");
        }
    }

    private static readonly JsonSerializerOptions StateOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static void WriteAtomically(string path, byte[] bytes)
    {
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }

    // MARK: Embedded copy and network

    public static byte[] ReadEmbedded()
    {
        using var stream = typeof(VoiceCatalogStore).Assembly.GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new InvalidOperationException("Catalogue des modèles vocaux absent de l’application.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>GET with a size limit and a 20-second budget; null on any failure.</summary>
    private static async Task<byte[]?> FetchAsync(Uri url, int maxBytes, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var response = await HttpClients.Shared.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            if (response.Content.Headers.ContentLength is > 0 and var length && length > maxBytes) return null;
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var copy = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
            {
                if (copy.Length + read > maxBytes) return null;
                copy.Write(buffer, 0, read);
            }
            return copy.ToArray();
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
