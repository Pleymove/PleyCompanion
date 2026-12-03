using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using OpenClicky.Core.Speech;
using OpenClicky.Core.Speech.Catalog;

namespace OpenClicky.Core.Tests.Speech.Catalog;

public sealed class ResumableDownloadTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-download-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] content = Enumerable.Range(0, 3_000_000).Select(index => (byte)(index * 31 % 251)).ToArray();
    private static readonly Uri Url = new("https://huggingface.co/a/b/resolve/0123456789abcdef0123456789abcdef01234567/model.gguf");

    public ResumableDownloadTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private string Sha => Convert.ToHexString(SHA256.HashData(content));
    private string Destination => Path.Combine(folder, "model.gguf");

    [Fact]
    public async Task ADownloadInterruptedMidwayResumesWhereItStopped()
    {
        var server = new RangeServer(content) { FailAfterBytes = 1_200_000 };
        using var client = new HttpClient(server);

        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            ResumableDownload.FetchAsync(Url, Sha, content.Length, Destination, _ => { }, CancellationToken.None, client: client));
        Assert.False(File.Exists(Destination));
        var kept = new FileInfo(ResumableDownload.PartialPath(Destination)).Length;
        Assert.InRange(kept, 1, content.Length - 1);

        server.FailAfterBytes = null;
        await ResumableDownload.FetchAsync(Url, Sha, content.Length, Destination, _ => { }, CancellationToken.None, client: client);

        Assert.Equal(content, File.ReadAllBytes(Destination));
        Assert.Equal(kept, server.LastRangeStart);
        Assert.False(File.Exists(ResumableDownload.PartialPath(Destination)));
    }

    [Fact]
    public async Task AServerThatIgnoresRangeStartsOver()
    {
        File.WriteAllBytes(ResumableDownload.PartialPath(Destination), content[..1000]);
        var server = new RangeServer(content) { IgnoresRange = true };
        using var client = new HttpClient(server);

        await ResumableDownload.FetchAsync(Url, Sha, content.Length, Destination, _ => { }, CancellationToken.None, client: client);

        Assert.Equal(content, File.ReadAllBytes(Destination));
    }

    [Fact]
    public async Task AWrongChecksumIsNeverKept()
    {
        using var client = new HttpClient(new RangeServer(content));

        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            ResumableDownload.FetchAsync(Url, new string('0', 64), content.Length, Destination, _ => { }, CancellationToken.None, client: client));

        Assert.False(File.Exists(Destination));
        Assert.False(File.Exists(ResumableDownload.PartialPath(Destination)));
    }

    [Fact]
    public async Task AFileLargerThanAnnouncedIsStopped()
    {
        using var client = new HttpClient(new RangeServer(content));

        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            ResumableDownload.FetchAsync(Url, Sha, content.Length - 10, Destination, _ => { }, CancellationToken.None, client: client));
        Assert.False(File.Exists(Destination));
    }

    [Fact]
    public async Task NotEnoughFreeSpaceStopsBeforeDownloading()
    {
        var server = new RangeServer(content);
        using var client = new HttpClient(server);

        var error = await Assert.ThrowsAsync<ModelDownloadException>(() => ResumableDownload.FetchAsync(Url, Sha, content.Length, Destination,
            _ => { }, CancellationToken.None, freeSpace: _ => 1_000_000, client: client));

        Assert.StartsWith("Espace disque insuffisant", error.Message);
        Assert.Equal(0, server.Requests);
    }

    [Fact]
    public async Task AFileAlreadyThereIsNotDownloadedAgain()
    {
        File.WriteAllBytes(Destination, content);
        var server = new RangeServer(content);
        using var client = new HttpClient(server);

        await ResumableDownload.FetchAsync(Url, Sha, content.Length, Destination, _ => { }, CancellationToken.None, client: client);

        Assert.Equal(0, server.Requests);
    }

    [Fact]
    public void CancelDiscardsThePartialFile()
    {
        File.WriteAllBytes(ResumableDownload.PartialPath(Destination), [1, 2, 3]);

        ResumableDownload.DiscardPartial(Destination);

        Assert.False(File.Exists(ResumableDownload.PartialPath(Destination)));
    }

    [Theory]
    [InlineData(500, "500 o")]
    [InlineData(465_000_000, "465 Mo")]
    [InlineData(3_280_000_000, "3,3 Go")]
    [InlineData(14_300_000_000, "14 Go")]
    public void SizesReadInFrench(long bytes, string expected) => Assert.Equal(expected, SizeText.Format(bytes));

    [Fact]
    public void LinksAndExecutablesInAnArchiveAreRefused()
    {
        var staging = Directory.CreateDirectory(Path.Combine(folder, "staging")).FullName;
        File.WriteAllText(Path.Combine(staging, "model.onnx"), "x");
        Assert.Null(ModelDownload.InspectUnpacked(staging));

        File.WriteAllText(Path.Combine(staging, "setup.exe"), "x");
        Assert.NotNull(ModelDownload.InspectUnpacked(staging));
        File.Delete(Path.Combine(staging, "setup.exe"));

        try
        {
            File.CreateSymbolicLink(Path.Combine(staging, "link.onnx"), Path.Combine(folder, "outside.onnx"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return; // Windows without the symbolic link privilege: bsdtar could not create one either.
        }
        Assert.NotNull(ModelDownload.InspectUnpacked(staging));
    }

    /// <summary>Serves <c>content</c> with Range support, optionally cutting the connection after some bytes.</summary>
    private sealed class RangeServer(byte[] content) : HttpMessageHandler
    {
        public long? FailAfterBytes { get; set; }
        public bool IgnoresRange { get; init; }
        public long? LastRangeStart { get; private set; }
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            var start = IgnoresRange ? 0 : request.Headers.Range?.Ranges.FirstOrDefault()?.From ?? 0;
            LastRangeStart = request.Headers.Range?.Ranges.FirstOrDefault()?.From;
            var body = content[(int)start..];
            Stream stream = FailAfterBytes is { } limit ? new FailingStream(body, (int)Math.Max(0, limit - start)) : new MemoryStream(body);
            var response = new HttpResponseMessage(start > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(stream) };
            response.Content.Headers.ContentLength = body.Length;
            if (start > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, content.Length - 1, content.Length);
            return Task.FromResult(response);
        }
    }

    private sealed class FailingStream(byte[] body, int failAfter) : MemoryStream(body)
    {
        public override int Read(byte[] buffer, int offset, int count) => Check(base.Read(buffer, offset, Math.Min(count, 65536)));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer, offset, count));
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var array = new byte[Math.Min(buffer.Length, 65536)];
            var read = Read(array, 0, array.Length);
            array.AsSpan(0, read).CopyTo(buffer.Span);
            return ValueTask.FromResult(read);
        }

        private int Check(int read)
        {
            if (Position > failAfter) throw new IOException("connexion coupée");
            return read;
        }
    }
}
