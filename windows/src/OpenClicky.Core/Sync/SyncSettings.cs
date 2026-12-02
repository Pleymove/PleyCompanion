//
//  SyncSettings.cs
//  PleyCompanion (Pley Sync)
//
//  Pley Sync's preferences. They describe this PC (its folder, its choices), so « sync. » is never backed up nor
//  synchronised (SettingsDataCategory.LocalOnlyPrefixes). Off by default: nothing leaves the PC until the person
//  chooses a folder and a passphrase.
//

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Sync;

public static class SyncSettings
{
    public const string Prefix = "sync.";
    public const string EnabledKey = "sync.enabled";
    public const string FolderKey = "sync.folder";
    public const string CategoriesKey = "sync.categories";
    public const string IncludeSecretLookingKey = "sync.includeSecretLooking";
    public const string DeviceNameKey = "sync.deviceName";

    /// <summary>Synchronised unless the person unticks them. The settings are offered, unticked: a PC's choices may differ.</summary>
    public static IReadOnlyList<string> DefaultCategories { get; } = ["notes", "snippets", "quicklinks", "words", "routines", "memory"];

    /// <summary>The categories the window offers, in this order (drawings, histories and caches never travel).</summary>
    public static IReadOnlyList<string> OfferedCategories { get; } = ["notes", "snippets", "quicklinks", "words", "routines", "memory", "settings"];

    /// <summary>How often a synchronisation runs while the app is open (and soon after another PC wrote).</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(3);

    public static bool IsEnabled(Preferences preferences) => preferences.GetBool(EnabledKey);

    public static IReadOnlyList<string> Categories(Preferences preferences) =>
        preferences.GetStringArray(CategoriesKey) is { } chosen
            ? chosen.Where(OfferedCategories.Contains).Distinct().ToList()
            : DefaultCategories;

    public static string DeviceName(Preferences preferences)
    {
        var name = preferences.GetString(DeviceNameKey)?.Trim();
        if (string.IsNullOrEmpty(name)) name = Environment.MachineName;
        return name.Length <= 60 ? name : name[..60];
    }
}
