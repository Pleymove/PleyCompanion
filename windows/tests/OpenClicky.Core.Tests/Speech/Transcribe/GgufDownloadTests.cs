// The GGUF download of the transcribe.cpp models: a fresh download, a resumed one (HTTP Range), a server that sends the
// whole file again, a file that fails its SHA-256, a file already in place, the disk space check, a cancelled download
// that keeps what it received, and the files it refuses to fetch.

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using OpenClicky.Core.LocalLlm;
using OpenClicky.Core.Speech.Transcribe;

namespace OpenClicky.Core.Tests.Speech.Transcribe;

public sealed class GgufDownloadTests : IDisposable
{
    private static readonly byte[] Content = Enumerable.Range(0, 300_000).Select(index => (byte)(index * 31 % 251)).ToArray();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-gguf-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private static GgufFile FileFor(byte[] content, string? sha256 = null) => new(
        "handy-computer/Test-gguf", new string('a', 40), "Test-Q5_K_M.gguf",
        sha256 ?? Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant(), content.Length, "Q5_K_M");

    private string Target(GgufFile file) => GgufDownload.TargetPath(file, folder);

    [Fact]
    public async Task AFreshDownloadInstallsTheCheckedFile()
    {
        var server = new FakeServer(Content);
        var file = FileFor(Content);
        var reports = new List<double>();
        await new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, reports.Add);

