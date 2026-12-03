// Ports Sherpa/ModelDownload.swift: fetching a sherpa-onnx model archive (Kokoro's voice,
// Parakeet's hearing): download, check against a pinned SHA-256, unpack into
// the models folder. Since the voice catalog, the archive download resumes after a failure (Catalog/ResumableDownload).
// Also the conditions an automatic download waits for.
//
// The archives are .tar.bz2; .NET reads tar but not bzip2, so Windows' own tar.exe (bsdtar, in
// System32 since Windows 10 1803) unpacks them, as /usr/bin/tar does on the Mac.

using System.Security.Cryptography;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Providers;

namespace OpenClicky.Core.Speech;

public sealed record ModelDownload(Uri Url, string Sha256, long Bytes)
{
    /// <summary>
    /// The archive entries to unpack (paths inside the archive); null: everything. sherpa-onnx's Whisper archives hold
    /// the full-precision files beside the int8 ones the app uses: unpacking only these saves up to a gigabyte on disk.
    /// </summary>
    public IReadOnlyList<string>? Members { get; init; }

    /// <summary>The free space an automatic download asks for: the archive and the unpacked model
    /// side by side, with room to spare.</summary>
    public const long AutomaticDownloadFreeSpace = 2_000_000_000;

    /// <summary>Windows' bsdtar.</summary>
    public static string TarExecutablePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");

    /// <summary>Downloads (resuming a partial archive), checks and unpacks into <paramref name="folder"/>, reporting the fraction downloaded.</summary>
    public async Task InstallAsync(string folder, Action<double> progress, IProcessRunner unpacker, CancellationToken cancellationToken = default,
        Func<string, bool>? validateStaging = null)
    {
        Directory.CreateDirectory(folder);
        var archive = ArchivePath(folder);
        // The archive and its unpacked files side by side: about twice the archive.
        await Catalog.ResumableDownload.FetchAsync(Url, Sha256, Bytes, archive, written => progress(Math.Min(1, written / (double)Bytes)),
            cancellationToken, extraSpace: Bytes * 2).ConfigureAwait(false);
        try
        {
            await UnpackAsync(archive, folder, unpacker, cancellationToken, validateStaging, Members).ConfigureAwait(false);
        }
        finally
        {
            TryDelete(archive);
        }
    }

    /// <summary>Where the archive is downloaded (and its ".partial" while it downloads), inside the model's folder.</summary>
    public string ArchivePath(string folder) => Path.Combine(folder, Path.GetFileName(Url.AbsolutePath));

    /// <summary>« Annuler »: drops the partial archive a cancelled download left in <paramref name="folder"/>.</summary>
    public void DiscardPartial(string folder) => Catalog.ResumableDownload.DiscardPartial(ArchivePath(folder));

