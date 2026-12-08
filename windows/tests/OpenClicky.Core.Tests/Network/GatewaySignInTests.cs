// « Se connecter à mon serveur »: discovery, PKCE, the browser's answer on the loopback, the tokens, their renewal and the
// sign-out, against a fake server (no network: the loopback callback only). Nothing here reads the machine's shell.json.

using System.Net;
using System.Net.Sockets;
using System.Text;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Network;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Tests.Network;

public sealed class GatewaySignInTests
{
    private static readonly Uri Gateway = new("https://passerelle.exemple/pley");

    private const string Metadata = """
        {
          "issuer": "https://passerelle.exemple/pley",
          "authorization_endpoint": "https://passerelle.exemple/connexion/autoriser",
          "token_endpoint": "https://passerelle.exemple/connexion/jeton",
          "revocation_endpoint": "https://passerelle.exemple/connexion/revoquer",
          "response_types_supported": ["code"],
          "grant_types_supported": ["authorization_code", "refresh_token"],
          "code_challenge_methods_supported": ["S256"]
        }
        """;

    private sealed class FakeProtector : INetworkSecretProtector
    {
        public byte[] Protect(byte[] data) => [0x42, .. data.Reverse()];
        public byte[] Unprotect(byte[] data) => data.Length > 0 && data[0] == 0x42
            ? data[1..].Reverse().ToArray()
            : throw new System.Security.Cryptography.CryptographicException("not sealed here");
    }

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>shell.json in memory.</summary>
    private sealed class Store
    {
        public OpenClickyShellSettings Settings { get; private set; } = new();
        public void Update(Action<OpenClickyShellSettings> change)
        {
            var copy = Settings.Clone();
            change(copy);
            Settings = copy;
        }
    }

    /// <summary>A fake server: the discovery document, a token address that hands out numbered tokens, a revocation address.</summary>
    private sealed class FakeServer
    {
        public List<(string Url, string? Token, Dictionary<string, string> Form)> Requests { get; } = [];
        public int Issued;
        public string? RefuseRefreshWith;
        public HttpStatusCode ProviderStatus = HttpStatusCode.OK;
        /// <summary>Holds each renewal until released (to play requests that overlap).</summary>
        public TaskCompletionSource? HoldRefresh;
        public int RefreshAsked;

        public async Task<HttpResponseMessage> Answer(HttpRequestMessage request, CancellationToken _)
        {
            var form = request.Content is null ? [] : GatewaySignIn.ParseQuery(await request.Content.ReadAsStringAsync());
            var token = request.Headers.TryGetValues(AiGateway.TokenHeader, out var values) ? values.Single() : null;
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add((url, token, form));
            if (url == "https://passerelle.exemple/pley/.well-known/oauth-authorization-server") return Json(Metadata);
            if (url == "https://passerelle.exemple/connexion/jeton")
            {
                if (form["grant_type"] == "refresh_token")
                {
                    Interlocked.Increment(ref RefreshAsked);
                    if (HoldRefresh is { } hold) await hold.Task;
                }
                if (form["grant_type"] == "refresh_token" && RefuseRefreshWith is { } error)
                    return Json($$"""{"error":"{{error}}"}""", HttpStatusCode.BadRequest);
                Issued++;
                return Json($$"""{"access_token":"acces-{{Issued}}","token_type":"Bearer","expires_in":3600,"refresh_token":"renouv-{{Issued}}"}""");
            }
            if (url == "https://passerelle.exemple/connexion/revoquer") return new HttpResponseMessage(HttpStatusCode.OK);
            return new HttpResponseMessage(ProviderStatus);
        }

