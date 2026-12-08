//
//  GatewaySession.cs
//  PleyCompanion (Réseau d'entreprise)
//
//  The sign-in to the person's own server (« Se connecter à mon serveur », GatewaySignIn) kept in shell.json: the address
//  it belongs to, the access and refresh tokens sealed for this Windows session (DPAPI), and the access token's expiry.
//  The access token then replaces the token typed by hand, for this gateway only; signing out brings that one back.
//
//  The access token is renewed a minute before it expires, by the first request that needs it (AiGatewayHandler, the
//  speech websockets), one renewal at a time. A server that no longer accepts the refresh token ends the session: the
//  settings page then asks to sign in again. Nothing here logs a token, an address or an account.
//

using System.Globalization;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Network;

/// <summary>The sign-in stored in shell.json for one gateway, opened. Values only: never logged.</summary>
public sealed record GatewaySessionState(string? AccessToken, string? RefreshToken, DateTimeOffset? ExpiresAt)
{
    /// <summary>
    /// The session stored for `gateway`, or null when there is none for it (none at all, or one opened for another address:
    /// its tokens never go to a server they were not given by).
    /// </summary>
    public static GatewaySessionState? Read(OpenClickyShellSettings shell, Uri gateway, INetworkSecretProtector? protector)
    {
        if (AiGateway.BaseAddress(shell.AiGatewaySignInUrl, out _) is not { } signedIn
            || !string.Equals(signedIn.AbsoluteUri, gateway.AbsoluteUri, StringComparison.Ordinal))
            return null;
        var access = NetworkSecrets.Open(shell.AiGatewayAccessToken, protector);
        var refresh = NetworkSecrets.Open(shell.AiGatewayRefreshToken, protector);
        DateTimeOffset? expires = DateTimeOffset.TryParse(shell.AiGatewayAccessTokenExpiresAt, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;
        return new GatewaySessionState(GatewaySignIn.IsHeaderSafe(access) ? access : null, GatewaySignIn.IsHeaderSafe(refresh) ? refresh : null, expires);
    }
}

/// <summary>The result of a sign-in or a sign-out: whether it worked, and the sentence to show.</summary>
public sealed record GatewaySignInResult(bool Succeeded, string Message);

public sealed class GatewaySession
{
    /// <summary>How long before its expiry an access token is renewed.</summary>
    public static readonly TimeSpan RenewAhead = TimeSpan.FromMinutes(1);

    /// <summary>How long the browser step may last before the sign-in gives up.</summary>
    public static readonly TimeSpan BrowserTimeout = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(30);

    private readonly Func<OpenClickyShellSettings> read;
    private readonly Action<Action<OpenClickyShellSettings>> update;
    private readonly Func<INetworkSecretProtector?> protector;
    private readonly Func<HttpMessageInvoker> client;
    private readonly TimeProvider time;
    private readonly SemaphoreSlim renewing = new(1, 1);
    private readonly object cacheLock = new();
    private (string Gateway, GatewayAuthorizationServer Server)? discovered;
    private long retryNotBeforeTicks; // UTC ticks, read and written atomically

