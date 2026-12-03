// The catalog the model manager shows, assembled with no one to maintain it: the models built into the app
// (windows/catalog/voice-models.json, compiled in), then the public catalogs read on their own at start-up (Handy's
// @handy-computer/models from the npm registry, checked by the registry's signature and SHA-512). A copy of each source
// is compiled in and the last good download is cached, so the catalog works offline. Reading never blocks start-up:
// the network check runs in the background, at most once every 20 hours unless a person presses « Actualiser ».

using System.Text.Json;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Speech.Catalog;

public enum VoiceCatalogSource
{
    /// <summary>The copy compiled into this version of the app.</summary>
    Embedded,
    /// <summary>A newer copy downloaded earlier, from %LOCALAPPDATA%\PleyCompanion\catalog.</summary>
    Cache,
    /// <summary>Downloaded and verified just now.</summary>
    Remote,
}

/// <summary>One source's state, for the line under « Actualiser ».</summary>
public sealed record VoiceCatalogSourceInfo(string Name, string Version, VoiceCatalogSource Source, int Models);

/// <summary>The merged catalog: the accepted entries (built-in first), the refused ones (with why), and its sources.</summary>
public sealed record VoiceCatalogSnapshot(IReadOnlyList<VoiceCatalogModel> Models, IReadOnlyList<CatalogIssue> Refused,
    IReadOnlyList<VoiceCatalogSourceInfo> Sources)
{
    public VoiceCatalogModel? Find(string? id) => id is null ? null : Models.FirstOrDefault(model => model.Id == id);
}

/// <summary>What the last refresh did.</summary>
public enum VoiceCatalogRefreshOutcome
{
    /// <summary>At least one source brought a newer catalog.</summary>
    Updated,
    /// <summary>Every source answered with what the app already has.</summary>
    UpToDate,
    /// <summary>No network, or a server error: the cached or compiled-in copies stay.</summary>
    Unreachable,
    /// <summary>A download did not pass the signature, checksum, schema or version checks: the current copy stays.</summary>
    Rejected,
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
    public const string EmbeddedResourceName = "PleyCompanion.VoiceCatalog.json";

    /// <summary>How often the app checks on its own; « Actualiser » checks at once.</summary>
    public static readonly TimeSpan AutomaticInterval = TimeSpan.FromHours(20);

    /// <summary>The largest file read from a source (Handy's catalog.json is about 200 kB).</summary>
    public const int MaxSourceBytes = 8 * 1024 * 1024;

    public static VoiceCatalogStore? Shared { get; set; }

    private static readonly object SharedGate = new();

    /// <summary>
    /// Start-up: creates the shared store off the interface thread and checks the public sources when due, unless the
    /// person turned the automatic check off (shell.json voiceCatalogAutoRefresh: false). Never waits, never throws.
    /// </summary>
    public static void StartBackgroundRefresh(TimeSpan delay)
    {
        if (!AutomaticRefreshAllowed) return;
        _ = Task.Run(() =>
        {
            try { EnsureShared().RefreshInBackgroundIfDue(delay); }
            catch (Exception error) { AppLog.Write($"voice catalog: start-up check not started ({error.GetType().Name})"); }
        });
    }

    /// <summary>The automatic check (start-up and opening the page); « Actualiser » always checks.</summary>
    public static bool AutomaticRefreshAllowed => OpenClickyConfiguration.Settings.VoiceCatalogAutoRefresh != false;

    /// <summary>The app's store, created on first use (start-up or the models page, whichever comes first).</summary>
    public static VoiceCatalogStore EnsureShared()
    {
        lock (SharedGate) return Shared ??= new VoiceCatalogStore();
    }

    private readonly object gate = new();
    private readonly string cacheDirectory;
    private readonly string appVersion;
    private readonly Func<Uri, int, CancellationToken, Task<byte[]?>> fetch;
    private readonly Func<DateTimeOffset> now;
    private readonly SemaphoreSlim refreshing = new(1, 1);
    private readonly IReadOnlyList<VoiceCatalogModel> builtIn;
    private readonly IReadOnlyList<CatalogIssue> builtInRefused;
    private HandySource handy;
    private VoiceCatalogSnapshot current;
    private VoiceCatalogRefreshState refreshState;

    private sealed record HandySource(string Version, VoiceCatalogSource Source, IReadOnlyList<VoiceCatalogModel> Entries);