        private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private static (GatewaySession Session, Store Store, FakeServer Server, FakeTime Time, HttpClient Client) Setup()
    {
        var store = new Store();
        var server = new FakeServer();
        var time = new FakeTime(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        var protector = new FakeProtector();
        // The sign-in's own requests go through the gateway handler as in the app (they must come out without its token).
        var client = new HttpClient(new AiGatewayHandler(new DelegatingTestHandler(server.Answer), () => NetworkSettings.FromShell(store.Settings, protector)));
        var session = new GatewaySession(() => store.Settings, store.Update, () => protector, () => client, time);
        return (session, store, server, time, client);
    }

    /// <summary>Plays the browser: follows the sign-in page to the loopback callback with the code (or what `answer` says).</summary>
    private static Func<Uri, bool> Browser(Func<Dictionary<string, string>, string> answer, List<string>? pages = null) => page =>
    {
        var query = GatewaySignIn.ParseQuery(page.Query);
        _ = Task.Run(async () =>
        {
            using var loopback = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            var target = $"{query["redirect_uri"]}?{answer(query)}";
            var html = await loopback.GetStringAsync(target);
            pages?.Add(html);
        });
        return true;
    };

    // MARK: protocol rules

    [Fact]
    public void DiscoveryLooksUnderTheGatewayFirst()
    {
        Assert.Equal([
            "https://passerelle.exemple/pley/.well-known/oauth-authorization-server",
            "https://passerelle.exemple/.well-known/oauth-authorization-server/pley",
            "https://passerelle.exemple/.well-known/oauth-authorization-server",
        ], GatewaySignIn.DiscoveryUrls(Gateway).Select(url => url.AbsoluteUri));
        Assert.Equal(["https://passerelle.exemple/.well-known/oauth-authorization-server"],
            GatewaySignIn.DiscoveryUrls(new Uri("https://passerelle.exemple/")).Select(url => url.AbsoluteUri));
    }

    [Fact]
    public void TheServerDescriptionIsRead()
    {
        var server = GatewaySignIn.ReadMetadata(Metadata, out var problem);
        Assert.Null(problem);
        Assert.Equal("https://passerelle.exemple/connexion/jeton", server!.TokenEndpoint.AbsoluteUri);
        Assert.Equal("https://passerelle.exemple/connexion/revoquer", server.RevocationEndpoint!.AbsoluteUri);
        Assert.Equal("https://passerelle.exemple/pley", server.Issuer);
    }

    [Theory]
    [InlineData("""{"token_endpoint":"https://s.exemple/t"}""")] // no sign-in page
    [InlineData("""{"authorization_endpoint":"http://s.exemple/a","token_endpoint":"https://s.exemple/t"}""")] // clear text on the internet
    [InlineData("""{"authorization_endpoint":"https://s.exemple/a","token_endpoint":"https://s.exemple/t","code_challenge_methods_supported":["plain"]}""")]
    [InlineData("""{"authorization_endpoint":"javascript:alert(1)","token_endpoint":"https://s.exemple/t"}""")]
    [InlineData("""[1,2]""")]
    [InlineData("""pas du json""")]
    public void AnUnusableDescriptionIsRefusedWithASentence(string json)
    {
        Assert.Null(GatewaySignIn.ReadMetadata(json, out var problem));
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    [Fact]
    public void APrivateHttpServerIsAccepted()
    {
        Assert.NotNull(GatewaySignIn.ReadMetadata("""{"authorization_endpoint":"http://10.0.0.5/a","token_endpoint":"http://10.0.0.5/t"}""", out _));
    }

    [Fact]
    public void ThePkceChallengeIsTheOneOfRfc7636()
    {
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", GatewaySignIn.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
        var pkce = GatewaySignIn.CreatePkce();
        Assert.Equal(64, pkce.Verifier.Length);
        Assert.NotEqual(pkce.Verifier, GatewaySignIn.CreatePkce().Verifier);
    }

    [Fact]
    public void TheSignInPageCarriesEverythingTheServerNeeds()
    {
        var server = GatewaySignIn.ReadMetadata(Metadata.Replace("/connexion/autoriser", "/connexion/autoriser?realm=bureau"), out _)!;
        var url = GatewaySignIn.AuthorizationUrl(server, new Uri("http://127.0.0.1:50123/callback"), "etat", new GatewayPkce("v", "defi"));
        var query = GatewaySignIn.ParseQuery(url.Query);
        Assert.StartsWith("https://passerelle.exemple/connexion/autoriser?realm=bureau&", url.AbsoluteUri);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("pleycompanion", query["client_id"]);
        Assert.Equal("http://127.0.0.1:50123/callback", query["redirect_uri"]);
        Assert.Equal("pley.gateway", query["scope"]);
        Assert.Equal("etat", query["state"]);
        Assert.Equal("defi", query["code_challenge"]);
        Assert.Equal("S256", query["code_challenge_method"]);
    }

    [Fact]
    public void TheBrowserAnswerIsCheckedAgainstThisSignIn()
    {
        var server = GatewaySignIn.ReadMetadata(Metadata, out _)!;
        Assert.Null(GatewaySignIn.ReadCallback("code=abc", "etat", server)); // no state: keep waiting
        Assert.Null(GatewaySignIn.ReadCallback("code=abc&state=autre", "etat", server)); // another sign-in
        Assert.Equal("abc", GatewaySignIn.ReadCallback("code=abc&state=etat", "etat", server)!.Code);
        Assert.Contains("refusée ou annulée", GatewaySignIn.ReadCallback("error=access_denied&state=etat", "etat", server)!.Problem);
        Assert.Contains("ne vient pas du serveur attendu", GatewaySignIn.ReadCallback("code=abc&state=etat&iss=https%3A%2F%2Fautre.exemple", "etat", server)!.Problem);
        var strict = server with { IssuerInCallback = true };
        Assert.Null(GatewaySignIn.ReadCallback("code=abc&state=etat", "etat", strict)!.Code); // the issuer was promised and is missing
        // A server's error text is never shown as is.
        Assert.DoesNotContain("<script>", GatewaySignIn.ReadCallback("error=%3Cscript%3E&state=etat", "etat", server)!.Problem);
    }

    [Fact]
    public void TheTokensAreReadAndChecked()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var tokens = GatewaySignIn.ReadTokens("""{"access_token":"a.b-c","token_type":"bearer","expires_in":"900"}""", "ancien", now);
        Assert.Equal("a.b-c", tokens.AccessToken);
        Assert.Equal("ancien", tokens.RefreshToken); // not replaced: the previous one is kept
        Assert.Equal(now.AddSeconds(900), tokens.ExpiresAt);
        Assert.Null(GatewaySignIn.ReadTokens("""{"access_token":"a","expires_in":5}""", null, now).ExpiresAt); // out of range: ignored
        Assert.Throws<GatewaySignInException>(() => GatewaySignIn.ReadTokens("""{"access_token":"a","token_type":"mac"}""", null, now));
        Assert.Throws<GatewaySignInException>(() => GatewaySignIn.ReadTokens("""{"access_token":"a\r\nX-Autre: 1"}""", null, now));
        Assert.Throws<GatewaySignInException>(() => GatewaySignIn.ReadTokens("""{"token_type":"Bearer"}""", null, now));
    }

    [Theory]
    [InlineData("GET /callback?code=1&state=2 HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n", "/callback?code=1&state=2")]
    [InlineData("POST /callback HTTP/1.1\r\n\r\n", null)]
    [InlineData("GET http://autre/ HTTP/1.1\r\n\r\n", null)]
    [InlineData("GET /callback", null)]
    public void OnlyAPlainGetReachesTheCallback(string head, string? expected)
    {
        Assert.Equal(expected, LoopbackCallback.ParseRequestLine(head));
    }

    [Fact]
    public void TheBrowserPageEscapesItsMessage()
    {
        var page = LoopbackCallback.Page(false, "<b>refus</b>");
        Assert.Contains("&lt;b&gt;refus&lt;/b&gt;", page);
        Assert.Contains("lang=\"fr\"", page);
    }

    // MARK: the loopback

    [Fact]
    public async Task TheLoopbackListensOnThisPcOnlyAndIgnoresStrayRequests()
    {
        using var callback = LoopbackCallback.Start();
        Assert.Equal("127.0.0.1", callback.RedirectUri.Host);
        Assert.Equal("/callback", callback.RedirectUri.AbsolutePath);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var wait = callback.WaitAsync(query => GatewaySignIn.ParseQuery(query).GetValueOrDefault("state") == "bon"
            ? new LoopbackCallback.Answer(true, true, "ok") : null, timeout.Token);

        using var browser = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        var origin = callback.RedirectUri.GetLeftPart(UriPartial.Authority);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(origin + "/favicon.ico")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(callback.RedirectUri + "?state=mauvais")).StatusCode);
        // A connection opened ahead of time that sends nothing does not hold the real answer back.
        using var silent = new TcpClient();
        await silent.ConnectAsync(IPAddress.Loopback, callback.RedirectUri.Port);
        var answer = await browser.GetAsync(callback.RedirectUri + "?state=bon&code=c");
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Contains("Connexion réussie", await answer.Content.ReadAsStringAsync());
        Assert.Equal("state=bon&code=c", await wait);
    }

