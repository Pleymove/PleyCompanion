// Pley Local : le moteur llama.cpp installé par l’application, vérifié par SHA-256 avant d’être ouvert, sans jamais rien
// écrire hors de son dossier, et retrouvé seulement quand son marqueur correspond à la version épinglée.

using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using OpenClicky.Core.LocalLlm;

namespace OpenClicky.Core.Tests.LocalLlm;

public sealed class LlamaCppInstallerTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "pley-local-engine-" + Guid.NewGuid().ToString("N"));

    public LlamaCppInstallerTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void EveryPinnedPackageComesFromTheOfficialReleaseWithAChecksum()
    {
        Assert.NotEmpty(LlamaCppRelease.Packages);
        foreach (var package in LlamaCppRelease.Packages)
        {
            Assert.NotEmpty(package.Archives);
            foreach (var archive in package.Archives)
            {
                Assert.Equal("github.com", archive.Url.Host);
                Assert.StartsWith($"/ggml-org/llama.cpp/releases/download/{LlamaCppRelease.Tag}/", archive.Url.AbsolutePath, StringComparison.Ordinal);
                Assert.Matches("^[0-9a-f]{64}$", archive.Sha256);
                Assert.NotEqual(new string('0', 64), archive.Sha256);
                Assert.True(archive.Bytes > 1_000_000);
                Assert.EndsWith(".zip", archive.FileName, StringComparison.Ordinal);
            }
        }
        Assert.Equal(LlamaBackend.Cpu, LlamaCppRelease.ProcessorPackage(CpuArchitecture.X64).Backend);
        Assert.Equal(CpuArchitecture.Arm64, LlamaCppRelease.ProcessorPackage(CpuArchitecture.Arm64).Architecture);
        Assert.Equal(CpuArchitecture.X64, LlamaCppRelease.ProcessorPackage(CpuArchitecture.Other).Architecture);
    }

    [Fact]
    public async Task APackageIsDownloadedCheckedAndFoundAgain()
    {
        var zip = Zip(("llama-server.exe", "server"), ("ggml.dll", "lib"), ("sub/readme.txt", "doc"));
        var package = Package(zip);
        var progress = new List<double>();
        using var client = new HttpClient(new Serve(zip));

        var server = await LlamaCppInstaller.InstallAsync(package, folder, progress.Add, client: client, freeSpace: _ => long.MaxValue);

        Assert.Equal(server, LlamaCppInstaller.ServerPath(package, folder));
        Assert.Equal("server", File.ReadAllText(server));
        Assert.True(File.Exists(Path.Combine(LlamaCppInstaller.FolderFor(package, folder), "sub", "readme.txt")));
        Assert.Equal(1, progress[^1]);
        Assert.False(Directory.Exists(LlamaCppInstaller.FolderFor(package, folder) + ".installing"));
        Assert.Empty(Directory.GetFiles(Path.Combine(folder, "llama.cpp", "_downloads")));

        Assert.True(LlamaCppInstaller.Remove(package, folder));
        Assert.Null(LlamaCppInstaller.ServerPath(package, folder));
    }

    [Fact]
    public async Task AnArchiveWithTheWrongChecksumIsNeverOpened()
    {
        var zip = Zip(("llama-server.exe", "server"));
        var package = Package(zip) with { Archives = [new EngineArchive("llama-test.zip", zip.Length, new string('a', 64))] };
        using var client = new HttpClient(new Serve(zip));

        await Assert.ThrowsAsync<LlamaCppInstallException>(() =>
            LlamaCppInstaller.InstallAsync(package, folder, _ => { }, client: client, freeSpace: _ => long.MaxValue));

        Assert.Null(LlamaCppInstaller.ServerPath(package, folder));
        Assert.False(Directory.Exists(LlamaCppInstaller.FolderFor(package, folder)));
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData("sub/../../evil.dll")]
    [InlineData("C:/Windows/evil.dll")]
    [InlineData("/etc/evil")]
    public void APathLeavingThePackageFolderIsRefused(string entry)
    {
        var archive = Path.Combine(folder, "evil.zip");
        File.WriteAllBytes(archive, Zip(("llama-server.exe", "server"), (entry, "evil")));
        var destination = Path.Combine(folder, "out");

        Assert.Throws<LlamaCppInstallException>(() => LlamaCppInstaller.ExtractSafely(archive, destination));
        Assert.False(File.Exists(Path.Combine(folder, "evil.dll")));
    }

    [Fact]
    public void AMarkerFromAnotherVersionOrPointingOutsideIsIgnored()
    {
        var package = LlamaCppRelease.ProcessorPackage(CpuArchitecture.X64);
        var target = LlamaCppInstaller.FolderFor(package, folder);
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "llama-server.exe"), "x");
        File.WriteAllText(Path.Combine(folder, "outside.exe"), "x");

        File.WriteAllText(Path.Combine(target, LlamaCppInstaller.MarkerFile),
            $$"""{"Tag":"b1","Package":"{{package.Id}}","Server":"llama-server.exe","InstalledAt":"2026-12-04T00:00:00+00:00"}""");
        Assert.Null(LlamaCppInstaller.ServerPath(package, folder));

        File.WriteAllText(Path.Combine(target, LlamaCppInstaller.MarkerFile),
            $$"""{"Tag":"{{LlamaCppRelease.Tag}}","Package":"{{package.Id}}","Server":"../../outside.exe","InstalledAt":"2026-12-04T00:00:00+00:00"}""");
        Assert.Null(LlamaCppInstaller.ServerPath(package, folder));

        File.WriteAllText(Path.Combine(target, LlamaCppInstaller.MarkerFile), "{ pas du json");
        Assert.Null(LlamaCppInstaller.ServerPath(package, folder));

        File.WriteAllText(Path.Combine(target, LlamaCppInstaller.MarkerFile),
            $$"""{"Tag":"{{LlamaCppRelease.Tag}}","Package":"{{package.Id}}","Server":"llama-server.exe","InstalledAt":"2026-12-04T00:00:00+00:00"}""");
        Assert.Equal(Path.Combine(target, "llama-server.exe"), LlamaCppInstaller.ServerPath(package, folder));
    }

    [Fact]
    public void OlderEnginesAreListedForCleanup()
    {
        Directory.CreateDirectory(Path.Combine(folder, "llama.cpp", "b1000-cpu-x64"));
        Directory.CreateDirectory(Path.Combine(folder, "llama.cpp", LlamaCppRelease.Tag + "-cpu-x64"));
        Directory.CreateDirectory(Path.Combine(folder, "llama.cpp", "_downloads"));

        var stale = LlamaCppInstaller.StaleFolders(folder);

        Assert.Equal(["b1000-cpu-x64"], stale.Select(Path.GetFileName));
    }

    private static LlamaCppPackage Package(byte[] zip) =>
        new("test-x64", LlamaBackend.Cpu, CpuArchitecture.X64, "Test",
            [new EngineArchive("llama-test.zip", zip.Length, Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant())]);

    private static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(content);
            }
        }
        return memory.ToArray();
    }

    private sealed class Serve(byte[] content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("github.com", request.RequestUri!.Host);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
        }
    }
}