    /// <param name="cacheDirectory">null: %LOCALAPPDATA%\PleyCompanion\catalog.</param>
    /// <param name="fetch">Downloads a URL with a byte limit; null on any failure (tests pass a fake).</param>
    /// <param name="embeddedBuiltIn">The built-in models manifest (tests); null: the app's resource.</param>
    /// <param name="embeddedHandy">Handy's catalog.json and its version (tests); null: the app's resource.</param>
    public VoiceCatalogStore(string? cacheDirectory = null, string? appVersion = null, Func<Uri, int, CancellationToken, Task<byte[]?>>? fetch = null,
        byte[]? embeddedBuiltIn = null, (byte[] Json, string Version)? embeddedHandy = null, Func<DateTimeOffset>? now = null)
    {
        this.cacheDirectory = cacheDirectory ?? Path.Combine(OpenClickyPaths.AppDataDirectory, "catalog");
        this.appVersion = appVersion ?? AppVersionText;
        this.fetch = fetch ?? FetchAsync;
        this.now = now ?? (() => DateTimeOffset.UtcNow);

        var builtInSnapshot = ParseBuiltIn(embeddedBuiltIn ?? ReadEmbedded(), this.appVersion)
            ?? throw new InvalidOperationException("Le catalogue des modèles intégrés est illisible.");
        builtIn = builtInSnapshot.Models;
        builtInRefused = builtInSnapshot.Refused;

        var (handyJson, handyVersion) = embeddedHandy ?? (HandyCatalog.ReadEmbedded(), HandyCatalog.EmbeddedVersion);
        handy = ToHandySource(handyJson, handyVersion, VoiceCatalogSource.Embedded) ?? new HandySource(handyVersion, VoiceCatalogSource.Embedded, []);
        if (ReadHandyCache() is { } cached && VersionText.IsAtLeast(cached.Version, handy.Version)) handy = cached;
        refreshState = ReadState();
        current = Build();
    }

    /// <summary>The app's version ("0.14.0").</summary>
    public static string AppVersionText => AppVersion.ShortVersion;

    public VoiceCatalogSnapshot Current
    {
        get { lock (gate) return current; }
    }

    public VoiceCatalogRefreshState RefreshState
    {
        get { lock (gate) return refreshState; }
    }

    /// <summary>Raised (on a background thread) after each check.</summary>
    public event EventHandler? Changed;

    public bool IsRefreshing => refreshing.CurrentCount == 0;

    /// <summary>Starts a background check when the last one is older than <see cref="AutomaticInterval"/>; never waits.</summary>
    public void RefreshInBackgroundIfDue(TimeSpan delay)
    {
        if (RefreshState.LastChecked is { } checkedAt && now() - checkedAt < AutomaticInterval) return;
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

    /// <summary>Checks the public catalogs now. Never throws for network or content problems.</summary>
    public async Task<VoiceCatalogRefreshOutcome> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
        VoiceCatalogRefreshOutcome outcome;
        string? detail;
        try
        {
            (outcome, detail) = await RefreshHandyAsync(cancellationToken).ConfigureAwait(false);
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
            current = Build();
        }
        WriteState();
        AppLog.Write($"voice catalog: refresh {outcome}{(detail is null ? "" : $" ({detail})")}, Handy {handy.Version}");
        Changed?.Invoke(this, EventArgs.Empty);
        return outcome;
    }

    // MARK: Handy's catalog (npm)

