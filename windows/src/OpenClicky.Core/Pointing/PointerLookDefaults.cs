// Which pointer a profile gets (0.13.0). Pierre's rule: the Éclat in the Pley violet for new profiles only; a profile
// that existed before 0.13.0 keeps exactly the pointer it had, even if nobody ever opened the setting. Both are made
// explicit in the preferences, once, so the fallbacks of PointerLook (red, triangle) never decide for anyone again.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Pointing;

public static class PointerLookDefaults
{
    /// <summary>Set once the profile's pointer was decided (new profile or migration); its presence stops any later change.</summary>
    public const string DecidedPreferenceKey = "pointer.lookMigrated";

    public const string NewProfileColor = PointerLook.PleyVioletColor;
    public const PointerStyle NewProfileStyle = PointerStyle.Eclat;

    /// <summary>A brand-new profile (OpenClickyConfiguration.InitializeNewWindowsProfile): the Éclat in the Pley violet.</summary>
    public static void ApplyToNewProfile(Preferences preferences)
    {
        if (!preferences.Contains(PointerLook.ColorPreferenceKey)) preferences.Set(PointerLook.ColorPreferenceKey, NewProfileColor);
        if (!preferences.Contains(PointerLook.StylePreferenceKey)) preferences.Set(PointerLook.StylePreferenceKey, NewProfileStyle.RawValue());
        preferences.Set(DecidedPreferenceKey, true);
    }

    /// <summary>A profile from before 0.13.0, at its first 0.13 launch: what it showed until now (the stored choice, else the
    /// red triangle) is written down, so it keeps it. Returns true when it ran; afterwards it never changes anything.</summary>
    public static bool MigrateExistingProfile(Preferences preferences)
    {
        if (preferences.Contains(DecidedPreferenceKey)) return false;
        if (!preferences.Contains(PointerLook.ColorPreferenceKey)) preferences.Set(PointerLook.ColorPreferenceKey, PointerLook.DefaultColor);
        if (!preferences.Contains(PointerLook.StylePreferenceKey)) preferences.Set(PointerLook.StylePreferenceKey, PointerStyle.Triangle.RawValue());
        preferences.Set(DecidedPreferenceKey, true);
        return true;
    }
}
