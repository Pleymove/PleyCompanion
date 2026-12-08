//
//  NetworkSettings.cs
//  PleyCompanion (Réseau d'entreprise)
//
//  How PleyCompanion reaches the internet, for a PC behind a company network that blocks AI services: the proxy (the one
//  Windows uses, none, or one the person types, with optional credentials) and an optional AI gateway, a server of the
//  person's own (nginx, LiteLLM…) that relays the requests to Claude, OpenAI and the others. Everything is off by default:
//  a profile that sets nothing keeps exactly the behaviour of earlier versions (the proxy Windows uses, direct requests).
//
//  The addresses are typed on the PC and stay in shell.json: none is ever written in the code, the logs or a release.
//  The proxy password and the gateway token are sealed for the Windows session (DPAPI, NetworkSecrets) before they
//  are written.
//

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Network;

/// <summary>Which proxy the requests go through.</summary>
public enum NetworkProxyMode
{
    /// <summary>The proxy Windows uses (Paramètres › Réseau et Internet › Proxy), as before 0.14: the default.</summary>
    System,
    /// <summary>No proxy at all, even if Windows names one.</summary>
    None,
    /// <summary>The proxy the person typed.</summary>
    Manual,
}

/// <summary>The network settings read from shell.json, checked. Values only: nothing here is ever logged.</summary>
public sealed record NetworkSettings
{
    public NetworkProxyMode ProxyMode { get; init; } = NetworkProxyMode.System;

    /// <summary>The proxy typed by the person (Manual only), « http://hôte:port ».</summary>
    public Uri? ProxyUri { get; init; }

    /// <summary>Hosts reached without the proxy (Manual only): « intranet.local », « *.interne », « 10.0.0.5 ».</summary>
    public IReadOnlyList<string> ProxyBypass { get; init; } = [];

    /// <summary>Sends the Windows session's own identity to the proxy (NTLM, Kerberos), as company proxies often ask.</summary>
    public bool UseWindowsCredentials { get; init; }

    public string? ProxyUser { get; init; }
    public string? ProxyPassword { get; init; }

    /// <summary>The AI gateway's address (null: requests go straight to each provider).</summary>
    public Uri? GatewayBase { get; init; }

    /// <summary>
    /// The gateway's access token, sent as <see cref="AiGateway.TokenHeader"/> to the gateway only: the one of the sign-in
    /// (« Se connecter à mon serveur ») when there is one for this gateway, else the one typed by hand.
    /// </summary>
    public string? GatewayToken { get; init; }

    /// <summary>The token comes from a sign-in to this gateway (GatewaySession), not from the field typed by hand.</summary>
    public bool GatewaySignedIn { get; init; }

    /// <summary>When the sign-in's access token expires, if the server said (it is renewed a minute before).</summary>
    public DateTimeOffset? GatewayTokenExpiresAt { get; init; }

    /// <summary>A sign-in was made for this gateway, but its tokens are gone or unreadable: sign in again.</summary>
    public bool GatewaySessionLost { get; init; }

    /// <summary>The settings of a profile that sets nothing: the behaviour of earlier versions.</summary>
    public static NetworkSettings Default { get; } = new();

    public bool HasGateway => GatewayBase is not null;

    /// <summary>Whether anything differs from earlier versions (the proxy Windows uses, as is, and no gateway).</summary>
    public bool IsCustomized => ProxyMode != NetworkProxyMode.System || UseWindowsCredentials || HasGateway;

    /// <summary>shell.json's `networkProxyMode`: null or "system", "none", "manual".</summary>
    public static NetworkProxyMode ModeFrom(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "none" => NetworkProxyMode.None,
        "manual" => NetworkProxyMode.Manual,
        _ => NetworkProxyMode.System,
    };

    public static string? StoredMode(NetworkProxyMode mode) => mode switch
    {
        NetworkProxyMode.None => "none",
        NetworkProxyMode.Manual => "manual",
        _ => null,
    };

    /// <summary>
    /// The settings in `shell`. A value that does not read (an address that is not one, a secret sealed on another PC)
    /// counts as absent, so a mistake never sends a request somewhere unexpected: a manual proxy without a valid address
    /// falls back to the proxy Windows uses, a gateway without a valid address is off.
    /// </summary>
    public static NetworkSettings FromShell(OpenClickyShellSettings shell, INetworkSecretProtector? protector)
    {
        var mode = ModeFrom(shell.NetworkProxyMode);
        var proxy = mode == NetworkProxyMode.Manual ? ProxyAddress(shell.NetworkProxyUrl, out _) : null;
        if (mode == NetworkProxyMode.Manual && proxy is null) mode = NetworkProxyMode.System;
        var gateway = AiGateway.BaseAddress(shell.AiGatewayUrl, out _);
        var session = gateway is null ? null : GatewaySessionState.Read(shell, gateway, protector);
        return new NetworkSettings
        {
            ProxyMode = mode,
            ProxyUri = proxy,
            ProxyBypass = mode == NetworkProxyMode.Manual ? BypassList(shell.NetworkProxyBypass) : [],
            UseWindowsCredentials = shell.NetworkProxyWindowsCredentials == true,
            ProxyUser = mode == NetworkProxyMode.Manual ? OpenClickyConfiguration.Cleaned(shell.NetworkProxyUser) : null,
            ProxyPassword = mode == NetworkProxyMode.Manual ? NetworkSecrets.Open(shell.NetworkProxyPassword, protector) : null,
            GatewayBase = gateway,
            GatewayToken = gateway is null ? null : session?.AccessToken ?? NetworkSecrets.Open(shell.AiGatewayToken, protector),
            GatewaySignedIn = session?.AccessToken is not null,
            GatewayTokenExpiresAt = session?.AccessToken is not null ? session.ExpiresAt : null,
            GatewaySessionLost = session is { AccessToken: null, RefreshToken: null },
        };
    }