    public GatewaySession(Func<OpenClickyShellSettings> read, Action<Action<OpenClickyShellSettings>> update,
                          Func<INetworkSecretProtector?> protector, Func<HttpMessageInvoker> client, TimeProvider? time = null)
    {
        this.read = read;
        this.update = update;
        this.protector = protector;
        this.client = client;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>The app's session: shell.json, the DPAPI protector NetworkRouting holds, and the shared client.</summary>
    public static GatewaySession Shared { get; } = new(
        () => OpenClickyConfiguration.Settings,
        OpenClickyConfiguration.Update,
        () => NetworkRouting.Protector,
        () => HttpClients.Shared);

    private DateTimeOffset Now => time.GetUtcNow();

    private bool WaitingAfterFailure => Now.UtcTicks < Interlocked.Read(ref retryNotBeforeTicks);

    /// <summary>The session stored for the gateway in shell.json now, or null.</summary>
    public GatewaySessionState? Current()
    {
        var shell = read();
        return AiGateway.BaseAddress(shell.AiGatewayUrl, out _) is { } gateway ? GatewaySessionState.Read(shell, gateway, protector()) : null;
    }

    // MARK: signing in

    /// <summary>
    /// Signs in to `gateway` in the browser: finds the server's sign-in addresses, opens its page with `openBrowser`,
    /// waits for the person to come back (at most five minutes), trades the code for the tokens, then saves the gateway's
    /// address and the session together. Nothing is saved when it fails or is cancelled.
    /// </summary>
    public async Task<GatewaySignInResult> SignInAsync(Uri gateway, Func<Uri, bool> openBrowser, CancellationToken cancellationToken)
    {
        if (protector() is null) return new GatewaySignInResult(false, "Ce PC ne peut pas protéger le jeton de connexion.");
        try
        {
            var server = await DiscoverAsync(gateway, cancellationToken, fresh: true).ConfigureAwait(false);
            using var callback = LoopbackCallback.Start();
            var state = GatewaySignIn.CreateState();
            var pkce = GatewaySignIn.CreatePkce();
            var page = GatewaySignIn.AuthorizationUrl(server, callback.RedirectUri, state, pkce);
            if (!openBrowser(page)) return new GatewaySignInResult(false, "Le navigateur ne s’est pas ouvert. Réessayez.");

            GatewaySignIn.Callback? answer = null;
            using (var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                wait.CancelAfter(BrowserTimeout);
                try
                {
                    await callback.WaitAsync(query =>
                    {
                        if (GatewaySignIn.ReadCallback(query, state, server) is not { } read) return null;
                        answer = read;
                        return new LoopbackCallback.Answer(true, read.Succeeded, read.Succeeded
                            ? "Vous êtes connecté. Vous pouvez fermer cet onglet et revenir à PleyCompanion."
                            : read.Problem + " Revenez à PleyCompanion pour réessayer.");
                    }, wait.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return new GatewaySignInResult(false, "Connexion abandonnée : le navigateur n’a pas répondu en cinq minutes.");
                }
            }
            if (answer is not { Code: { } code }) return new GatewaySignInResult(false, answer?.Problem ?? "Connexion non aboutie.");

            using var limit = Limit(cancellationToken);
            var tokens = await GatewaySignIn.ExchangeCodeAsync(server, code, pkce, callback.RedirectUri, client(), Now, limit.Token).ConfigureAwait(false);
            Save(gateway, tokens, setGateway: true);
            return new GatewaySignInResult(true, tokens.RefreshToken is null
                ? "Connecté à votre serveur. Reconnectez-vous quand la session expirera."
                : "Connecté à votre serveur. La session se renouvelle toute seule.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new GatewaySignInResult(false, "Connexion annulée.");
        }
        catch (GatewaySignInException error)
        {
            return new GatewaySignInResult(false, error.Message);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Write($"passerelle : connexion impossible ({error.GetType().Name})");
            return new GatewaySignInResult(false, "La connexion n’a pas pu se faire. Réessayez.");
        }
    }

    /// <summary>Forgets the session on this PC, after asking the server to revoke it when it offers that. The token typed by hand applies again.</summary>
    public async Task<GatewaySignInResult> SignOutAsync(CancellationToken cancellationToken = default)
    {
        // Revue Codex : one lock with the renewals, so a renewal under way can never write the session back after this.
        await renewing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await SignOutLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            renewing.Release();
        }
    }

    private async Task<GatewaySignInResult> SignOutLockedAsync(CancellationToken cancellationToken)
    {
        var shell = read();
        var gateway = AiGateway.BaseAddress(shell.AiGatewaySignInUrl, out _);
        var session = gateway is null ? null : GatewaySessionState.Read(shell, gateway, protector());
        if (gateway is not null && (session?.RefreshToken ?? session?.AccessToken) is { } token)
        {
            try
            {
                using var limit = Limit(cancellationToken);
                var server = await DiscoverAsync(gateway, limit.Token).ConfigureAwait(false);
                await GatewaySignIn.RevokeAsync(server, token, session!.RefreshToken is not null, client(), limit.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
            {
                // Unreachable server: the session is forgotten here all the same, and expires there.
            }
        }
        Forget(keepAddress: false);
        return new GatewaySignInResult(true, "Déconnecté. Le jeton saisi à la main, s’il y en a un, s’applique de nouveau.");
    }

    // MARK: renewing

    /// <summary>Whether the session for the gateway in force needs a new access token now (expiring within a minute, or gone).</summary>
    public bool NeedsRenewal()
    {
        if (Current() is not { RefreshToken: not null } session) return false;
        return session.AccessToken is null || session.ExpiresAt is { } expires && expires - RenewAhead <= Now;
    }

    /// <summary>
    /// Renews the access token when it expires within a minute. Called before a request to the gateway; cheap when there
    /// is nothing to do. Never throws: a failure leaves the current token, and waits 30 s before trying again.
    /// </summary>
    public async Task EnsureFreshAsync(CancellationToken cancellationToken = default)
    {
        if (WaitingAfterFailure || !NeedsRenewal()) return;
        await RenewAsync(rejectedToken: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The gateway refused `rejectedToken` (401): renews it once, unless another request already did.</summary>
    public async Task RenewAfterRejectionAsync(string rejectedToken, CancellationToken cancellationToken = default)
    {
        if (Current() is not { RefreshToken: not null } session || session.AccessToken != rejectedToken || WaitingAfterFailure) return;
        await RenewAsync(rejectedToken, cancellationToken).ConfigureAwait(false);
    }

    private async Task RenewAsync(string? rejectedToken, CancellationToken cancellationToken)
    {
        string? usedRefresh = null; // the sealed refresh token as stored: the session this renewal belongs to
        try
        {
            await renewing.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        try
        {
            // Another request may have renewed it while this one waited, or failed just now (Revue Codex : the 30 s pause
            // holds for the requests that were already waiting too).
            if (WaitingAfterFailure) return;
            var shell = read();
            if (AiGateway.BaseAddress(shell.AiGatewayUrl, out _) is not { } gateway
                || GatewaySessionState.Read(shell, gateway, protector()) is not { RefreshToken: { } refreshToken } session)
                return;
            var stillNeeded = rejectedToken is not null
                ? session.AccessToken == rejectedToken
                : session.AccessToken is null || session.ExpiresAt is { } expires && expires - RenewAhead <= Now;
            if (!stillNeeded) return;
            usedRefresh = shell.AiGatewayRefreshToken;

            using var limit = Limit(cancellationToken);
            var server = await DiscoverAsync(gateway, limit.Token).ConfigureAwait(false);
            var tokens = await GatewaySignIn.RefreshAsync(server, refreshToken, client(), Now, limit.Token).ConfigureAwait(false);
            Save(gateway, tokens, setGateway: false, replacing: shell.AiGatewayRefreshToken);
            Interlocked.Exchange(ref retryNotBeforeTicks, 0);
        }
        catch (GatewaySignInException error) when (error.SessionEnded)
        {
            // The server no longer accepts this session: forget its tokens, keep the address so the page asks to sign in again.
            AppLog.Write("passerelle : session expirée, reconnexion nécessaire");
            Forget(keepAddress: true, replacing: usedRefresh);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Unreachable server, cancelled request: keep the token, try again a little later.
            Interlocked.Exchange(ref retryNotBeforeTicks, (Now + RetryAfterFailure).UtcTicks);
            if (error is not OperationCanceledException) AppLog.Write($"passerelle : renouvellement reporté ({error.GetType().Name})");
        }
        finally
        {
            renewing.Release();
        }
    }

    // MARK: helpers

    private async Task<GatewayAuthorizationServer> DiscoverAsync(Uri gateway, CancellationToken cancellationToken, bool fresh = false)
    {
        lock (cacheLock)
        {
            if (!fresh && discovered is { } known && known.Gateway == gateway.AbsoluteUri) return known.Server;
        }
        using var limit = Limit(cancellationToken);
        var server = await GatewaySignIn.DiscoverAsync(gateway, client(), limit.Token).ConfigureAwait(false);
        lock (cacheLock) discovered = (gateway.AbsoluteUri, server);
        return server;
    }

    private static CancellationTokenSource Limit(CancellationToken cancellationToken)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(RequestTimeout);
        return limit;
    }

    /// <summary>
    /// Writes the session. With `replacing` (a renewal), only when shell.json still holds that session: a sign-out, a new
    /// sign-in or another address in the meantime wins, and the renewed tokens are dropped.
    /// </summary>
    private void Save(Uri gateway, GatewayTokens tokens, bool setGateway, string? replacing = null)
    {
        var sealer = protector() ?? throw new GatewaySignInException("Ce PC ne peut pas protéger le jeton de connexion.");
        var access = NetworkSecrets.Seal(tokens.AccessToken, sealer);
        var refresh = NetworkSecrets.Seal(tokens.RefreshToken, sealer);
        var address = gateway.AbsoluteUri.TrimEnd('/');
        update(stored =>
        {
            if (replacing is not null && (stored.AiGatewayRefreshToken != replacing || stored.AiGatewaySignInUrl is null)) return;
            if (setGateway) stored.AiGatewayUrl = address;
            stored.AiGatewaySignInUrl = address;
            stored.AiGatewayAccessToken = access;
            stored.AiGatewayRefreshToken = refresh;
            stored.AiGatewayAccessTokenExpiresAt = tokens.ExpiresAt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        });
    }

    private void Forget(bool keepAddress, string? replacing = null)
    {
        update(stored =>
        {
            if (replacing is not null && stored.AiGatewayRefreshToken != replacing) return;
            if (!keepAddress) stored.AiGatewaySignInUrl = null;
            stored.AiGatewayAccessToken = null;
            stored.AiGatewayRefreshToken = null;
            stored.AiGatewayAccessTokenExpiresAt = null;
        });
    }

    /// <summary>Forgets a session opened for another address than `gateway` (the person typed a new one): its tokens are of no use there.</summary>
    public static void ForgetOtherGateway(OpenClickyShellSettings stored, Uri? gateway)
    {
        if (stored.AiGatewaySignInUrl is null) return;
        var signedIn = AiGateway.BaseAddress(stored.AiGatewaySignInUrl, out _);
        if (gateway is not null && signedIn is not null && signedIn.AbsoluteUri == gateway.AbsoluteUri) return;
        stored.AiGatewaySignInUrl = null;
        stored.AiGatewayAccessToken = null;
        stored.AiGatewayRefreshToken = null;
        stored.AiGatewayAccessTokenExpiresAt = null;
    }
}