        Assert.Equal(Content, await File.ReadAllBytesAsync(Target(file)));
        Assert.False(File.Exists(Target(file) + GgufDownload.PartialSuffix));
        Assert.True(GgufDownload.IsInstalledIn(file, folder));
        Assert.Null(server.Ranges.Single());
        Assert.Equal(1, reports[^1]);
        Assert.Equal(file.Url, server.Requests.Single());
    }

    [Fact]
    public async Task AnInterruptedDownloadResumesWhereItStopped()
    {
        var file = FileFor(Content);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Target(file) + GgufDownload.PartialSuffix, Content[..120_000]);
        var server = new FakeServer(Content);

        await new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { });

        Assert.Equal(120_000, server.Ranges.Single()!.Ranges.Single().From);
        Assert.Equal(Content.Length - 120_000, server.BytesSent);
        Assert.Equal(Content, await File.ReadAllBytesAsync(Target(file)));
    }

    [Fact]
    public async Task AServerThatIgnoresTheRangeSendsTheWholeFileAgain()
    {
        var file = FileFor(Content);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Target(file) + GgufDownload.PartialSuffix, Content[..50_000]);
        var server = new FakeServer(Content) { HonoursRanges = false };

        await new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { });

        Assert.Equal(Content.Length, server.BytesSent);
        Assert.Equal(Content, await File.ReadAllBytesAsync(Target(file)));
    }

    [Fact]
    public async Task AFileThatFailsItsChecksumIsDeletedNotInstalled()
    {
        var file = FileFor(Content, sha256: new string('0', 64));
        var server = new FakeServer(Content);

        var error = await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { }));

        Assert.Contains("SHA-256", error.Message);
        Assert.False(File.Exists(Target(file)));
        Assert.False(File.Exists(Target(file) + GgufDownload.PartialSuffix));
    }

    [Fact]
    public async Task AFileAlreadyInPlaceIsCheckedAndNeverDownloadedAgain()
    {
        var file = FileFor(Content);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Target(file), Content);
        var server = new FakeServer(Content);
        var reports = new List<double>();

        await new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, reports.Add);

        Assert.Empty(server.Requests);
        Assert.Equal([1.0], reports);
    }

    [Fact]
    public async Task AFileInPlaceWithTheRightSizeButOtherBytesIsReplaced()
    {
        var file = FileFor(Content);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Target(file), new byte[Content.Length]);
        var server = new FakeServer(Content);

        await new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { });

        Assert.Single(server.Requests);
        Assert.Equal(Content, await File.ReadAllBytesAsync(Target(file)));
    }

    [Fact]
    public async Task NotEnoughDiskSpaceStopsBeforeAnyRequest()
    {
        var file = FileFor(Content);
        var server = new FakeServer(Content);

        var error = await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(server), _ => 10_000).InstallAsync(file, folder, _ => { }));

        Assert.Contains("Espace disque insuffisant", error.Message);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public void TheSpaceNeededCountsOnlyWhatIsLeftPlusTheMargin()
    {
        var file = FileFor(Content);
        Assert.Equal(Content.Length + GgufDownload.SpareSpaceBytes, GgufDownload.RequiredFreeSpace(file, 0));
        Assert.Equal(Content.Length - 100_000 + GgufDownload.SpareSpaceBytes, GgufDownload.RequiredFreeSpace(file, 100_000));
    }

    [Fact]
    public async Task ACancelledDownloadKeepsWhatItReceivedForTheNextAttempt()
    {
        var file = FileFor(Content);
        var server = new FakeServer(Content) { StallAfterBytes = 100_000 };
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, fraction =>
            {
                if (fraction > 0) cancellation.Cancel();
            }, cancellation.Token));

        Assert.False(File.Exists(Target(file)));
        Assert.Equal(100_000, GgufDownload.PartialBytes(file, folder));

        // The next attempt asks only for the rest.
        var resumed = new FakeServer(Content);
        await new GgufDownload(new HttpClient(resumed), _ => long.MaxValue).InstallAsync(file, folder, _ => { });
        Assert.Equal(100_000, resumed.Ranges.Single()!.Ranges.Single().From);
        Assert.Equal(Content, await File.ReadAllBytesAsync(Target(file)));
    }

    [Fact]
    public async Task APartialFileTheServerCannotContinueIsDropped()
    {
        var file = FileFor(Content);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Target(file) + GgufDownload.PartialSuffix, Content[..10]);
        var server = new FakeServer(Content) { Status = HttpStatusCode.RequestedRangeNotSatisfiable };

        await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { }));

        Assert.Equal(0, GgufDownload.PartialBytes(file, folder));
    }

    [Fact]
    public async Task AServerAnnouncingAnotherSizeIsRefused()
    {
        var file = FileFor(Content) with { Bytes = Content.Length + 1 };
        var server = new FakeServer(Content);

        await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { }));
        Assert.False(File.Exists(Target(file)));
    }

    [Theory]
    [InlineData("handy-computer/Test-gguf", "main", "Test.gguf")]
    [InlineData("handy-computer/Test-gguf", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "Test.gguf")]
    [InlineData("handy-computer/../evil", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Test.gguf")]
    [InlineData("handy-computer", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Test.gguf")]
    [InlineData("handy-computer/Test-gguf", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "../Test.gguf")]
    [InlineData("handy-computer/Test-gguf", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "sub/Test.gguf")]
    [InlineData("handy-computer/Test-gguf", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Test.zip")]
    [InlineData("handy-computer/Test-gguf", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Test.exe")]
    public async Task OnlyAPlainGgufAtAnImmutableCommitIsFetched(string repository, string revision, string fileName)
    {
        var file = new GgufFile(repository, revision, fileName, new string('a', 64), 10, "Q4_K_M");
        Assert.NotNull(GgufDownload.Refusal(file));
        var server = new FakeServer(Content);
        await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { }));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public void AChecksumOrSizeThatIsNotOneIsRefused()
    {
        Assert.NotNull(GgufDownload.Refusal(FileFor(Content, sha256: "abc")));
        Assert.NotNull(GgufDownload.Refusal(FileFor(Content) with { Bytes = 0 }));
    }

    [Fact]
    public void ThePinnedModelsAreAccepted()
    {
        foreach (var spec in TranscribeCppModels.All)
        {
            Assert.Null(GgufDownload.Refusal(spec.File));
            Assert.Equal("huggingface.co", spec.File.Url.Host);
            Assert.Contains("/resolve/" + spec.File.Revision + "/", spec.File.Url.AbsolutePath);
        }
    }

    /// <summary>Serves <c>content</c> like Hugging Face's file server: 200, or 206 for a Range request.</summary>
    [Fact]
    public async Task ARefusedDownloadSaysWhoRefusedWithoutWorkingAroundIt()
    {
        var file = FileFor(Content);
        var refused = await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(new FakeServer(Content) { Status = HttpStatusCode.Forbidden }), _ => long.MaxValue).InstallAsync(file, folder, _ => { }));
        Assert.StartsWith("Téléchargement refusé (HTTP 403). Sur un réseau d’entreprise", refused.Message, StringComparison.Ordinal);
        Assert.Contains("huggingface.co", refused.Message, StringComparison.Ordinal);

        using var zscaler = new HttpResponseMessage(HttpStatusCode.Forbidden);
        zscaler.Headers.Server.ParseAdd("Zscaler/6.2");
        Assert.Equal("Zscaler", GgufDownload.NetworkFilterName(zscaler));
        Assert.StartsWith("Le filtre réseau de votre entreprise (Zscaler) a refusé", GgufDownload.RefusalSentence(403, "Zscaler"), StringComparison.Ordinal);
        using var huggingFace = new HttpResponseMessage(HttpStatusCode.Forbidden);
        huggingFace.Headers.Server.ParseAdd("AmazonS3");
        Assert.Null(GgufDownload.NetworkFilterName(huggingFace));
        Assert.Equal("Téléchargement impossible : le serveur a répondu 500.", GgufDownload.RefusalSentence(500, null));
    }

    private static readonly GgufMirror Mirror = new("unsloth/Test-GGUF", new string('b', 40));

    [Fact]
    public async Task WhenHuggingFaceRefusesTheSameFileComesFromModelScopeAndIsChecked()
    {
        var file = FileFor(Content) with { Mirror = Mirror };
        var server = new FakeServer(Content) { StatusByHost = { ["huggingface.co"] = HttpStatusCode.Forbidden } };

        await new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { });

        Assert.Equal([file.Url, file.MirrorUrl!], server.Requests);
        Assert.Equal("https://modelscope.cn/models/unsloth/Test-GGUF/resolve/" + new string('b', 40) + "/Test-Q5_K_M.gguf", file.MirrorUrl!.AbsoluteUri);
        Assert.Equal(Content, await File.ReadAllBytesAsync(Target(file)));
    }

    [Fact]
    public async Task ModelScopeResumesWhatHuggingFaceAlreadySent()
    {
        var file = FileFor(Content) with { Mirror = Mirror };
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Target(file) + GgufDownload.PartialSuffix, Content[..120_000]);
        var server = new FakeServer(Content) { StatusByHost = { ["huggingface.co"] = HttpStatusCode.Forbidden } };

        await new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { });

        Assert.Equal(120_000, server.Ranges[^1]!.Ranges.Single().From);
        Assert.Equal(Content, await File.ReadAllBytesAsync(Target(file)));
    }

    [Fact]
    public async Task WhenBothOfficialSourcesAreRefusedTheMessageSaysSoAndNothingElseIsTried()
    {
        var file = FileFor(Content) with { Mirror = Mirror };
        var server = new FakeServer(Content)
        {
            StatusByHost = { ["huggingface.co"] = HttpStatusCode.Forbidden, ["modelscope.cn"] = HttpStatusCode.Forbidden },
            ServerHeader = "Zscaler/6.2",
        };

        var error = await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { }));

        Assert.Equal(2, server.Requests.Count);
        Assert.StartsWith("Le filtre réseau de votre entreprise (Zscaler) refuse les deux sources officielles du modèle : "
            + "Hugging Face (HTTP 403) et ModelScope (HTTP 403).", error.Message, StringComparison.Ordinal);
        Assert.Contains("ne le contourne pas", error.Message, StringComparison.Ordinal);
        Assert.Contains("modelscope.cn", error.Message, StringComparison.Ordinal);
        Assert.Contains("Ouvrir le dossier du modèle", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Target(file)));
    }

    [Fact]
    public async Task AHuggingFaceThatCannotBeReachedAlsoFallsBack()
    {
        var file = FileFor(Content) with { Mirror = Mirror };
        var unreachable = new FakeServer(Content) { UnreachableHosts = { "huggingface.co" }, StatusByHost = { ["modelscope.cn"] = HttpStatusCode.NotFound } };

        var error = await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(unreachable), _ => long.MaxValue).InstallAsync(file, folder, _ => { }));
        Assert.StartsWith("Les deux sources officielles du modèle ont refusé le téléchargement : Hugging Face (connexion impossible) et ModelScope (HTTP 404).",
            error.Message, StringComparison.Ordinal);

        var server = new FakeServer(Content) { UnreachableHosts = { "huggingface.co" } };
        await new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { });
        Assert.Equal(Content, await File.ReadAllBytesAsync(Target(file)));
    }

    [Fact]
    public async Task WithoutAMirrorOrForAFileThatFailsItsCheckModelScopeIsNeverAsked()
    {
        var alone = FileFor(Content);
        var server = new FakeServer(Content) { StatusByHost = { ["huggingface.co"] = HttpStatusCode.Forbidden } };
        await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(alone, folder, _ => { }));
        Assert.Single(server.Requests);

        var corrupt = FileFor(Content, sha256: new string('0', 64)) with { Mirror = Mirror };
        var served = new FakeServer(Content);
        var error = await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(served), _ => long.MaxValue).InstallAsync(corrupt, folder, _ => { }));
        Assert.Contains("SHA-256", error.Message);
        Assert.Equal("huggingface.co", served.Requests.Single().Host);
    }

    [Theory]
    [InlineData("unsloth/Test-GGUF", "master")]
    [InlineData("unsloth/../evil", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    [InlineData("unsloth", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    public void AMirrorThatIsNotAPinnedRepositoryIsRefused(string repository, string revision)
    {
        Assert.Null(GgufDownload.Refusal(FileFor(Content) with { Mirror = Mirror }));
        Assert.NotNull(GgufDownload.Refusal(FileFor(Content) with { Mirror = new GgufMirror(repository, revision) }));
    }

    [Fact]
    public void EveryQwen4FileHasItsModelScopeCopyAtAPinnedCommit()
    {
        var qwen4 = LocalLlmCatalog.Models.Where(model => model.Id.StartsWith("qwen4-", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, qwen4.Count);
        foreach (var file in qwen4.SelectMany(model => model.ExtraParts.Prepend(model.Weights).Append(model.Projector!)))
        {
            Assert.Null(GgufDownload.Refusal(file));
            Assert.Equal("modelscope.cn", file.MirrorUrl!.Host);
            Assert.Equal("unsloth/Qwen4-35B-A3B-GGUF", file.Mirror!.Repository);
            Assert.EndsWith(file.Url.AbsolutePath.Split("/resolve/" + file.Revision)[1], file.MirrorUrl.AbsolutePath, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ARefusalNamesTheAddressTheRoadAndWhatTheBlockPageSaid()
    {
        var file = FileFor(Content);
        var page = "<html><head><title>Website blocked</title><style>body{color:red}</style><script>var x = 1;</script></head>"
            + "<body><h1>Website blocked</h1><p>Your organization&#39;s policy does not allow downloading files of this type.</p>"
            + "<p>URL: https://cdn.example.net/file.gguf?X-Amz-Signature=secret123&amp;Expires=1</p><p>User: jean.dupont@exemple.fr</p></body></html>";
        var server = new FakeServer(Content) { Status = HttpStatusCode.Forbidden, RefusalBody = page, ServerHeader = "Zscaler/6.2" };

        var error = await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { }));

        Assert.StartsWith("Le filtre réseau de votre entreprise (Zscaler) a refusé", error.Message, StringComparison.Ordinal);
        Assert.Contains("adresse refusée " + file.Url.AbsoluteUri, error.Message, StringComparison.Ordinal);
        Assert.Contains("connexion ", error.Message, StringComparison.Ordinal);
        Assert.Contains("« Website blocked : Your organization's policy does not allow downloading files of this type.", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret123", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("jean.dupont", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("color:red", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("var x", error.Message, StringComparison.Ordinal);
        Assert.Equal(file.Url.AbsoluteUri, error.RefusedAddress);
    }

    [Fact]
    public void APageExcerptIsShortPlainTextAndABinaryOrEmptyPageGivesNone()
    {
        Assert.Null(GgufDownload.PageExcerpt("   "));
        Assert.Equal("{ \"Code\": 10010205001, \"Message\": \"forbidden\" }", GgufDownload.PageExcerpt("{ \"Code\": 10010205001,\n \"Message\": \"forbidden\" }"));
        var longPage = "<title>Blocked</title>" + string.Concat(Enumerable.Repeat("mot ", 200));
        var excerpt = GgufDownload.PageExcerpt(longPage)!;
        Assert.StartsWith("Blocked : mot mot", excerpt, StringComparison.Ordinal);
        Assert.True(excerpt.Length <= GgufDownload.ExcerptLength + 1);
        Assert.EndsWith("…", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProxyThatAsksForAnIdentityPointsToTheWindowsSessionSetting()
    {
        var file = FileFor(Content) with { Mirror = Mirror };
        var server = new FakeServer(Content) { Status = HttpStatusCode.ProxyAuthenticationRequired };

        var error = await Assert.ThrowsAsync<GgufDownloadException>(() =>
            new GgufDownload(new HttpClient(server), _ => long.MaxValue).InstallAsync(file, folder, _ => { }));

        Assert.Contains("HTTP 407", error.Message, StringComparison.Ordinal);
        Assert.Contains("« Utiliser ma session Windows »", error.Message, StringComparison.Ordinal);
        Assert.Contains("ModelScope : adresse refusée https://modelscope.cn/models/", error.Message, StringComparison.Ordinal);
        Assert.StartsWith("Le proxy demande une identification (HTTP 407)", GgufDownload.RefusalSentence(407, null), StringComparison.Ordinal);
    }

    [Fact]
    public void TheDownloadSaysHonestlyWhoAsks()
    {
        Assert.StartsWith("PleyCompanion-Windows/", GgufDownload.UserAgent, StringComparison.Ordinal);
        Assert.DoesNotContain("Mozilla", GgufDownload.UserAgent, StringComparison.Ordinal);
        Assert.True(GgufDownload.UserAgent.All(character => character is >= ' ' and <= '~'));
    }

    private sealed class FakeServer(byte[] content) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        public List<RangeHeaderValue?> Ranges { get; } = [];
        public bool HonoursRanges { get; init; } = true;
        public HttpStatusCode? Status { get; init; }
        public Dictionary<string, HttpStatusCode> StatusByHost { get; } = [];
        public HashSet<string> UnreachableHosts { get; } = [];
        public string? ServerHeader { get; init; }
        public string? RefusalBody { get; init; }
        public int? StallAfterBytes { get; init; }
        public long BytesSent { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            Ranges.Add(request.Headers.Range);
            var host = request.RequestUri!.Host;
            if (UnreachableHosts.Contains(host)) throw new HttpRequestException(HttpRequestError.NameResolutionError, "Hôte introuvable");
            if ((Status ?? (StatusByHost.TryGetValue(host, out var byHost) ? byHost : null)) is { } status)
            {
                var refused = new HttpResponseMessage(status) { RequestMessage = request };
                if (RefusalBody is not null) refused.Content = new StringContent(RefusalBody, System.Text.Encoding.UTF8, "text/html");
                if (ServerHeader is not null) refused.Headers.Server.ParseAdd(ServerHeader);
                return Task.FromResult(refused);
            }
            var from = HonoursRanges && request.Headers.Range?.Ranges.Single().From is { } start ? (int)start : 0;
            var body = content[from..];
            BytesSent += body.Length;
            HttpContent payload = StallAfterBytes is { } stall
                ? new StreamContent(new StallingStream(body, stall))
                : new ByteArrayContent(body);
            payload.Headers.ContentLength = body.Length;
            var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = payload };
            if (from > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, content.Length - 1, content.Length);
            return Task.FromResult(response);
        }
    }

    /// <summary>Gives the first bytes, then waits until the download is cancelled (a connection that stops sending).</summary>
    private sealed class StallingStream(byte[] body, int stallAfter) : Stream
    {
        private int position;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (position >= stallAfter)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return 0;
            }
            var count = Math.Min(buffer.Length, stallAfter - position);
            body.AsMemory(position, count).CopyTo(buffer);
            position += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
