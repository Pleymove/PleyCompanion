// The French words of the updater: the panel's title and detail for each stage, its buttons, the last
// check, sizes, and release notes made readable as plain text.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenClicky.Core.Updates;

/// <summary>What the panel's buttons do.</summary>
public enum UpdateAction
{
    None,
    Check,
    Download,
    Cancel,
    InstallAndRestart,
    Retry,
}

/// <summary>The panel for one status: a title, a detail, and up to two buttons (the first is the primary one).</summary>
public sealed record UpdatePresentation(string Title, string Detail, UpdateAction Primary, string PrimaryLabel, UpdateAction Secondary = UpdateAction.None,
    string SecondaryLabel = "")
{
    public static string LabelFor(UpdateAction action) => action switch
    {
        UpdateAction.Check => "Rechercher les mises à jour",
        UpdateAction.Download => "Télécharger",
        UpdateAction.Cancel => "Annuler",
        UpdateAction.InstallAndRestart => "Installer et redémarrer",
        UpdateAction.Retry => "Réessayer",
        _ => "",
    };
}

public static partial class UpdateText
{
    public static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    public static UpdatePresentation Present(UpdateStatus status, string currentVersion, string appName = "PleyCompanion",
        UpdateChannel channel = UpdateChannel.Stable)
    {
        UpdatePresentation Make(string title, string detail, UpdateAction primary, UpdateAction secondary = UpdateAction.None) =>
            new(title, detail, primary, UpdatePresentation.LabelFor(primary), secondary, UpdatePresentation.LabelFor(secondary));
        var release = status.Release;
        var current = VersionLabel(currentVersion);
        // Back on Stable with a beta installed: nothing is downgraded, the beta stays until a newer stable version.
        var keptBeta = channel == UpdateChannel.Stable && UpdateChannels.IsPrerelease(currentVersion)
            ? $" Canal stable : vous gardez la {current} jusqu’à la prochaine version stable."
            : "";
        var source = channel == UpdateChannel.Beta
            ? "Canal bêta : vous recevez les versions de test avant leur publication stable, et les versions stables."
            : "Les nouvelles versions sont publiées sur GitHub par Pleymove.";
        return status.Stage switch
        {
            UpdateStage.Disabled => Make("Mises à jour indisponibles",
                "Cette copie n’a pas été installée avec l’installateur PleyCompanion : elle ne peut pas se mettre à jour toute seule.", UpdateAction.None),
            UpdateStage.Idle => Make($"{appName} {current}", keptBeta.Length > 0 ? keptBeta.TrimStart() : source, UpdateAction.Check),
            UpdateStage.Checking => Make("Recherche en cours…", "Interrogation des versions publiées sur GitHub.", UpdateAction.None),
            UpdateStage.UpToDate => Make("PleyCompanion est à jour",
                (channel == UpdateChannel.Beta ? $"Vous utilisez la dernière version publiée, bêta comprise ({current})." : $"Vous utilisez la dernière version publiée ({current}).") + keptBeta,
                UpdateAction.Check),
            UpdateStage.Available when release is not null => Make($"Version {VersionLabel(release.Version)} disponible",
                $"Vous avez la version {current}. Téléchargement de {DownloadSizeText(release)}.", UpdateAction.Download),
            UpdateStage.Downloading when release is not null => Make($"Téléchargement de la version {VersionLabel(release.Version)}",
                DownloadProgressText(release, status.Percent), UpdateAction.Cancel),
            UpdateStage.ReadyToInstall when release is not null => Make($"Version {VersionLabel(release.Version)} prête",
                $"{appName} va se fermer quelques secondes, puis se rouvrir. Vos réglages, clés, modèles vocaux et raccourcis sont conservés.",
                UpdateAction.InstallAndRestart),
            UpdateStage.Restarting => Make("Installation…", $"{appName} se ferme et redémarre dans la nouvelle version.", UpdateAction.None),
            UpdateStage.Failed when status.Failure is { } failure => Make(
                failure.FailedDuring == UpdateStage.Downloading ? "Le téléchargement a échoué" : "La vérification a échoué",
                failure.Message, UpdateAction.Retry),
            _ => Make($"{appName} {currentVersion}", "", UpdateAction.Check),
        };
    }