    /// <summary>The file's SHA-256, lower-case hex.</summary>
    public static string Sha256Of(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>
    /// Unpacks into a staging folder beside the model, then moves what it holds into <paramref name="folder"/>. Unpacked
    /// in place, a model's files exist long before they are whole (Parakeet's 650 MB encoder takes half a minute), and
    /// IsInstalled only checks that they exist: on a fresh install the voice and hands-free used Kokoro and Parakeet
    /// mid-unpack and failed with "the offline speech model didn't load" (2026-10-29). A folder move on one volume is
    /// immediate, so the model appears whole or not at all.
    /// </summary>
    internal static async Task UnpackAsync(string archive, string folder, IProcessRunner unpacker, CancellationToken cancellationToken,
        Func<string, bool>? validateStaging = null, IReadOnlyList<string>? members = null)
    {
        var staging = Path.Combine(folder, ".unpacking");
        TryDeleteFolder(staging);
        Directory.CreateDirectory(staging);
        try
        {
            var result = await unpacker.RunAsync(new ProcessLaunchRequest
            {
                Command = TarExecutablePath,
                Arguments = TarArguments(archive, staging, members),
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0) throw ModelDownloadException.UnpackFailed($"tar s’est arrêté avec le code {result.ExitCode}");
            cancellationToken.ThrowIfCancellationRequested();
            if (InspectUnpacked(staging) is { } unsafeEntry) throw ModelDownloadException.UnpackFailed(unsafeEntry);
            if (validateStaging is not null && !validateStaging(staging))
                throw ModelDownloadException.UnpackFailed("les fichiers requis sont absents");
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var entry in Directory.EnumerateFileSystemEntries(staging))
            {
                var destination = Path.Combine(folder, Path.GetFileName(entry));
                if (Directory.Exists(entry))
                {
                    TryDeleteFolder(destination);
                    Directory.Move(entry, destination);
                }
                else
                {
                    File.Move(entry, destination, overwrite: true);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw ModelDownloadException.UnpackFailed(error.Message);
        }
        finally
        {
            TryDeleteFolder(staging);
        }
    }

    /// <summary>
    /// Checks what an archive put in the staging folder before anything moves into the models folder: no link or other
    /// reparse point (a link could point outside the folder), no file Windows could run. bsdtar already refuses absolute
    /// paths and ".." (its secure defaults, no -P). Null when the content is safe, else the reason.
    /// </summary>
    internal static string? InspectUnpacked(string staging)
    {
        foreach (var entry in new DirectoryInfo(staging).EnumerateFileSystemInfos("*", new EnumerationOptions
                 { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false, ReturnSpecialDirectories = false }))
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || entry.LinkTarget is not null) return $"lien refusé dans l’archive ({entry.Name})";
            if (entry is FileInfo && Catalog.VoiceCatalogValidator.HasForbiddenExtension(entry.Name)) return $"fichier exécutable refusé dans l’archive ({entry.Name})";
        }
        return null;
    }

    /// <summary>bsdtar's arguments: unpack <paramref name="archive"/> into <paramref name="staging"/>, only <paramref name="members"/> when given.</summary>
    internal static IReadOnlyList<string> TarArguments(string archive, string staging, IReadOnlyList<string>? members) =>
        [ "-xjf", archive, "-C", staging, .. members ?? [] ];

    private static void TryDeleteFolder(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    // MARK: Automatic downloads

    /// <summary>Free bytes on the drive holding <paramref name="path"/> (the models folder by default); 0 when unknown.</summary>
    public static long FreeSpace(string? path = null)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path ?? Configuration.OpenClickyPaths.AppDataDirectory));
            return string.IsNullOrEmpty(root) ? 0 : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Offline, a phone hotspot or a metered connection: an automatic download waits for the next launch.</summary>
    public static bool NetworkIsExpensiveOrConstrained(INetworkReachability network) =>
        !network.IsOnline || network.IsMetered || network.IsConstrained;
}

public sealed class ModelDownloadException(string message) : Exception(message)
{
    public static ModelDownloadException DownloadFailed(string reason) => new($"Échec du téléchargement : {reason}.");
    public static ModelDownloadException UnpackFailed(string reason) => new($"Échec de l’extraction : {reason}.");
}

/// <summary>What a model download is doing, as Settings shows it. Compare with ==.</summary>
public abstract record ModelInstallState
{
    private ModelInstallState() { }

    public sealed record NotInstalledState : ModelInstallState;
    public sealed record DownloadingState(double Fraction) : ModelInstallState;
    public sealed record UnpackingState : ModelInstallState;
    public sealed record RemovingState : ModelInstallState;
    public sealed record InstalledState : ModelInstallState;
    public sealed record FailedState(string Message) : ModelInstallState;

    public static ModelInstallState NotInstalled { get; } = new NotInstalledState();
    public static ModelInstallState Unpacking { get; } = new UnpackingState();
    public static ModelInstallState Removing { get; } = new RemovingState();
    public static ModelInstallState Installed { get; } = new InstalledState();
    public static ModelInstallState Downloading(double fraction) => new DownloadingState(fraction);
    public static ModelInstallState Failed(string message) => new FailedState(message);

    public bool IsBusy => this is DownloadingState or UnpackingState or RemovingState;

    /// <summary>The whole percent a download shows (0 to 100).</summary>
    public static int Percent(double fraction) => (int)Math.Floor(Math.Clamp(double.IsNaN(fraction) ? 0 : fraction, 0, 1) * 100);

    /// <summary>True when <paramref name="next"/> would show the same thing as <paramref name="previous"/>: two download
    /// progress reports on the same whole percent. Any other change of state always counts.</summary>
    public static bool IsSameStep(ModelInstallState? previous, ModelInstallState next) =>
        previous is DownloadingState before && next is DownloadingState after && Percent(before.Fraction) == Percent(after.Fraction);
}
