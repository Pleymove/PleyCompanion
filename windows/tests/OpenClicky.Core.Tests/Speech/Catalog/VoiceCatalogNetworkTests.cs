using System.Net;
using System.Security.Cryptography;
using OpenClicky.Core.Providers;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Tests.Speech.Catalog;

/// <summary>The real download path of the catalog (HttpClients.Shared), with a fake registry behind the shared handler.</summary>
[Collection("HttpClients")]
public sealed class VoiceCatalogNetworkTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-catalog-net-" + Guid.NewGuid().ToString("N"));

    public VoiceCatalogNetworkTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        HttpClients.Reset();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private sealed class TrackedContent(byte[] bytes) : ByteArrayContent(bytes)
    {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task RefreshesGoThroughTheOneSharedClientAndReleaseEveryResponse()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var registry = new HandyCatalogTests.FakeRegistry(key, "0.4.0", HandyCatalogTests.WithOneExtraModel());
        var contents = new List<TrackedContent>();
        HttpClients.UseHandler(new DelegatingTestHandler(async (request, cancellationToken) =>
        {
            var bytes = await registry.Fetch(request.RequestUri!, int.MaxValue, cancellationToken);
            var content = new TrackedContent(bytes!);
            lock (contents) contents.Add(content);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));
        var client = HttpClients.Shared;
        var store = new VoiceCatalogStore(folder, "0.14.0", embeddedHandy: (HandyCatalog.ReadEmbedded(), HandyCatalog.EmbeddedVersion));

        Assert.Equal(VoiceCatalogRefreshOutcome.Updated, await store.RefreshAsync());
        Assert.Equal(VoiceCatalogRefreshOutcome.UpToDate, await store.RefreshAsync());
        Assert.Equal(VoiceCatalogRefreshOutcome.UpToDate, await store.RefreshAsync());

        // One client for every request, never one per refresh; every response (and its stream) released.
        Assert.Same(client, HttpClients.Shared);
        Assert.Equal(registry.Requests, contents.Count);
        Assert.Equal(5, contents.Count); // latest, keys, archive, then latest twice
        Assert.All(contents, content => Assert.True(content.Disposed));
        Assert.NotNull(store.Current.Find("brand-new-asr-gguf"));
    }
}
