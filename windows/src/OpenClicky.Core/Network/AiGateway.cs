//
//  AiGateway.cs
//  PleyCompanion (Réseau d'entreprise)
//
//  An AI gateway is a server of the person's own (nginx, LiteLLM…) that relays the requests meant for the online AI
//  providers. When one is set, a request for a known provider host is sent to the gateway instead, under a path prefix
//  that names the provider:
//
//      https://api.anthropic.com/v1/messages  →  https://passerelle.exemple/anthropic/v1/messages
//      wss://api.openai.com/v1/realtime?…      →  wss://passerelle.exemple/openai/v1/realtime?…
//
//  so a single nginx `location /anthropic/ { proxy_pass https://api.anthropic.com/; }` per provider is the whole server
//  side (windows/docs/reseau-entreprise.md). Only the hosts below are rewritten: model downloads, updates and every
//  other request keep their address (they follow the proxy setting). The gateway may hold the real keys itself and
//  replace whatever the PC sends, so a key never has to be on the PC.
//

namespace OpenClicky.Core.Network;

public static class AiGateway
{
    /// <summary>The header carrying the gateway's own access token. Sent to the gateway only; the gateway removes it.</summary>
    public const string TokenHeader = "X-Pley-Gateway-Token";

    /// <summary>Each online AI provider's host, and the path prefix it gets at the gateway.</summary>
    public static IReadOnlyDictionary<string, string> Prefixes { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["api.anthropic.com"] = "anthropic",
        ["api.openai.com"] = "openai",
        ["generativelanguage.googleapis.com"] = "gemini",
        ["openrouter.ai"] = "openrouter",
        ["api.groq.com"] = "groq",
        ["api.mistral.ai"] = "mistral",
        ["api.x.ai"] = "xai",
    };

    /// <summary>
    /// The gateway's base address as typed (« https://passerelle.exemple » or with a path, « http://100.64.0.7:8080/pley »),
    /// without a trailing slash; null with the sentence to show when it can't be used. Plain http is accepted only for an
    /// address that never crosses the internet in clear: this PC, a private network, Tailscale (100.64.0.0/10, *.ts.net),
    /// since the requests carry API keys and the person's questions.
    /// </summary>
    public static Uri? BaseAddress(string? typed, out string? problem)
    {
        problem = null;
        var cleaned = typed?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(cleaned)) return null;
        if (!Uri.TryCreate(cleaned, UriKind.Absolute, out var uri) || uri.Host.Length == 0
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            problem = "L’adresse de la passerelle doit commencer par https:// (ou http:// sur un réseau privé).";
            return null;
        }
        if (uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0)
        {
            problem = "Indiquez seulement l’adresse de la passerelle, sans identifiant ni paramètres.";
            return null;
        }
        if (Prefixes.ContainsKey(uri.Host))
        {
            problem = "Indiquez l’adresse de votre propre serveur, pas celle d’un fournisseur d’IA.";
            return null;
        }
        if (uri.Scheme == Uri.UriSchemeHttp && !StaysPrivate(uri.Host))
        {
            problem = "En http://, les clés et les questions passeraient en clair sur Internet. Utilisez https://, ou une adresse privée ou Tailscale.";
            return null;
        }
        return new Uri(uri.GetLeftPart(UriPartial.Path).TrimEnd('/'));
    }

    /// <summary>Whether `host` is on this PC, a private network or a Tailscale network: plain http stays off the internet.</summary>
    public static bool StaysPrivate(string host)
    {
        var name = host.Trim('[', ']').ToLowerInvariant();
        if (name == "localhost" || name.EndsWith(".ts.net", StringComparison.Ordinal)) return true;
        if (!System.Net.IPAddress.TryParse(name, out var address)) return false;
        if (System.Net.IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv4MappedToIPv6) return StaysPrivate(address.MapToIPv4().ToString());
            var first = address.GetAddressBytes()[0];
            return (first & 0xFE) == 0xFC || address.IsIPv6LinkLocal; // fc00::/7 (ULA, Tailscale's fd7a:…) and fe80::/10
        }
        var b = address.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) // 100.64.0.0/10: Tailscale and other carrier-grade NAT
            || (b[0] == 169 && b[1] == 254);
    }

    /// <summary>Whether `uri` is the gateway itself or below it: same scheme, host and port, and a path under its own.</summary>
    public static bool IsUnder(Uri uri, Uri? gateway)
    {
        if (gateway is null || !uri.IsAbsoluteUri) return false;
        if (!string.Equals(uri.Scheme, gateway.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.IdnHost, gateway.IdnHost, StringComparison.OrdinalIgnoreCase)
            || uri.Port != gateway.Port) return false;
        var basePath = gateway.AbsolutePath.TrimEnd('/');
        return basePath.Length == 0
            || uri.AbsolutePath.Equals(basePath, StringComparison.Ordinal)
            || uri.AbsolutePath.StartsWith(basePath + "/", StringComparison.Ordinal);
    }

    /// <summary>Whether a request for `uri` goes to the gateway: an online AI provider's host, over https or wss.</summary>
    public static bool IsProviderRequest(Uri uri) =>
        uri.IsAbsoluteUri && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == "wss") && Prefixes.ContainsKey(uri.Host);

    /// <summary>
    /// The address `uri` is sent to with `gateway` set: the gateway, the provider's prefix, then the original path and query.
    /// Null when the request is not for an online AI provider (it keeps its address). A websocket keeps a websocket scheme
    /// (wss, or ws for a private http gateway).
    /// </summary>
    public static Uri? Rewrite(Uri uri, Uri? gateway)
    {
        if (gateway is null || !IsProviderRequest(uri)) return null;
        var prefix = Prefixes[uri.Host];
        var scheme = uri.Scheme == "wss"
            ? (gateway.Scheme == Uri.UriSchemeHttps ? "wss" : "ws")
            : gateway.Scheme;
        // Built as text: UriBuilder would escape the « % » of an already escaped path or query a second time.
        var authority = gateway.Authority; // the port only when it is not the scheme's own (https and wss share 443)
        var basePath = gateway.GetComponents(UriComponents.Path, UriFormat.UriEscaped).Trim('/');
        var path = (basePath.Length > 0 ? "/" + basePath : "") + "/" + prefix + uri.GetComponents(UriComponents.Path | UriComponents.KeepDelimiter, UriFormat.UriEscaped);
        return new Uri($"{scheme}://{authority}{path}{uri.GetComponents(UriComponents.Query | UriComponents.KeepDelimiter, UriFormat.UriEscaped)}");
    }
}