    // MARK: the session

    [Fact]
    public async Task SigningInSavesTheAddressAndTheSessionSealed()
    {
        var (session, store, server, _, _) = Setup();
        var pages = new List<string>();
        var result = await session.SignInAsync(Gateway, Browser(q => $"code=le-code&state={Uri.EscapeDataString(q["state"])}", pages), CancellationToken.None);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("https://passerelle.exemple/pley", store.Settings.AiGatewayUrl);
        Assert.Equal("https://passerelle.exemple/pley", store.Settings.AiGatewaySignInUrl);
        Assert.StartsWith(NetworkSecrets.Prefix, store.Settings.AiGatewayAccessToken);
        Assert.StartsWith(NetworkSecrets.Prefix, store.Settings.AiGatewayRefreshToken);
        Assert.DoesNotContain("acces-1", store.Settings.Encode()); // never in clear in shell.json
        Assert.Equal("2026-12-08T13:00:00.0000000+00:00", store.Settings.AiGatewayAccessTokenExpiresAt);

        var exchange = server.Requests.Single(request => request.Url.EndsWith("/connexion/jeton"));
        Assert.Equal("authorization_code", exchange.Form["grant_type"]);
        Assert.Equal("le-code", exchange.Form["code"]);
        Assert.Equal("pleycompanion", exchange.Form["client_id"]);
        Assert.StartsWith("http://127.0.0.1:", exchange.Form["redirect_uri"]);
        Assert.Equal(64, exchange.Form["code_verifier"].Length);
        Assert.All(server.Requests, request => Assert.Null(request.Token)); // the sign-in's own requests carry no gateway token

        var settings = NetworkSettings.FromShell(store.Settings, new FakeProtector());
        Assert.True(settings.GatewaySignedIn);
        Assert.Equal("acces-1", settings.GatewayToken);
        Assert.Contains("avec votre compte", settings.Summary());
    }

