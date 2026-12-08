//
//  GatewaySignIn.cs
//  PleyCompanion (Réseau d'entreprise)
//
//  « Se connecter à mon serveur »: the person signs in to their own server in their browser, with the server's usual
//  page (password, second factor), and the AI gateway's access token comes back to the app by itself. Standard OAuth 2.0
//  for a native app, so any server can offer it without anything named in this public code:
//
//    - discovery (RFC 8414): {passerelle}/.well-known/oauth-authorization-server;
//    - authorization code with PKCE S256 (RFC 7636), public client `pleycompanion`, scope `pley.gateway`;
//    - redirect to this PC's loopback, http://127.0.0.1:{random port}/callback (RFC 8252, LoopbackCallback);
//    - refresh token, and revocation on sign-out when the server offers it (RFC 7009).
//
//  The password never goes through PleyCompanion. The access token is then sent like the token typed by hand, in
//  X-Pley-Gateway-Token, to the gateway only. The contract the server keeps is in windows/docs/reseau-entreprise.md.
//  This file holds the protocol's rules and messages; GatewaySession keeps the session in shell.json.
//

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OpenClicky.Core.Network;

/// <summary>What the server announces at its discovery address, checked.</summary>
public sealed record GatewayAuthorizationServer
{
    public string? Issuer { get; init; }
    public required Uri AuthorizationEndpoint { get; init; }
    public required Uri TokenEndpoint { get; init; }
    public Uri? RevocationEndpoint { get; init; }

    /// <summary>The server puts its issuer in the callback (RFC 9207): the app then checks it.</summary>
    public bool IssuerInCallback { get; init; }
}

/// <summary>The tokens the server gave. Values only: never logged.</summary>
public sealed record GatewayTokens(string AccessToken, string? RefreshToken, DateTimeOffset? ExpiresAt);

/// <summary>A PKCE pair: the secret kept by the app and the challenge sent through the browser.</summary>
public sealed record GatewayPkce(string Verifier, string Challenge);

/// <summary>A refusal from the server's token address (an OAuth error code), or an answer that does not read.</summary>
public sealed class GatewaySignInException(string message, string? oauthError = null, bool sessionEnded = false) : Exception(message)
{
    /// <summary>The OAuth error code (« invalid_grant »…), checked to be plain ASCII; null for a network or format failure.</summary>
    public string? OAuthError { get; } = oauthError;

    /// <summary>The server no longer accepts this session (refresh token refused): sign in again.</summary>
    public bool SessionEnded { get; } = sessionEnded;
}

public static class GatewaySignIn
{
    public const string ClientId = "pleycompanion";
    public const string Scope = "pley.gateway";
    public const string CallbackPath = "/callback";
    public const string WellKnownPath = ".well-known/oauth-authorization-server";

    /// <summary>Marks a request of the sign-in itself: AiGatewayHandler sends it as is, without the gateway's token.</summary>
    public static readonly HttpRequestOptionsKey<bool> SignInRequest = new("PleyGatewaySignIn");

    private const int MaxAnswerBytes = 64 * 1024;
    private const int MaxTokenLength = 8 * 1024;

    // MARK: discovery

    /// <summary>
    /// Where the server's description is looked for, in this order: under the gateway (the contract), then the RFC 8414
    /// form for an issuer with a path, then the server's root. The first that answers wins.
    /// </summary>
    public static IReadOnlyList<Uri> DiscoveryUrls(Uri gateway)
    {
        var origin = gateway.GetLeftPart(UriPartial.Authority);
        var path = gateway.AbsolutePath.Trim('/');
        var urls = new List<Uri> { new($"{gateway.AbsoluteUri.TrimEnd('/')}/{WellKnownPath}") };
        if (path.Length > 0)
        {
            urls.Add(new Uri($"{origin}/{WellKnownPath}/{path}"));
            urls.Add(new Uri($"{origin}/{WellKnownPath}"));
        }
        return urls.DistinctBy(url => url.AbsoluteUri).ToList();
    }

