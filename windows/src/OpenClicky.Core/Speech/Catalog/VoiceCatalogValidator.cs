// The security rules every catalog entry must pass before the model manager shows it (windows/docs/voice-catalog.md,
// « Règles de validation »). A refused entry is dropped with its reason; the rest of the catalog is kept.

using System.Text.RegularExpressions;

namespace OpenClicky.Core.Speech.Catalog;

public sealed record CatalogIssue(string ModelId, string Reason);

public sealed record CatalogValidation(IReadOnlyList<VoiceCatalogModel> Accepted, IReadOnlyList<CatalogIssue> Refused);

public static partial class VoiceCatalogValidator
{
    /// <summary>The largest single file a catalog may announce (Voxtral Small 24B Q8_0 is about 26 GB).</summary>
    public const long MaxFileBytes = 40L * 1024 * 1024 * 1024;

    /// <summary>The largest manifest the app reads (and the largest signature file).</summary>
    public const int MaxManifestBytes = 2 * 1024 * 1024;

    public const int MaxModels = 500;

    /// <summary>Extensions never downloaded nor unpacked: Windows could run them.</summary>
    public static readonly IReadOnlySet<string> ForbiddenExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi",
        ".msp", ".mst", ".scr", ".com", ".lnk", ".url", ".reg", ".hta", ".cpl", ".jar", ".appx", ".msix", ".application", ".pif",
        ".inf", ".ocx", ".drv", ".efi",
    };

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{1,62})[a-z0-9]$")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256Pattern();

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex CommitPattern();

    /// <summary>Checks the whole manifest: header first (null when acceptable, else the reason), then each entry.</summary>
    public static string? CheckHeader(VoiceCatalogManifest manifest, string appVersion)
    {
        if (manifest.SchemaVersion < 1 || manifest.SchemaVersion > VoiceCatalogManifest.SupportedSchemaVersion)
            return $"schéma {manifest.SchemaVersion} non pris en charge";
        if (manifest.CatalogVersion <= 0) return "version du catalogue absente";
        if (manifest.Models is null || manifest.Models.Count > MaxModels) return "liste de modèles absente ou trop longue";
        if (!VersionText.IsAtLeast(appVersion, manifest.MinAppVersion)) return "catalogue prévu pour une version plus récente";
        return null;
    }

    public static CatalogValidation Validate(IEnumerable<VoiceCatalogModel> models)
    {
        var accepted = new List<VoiceCatalogModel>();
        var refused = new List<CatalogIssue>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in models)
        {
            if (model is null) continue;
            var reason = Check(model);
            if (reason is null && !ids.Add(model.Id)) reason = "identifiant en double";
            if (reason is null && model.Download is { StorageFolder: var folder } && !folders.Add(folder)) reason = "dossier de stockage en double";
            if (reason is null && model.Origin is not (VoiceCatalogModel.Origins.BuiltIn or VoiceCatalogModel.Origins.Handy or VoiceCatalogModel.Origins.SherpaOnnx))
                reason = "origine inconnue";
            if (reason is null) accepted.Add(Normalize(model));
            else refused.Add(new CatalogIssue(model.Id ?? "", reason));
        }
        return new(accepted, refused);
    }

    /// <summary>A non-commercial or unclear licence can never be recommended: such an entry moves to the restricted list.</summary>
    private static VoiceCatalogModel Normalize(VoiceCatalogModel model) =>
        model.Tier == VoiceModelTier.Recommended && model.License.CommercialUse != CommercialUse.Allowed
            ? model with { Tier = VoiceModelTier.Restricted, Rank = null }
            : model;

    /// <summary>Null when the entry is acceptable, else the reason it is refused.</summary>
    public static string? Check(VoiceCatalogModel model)
    {
        if (string.IsNullOrEmpty(model.Id) || !IdPattern().IsMatch(model.Id)) return "identifiant invalide";
        if (!Enum.IsDefined(model.Kind)) return "type inconnu";
        if (!Enum.IsDefined(model.Tier)) return "rang inconnu";
        if (!Enum.IsDefined(model.Streaming)) return "mode de diffusion inconnu";
        if (string.IsNullOrWhiteSpace(model.Name) || model.Name.Length > 80) return "nom invalide";
        if (string.IsNullOrWhiteSpace(model.Engine) || model.Engine.Length > 64) return "moteur absent";
        if (model.Languages is { } languages && languages.Any(code => string.IsNullOrEmpty(code) || code.Length > 8 || !code.All(char.IsAsciiLetterLower)))
            return "code de langue invalide";
        if (model.License is null || !Enum.IsDefined(model.License.CommercialUse)) return "licence absente";
        if (model.License.Url is { } licenseUrl && !IsHttps(licenseUrl)) return "adresse de licence invalide";
        if (model.Homepage is { } homepage && !IsHttps(homepage)) return "adresse de la fiche invalide";
        if (model.Hardware is null) return "matériel absent";
        if (model.Download is { } download)
        {
            if (CheckDownload(download) is { } downloadIssue) return downloadIssue;
        }
        else if (string.IsNullOrWhiteSpace(model.Blocked)) return "téléchargement absent";
        if (model.Blocked is { Length: > 200 }) return "motif de blocage trop long";
        foreach (var variant in model.Variants ?? [])
        {
            if (variant is null || !BuiltInEngines.SafeName(variant.Name) || variant.File is null || CheckFile(variant.File, requirePath: true) is not null)
                return "variante invalide";
        }
        if (model.Variants is { Count: > 16 }) return "trop de variantes";
        if (model.EngineOptions is { } options && options.Any(pair => !BuiltInEngines.SafeName(pair.Key) || pair.Value is null || pair.Value.Length > 128
                || pair.Value.Contains("://", StringComparison.Ordinal) || pair.Value.Contains('\\') || pair.Value.Contains('/') || pair.Value.Contains("..", StringComparison.Ordinal)))
            return "option de moteur invalide";
        if (model.Sample is { } sample && CheckSample(sample) is { } sampleIssue) return sampleIssue;
        foreach (var voice in model.Voices ?? [])
        {
            if (voice is null || string.IsNullOrEmpty(voice.Id) || voice.Id.Length > 64 || !voice.Id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
                return "voix invalide";
            if (voice.Sample is { } voiceSample && CheckSample(voiceSample) is { } voiceIssue) return voiceIssue;
        }
        foreach (var benchmark in model.Benchmarks ?? [])
        {
            if (benchmark is null || string.IsNullOrEmpty(benchmark.Metric) || !IsHttps(benchmark.Source) || double.IsNaN(benchmark.Value) || double.IsInfinity(benchmark.Value))
                return "mesure sans source";
        }
        return null;
    }

    private static string? CheckDownload(VoiceModelDownload download)
    {
        if (!IsSafeRelativePath(download.StorageFolder, allowSubfolders: false)) return "dossier de stockage invalide";
        if (download.ArchiveFolder.Length > 0 && !IsSafeRelativePath(download.ArchiveFolder, allowSubfolders: false)) return "dossier de l’archive invalide";
        if (download.InstalledBytes is < 0 or > MaxFileBytes * 2) return "taille installée invalide";
        switch (download.Format)
        {
            case VoiceModelDownload.TarBz2:
                if (download.Archive is not { } archive || CheckFile(archive, requirePath: false) is { } archiveIssue) return "archive invalide";
                if (download.Files is { Count: > 0 }) return "archive et fichiers à la fois";
                if (download.Members is { } members && (members.Count == 0 || members.Any(member => !IsSafeRelativePath(member, allowSubfolders: true) || HasForbiddenExtension(member))))
                    return "entrée d’archive invalide";
                return null;
            case VoiceModelDownload.PlainFiles:
                if (download.Archive is not null || download.Files is not { Count: > 0 } files || files.Count > 64) return "liste de fichiers invalide";
                if (files.Any(file => file is null || CheckFile(file, requirePath: true) is not null)) return "fichier invalide";
                if (files.Select(file => file.Path!.ToLowerInvariant()).Distinct().Count() != files.Count) return "fichier en double";
                return null;
            case BuiltInEngines.AppManagedFormat:
                // Pocket TTS: the URLs are pinned in the app's code; the catalog may not add any.
                return download.Archive is null && download.Files is null ? null : "téléchargement géré par l’application";
            default:
                return "format de téléchargement inconnu";
        }
    }

    private static string? CheckFile(VoiceModelFile file, bool requirePath)
    {
        if (!IsAllowedDownloadUrl(file.Url)) return "adresse non autorisée";
        if (!Sha256Pattern().IsMatch(file.Sha256 ?? "")) return "somme SHA-256 invalide";
        if (file.Bytes <= 0 || file.Bytes > MaxFileBytes) return "taille invalide";
        if (requirePath && (!IsSafeRelativePath(file.Path, allowSubfolders: true) || HasForbiddenExtension(file.Path!))) return "chemin invalide";
        if (HasForbiddenExtension(new Uri(file.Url).AbsolutePath)) return "fichier exécutable refusé";
        return null;
    }

    private static string? CheckSample(VoiceModelSample sample)
    {
        if (!IsAllowedDownloadUrl(sample.Url)) return "adresse d’échantillon non autorisée";
        if (!Sha256Pattern().IsMatch(sample.Sha256 ?? "")) return "échantillon sans SHA-256";
        if (sample.Bytes <= 0 || sample.Bytes > 5 * 1024 * 1024) return "échantillon trop gros";
        var path = new Uri(sample.Url).AbsolutePath;
        return path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ? null : "échantillon dans un format inattendu";
    }

    /// <summary>
    /// https only, no credentials, no port, and one of the sources the catalog may use: GitHub release downloads, Hugging
    /// Face files at an immutable 40-hex commit (never a branch such as main), or this repository's raw files (samples).
    /// </summary>
    public static bool IsAllowedDownloadUrl(string? text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url)) return false;
        if (url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length > 0 || url.Query.Length > 0 || url.Fragment.Length > 0) return false;
        var segments = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment is "." or "..")) return false;
        switch (url.Host.ToLowerInvariant())
        {
            case "github.com":
                // /<owner>/<repo>/releases/download/<tag>/<file>
                return segments.Length >= 6 && segments[2] == "releases" && segments[3] == "download";
            case "huggingface.co":
                // /<owner>/<repo>/resolve/<commit>/<path…>
                var resolve = Array.IndexOf(segments, "resolve");
                return resolve == 2 && segments.Length > resolve + 2 && CommitPattern().IsMatch(segments[resolve + 1]);
            case "raw.githubusercontent.com":
                return segments.Length >= 4 && segments[0] == "Pleymove" && segments[1] == "PleyCompanion";
            default:
                return false;
        }
    }

    private static bool IsHttps(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps && url.UserInfo.Length == 0;

    /// <summary>A relative path with '/' separators: no root, drive, '..', '\', ':', control characters or empty segment.</summary>
    public static bool IsSafeRelativePath(string? path, bool allowSubfolders)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 260) return false;
        if (path.Any(c => char.IsControl(c) || c is '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')) return false;
        if (path.StartsWith('/') || path.EndsWith('/')) return false;
        var segments = path.Split('/');
        if (!allowSubfolders && segments.Length != 1) return false;
        return segments.All(segment => segment.Length > 0 && segment is not "." and not ".." && !segment.EndsWith('.') && !segment.EndsWith(' ')
            && !IsReservedDeviceName(segment));
    }

    public static bool HasForbiddenExtension(string path) => ForbiddenExtensions.Contains(Path.GetExtension(path));

    private static bool IsReservedDeviceName(string segment)
    {
        var stem = segment.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CLOCK$"
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && char.IsAsciiDigit(stem[3]));
    }
}