    [Fact]
    public async Task ARefusedOrForeignAnswerSavesNothing()
    {
        var (session, store, _, _, _) = Setup();
        var refused = await session.SignInAsync(Gateway, Browser(q => $"error=access_denied&state={Uri.EscapeDataString(q["state"])}"), CancellationToken.None);
        Assert.False(refused.Succeeded);
        Assert.Contains("refusée", refused.Message);
        Assert.Null(store.Settings.AiGatewayUrl);
        Assert.Null(store.Settings.AiGatewayAccessToken);

        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var stray = await session.SignInAsync(Gateway, Browser(_ => "code=vol&state=autre"), cancel.Token);
        Assert.False(stray.Succeeded);
        Assert.Contains("annulée", stray.Message);
        Assert.Null(store.Settings.AiGatewayAccessToken);
    }

    [Fact]
    public void ATokenTypedByHandStaysWhenThereIsNoSessionAndTheSessionNeverGoesToAnotherGateway()
    {
        var protector = new FakeProtector();
        var shell = new OpenClickyShellSettings
        {
            AiGatewayUrl = "https://passerelle.exemple/pley",
            AiGatewayToken = NetworkSecrets.Seal("manuel", protector),
        };
        Assert.Equal("manuel", NetworkSettings.FromShell(shell, protector).GatewayToken);
        Assert.False(NetworkSettings.FromShell(shell, protector).GatewaySignedIn);

        shell.AiGatewaySignInUrl = "https://autre.exemple/pley";
        shell.AiGatewayAccessToken = NetworkSecrets.Seal("du-compte", protector);
        Assert.Equal("manuel", NetworkSettings.FromShell(shell, protector).GatewayToken);

        shell.AiGatewaySignInUrl = "https://passerelle.exemple/pley/";
        Assert.Equal("du-compte", NetworkSettings.FromShell(shell, protector).GatewayToken);
        Assert.True(NetworkSettings.FromShell(shell, protector).GatewaySignedIn);

        // Sealed on another PC: no session, the typed token applies, and the page asks to sign in again.
        shell.AiGatewayAccessToken = "dpapi:QUJD";
        var lost = NetworkSettings.FromShell(shell, protector);
        Assert.Equal("manuel", lost.GatewayToken);
        Assert.True(lost.GatewaySessionLost);
    }

    [Fact]
    public void ANewAddressForgetsTheOldSession()
    {
        var shell = new OpenClickyShellSettings { AiGatewaySignInUrl = "https://passerelle.exemple/pley", AiGatewayAccessToken = "dpapi:x", AiGatewayRefreshToken = "dpapi:y" };
        GatewaySession.ForgetOtherGateway(shell, Gateway);
        Assert.NotNull(shell.AiGatewayAccessToken);
        GatewaySession.ForgetOtherGateway(shell, new Uri("https://autre.exemple/pley"));
        Assert.Null(shell.AiGatewaySignInUrl);
        Assert.Null(shell.AiGatewayAccessToken);
        Assert.Null(shell.AiGatewayRefreshToken);
    }

