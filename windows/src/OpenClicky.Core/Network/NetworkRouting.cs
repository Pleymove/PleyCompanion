//
//  NetworkRouting.cs
//  PleyCompanion (Réseau d'entreprise)
//
//  Puts NetworkSettings in force for the whole app. The proxy is .NET's process-wide default (HttpClient.DefaultProxy),
//  which every HttpClient, websocket and Velopack download already follows unless told otherwise: setting it once covers
//  model downloads, updates and the AI providers alike, without touching each caller. The AI gateway is a handler in the
//  shared client (AiGatewayHandler) and a rewrite in the speech websockets, read on each request so a change applies
//  at once. Nothing here ever logs an address, a user name or a secret.
//

using System.Net;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Network;

public static class NetworkRouting
{
    private static readonly object Lock = new();
    private static OpenClickyShellSettings? lastShell;
    private static NetworkSettings current = NetworkSettings.Default;
    private static IWebProxy? systemProxy;
    private static string? appliedFingerprint;
    private static bool watching;

    /// <summary>Seals the proxy password and the gateway token (DPAPI on Windows). Null until the app sets it: no secret is read.</summary>
    public static INetworkSecretProtector? Protector { get; set; }

    /// <summary>The settings in shell.json now (cached until shell.json changes).</summary>
    public static NetworkSettings Current
    {
        get
        {
            var shell = OpenClickyConfiguration.Settings;
            lock (Lock)
            {
                if (!ReferenceEquals(shell, lastShell))
                {
                    current = NetworkSettings.FromShell(shell, Protector);
                    lastShell = shell;
                }
                return current;
            }
        }
    }

    /// <summary>
    /// Applies the settings now and again whenever shell.json changes. Called once at launch, before the first request.
    /// The subscription lasts as long as the app (the settings file is the app's own); <see cref="Stop"/> ends it.
    /// </summary>
    public static void Start(INetworkSecretProtector? protector)
    {
        Protector = protector;
        lock (Lock)
        {
            lastShell = null;
            if (!watching)
            {
                OpenClickyConfiguration.SettingsChanged += Apply;
                watching = true;
            }
        }
        Apply();
    }

    public static void Stop()
    {
        lock (Lock)
        {
            if (!watching) return;
            OpenClickyConfiguration.SettingsChanged -= Apply;
            watching = false;
        }
    }

    /// <summary>
    /// Puts the proxy in force when it changed: the process-wide default proxy, then a fresh shared client (a handler keeps
    /// the proxy it started with). A request already under way finishes on the old one.
    /// </summary>
    public static void Apply()
    {
        try
        {
            var settings = Current;
            var fingerprint = Fingerprint(settings);
            IWebProxy proxy;
            lock (Lock)
            {
                if (fingerprint == appliedFingerprint) return;
                systemProxy ??= HttpClient.DefaultProxy;
                proxy = BuildProxy(settings, systemProxy);
                appliedFingerprint = fingerprint;
            }
            HttpClient.DefaultProxy = proxy;
            HttpClients.Reset();
            AppLog.Write($"réseau : {LogDescription(settings)}");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Never stops the app: the requests keep the proxy they had.
            AppLog.Write($"réseau : réglage non appliqué ({error.GetType().Name})");
        }
    }

    /// <summary>What the log says: modes only, never an address, a user name or a secret.</summary>
    public static string LogDescription(NetworkSettings settings)
    {
        var proxy = settings.ProxyMode switch
        {
            NetworkProxyMode.None => "sans proxy",
            NetworkProxyMode.Manual => "proxy personnalisé" + (settings.ProxyUser is not null ? " avec identifiant" : ""),
            _ => "proxy de Windows",
        };
        if (settings.UseWindowsCredentials) proxy += ", session Windows";
        return proxy + (settings.HasGateway ? ", passerelle IA active" : ", sans passerelle IA");
    }

    private static string Fingerprint(NetworkSettings settings) => string.Join('\u001F',
        settings.ProxyMode, settings.ProxyUri, string.Join(';', settings.ProxyBypass), settings.UseWindowsCredentials,
        settings.ProxyUser, settings.ProxyPassword, settings.GatewayBase?.Authority);

    /// <summary>
    /// The proxy for `settings`. The gateway's host is always reached directly: it is the person's own server, on their
    /// network or their tunnel (Tailscale, WireGuard), which a company proxy would only get in the way of.
    /// </summary>
    public static IWebProxy BuildProxy(NetworkSettings settings, IWebProxy? system)
    {
        // A profile that sets nothing keeps Windows' own proxy object, untouched: the behaviour of earlier versions,
        // PAC scripts and their failover list included.
        if (!settings.IsCustomized && system is not null) return system;
        ICredentials? credentials = settings.ProxyUser is { } user
            ? new NetworkCredential(user, settings.ProxyPassword ?? "")
            : settings.UseWindowsCredentials ? CredentialCache.DefaultCredentials : null;
        IWebProxy inner = settings.ProxyMode switch
        {
            NetworkProxyMode.None => DirectProxy.Instance,
            NetworkProxyMode.Manual when settings.ProxyUri is { } address => new ManualProxy(address, settings.ProxyBypass),
            _ => system ?? DirectProxy.Instance,
        };
        return new RoutedProxy(inner, settings.GatewayBase?.Host, credentials ?? (settings.ProxyMode == NetworkProxyMode.System ? system?.Credentials : null));
    }