    /// <summary>
    /// The server's description read from its JSON, or null with the sentence to show. The addresses must be https
    /// (plain http only on this PC, a private network or Tailscale, like the gateway), the code flow and PKCE S256
    /// must be offered when the server lists what it offers.
    /// </summary>
    public static GatewayAuthorizationServer? ReadMetadata(string json, out string? problem)
    {
        problem = null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
            var authorization = Endpoint(root, "authorization_endpoint");
            var token = Endpoint(root, "token_endpoint");
            if (authorization is null || token is null)
            {
                problem = "Le serveur ne propose pas la connexion par navigateur. Utilisez un jeton d’accès.";
                return null;
            }
            if (!Lists(root, "response_types_supported", "code")
                || !Lists(root, "grant_types_supported", "authorization_code")
                || !Lists(root, "code_challenge_methods_supported", "S256"))
            {
                problem = "Le serveur propose une connexion que PleyCompanion ne sait pas utiliser (code d’autorisation avec PKCE S256 attendu).";
                return null;
            }
            return new GatewayAuthorizationServer
            {
                Issuer = root.TryGetProperty("issuer", out var issuer) && issuer.ValueKind == JsonValueKind.String ? issuer.GetString() : null,
                AuthorizationEndpoint = authorization,
                TokenEndpoint = token,
                RevocationEndpoint = Endpoint(root, "revocation_endpoint"),
                IssuerInCallback = root.TryGetProperty("authorization_response_iss_parameter_supported", out var iss) && iss.ValueKind == JsonValueKind.True,
            };
        }
        catch (JsonException)
        {
            problem = "Le serveur a répondu, mais sa description de connexion ne se lit pas.";
            return null;
        }
    }

    /// <summary>An address the app may send a code, a token or the person to: https, or plain http that stays off the internet.</summary>
    public static bool IsAcceptableEndpoint(Uri uri) =>
        uri.IsAbsoluteUri && uri.Host.Length > 0 && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && AiGateway.StaysPrivate(uri.Host));

    private static Uri? Endpoint(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var uri) && IsAcceptableEndpoint(uri)
            ? uri
            : null;

    /// <summary>True when the list is absent (nothing announced) or names `wanted`.</summary>
    private static bool Lists(JsonElement root, string name, string wanted)
    {
        if (!root.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return true;
        return list.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && item.GetString() == wanted);
    }

    /// <summary>The server's description, from the first discovery address that answers. Throws a GatewaySignInException with the sentence to show.</summary>
    public static async Task<GatewayAuthorizationServer> DiscoverAsync(Uri gateway, HttpMessageInvoker client, CancellationToken cancellationToken)
    {
        string? lastProblem = null;
        foreach (var url in DiscoveryUrls(gateway))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Options.Set(SignInRequest, true);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await Send(client, request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) continue;
            if (!response.IsSuccessStatusCode)
            {
                lastProblem = $"Le serveur a répondu {(int)response.StatusCode} à la demande de connexion.";
                continue;
            }
            var json = await ReadLimitedAsync(response, cancellationToken).ConfigureAwait(false);
            if (ReadMetadata(json, out var problem) is { } server) return server;
            lastProblem = problem;
        }
        throw new GatewaySignInException(lastProblem ?? "Le serveur ne propose pas la connexion par navigateur. Utilisez un jeton d’accès.");
    }

    // MARK: the browser step

    /// <summary>A new PKCE pair: 48 random bytes as the verifier (64 characters), its SHA-256 as the challenge.</summary>
    public static GatewayPkce CreatePkce()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        return new GatewayPkce(verifier, Challenge(verifier));
    }

    public static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    /// <summary>A random value tying the browser's answer to this sign-in (CSRF protection).</summary>
    public static string CreateState() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The page the browser opens: the server's own sign-in page, with what it needs to send the person back here.</summary>
    public static Uri AuthorizationUrl(GatewayAuthorizationServer server, Uri redirectUri, string state, GatewayPkce pkce)
    {
        var parameters = new[]
        {
            ("response_type", "code"),
            ("client_id", ClientId),
            ("redirect_uri", redirectUri.AbsoluteUri),
            ("scope", Scope),
            ("state", state),
            ("code_challenge", pkce.Challenge),
            ("code_challenge_method", "S256"),
        };
        var query = string.Join('&', parameters.Select(pair => $"{pair.Item1}={Uri.EscapeDataString(pair.Item2)}"));
        var endpoint = server.AuthorizationEndpoint.AbsoluteUri;
        return new Uri(endpoint + (server.AuthorizationEndpoint.Query.Length > 0 ? "&" : "?") + query);
    }

    /// <summary>What the browser brought back to the callback address.</summary>
    public sealed record Callback(string? Code, string? Problem)
    {
        public bool Succeeded => Code is not null;
    }

    /// <summary>
    /// Reads the callback's query. Null when it is not the answer to this sign-in (another state, or none): the app
    /// keeps waiting, so a stray page cannot end the sign-in. Otherwise the code, or the sentence to show.
    /// </summary>
    public static Callback? ReadCallback(string query, string expectedState, GatewayAuthorizationServer server)
    {
        var values = ParseQuery(query);
        if (!values.TryGetValue("state", out var state) || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(expectedState)))
            return null;
        // RFC 9207: an answer from another server than the one asked is refused (mix-up attack).
        if (values.TryGetValue("iss", out var issuer) ? server.Issuer is not null && issuer != server.Issuer : server.IssuerInCallback)
            return new Callback(null, "La réponse ne vient pas du serveur attendu. Connexion annulée.");
        if (values.TryGetValue("error", out var error))
        {
            return new Callback(null, SafeCode(error) switch
            {
                "access_denied" => "Connexion refusée ou annulée sur le serveur.",
                "unauthorized_client" or "invalid_scope" or "invalid_request" or "unsupported_response_type" or "invalid_client" or "invalid_redirect_uri" =>
                    $"Le serveur n’accepte pas encore PleyCompanion ({SafeCode(error)}). Voyez avec la personne qui gère le serveur.",
                { } other => $"Le serveur a refusé la connexion ({other}).",
                null => "Le serveur a refusé la connexion.",
            });
        }
        return values.TryGetValue("code", out var code) && code.Length > 0 && code.Length <= MaxTokenLength
            ? new Callback(code, null)
            : new Callback(null, "Le serveur n’a pas renvoyé de code de connexion.");
    }

    /// <summary>An OAuth error code, kept only when it is the short ASCII word the standard allows (never shown otherwise).</summary>
    public static string? SafeCode(string? error) =>
        error is { Length: > 0 and <= 64 } && error.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') ? error : null;

    public static Dictionary<string, string> ParseQuery(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = part.IndexOf('=');
            var name = Decode(equals < 0 ? part : part[..equals]);
            var value = equals < 0 ? "" : Decode(part[(equals + 1)..]);
            values.TryAdd(name, value); // a repeated parameter keeps its first value
        }
        return values;

        static string Decode(string text)
        {
            try { return Uri.UnescapeDataString(text.Replace('+', ' ')); }
            catch (UriFormatException) { return text; }
        }
    }

    // MARK: the token address

    /// <summary>Trades the browser's code for the tokens.</summary>
    public static Task<GatewayTokens> ExchangeCodeAsync(GatewayAuthorizationServer server, string code, GatewayPkce pkce, Uri redirectUri,
                                                       HttpMessageInvoker client, DateTimeOffset now, CancellationToken cancellationToken) =>
        TokenRequestAsync(server, [
            new("grant_type", "authorization_code"),
            new("code", code),
            new("redirect_uri", redirectUri.AbsoluteUri),
            new("client_id", ClientId),
            new("code_verifier", pkce.Verifier),
        ], previousRefreshToken: null, client, now, cancellationToken);

    /// <summary>A new access token from the refresh token. A refresh token the server did not replace is kept.</summary>
    public static Task<GatewayTokens> RefreshAsync(GatewayAuthorizationServer server, string refreshToken, HttpMessageInvoker client,
                                                   DateTimeOffset now, CancellationToken cancellationToken) =>
        TokenRequestAsync(server, [
            new("grant_type", "refresh_token"),
            new("refresh_token", refreshToken),
            new("client_id", ClientId),
        ], refreshToken, client, now, cancellationToken);

    private static async Task<GatewayTokens> TokenRequestAsync(GatewayAuthorizationServer server, KeyValuePair<string, string>[] form,
                                                               string? previousRefreshToken, HttpMessageInvoker client, DateTimeOffset now,
                                                               CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, server.TokenEndpoint) { Content = new FormUrlEncodedContent(form) };
        request.Options.Set(SignInRequest, true);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response = await Send(client, request, cancellationToken).ConfigureAwait(false);
        var body = await ReadLimitedAsync(response, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var error = SafeCode(ReadString(body, "error"));
            // RFC 6749 5.2: invalid_grant is the refresh token (or the code) no longer accepted: the session is over.
            var ended = error is "invalid_grant" or "invalid_client" or "unauthorized_client";
            throw new GatewaySignInException(error is null
                ? $"Le serveur a répondu {(int)response.StatusCode} à la demande de jeton."
                : $"Le serveur a refusé la demande de jeton ({error}).", error, ended);
        }
        return ReadTokens(body, previousRefreshToken, now);
    }

    /// <summary>
    /// The tokens in a token answer. The access token must be a Bearer token made of visible ASCII characters only (it
    /// goes in a header); a lifetime outside a minute to a year is ignored rather than trusted.
    /// </summary>
    public static GatewayTokens ReadTokens(string json, string? previousRefreshToken, DateTimeOffset now)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var access = ReadString(root, "access_token");
            if (!IsHeaderSafe(access)) throw new GatewaySignInException("Le serveur n’a pas renvoyé de jeton utilisable.");
            var type = ReadString(root, "token_type");
            if (type is not null && !type.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
                throw new GatewaySignInException("Le serveur a renvoyé un type de jeton que PleyCompanion ne sait pas utiliser.");
            var refresh = ReadString(root, "refresh_token");
            if (refresh is not null && !IsHeaderSafe(refresh)) refresh = null;
            DateTimeOffset? expires = null;
            if (root.TryGetProperty("expires_in", out var lifetime))
            {
                double seconds = lifetime.ValueKind switch
                {
                    JsonValueKind.Number when lifetime.TryGetDouble(out var number) => number,
                    JsonValueKind.String when double.TryParse(lifetime.GetString(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var number) => number,
                    _ => 0,
                };
                if (seconds >= 60 && seconds <= 366 * 24 * 3600) expires = now.AddSeconds(seconds);
            }
            return new GatewayTokens(access!, refresh ?? previousRefreshToken, expires);
        }
        catch (JsonException)
        {
            throw new GatewaySignInException("La réponse du serveur ne se lit pas.");
        }
    }

    /// <summary>Visible ASCII only, at most 8 Kio: safe to put in a header, never a line break.</summary>
    public static bool IsHeaderSafe(string? token) =>
        token is { Length: > 0 and <= MaxTokenLength } && token.All(c => c >= '!' && c <= '~');

    /// <summary>Asks the server to forget the session (RFC 7009). Best effort: a failure is ignored, the app forgets it anyway.</summary>
    public static async Task RevokeAsync(GatewayAuthorizationServer server, string token, bool isRefreshToken, HttpMessageInvoker client,
                                         CancellationToken cancellationToken)
    {
        if (server.RevocationEndpoint is null) return;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, server.RevocationEndpoint)
            {
                Content = new FormUrlEncodedContent([
                    new("token", token),
                    new("token_type_hint", isRefreshToken ? "refresh_token" : "access_token"),
                    new("client_id", ClientId),
                ]),
            };
            request.Options.Set(SignInRequest, true);
            using var _ = await Send(client, request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
        {
            // The server is unreachable: the session is forgotten on this PC all the same.
        }
    }

    // MARK: helpers

    private static async Task<HttpResponseMessage> Send(HttpMessageInvoker client, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GatewaySignInException("Le serveur ne répond pas. Vérifiez l’adresse et réessayez.");
        }
        catch (HttpRequestException error)
        {
            throw new GatewaySignInException(error.InnerException is System.Security.Authentication.AuthenticationException
                ? "Connexion sécurisée refusée : le certificat https du serveur n’est pas reconnu par Windows."
                : "Impossible de joindre le serveur. Vérifiez l’adresse et votre connexion.");
        }
    }

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > MaxAnswerBytes) throw new GatewaySignInException("La réponse du serveur est trop longue.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[MaxAnswerBytes + 1];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false)) > 0)
            total += read;
        if (total > MaxAnswerBytes) throw new GatewaySignInException("La réponse du serveur est trop longue.");
        return Encoding.UTF8.GetString(buffer, 0, total);
    }

    private static string? ReadString(string json, string name)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return ReadString(document.RootElement, name);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
