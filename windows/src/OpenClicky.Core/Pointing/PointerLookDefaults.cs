// Which pointer a profile gets (0.13.0). New profiles: the Éclat in the Pley violet. Existing profiles (Pierre's
// decision of 1 December, after beta.1): a profile that still shows the original look, the red triangle, never chose
// one, so it moves to the Éclat too; any other look was chosen in Settings and is kept exactly. Decided once, then
// written in the preferences, so a later choice (the red triangle included) is never undone.
//
// beta.1 wrote "red" + "triangle" for profiles without a choice and marked them with pointer.lookMigrated; beta.2 decides
// again with its own marker, pointer.lookDecided, so those profiles get the Éclat as well. A person who had picked the
// red triangle on purpose before 0.13 cannot be told apart from one who never chose: they get the Éclat and can pick
// the triangle again in Settings.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Pointing;

public static class PointerLookDefaults
{
    /// <summary>Set once the profile's pointer was decided (0.13.0-beta.2 onwards); its presence stops any later change.</summary>
    public const string DecidedPreferenceKey = "pointer.lookDecided";
    /// <summary>beta.1's marker, kept so a profile shows where it came from; it no longer stops the decision.</summary>
    public const string Beta1MigratedPreferenceKey = "pointer.lookMigrated";

    public const string NewProfileColor = PointerLook.PleyVioletColor;
    public const PointerStyle NewProfileStyle = PointerStyle.Eclat;

    /// <summary>A brand-new profile (OpenClickyConfiguration.InitializeNewWindowsProfile): the Éclat in the Pley violet.</summary>
    public static void ApplyToNewProfile(Preferences preferences)
    {
        if (!preferences.Contains(PointerLook.ColorPreferenceKey)) preferences.Set(PointerLook.ColorPreferenceKey, NewProfileColor);
        if (!preferences.Contains(PointerLook.StylePreferenceKey)) preferences.Set(PointerLook.StylePreferenceKey, NewProfileStyle.RawValue());
        preferences.Set(DecidedPreferenceKey, true);
    }

    /// <summary>A profile from before 0.13.0-beta.2, at its first launch of it: the original look (red triangle, stored or
    /// not) becomes the violet Éclat; any other look is written down as it is. Returns true when it ran; afterwards it
    /// never changes anything.</summary>
    public static bool MigrateExistingProfile(Preferences preferences)
    {
        if (preferences.GetBool(DecidedPreferenceKey)) return false;
        var color = preferences.GetString(PointerLook.ColorPreferenceKey);
        var style = preferences.GetString(PointerLook.StylePreferenceKey);
        if (IsOriginalLook(color, style))
        {
            preferences.Set(PointerLook.ColorPreferenceKey, NewProfileColor);
            preferences.Set(PointerLook.StylePreferenceKey, NewProfileStyle.RawValue());
        }
        else
        {
            // A choice: written in full, so the fallbacks of PointerLook never decide for it.
            if (string.IsNullOrWhiteSpace(color)) preferences.Set(PointerLook.ColorPreferenceKey, PointerLook.DefaultColor);
            if (string.IsNullOrWhiteSpace(style)) preferences.Set(PointerLook.StylePreferenceKey, PointerStyle.Triangle.RawValue());
        }
        preferences.Set(DecidedPreferenceKey, true);
        return true;
    }

    /// <summary>The look every profile had before choosing one: the red (#F0452B) triangle, stored or by default.</summary>
    public static bool IsOriginalLook(string? color, string? style)
    {
        var originalColor = string.IsNullOrWhiteSpace(color)
            || string.Equals(color.Trim(), PointerLook.DefaultColor, StringComparison.OrdinalIgnoreCase)
            || string.Equals(color.Trim(), PointerLook.DefaultColorHex, StringComparison.OrdinalIgnoreCase);
        var originalStyle = string.IsNullOrWhiteSpace(style) || PointerLook.StyleFrom(style) == PointerStyle.Triangle;
        return originalColor && originalStyle;
    }
}