    /// <summary>
    /// A proxy address: « hôte:port » or « http://hôte:port » (http, https, socks4, socks5), without a path. Null with
    /// the sentence to show when it is not one.
    /// </summary>
    public static Uri? ProxyAddress(string? typed, out string? problem)
    {
        problem = null;
        var cleaned = OpenClickyConfiguration.Cleaned(typed);
        if (cleaned is null)
        {
            problem = "Indiquez l’adresse du proxy, par exemple http://proxy:3128.";
            return null;
        }
        if (!cleaned.Contains("://", StringComparison.Ordinal)) cleaned = "http://" + cleaned;
        if (!Uri.TryCreate(cleaned, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
        {
            problem = "Ce n’est pas une adresse de proxy. Exemple : http://proxy:3128.";
            return null;
        }
        if (uri.Scheme is not ("http" or "https" or "socks4" or "socks4a" or "socks5"))
        {
            problem = "Le proxy doit commencer par http://, https:// ou socks5://.";
            return null;
        }
        if (uri.AbsolutePath is not ("/" or "") || uri.Query.Length > 0 || uri.UserInfo.Length > 0)
        {
            problem = "Indiquez seulement l’hôte et le port du proxy. L’identifiant et le mot de passe ont leurs propres champs.";
            return null;
        }
        return new Uri($"{uri.Scheme}://{uri.Authority}");
    }

    /// <summary>The bypass list as typed (« a.local; *.interne, 10.0.0.5 »): trimmed entries, separated by ; , or spaces.</summary>
    public static IReadOnlyList<string> BypassList(string? typed) =>
        string.IsNullOrWhiteSpace(typed)
            ? []
            : typed.Split([';', ',', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(entry => entry.ToLowerInvariant())
                .Distinct()
                .Take(64)
                .ToList();

    /// <summary>The sentence the settings page shows for what is in force now. Never names an address.</summary>
    public string Summary()
    {
        var proxy = ProxyMode switch
        {
            NetworkProxyMode.None => "Sans proxy.",
            NetworkProxyMode.Manual => "Proxy personnalisé" + (ProxyUser is not null ? ", avec identifiant." : UseWindowsCredentials ? ", avec votre session Windows." : "."),
            _ => "Proxy de Windows" + (UseWindowsCredentials ? ", avec votre session Windows." : "."),
        };
        var gateway = HasGateway
            ? GatewaySignedIn
                ? " Les fournisseurs d’IA en ligne passent par votre passerelle, avec votre compte."
                : " Les fournisseurs d’IA en ligne passent par votre passerelle."
            : " Les fournisseurs d’IA en ligne sont joints directement.";
        return proxy + gateway;
    }
}

/// <summary>Seals a secret for the Windows session (DPAPI on Windows; tests use a fake).</summary>
public interface INetworkSecretProtector
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
}

/// <summary>The proxy password and the gateway token as stored in shell.json: « dpapi: » then the sealed bytes in base64.</summary>
public static class NetworkSecrets
{
    public const string Prefix = "dpapi:";

    /// <summary>The value to store, or null for an empty secret. Throws when there is no protector (never stored in clear).</summary>
    public static string? Seal(string? secret, INetworkSecretProtector? protector)
    {
        if (string.IsNullOrEmpty(secret)) return null;
        if (protector is null) throw new InvalidOperationException("Ce PC ne peut pas protéger ce secret.");
        return Prefix + Convert.ToBase64String(protector.Protect(System.Text.Encoding.UTF8.GetBytes(secret)));
    }

    /// <summary>The secret, or null when there is none or it cannot be opened (sealed on another PC or account, damaged).</summary>
    public static string? Open(string? stored, INetworkSecretProtector? protector)
    {
        if (protector is null || string.IsNullOrEmpty(stored) || !stored.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        try
        {
            var text = System.Text.Encoding.UTF8.GetString(protector.Unprotect(Convert.FromBase64String(stored[Prefix.Length..])));
            return text.Length == 0 ? null : text;
        }
        // Sealed on another PC or account, damaged, or a protector that refuses: no secret rather than a failure.
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return null;
        }
    }
}
