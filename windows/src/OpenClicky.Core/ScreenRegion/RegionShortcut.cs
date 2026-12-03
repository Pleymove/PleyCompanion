// Screen region selection (0.14), its global shortcut: Alt + Maj + S by default, another choice or none in the settings
// (preferences.json « screenRegion.shortcut »). Each action can also get its own global shortcut from the launcher:
// its rows (« Zone de l'écran : traduire ») take « Attribuer un raccourci global… » in Ctrl + K like every other row.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.ScreenRegion;

public enum RegionShortcutChoice
{
    AltShiftS,
    CtrlAltShiftS,
    CtrlShiftSpace,
    Off,
}

public static class RegionShortcut
{
    public const string PreferenceKey = "screenRegion.shortcut";

    private const int KeyS = 0x53, KeySpace = 0x20;

    public static IReadOnlyList<(RegionShortcutChoice Choice, string Title)> Choices { get; } =
    [
        (RegionShortcutChoice.AltShiftS, "Alt + Maj + S"),
        (RegionShortcutChoice.CtrlAltShiftS, "Ctrl + Alt + Maj + S"),
        (RegionShortcutChoice.CtrlShiftSpace, "Ctrl + Maj + Espace"),
        (RegionShortcutChoice.Off, "Aucun"),
    ];

    /// <summary>The saved choice; Alt + Maj + S when unset or unknown (a later version's value keeps the default).</summary>
    public static RegionShortcutChoice From(string? raw) => raw switch
    {
        "ctrlAltShiftS" => RegionShortcutChoice.CtrlAltShiftS,
        "ctrlShiftSpace" => RegionShortcutChoice.CtrlShiftSpace,
        "off" => RegionShortcutChoice.Off,
        _ => RegionShortcutChoice.AltShiftS,
    };

    public static string RawValue(RegionShortcutChoice choice) => choice switch
    {
        RegionShortcutChoice.CtrlAltShiftS => "ctrlAltShiftS",
        RegionShortcutChoice.CtrlShiftSpace => "ctrlShiftSpace",
        RegionShortcutChoice.Off => "off",
        _ => "altShiftS",
    };

    public static RegionShortcutChoice Load(Preferences preferences) => From(preferences.GetString(PreferenceKey));

    public static void Save(Preferences preferences, RegionShortcutChoice choice) => preferences.Set(PreferenceKey, RawValue(choice));

    public static string Title(RegionShortcutChoice choice) => Choices.First(each => each.Choice == choice).Title;

    /// <summary>The keys to register with RegisterHotKey, or null for none.</summary>
    public static LauncherHotkey? Hotkey(RegionShortcutChoice choice) => choice switch
    {
        RegionShortcutChoice.AltShiftS => new(LauncherHotkeyModifiers.Alt | LauncherHotkeyModifiers.Shift, KeyS),
        RegionShortcutChoice.CtrlAltShiftS => new(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt | LauncherHotkeyModifiers.Shift, KeyS),
        RegionShortcutChoice.CtrlShiftSpace => new(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Shift, KeySpace),
        _ => null,
    };

    /// <summary>Said in the log and the settings when Windows refuses the keys (another app holds them).</summary>
    public static string TakenSentence(RegionShortcutChoice choice) =>
        $"{Title(choice)} est déjà pris par une autre application. Choisissez un autre raccourci, ou lancez la sélection depuis le lanceur.";
}