    [Fact]
    public async Task ATokenAboutToExpireIsRenewedBeforeTheRequestThatNeedsIt()
    {
        var (session, store, server, time, _) = Setup();
        await session.SignInAsync(Gateway, Browser(q => $"code=c&state={Uri.EscapeDataString(q["state"])}"), CancellationToken.None);
        var protector = new FakeProtector();
        using var client = new HttpClient(new AiGatewayHandler(new DelegatingTestHandler(server.Answer),
            () => NetworkSettings.FromShell(store.Settings, protector), session));

        (await client.PostAsync("https://api.anthropic.com/v1/messages", new StringContent("{}"))).Dispose();
        Assert.Equal("acces-1", server.Requests.Last().Token); // still valid: no renewal

        time.Now = time.Now.AddMinutes(59.5);
        (await client.PostAsync("https://api.anthropic.com/v1/messages", new StringContent("{}"))).Dispose();
        var renewal = server.Requests.Single(request => request.Form.GetValueOrDefault("grant_type") == "refresh_token");
        Assert.Equal("renouv-1", renewal.Form["refresh_token"]);
        Assert.Null(renewal.Token);
        Assert.Equal("https://passerelle.exemple/pley/anthropic/v1/messages", server.Requests.Last().Url);
        Assert.Equal("acces-2", server.Requests.Last().Token);
        Assert.Equal("acces-2", session.Current()!.AccessToken);
        Assert.Equal("renouv-2", session.Current()!.RefreshToken);
    }

    [Fact]
    public async Task ARefusedTokenIsRenewedOnceForTheNextRequest()
    {
        var (session, store, server, _, _) = Setup();
        await session.SignInAsync(Gateway, Browser(q => $"code=c&state={Uri.EscapeDataString(q["state"])}"), CancellationToken.None);
        var protector = new FakeProtector();
        using var client = new HttpClient(new AiGatewayHandler(new DelegatingTestHandler(server.Answer),
            () => NetworkSettings.FromShell(store.Settings, protector), session));
        server.ProviderStatus = HttpStatusCode.Unauthorized;
        var refused = await client.GetAsync("https://api.openai.com/v1/models");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal("acces-2", session.Current()!.AccessToken);
        server.ProviderStatus = HttpStatusCode.OK;
        (await client.GetAsync("https://api.openai.com/v1/models")).Dispose();
        Assert.Equal("acces-2", server.Requests.Last().Token);
        Assert.Equal(2, server.Issued);
    }

    [Fact]
    public async Task ASessionTheServerNoLongerAcceptsEndsAndAsksToSignInAgain()
    {
        var (session, store, server, time, _) = Setup();
        await session.SignInAsync(Gateway, Browser(q => $"code=c&state={Uri.EscapeDataString(q["state"])}"), CancellationToken.None);
        server.RefuseRefreshWith = "invalid_grant";
        time.Now = time.Now.AddHours(2);
        await session.EnsureFreshAsync();
        Assert.Null(store.Settings.AiGatewayAccessToken);
        Assert.Null(store.Settings.AiGatewayRefreshToken);
        Assert.Equal("https://passerelle.exemple/pley", store.Settings.AiGatewaySignInUrl);
        Assert.True(NetworkSettings.FromShell(store.Settings, new FakeProtector()).GatewaySessionLost);
        Assert.Equal("https://passerelle.exemple/pley", store.Settings.AiGatewayUrl); // the gateway itself stays on
    }

    [Fact]
    public async Task AnUnreachableServerKeepsTheSessionAndWaitsBeforeTryingAgain()
    {
        var (session, store, server, time, _) = Setup();
        await session.SignInAsync(Gateway, Browser(q => $"code=c&state={Uri.EscapeDataString(q["state"])}"), CancellationToken.None);
        server.RefuseRefreshWith = "temporarily_unavailable"; // not an end of session
        time.Now = time.Now.AddHours(2);
        await session.EnsureFreshAsync();
        var tries = server.Requests.Count;
        await session.EnsureFreshAsync(); // within 30 s: not asked again
        Assert.Equal(tries, server.Requests.Count);
        Assert.NotNull(store.Settings.AiGatewayRefreshToken);
    }

