//
//  ClipHistorySettings.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  The clipboard history's settings, in preferences.json. They are edited in the history window
//  (OpenClicky.Windows/ClipHistory/ClipHistoryWindow), not in the Settings window, so the module
//  owns them alone. A missing or unknown value keeps the default below; a value the person set is
//  never reset.
//

using OpenClicky.Core.Configuration;
using OpenClicky.Core.ScreenUnderstanding;
using OpenClicky.Core.Snippets;

namespace OpenClicky.Core.ClipHistory;

/// <param name="Enabled">Record what is copied. On by default; off stops listening at once and keeps what was kept.</param>
/// <param name="RetentionDays">How long an unpinned copy is kept; 0 keeps it until the item limit pushes it out.</param>
/// <param name="MaxItems">How many unpinned copies are kept (pinned ones never count and never go).</param>
/// <param name="KeepImages">Record copied images (and show them as thumbnails).</param>
/// <param name="SkipSecrets">Skip copies that look like a key, a token or a private key (ClipSecrets).</param>
/// <param name="SkipPrivateBrowsing">Skip copies made while a private browsing window is in front.</param>
/// <param name="ExcludedApps">Executable names whose copies are never recorded (« Applications ignorées »), besides
/// the password managers that are always ignored and the screen's « Applications jamais regardées ».</param>
public sealed record ClipHistorySettings(
    bool Enabled,
    int RetentionDays,
    int MaxItems,
    bool KeepImages,
    bool SkipSecrets,
    bool SkipPrivateBrowsing,
    IReadOnlyList<string> ExcludedApps)
{
    public const string EnabledKey = "clipboardHistory.enabled";
    public const string RetentionDaysKey = "clipboardHistory.retentionDays";
    public const string MaxItemsKey = "clipboardHistory.maxItems";
    public const string KeepImagesKey = "clipboardHistory.images";
    public const string SkipSecretsKey = "clipboardHistory.skipSecrets";
    public const string SkipPrivateBrowsingKey = "clipboardHistory.skipPrivateBrowsing";
    public const string ExcludedAppsKey = "clipboardHistory.excludedApps";

    public static readonly IReadOnlyList<string> AllKeys =
        [EnabledKey, RetentionDaysKey, MaxItemsKey, KeepImagesKey, SkipSecretsKey, SkipPrivateBrowsingKey, ExcludedAppsKey];

    public const int DefaultRetentionDays = 30;
    public const int DefaultMaxItems = 200;

    /// <summary>The choices offered in the window: 1 day, 1 week, 1 month, 3 months, 1 year, and 0 (no time limit).</summary>
    public static readonly IReadOnlyList<int> RetentionChoices = [1, 7, 30, 90, 365, 0];

    /// <summary>The choices offered in the window.</summary>
    public static readonly IReadOnlyList<int> MaxItemsChoices = [50, 100, 200, 500, 1000];

    public const int MinItems = 10;
    public const int MaxItemsLimit = 1000;

    /// <summary>
    /// Password managers: their copies are never recorded, whatever the lists say (they also mark their copies as
    /// private, which is honoured first; this catches the ones that do not).
    /// </summary>
    public static readonly IReadOnlySet<string> AlwaysExcludedApps = new HashSet<string>(
        ScreenPrivacySettings.DefaultExcludedApps.Concat(SnippetExpansionGuard.ExcludedProcesses)
            .Concat(["LastPass.exe", "RoboForm.exe", "Keeper.exe", "KeeperPasswordManager.exe", "pwsafe.exe", "Passwarden.exe"]),
        StringComparer.OrdinalIgnoreCase);

    public static ClipHistorySettings Default { get; } = new(true, DefaultRetentionDays, DefaultMaxItems, true, true, true, []);

    public static ClipHistorySettings Load(Preferences preferences) => new(
        preferences.GetBool(EnabledKey, Default.Enabled),
        NormalizeRetention(preferences.Contains(RetentionDaysKey) ? preferences.GetInt(RetentionDaysKey, DefaultRetentionDays) : DefaultRetentionDays),
        NormalizeMaxItems(preferences.Contains(MaxItemsKey) ? preferences.GetInt(MaxItemsKey, DefaultMaxItems) : DefaultMaxItems),
        preferences.GetBool(KeepImagesKey, Default.KeepImages),
        preferences.GetBool(SkipSecretsKey, Default.SkipSecrets),
        preferences.GetBool(SkipPrivateBrowsingKey, Default.SkipPrivateBrowsing),
        CleanApps(preferences.GetStringArray(ExcludedAppsKey) ?? []));

    public void Save(Preferences preferences)
    {
        preferences.Set(EnabledKey, Enabled);
        preferences.Set(RetentionDaysKey, NormalizeRetention(RetentionDays));
        preferences.Set(MaxItemsKey, NormalizeMaxItems(MaxItems));
        preferences.Set(KeepImagesKey, KeepImages);
        preferences.Set(SkipSecretsKey, SkipSecrets);
        preferences.Set(SkipPrivateBrowsingKey, SkipPrivateBrowsing);
        preferences.Set(ExcludedAppsKey, CleanApps(ExcludedApps));
    }

    /// <summary>Negative becomes the default; anything else is kept (0 means no time limit), capped at ten years.</summary>
    public static int NormalizeRetention(int days) => days < 0 ? DefaultRetentionDays : Math.Min(days, 3650);

    public static int NormalizeMaxItems(int count) => count <= 0 ? DefaultMaxItems : Math.Clamp(count, MinItems, MaxItemsLimit);

    /// <summary>Trimmed, ".exe" added when missing, duplicates (case ignored) and blanks removed.</summary>
    public static IReadOnlyList<string> CleanApps(IEnumerable<string> apps) => apps
        .Select(app => (app ?? "").Trim().Trim('"'))
        .Where(app => app.Length > 0 && app.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
        .Select(app => app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app : app + ".exe")
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>« 30 jours », « 1 an », « Sans limite de durée ».</summary>
    public static string RetentionLabel(int days) => days switch
    {
        0 => "Sans limite de durée",
        1 => "1 jour",
        7 => "1 semaine",
        30 => "1 mois",
        90 => "3 mois",
        365 => "1 an",
        _ => $"{days} jours",
    };
}