    private async Task<(VoiceCatalogRefreshOutcome, string?)> RefreshHandyAsync(CancellationToken cancellationToken)
    {
        var documentBytes = await fetch(NpmPackage.LatestUrl(HandyCatalog.PackageName), 256 * 1024, cancellationToken).ConfigureAwait(false);
        if (documentBytes is null || NpmPackage.ParseVersion(documentBytes) is not { } document) return (VoiceCatalogRefreshOutcome.Unreachable, null);

        // Nothing to do for a version already known (no signature to check, no key list to read).
        HandySource known;
        lock (gate) known = handy;
        if (VersionText.Parse(document.Version) is not null && VersionText.IsAtLeast(known.Version, document.Version))
            return (VoiceCatalogRefreshOutcome.UpToDate, null);

        string? problem = NpmPackage.Check(document, HandyCatalog.PackageName, NpmPackage.KnownKeys);
        if (problem is not null && document.Dist.Signatures.Any(signature => !NpmPackage.KnownKeys.ContainsKey(signature.KeyId)))
        {
            // A key the app does not know yet: the registry rotated its keys. Its current list (HTTPS) is accepted.
            var keys = new Dictionary<string, string>(NpmPackage.KnownKeys, StringComparer.Ordinal);
            foreach (var (id, key) in NpmPackage.ParseKeys(await fetch(NpmPackage.KeysUrl, 64 * 1024, cancellationToken).ConfigureAwait(false), now()))
                keys[id] = key;
            problem = NpmPackage.Check(document, HandyCatalog.PackageName, keys);
        }
        if (problem is not null) return (VoiceCatalogRefreshOutcome.Rejected, problem);

        var tarball = await fetch(new Uri(document.Dist.Tarball), MaxSourceBytes, cancellationToken).ConfigureAwait(false);
        if (tarball is null) return (VoiceCatalogRefreshOutcome.Unreachable, "archive du catalogue Handy");
        if (!NpmPackage.MatchesIntegrity(tarball, document.Dist.Integrity)) return (VoiceCatalogRefreshOutcome.Rejected, "empreinte SHA-512 incorrecte");
        if (NpmPackage.ReadFile(tarball, HandyCatalog.CatalogPath, MaxSourceBytes) is not { } json
            || ToHandySource(json, document.Version, VoiceCatalogSource.Remote) is not { } fresh)
            return (VoiceCatalogRefreshOutcome.Rejected, "catalogue Handy illisible ou d’un schéma inconnu");

        WriteHandyCache(json, document.Version);
        lock (gate) handy = fresh;
        return (VoiceCatalogRefreshOutcome.Updated, $"Handy {document.Version}");
    }

    private static HandySource? ToHandySource(byte[] json, string version, VoiceCatalogSource source) =>
        HandyCatalog.Parse(json) is { } data ? new HandySource(version, source, HandyCatalog.ToEntries(data, version)) : null;

    private string HandyCacheFile => Path.Combine(cacheDirectory, "handy-models.json");
    private string HandyCacheVersionFile => Path.Combine(cacheDirectory, "handy-models.version");

    private HandySource? ReadHandyCache()
    {
        try
        {
            if (!File.Exists(HandyCacheFile) || !File.Exists(HandyCacheVersionFile) || new FileInfo(HandyCacheFile).Length > MaxSourceBytes) return null;
            var version = File.ReadAllText(HandyCacheVersionFile).Trim();
            // The cache holds data only; every entry is validated again below, and downloads are still checked by SHA-256.
            return VersionText.Parse(version) is null ? null : ToHandySource(File.ReadAllBytes(HandyCacheFile), version, VoiceCatalogSource.Cache);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void WriteHandyCache(byte[] json, string version)
    {
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            WriteAtomically(HandyCacheFile, json);
            WriteAtomically(HandyCacheVersionFile, System.Text.Encoding.UTF8.GetBytes(version));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"voice catalog: Handy cache not written ({error.GetType().Name})");
        }
    }

    // MARK: Merging

    private VoiceCatalogSnapshot Build()
    {
        var validation = VoiceCatalogValidator.Validate(handy.Entries.Where(entry => builtIn.All(model => model.Id != entry.Id)));
        return new VoiceCatalogSnapshot([.. builtIn, .. validation.Accepted], [.. builtInRefused, .. validation.Refused],
        [
            new VoiceCatalogSourceInfo("PleyCompanion", appVersion, VoiceCatalogSource.Embedded, builtIn.Count),
            new VoiceCatalogSourceInfo("Handy", handy.Version, handy.Source, validation.Accepted.Count),
        ]);
    }

    /// <summary>The built-in manifest: header checked, every entry validated.</summary>
    public static VoiceCatalogSnapshot? ParseBuiltIn(byte[] bytes, string appVersion)
    {
        if (bytes.Length == 0 || bytes.Length > VoiceCatalogValidator.MaxManifestBytes) return null;
        VoiceCatalogManifest? manifest;
        try { manifest = JsonSerializer.Deserialize<VoiceCatalogManifest>(bytes, VoiceCatalogJson.Options); }
        catch (Exception error) when (error is JsonException or NotSupportedException or ArgumentException) { return null; }
        if (manifest is null || VoiceCatalogValidator.CheckHeader(manifest, appVersion) is not null) return null;
        var validation = VoiceCatalogValidator.Validate(manifest.Models);
        return new VoiceCatalogSnapshot(validation.Accepted, validation.Refused, []);
    }

    // MARK: Refresh state

    private string StateFile => Path.Combine(cacheDirectory, "refresh.json");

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

    /// <summary>GET with a size limit and a 30-second budget; null on any failure.</summary>
    private static async Task<byte[]?> FetchAsync(Uri url, int maxBytes, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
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
