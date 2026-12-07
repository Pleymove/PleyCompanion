// Réseau d'entreprise: the AI gateway's rewrite (only the online AI providers, path and query kept, websockets too), the
// addresses accepted for it (no plain http across the internet), the proxy settings read from shell.json (absent keeps
// the behaviour of earlier versions), the bypass rules, the sealed secrets, and the handler that sends the requests.
// Nothing here reads the machine's shell.json or touches the network.

using System.Net;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Network;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Tests.Network;

public sealed class NetworkRoutingTests
{
    private static readonly Uri Gateway = new("https://passerelle.exemple/pley");

    /// <summary>A reversible stand-in for DPAPI: the bytes reversed, behind a marker.</summary>
    private sealed class FakeProtector : INetworkSecretProtector
    {
        public byte[] Protect(byte[] data) => [0x42, .. data.Reverse()];
        public byte[] Unprotect(byte[] data) => data.Length > 0 && data[0] == 0x42
            ? data[1..].Reverse().ToArray()
            : throw new System.Security.Cryptography.CryptographicException("not sealed here");
    }

    // MARK: the rewrite

    [Theory]
    [InlineData("https://api.anthropic.com/v1/messages", "https://passerelle.exemple/pley/anthropic/v1/messages")]
    [InlineData("https://api.openai.com/v1/chat/completions", "https://passerelle.exemple/pley/openai/v1/chat/completions")]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash:generateContent",
                "https://passerelle.exemple/pley/gemini/v1beta/models/gemini-3.8-flash:generateContent")]
    [InlineData("https://openrouter.ai/api/v1/chat/completions", "https://passerelle.exemple/pley/openrouter/api/v1/chat/completions")]
    [InlineData("https://api.groq.com/openai/v1/chat/completions", "https://passerelle.exemple/pley/groq/openai/v1/chat/completions")]
    [InlineData("https://api.mistral.ai/v1/chat/completions", "https://passerelle.exemple/pley/mistral/v1/chat/completions")]
    [InlineData("https://api.x.ai/v1/chat/completions", "https://passerelle.exemple/pley/xai/v1/chat/completions")]
    [InlineData("https://api.anthropic.com/v1/models?limit=1", "https://passerelle.exemple/pley/anthropic/v1/models?limit=1")]
    [InlineData("wss://api.openai.com/v1/realtime?model=gpt-realtime", "wss://passerelle.exemple/pley/openai/v1/realtime?model=gpt-realtime")]
    public void AProviderRequestGoesToTheGatewayUnderItsPrefix(string original, string expected)
    {
        Assert.Equal(expected, AiGateway.Rewrite(new Uri(original), Gateway)!.AbsoluteUri);
    }

    [Fact]
    public void AnEscapedQueryIsNotEscapedTwice()
    {
        var rewritten = AiGateway.Rewrite(new Uri("https://api.openai.com/v1/realtime?model=a%2Fb&x=%20"), Gateway)!;
        Assert.Equal("https://passerelle.exemple/pley/openai/v1/realtime?model=a%2Fb&x=%20", rewritten.AbsoluteUri);
    }

    [Theory]
    [InlineData("https://huggingface.co/model.gguf")]
    [InlineData("https://github.com/Pleymove/PleyCompanion/releases")]
    [InlineData("http://localhost:11434/v1/chat/completions")]
    [InlineData("http://api.openai.com/v1/chat/completions")] // never in clear: not rewritten, and the app never sends it
    public void EveryOtherRequestKeepsItsAddress(string original)
    {
        Assert.Null(AiGateway.Rewrite(new Uri(original), Gateway));
    }

    [Fact]
    public void WithoutAGatewayNothingIsRewritten()
    {
        Assert.Null(AiGateway.Rewrite(new Uri("https://api.anthropic.com/v1/messages"), null));
    }

    [Fact]
    public void APrivateHttpGatewayKeepsItsPortAndAWebsocketBecomesWs()
    {
        var gateway = AiGateway.BaseAddress("http://100.101.102.103:8080/", out _)!;
        Assert.Equal("http://100.101.102.103:8080/anthropic/v1/messages",
            AiGateway.Rewrite(new Uri("https://api.anthropic.com/v1/messages"), gateway)!.AbsoluteUri);
        Assert.Equal("ws://100.101.102.103:8080/openai/v1/realtime?model=x",
            AiGateway.Rewrite(new Uri("wss://api.openai.com/v1/realtime?model=x"), gateway)!.AbsoluteUri);
    }

    // MARK: the gateway's address

    [Theory]
    [InlineData("https://passerelle.exemple", "https://passerelle.exemple/")]
    [InlineData("  https://passerelle.exemple/pley/  ", "https://passerelle.exemple/pley")]
    [InlineData("http://localhost:4000", "http://localhost:4000/")]
    [InlineData("http://10.1.2.3:8080", "http://10.1.2.3:8080/")]
    [InlineData("http://192.168.1.20", "http://192.168.1.20/")]
    [InlineData("http://172.20.0.4", "http://172.20.0.4/")]
    [InlineData("http://100.64.0.7", "http://100.64.0.7/")]
    [InlineData("http://serveur.tailnet-exemple.ts.net", "http://serveur.tailnet-exemple.ts.net/")]
    [InlineData("http://[fd7a:115c:a1e0::1]:8080", "http://[fd7a:115c:a1e0::1]:8080/")]
    public void AGatewayAddressIsAccepted(string typed, string expected)
    {
        var address = AiGateway.BaseAddress(typed, out var problem);
        Assert.Null(problem);
        Assert.Equal(expected, address!.AbsoluteUri);
    }

    [Theory]
    [InlineData("http://passerelle.exemple")] // plain http across the internet
    [InlineData("http://8.8.8.8")]
    [InlineData("http://172.32.0.1")]
    [InlineData("http://100.128.0.1")]
    [InlineData("ftp://passerelle.exemple")]
    [InlineData("passerelle.exemple")]
    [InlineData("https://user:secret@passerelle.exemple")]
    [InlineData("https://passerelle.exemple/?x=1")]
    [InlineData("https://api.anthropic.com")] // a provider is not a gateway
    public void AnUnsafeOrWrongGatewayAddressIsRefusedWithASentence(string typed)
    {
        Assert.Null(AiGateway.BaseAddress(typed, out var problem));
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    [Fact]
    public void AnEmptyGatewayIsOffWithoutComplaint()
    {
        Assert.Null(AiGateway.BaseAddress("  ", out var problem));
        Assert.Null(problem);
    }

    // MARK: settings from shell.json

    [Fact]
    public void AProfileThatSetsNothingKeepsTheBehaviourOfEarlierVersions()
    {
        var settings = NetworkSettings.FromShell(new OpenClickyShellSettings(), new FakeProtector());
        Assert.Equal(NetworkProxyMode.System, settings.ProxyMode);
        Assert.Null(settings.ProxyUri);
        Assert.False(settings.UseWindowsCredentials);
        Assert.False(settings.HasGateway);
        Assert.Null(settings.GatewayToken);
    }

    [Theory]
    [InlineData(null, NetworkProxyMode.System)]
    [InlineData("system", NetworkProxyMode.System)]
    [InlineData("NONE", NetworkProxyMode.None)]
    [InlineData("manual", NetworkProxyMode.Manual)]
    [InlineData("autre-chose", NetworkProxyMode.System)]
    public void AnUnknownModeReadsAsTheWindowsProxy(string? raw, NetworkProxyMode expected)
    {
        Assert.Equal(expected, NetworkSettings.ModeFrom(raw));
    }

    [Fact]
    public void AManualProxyWithoutAValidAddressFallsBackToTheWindowsProxy()
    {
        var shell = new OpenClickyShellSettings { NetworkProxyMode = "manual", NetworkProxyUrl = "pas une adresse :::" };
        Assert.Equal(NetworkProxyMode.System, NetworkSettings.FromShell(shell, null).ProxyMode);
    }

    [Fact]
    public void AManualProxyReadsItsAddressBypassAndSealedPassword()
    {
        var protector = new FakeProtector();
        var shell = new OpenClickyShellSettings
        {
            NetworkProxyMode = "manual",
            NetworkProxyUrl = "proxy.interne:3128",
            NetworkProxyBypass = "*.interne; 10.0.0.5, Intranet.Local",
            NetworkProxyUser = " jdupont ",
            NetworkProxyPassword = NetworkSecrets.Seal("motdepasse", protector),
            AiGatewayUrl = "https://passerelle.exemple/pley",
            AiGatewayToken = NetworkSecrets.Seal("jeton-123", protector),
        };
        var settings = NetworkSettings.FromShell(shell, protector);
        Assert.Equal(NetworkProxyMode.Manual, settings.ProxyMode);
        Assert.Equal("http://proxy.interne:3128/", settings.ProxyUri!.AbsoluteUri);
        Assert.Equal(["*.interne", "10.0.0.5", "intranet.local"], settings.ProxyBypass);
        Assert.Equal("jdupont", settings.ProxyUser);
        Assert.Equal("motdepasse", settings.ProxyPassword);
        Assert.Equal("https://passerelle.exemple/pley", settings.GatewayBase!.AbsoluteUri);
        Assert.Equal("jeton-123", settings.GatewayToken);
    }

    [Theory]
    [InlineData("http://proxy:3128", "http://proxy:3128/")]
    [InlineData("socks5://127.0.0.1:1080", "socks5://127.0.0.1:1080/")]
    [InlineData("https://proxy.interne:443", "https://proxy.interne/")]
    public void AProxyAddressIsAccepted(string typed, string expected)
    {
        Assert.Equal(expected, NetworkSettings.ProxyAddress(typed, out var problem)!.AbsoluteUri);
        Assert.Null(problem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ftp://proxy:21")]
    [InlineData("http://user:pass@proxy:3128")]
    [InlineData("http://proxy:3128/chemin")]
    public void AWrongProxyAddressIsRefusedWithASentence(string typed)
    {
        Assert.Null(NetworkSettings.ProxyAddress(typed, out var problem));
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    // MARK: secrets

    [Fact]
    public void ASecretIsNeverStoredInClear()
    {
        var stored = NetworkSecrets.Seal("jeton-123", new FakeProtector())!;
        Assert.StartsWith(NetworkSecrets.Prefix, stored);
        Assert.DoesNotContain("jeton-123", stored);
        Assert.Equal("jeton-123", NetworkSecrets.Open(stored, new FakeProtector()));
        Assert.Throws<InvalidOperationException>(() => NetworkSecrets.Seal("jeton-123", null));
        Assert.Null(NetworkSecrets.Seal("", new FakeProtector()));
    }

    [Theory]
    [InlineData("jeton en clair")]
    [InlineData("dpapi:pas-du-base64!")]
    [InlineData("dpapi:AAEC")] // sealed elsewhere: the protector refuses it
    public void ASecretThatDoesNotOpenCountsAsAbsent(string stored)
    {
        Assert.Null(NetworkSecrets.Open(stored, new FakeProtector()));
    }

    [Fact]
    public void TheSecretsAreLeftOutOfBackupsByTheirNames()
    {
        Assert.True(OpenClicky.Core.DataLibrary.SecretFilter.IsSecretName("networkProxyPassword"));
        Assert.True(OpenClicky.Core.DataLibrary.SecretFilter.IsSecretName("aiGatewayToken"));
    }

    // MARK: the proxy

    [Fact]
    public void AManualProxyIsBypassedForThisPCIntranetNamesAndTheList()
    {
        var proxy = new ManualProxy(new Uri("http://proxy:3128"), ["*.interne", ".corp.exemple", "10.0.0.5", "intranet.local"]);
        Assert.Equal(new Uri("http://proxy:3128"), proxy.GetProxy(new Uri("https://api.anthropic.com/v1/messages")));
        foreach (var direct in new[]
                 {
                     "http://localhost:8080/", "http://127.0.0.1/", "http://serveur/", "https://outil.interne/", "https://interne/",
                     "https://a.b.corp.exemple/", "http://10.0.0.5:4000/", "https://intranet.local/",
                 })
        {
            Assert.True(proxy.IsBypassed(new Uri(direct)), direct);
            Assert.Null(proxy.GetProxy(new Uri(direct)));
        }
        Assert.False(proxy.IsBypassed(new Uri("https://pasinterne.com/")));
        Assert.False(proxy.IsBypassed(new Uri("https://intranet.local.exemple.com/")));
    }

    [Fact]
    public void TheGatewayIsReachedWithoutTheProxyWhateverTheMode()
    {
        var settings = new NetworkSettings
        {
            ProxyMode = NetworkProxyMode.Manual, ProxyUri = new Uri("http://proxy:3128"), GatewayBase = Gateway,
        };
        var proxy = NetworkRouting.BuildProxy(settings, system: null);
        Assert.True(proxy.IsBypassed(new Uri("https://passerelle.exemple/pley/anthropic/v1/messages")));
        Assert.Equal(new Uri("http://proxy:3128"), proxy.GetProxy(new Uri("https://huggingface.co/x")));

        var viaWindows = NetworkRouting.BuildProxy(settings with { ProxyMode = NetworkProxyMode.System, ProxyUri = null },
            system: new ManualProxy(new Uri("http://proxy-windows:8080"), []));
        Assert.True(viaWindows.IsBypassed(new Uri("https://passerelle.exemple/x")));
        Assert.Equal(new Uri("http://proxy-windows:8080"), viaWindows.GetProxy(new Uri("https://github.com/")));
    }

    [Fact]
    public void AProfileThatSetsNothingKeepsWindowsOwnProxyObject()
    {
        var system = new ManualProxy(new Uri("http://proxy-windows:8080"), []);
        Assert.Same(system, NetworkRouting.BuildProxy(NetworkSettings.Default, system));
        Assert.False(NetworkSettings.Default.IsCustomized);
        Assert.True((NetworkSettings.Default with { UseWindowsCredentials = true }).IsCustomized);
        Assert.True((NetworkSettings.Default with { GatewayBase = Gateway }).IsCustomized);
        Assert.True((NetworkSettings.Default with { ProxyMode = NetworkProxyMode.None }).IsCustomized);
    }

    [Fact]
    public void NoProxyMeansEveryAddressDirectly()
    {
        var proxy = NetworkRouting.BuildProxy(new NetworkSettings { ProxyMode = NetworkProxyMode.None },
            system: new ManualProxy(new Uri("http://proxy-windows:8080"), []));
        Assert.True(proxy.IsBypassed(new Uri("https://api.openai.com/")));
        Assert.Null(proxy.GetProxy(new Uri("https://api.openai.com/")));
    }

    [Fact]
    public void TheProxyCarriesTheCredentialsChosen()
    {
        var withUser = NetworkRouting.BuildProxy(new NetworkSettings
        {
            ProxyMode = NetworkProxyMode.Manual, ProxyUri = new Uri("http://proxy:3128"), ProxyUser = "jdupont", ProxyPassword = "mdp",
        }, null);
        var credential = withUser.Credentials!.GetCredential(new Uri("http://proxy:3128"), "Basic")!;
        Assert.Equal("jdupont", credential.UserName);
        Assert.Equal("mdp", credential.Password);

        var withSession = NetworkRouting.BuildProxy(new NetworkSettings { UseWindowsCredentials = true }, null);
        Assert.Same(CredentialCache.DefaultCredentials, withSession.Credentials);

        Assert.Null(NetworkRouting.BuildProxy(NetworkSettings.Default, null).Credentials);
    }

    [Fact]
    public void TheLogLineNeverNamesAnAddressAUserOrASecret()
    {
        var settings = new NetworkSettings
        {
            ProxyMode = NetworkProxyMode.Manual, ProxyUri = new Uri("http://proxy.secret-entreprise:3128"), ProxyUser = "jdupont",
            ProxyPassword = "mdp", GatewayBase = Gateway, GatewayToken = "jeton-123",
        };
        foreach (var line in new[] { NetworkRouting.LogDescription(settings), settings.Summary() })
        {
            Assert.DoesNotContain("secret-entreprise", line);
            Assert.DoesNotContain("passerelle.exemple", line);
            Assert.DoesNotContain("jdupont", line);
            Assert.DoesNotContain("mdp", line);
            Assert.DoesNotContain("jeton-123", line);
        }
    }

    // MARK: the handler

    [Fact]
    public async Task TheHandlerSendsProviderRequestsToTheGatewayWithItsTokenAndNothingElse()
    {
        var sent = new List<(Uri Uri, string? Token)>();
        var inner = new DelegatingTestHandler((request, _) =>
        {
            sent.Add((request.RequestUri!, request.Headers.TryGetValues(AiGateway.TokenHeader, out var values) ? values.Single() : null));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var settings = new NetworkSettings { GatewayBase = Gateway, GatewayToken = "jeton-123" };
        using var client = new HttpClient(new AiGatewayHandler(inner, () => settings));

        using (var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages"))
        {
            request.Headers.TryAddWithoutValidation("x-api-key", "sk-ant-cle");
            using var _ = await client.SendAsync(request);
        }
        using (var request = new HttpRequestMessage(HttpMethod.Get, "https://huggingface.co/model.gguf"))
        {
            // A token set by anyone else never reaches a server that is not the gateway.
            request.Headers.TryAddWithoutValidation(AiGateway.TokenHeader, "planté");
            using var _ = await client.SendAsync(request);
        }

        Assert.Equal("https://passerelle.exemple/pley/anthropic/v1/messages", sent[0].Uri.AbsoluteUri);
        Assert.Equal("jeton-123", sent[0].Token);
        Assert.Equal("https://huggingface.co/model.gguf", sent[1].Uri.AbsoluteUri);
        Assert.Null(sent[1].Token);
    }

    [Fact]
    public async Task TheGatewayTestThroughTheSharedHandlerCarriesTheToken()
    {
        // Revue Codex (PR #90) : « Tester » passes through AiGatewayHandler, which used to strip the token it sends.
        string? token = null;
        var inner = new DelegatingTestHandler((request, _) =>
        {
            token = request.Headers.TryGetValues(AiGateway.TokenHeader, out var values) ? values.Single() : null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var settings = new NetworkSettings { GatewayBase = Gateway, GatewayToken = "jeton-123" };
        using var client = new HttpClient(new AiGatewayHandler(inner, () => settings));
        var sentence = await AiGatewayCheck.CheckAsync(Gateway, settings.GatewayToken, client);
        Assert.Equal("jeton-123", token);
        Assert.Contains("répond et accepte", sentence);
    }

    [Theory]
    [InlineData("https://passerelle.exemple/pley", true)]
    [InlineData("https://passerelle.exemple/pley/pley-sante", true)]
    [InlineData("https://PASSERELLE.exemple/pley/anthropic/v1/messages", true)]
    [InlineData("https://passerelle.exemple/pleyx/pley-sante", false)]
    [InlineData("https://passerelle.exemple/autre", false)]
    [InlineData("http://passerelle.exemple/pley/pley-sante", false)]
    [InlineData("https://passerelle.exemple:8443/pley/pley-sante", false)]
    [InlineData("https://autre.exemple/pley/pley-sante", false)]
    public void OnlyTheGatewayItselfGetsItsToken(string address, bool expected)
    {
        Assert.Equal(expected, AiGateway.IsUnder(new Uri(address), Gateway));
        Assert.False(AiGateway.IsUnder(new Uri(address), null));
    }

    [Fact]
    public async Task WithoutAGatewayTheHandlerChangesNothing()
    {
        Uri? seen = null;
        var inner = new DelegatingTestHandler((request, _) =>
        {
            seen = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var client = new HttpClient(new AiGatewayHandler(inner, () => NetworkSettings.Default));
        using var _ = await client.GetAsync("https://api.openai.com/v1/models");
        Assert.Equal("https://api.openai.com/v1/models", seen!.AbsoluteUri);
    }

    // MARK: the gateway check

    [Theory]
    [InlineData(HttpStatusCode.OK, "répond et accepte")]
    [InlineData(HttpStatusCode.Unauthorized, "refuse le jeton")]
    [InlineData(HttpStatusCode.Forbidden, "refuse le jeton")]
    [InlineData(HttpStatusCode.NotFound, "/pley-sante")]
    [InlineData(HttpStatusCode.ProxyAuthenticationRequired, "identifiant")]
    [InlineData(HttpStatusCode.BadGateway, "502")]
    public async Task TheCheckSaysWhatTheGatewayAnswered(HttpStatusCode status, string expected)
    {
        Uri? asked = null;
        string? token = null;
        using var client = new HttpClient(new DelegatingTestHandler((request, _) =>
        {
            asked = request.RequestUri;
            token = request.Headers.TryGetValues(AiGateway.TokenHeader, out var values) ? values.Single() : null;
            return Task.FromResult(new HttpResponseMessage(status));
        }));
        var sentence = await AiGatewayCheck.CheckAsync(Gateway, "jeton-123", client);
        Assert.Contains(expected, sentence);
        Assert.DoesNotContain("jeton-123", sentence);
        Assert.Equal("https://passerelle.exemple/pley/pley-sante", asked!.AbsoluteUri);
        Assert.Equal("jeton-123", token);
    }

    [Fact]
    public async Task AGatewayThatCannotBeReachedIsSaidPlainly()
    {
        using var client = new HttpClient(new DelegatingTestHandler((_, _) => throw new HttpRequestException("refused")));
        Assert.Contains("Impossible de joindre", await AiGatewayCheck.CheckAsync(Gateway, null, client));
    }

    [Fact]
    public async Task AGatewayThatNeverAnswersStopsAfterTheTimeout()
    {
        using var client = new HttpClient(new DelegatingTestHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        Assert.Contains("ne répond pas", await AiGatewayCheck.CheckAsync(Gateway, null, client, TimeSpan.FromMilliseconds(50)));
    }
}