    /// <summary>The proxy every new request follows now (for a websocket, which keeps its own).</summary>
    public static IWebProxy DefaultProxy => HttpClient.DefaultProxy;
}

/// <summary>No proxy: every address is reached directly.</summary>
public sealed class DirectProxy : IWebProxy
{
    public static DirectProxy Instance { get; } = new();
    public ICredentials? Credentials { get; set; }
    public Uri? GetProxy(Uri destination) => null;
    public bool IsBypassed(Uri host) => true;
}

/// <summary>
/// The proxy the person typed. Bypassed for this PC, for a name without a dot (an intranet name), and for the entries of
/// the bypass list: a host (« intranet.local »), a suffix (« *.interne » or « .interne »), or an IP address.
/// </summary>
public sealed class ManualProxy(Uri address, IReadOnlyList<string> bypass) : IWebProxy
{
    public Uri Address { get; } = address;
    public ICredentials? Credentials { get; set; }

    public Uri? GetProxy(Uri destination) => IsBypassed(destination) ? null : Address;

    public bool IsBypassed(Uri host)
    {
        var name = host.IdnHost.Trim('[', ']').ToLowerInvariant();
        if (host.IsLoopback || name == "localhost" || !name.Contains('.') && !name.Contains(':')) return true;
        foreach (var entry in bypass)
        {
            var rule = entry.Trim('[', ']');
            if (rule == "<local>") continue; // dotless names are always bypassed above
            if (rule.StartsWith("*.", StringComparison.Ordinal)) rule = rule[1..];
            if (rule.StartsWith('.') ? name.EndsWith(rule, StringComparison.Ordinal) || name == rule[1..] : name == rule) return true;
        }
        return false;
    }
}

/// <summary>Another proxy, with the gateway's host reached directly and the credentials the person chose.</summary>
public sealed class RoutedProxy(IWebProxy inner, string? directHost, ICredentials? credentials) : IWebProxy
{
    public IWebProxy Inner { get; } = inner;
    public ICredentials? Credentials { get; set; } = credentials;

    private bool IsDirect(Uri uri) => directHost is not null && string.Equals(uri.IdnHost, directHost, StringComparison.OrdinalIgnoreCase);

    public Uri? GetProxy(Uri destination) => IsDirect(destination) ? null : Inner.GetProxy(destination);

    public bool IsBypassed(Uri host) => IsDirect(host) || Inner.IsBypassed(host);
}

/// <summary>
/// Sends a request meant for an online AI provider to the AI gateway instead (AiGateway.Rewrite), with the gateway's
/// access token. Every other request goes out unchanged. Reads the settings on each request: a change applies at once.
/// With a sign-in (« Se connecter à mon serveur »), the access token is renewed first when it is about to expire, and once
/// more after the gateway refuses it (the next request then carries the new one). The sign-in's own requests
/// (GatewaySignIn.SignInRequest) go out as they are, without the token.
/// </summary>
public sealed class AiGatewayHandler(HttpMessageHandler inner, Func<NetworkSettings>? settings = null, GatewaySession? session = null) : DelegatingHandler(inner)
{
    private readonly Func<NetworkSettings> settings = settings ?? (() => NetworkRouting.Current);
    private readonly GatewaySession? session = session ?? (settings is null ? GatewaySession.Shared : null);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // The header is the gateway's alone: never let one reach a provider or any other server.
        request.Headers.Remove(AiGateway.TokenHeader);
        if (request.Options.TryGetValue(GatewaySignIn.SignInRequest, out var signIn) && signIn)
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        var now = settings();
        var toGateway = request.RequestUri is { } target
            && (AiGateway.IsProviderRequest(target) || AiGateway.IsUnder(target, now.GatewayBase)) && now.HasGateway;
        if (toGateway && now.GatewaySignedIn && session is not null)
        {
            await session.EnsureFreshAsync(cancellationToken).ConfigureAwait(false);
            now = settings();
        }

        string? sent = null;
        if (request.RequestUri is { } uri && AiGateway.Rewrite(uri, now.GatewayBase) is { } rewritten)
        {
            request.RequestUri = rewritten;
            if (now.GatewayToken is { } token) request.Headers.TryAddWithoutValidation(AiGateway.TokenHeader, sent = token);
        }
        // A request already addressed to the gateway (« Tester », its health address) carries the gateway's own token too.
        else if (request.RequestUri is { } direct && AiGateway.IsUnder(direct, now.GatewayBase) && now.GatewayToken is { } token)
        {
            request.Headers.TryAddWithoutValidation(AiGateway.TokenHeader, sent = token);
        }

        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && now.GatewaySignedIn && sent is not null && session is not null)
            await session.RenewAfterRejectionAsync(sent, cancellationToken).ConfigureAwait(false);
        return response;
    }
}