    [Fact]
    public async Task RequestsWaitingDuringAFailedRenewalDoNotEachTryAgain()
    {
        // Revue Codex : the 30 s pause also holds for the requests already waiting on the renewal lock.
        var (session, _, server, time, _) = Setup();
        await session.SignInAsync(Gateway, Browser(q => $"code=c&state={Uri.EscapeDataString(q["state"])}"), CancellationToken.None);
        server.RefuseRefreshWith = "temporarily_unavailable";
        server.HoldRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        time.Now = time.Now.AddHours(2);
        var waiting = Enumerable.Range(0, 3).Select(_ => session.EnsureFreshAsync()).ToList();
        while (Volatile.Read(ref server.RefreshAsked) == 0) await Task.Delay(10);
        server.HoldRefresh.SetResult();
        await Task.WhenAll(waiting);
        Assert.Equal(1, server.RefreshAsked);
    }

    [Fact]
    public async Task ARenewalUnderWayNeverWritesTheSessionBackAfterASignOut()
    {
        // Revue Codex : sign-out and renewal share one lock, and a renewal only writes over the session it started from.
        var (session, store, server, time, _) = Setup();
        await session.SignInAsync(Gateway, Browser(q => $"code=c&state={Uri.EscapeDataString(q["state"])}"), CancellationToken.None);
        server.HoldRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        time.Now = time.Now.AddHours(2);
        var renewal = session.EnsureFreshAsync();
        while (Volatile.Read(ref server.RefreshAsked) == 0) await Task.Delay(10);
        var signOut = session.SignOutAsync();
        server.HoldRefresh.SetResult();
        await Task.WhenAll(renewal, signOut);
        Assert.Null(store.Settings.AiGatewaySignInUrl);
        Assert.Null(store.Settings.AiGatewayAccessToken);
        Assert.Null(store.Settings.AiGatewayRefreshToken);
        Assert.False(NetworkSettings.FromShell(store.Settings, new FakeProtector()).GatewaySignedIn);
    }

    [Fact]
    public async Task ARenewalFromAnOldSessionIsDroppedWhenANewOneWasSaved()
    {
        var (session, store, server, time, _) = Setup();
        await session.SignInAsync(Gateway, Browser(q => $"code=c&state={Uri.EscapeDataString(q["state"])}"), CancellationToken.None);
        server.HoldRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        time.Now = time.Now.AddHours(2);
        var renewal = session.EnsureFreshAsync();
        while (Volatile.Read(ref server.RefreshAsked) == 0) await Task.Delay(10);
        var newer = NetworkSecrets.Seal("renouv-nouvelle-session", new FakeProtector());
        store.Update(stored => stored.AiGatewayRefreshToken = newer);
        server.HoldRefresh.SetResult();
        await renewal;
        Assert.Equal(newer, store.Settings.AiGatewayRefreshToken);
    }

    [Fact]
    public async Task SigningOutRevokesForgetsAndBringsTheTypedTokenBack()
    {
        var (session, store, server, _, _) = Setup();
        var protector = new FakeProtector();
        store.Update(stored => stored.AiGatewayToken = NetworkSecrets.Seal("manuel", protector));
        await session.SignInAsync(Gateway, Browser(q => $"code=c&state={Uri.EscapeDataString(q["state"])}"), CancellationToken.None);
        Assert.Equal("acces-1", NetworkSettings.FromShell(store.Settings, protector).GatewayToken);

        var result = await session.SignOutAsync();
        Assert.True(result.Succeeded);
        var revoke = server.Requests.Single(request => request.Url.EndsWith("/connexion/revoquer"));
        Assert.Equal("renouv-1", revoke.Form["token"]);
        Assert.Equal("refresh_token", revoke.Form["token_type_hint"]);
        Assert.Null(store.Settings.AiGatewaySignInUrl);
        Assert.Null(store.Settings.AiGatewayAccessToken);
        Assert.Equal("manuel", NetworkSettings.FromShell(store.Settings, protector).GatewayToken);
        Assert.Equal("https://passerelle.exemple/pley", store.Settings.AiGatewayUrl);
    }

    [Fact]
    public async Task AServerWithoutBrowserSignInSaysSo()
    {
        var store = new Store();
        using var client = new HttpClient(new DelegatingTestHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        var session = new GatewaySession(() => store.Settings, store.Update, () => new FakeProtector(), () => client);
        var opened = false;
        var result = await session.SignInAsync(Gateway, _ => opened = true, CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.False(opened);
        Assert.Contains("ne propose pas la connexion par navigateur", result.Message);
    }
}