    /// <summary>"0.13.0-beta.1 (bêta)" for a prerelease, the version as it is otherwise.</summary>
    public static string VersionLabel(string version) => UpdateChannels.IsPrerelease(version) ? $"{version} (bêta)" : version;

    /// <summary>"Dernière vérification : aujourd’hui à 9:41", or "Jamais vérifié".</summary>
    public static string LastCheck(DateTimeOffset? lastCheck, DateTimeOffset now)
    {
        if (lastCheck is not { } checkedAt) return "Jamais vérifié";
        var local = checkedAt.ToLocalTime();
        var today = now.ToLocalTime().Date;
        var day = local.Date == today ? "aujourd’hui"
            : local.Date == today.AddDays(-1) ? "hier"
            : "le " + local.ToString("d MMMM", French);
        return $"Dernière vérification : {day} à {local.ToString("H:mm", French)}";
    }

    /// <summary>"12,4 Mo", "820 Ko".</summary>
    public static string Size(long bytes)
    {
        if (bytes <= 0) return "0 Ko";
        const double kilo = 1024, mega = kilo * 1024, giga = mega * 1024;
        if (bytes >= giga) return (bytes / giga).ToString("0.0", French) + " Go";
        if (bytes >= mega) return (bytes / mega).ToString(bytes >= 100 * mega ? "0" : "0.0", French) + " Mo";
        return Math.Max(1, Math.Round(bytes / kilo)).ToString("0", French) + " Ko";
    }

    public static string DownloadSizeText(UpdateRelease release) => release.HasDelta
        ? $"{Size(release.DeltaSizeBytes)} (mise à jour différentielle ; {Size(release.FullSizeBytes)} si le paquet complet est nécessaire)"
        : Size(release.FullSizeBytes);

    public static string DownloadProgressText(UpdateRelease release, int percent)
    {
        var total = release.ExpectedDownloadBytes;
        var done = total * Math.Clamp(percent, 0, 100) / 100;
        return total > 0 ? $"{percent} % · {Size(done)} sur {Size(total)}" : $"{percent} %";
    }

    /// <summary>
    /// Release notes as plain text for the panel: headings and list markers become plain lines and
    /// bullets, emphasis and links lose their markup, and the text is cut at <paramref name="limit"/>.
    /// </summary>
    public static string NotesPlainText(string? markdown, int limit = 1_500)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var builder = new StringBuilder();
        var lastWasBlank = true;
        foreach (var rawLine in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (line.Trim().Length == 0)
            {
                if (!lastWasBlank) builder.Append('\n');
                lastWasBlank = true;
                continue;
            }
            var trimmed = line.TrimStart();
            var indent = line.Length - trimmed.Length >= 2 ? "  " : "";
            if (HeadingPattern().Match(trimmed) is { Success: true } heading) trimmed = heading.Groups[1].Value;
            else if (BulletPattern().Match(trimmed) is { Success: true } bullet) trimmed = indent + "• " + bullet.Groups[1].Value;
            trimmed = LinkPattern().Replace(trimmed, "$1");
            trimmed = EmphasisPattern().Replace(trimmed, "$2");
            trimmed = trimmed.Replace("`", "");
            builder.Append(trimmed).Append('\n');
            lastWasBlank = false;
        }
        var text = builder.ToString().Trim();
        if (text.Length > limit) text = text[..limit].TrimEnd() + "…";
        return text;
    }

    [GeneratedRegex(@"^#{1,6}\s+(.*)$")]
    private static partial Regex HeadingPattern();

    [GeneratedRegex(@"^(?:[-*+]|\d+[.)])\s+(.*)$")]
    private static partial Regex BulletPattern();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"(\*\*|__|\*)(\S(?:.*?\S)?)\1")]
    private static partial Regex EmphasisPattern();
}
