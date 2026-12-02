// Screen privacy (0.13.2, lot L5), the pure half: what may leave the PC when a question sends the screen. Decided before
// the capture from the windows on screen: the whole screen is withheld when looking is paused or when an excluded app
// (a password manager) or a private browsing window is in front; otherwise excluded and private windows behind, and the
// password fields of the window in front, are painted over before the image is encoded.
//
// The wiring is in CompanionManager.ScreenUnderstanding.cs (capture masks), the settings page and the tray entry.

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.ScreenUnderstanding;

/// <summary>The screen privacy settings, in preferences.json.</summary>
/// <param name="Paused">« Ne pas regarder l'écran »: questions go without any image.</param>
/// <param name="ExcludedApps">Executable names never looked at (case ignored), « Applications jamais regardées ».</param>
/// <param name="HidePrivateBrowsing">« Masquer la navigation privée ».</param>
/// <param name="MaskPasswordFields">« Masquer les champs de mot de passe ».</param>
public sealed record ScreenPrivacySettings(bool Paused, IReadOnlyList<string> ExcludedApps, bool HidePrivateBrowsing, bool MaskPasswordFields)
{
    public const string PausedKey = "screen.paused";
    public const string ExcludedAppsKey = "screen.excludedApps";
    public const string HidePrivateBrowsingKey = "screen.hidePrivateBrowsing";
    public const string MaskPasswordFieldsKey = "screen.maskPasswordFields";

    /// <summary>Password managers, never looked at unless the person removes them from the list.</summary>
    public static readonly IReadOnlyList<string> DefaultExcludedApps =
    [
        "1Password.exe", "Bitwarden.exe", "KeePass.exe", "KeePassXC.exe", "Dashlane.exe", "LastPass.exe", "Proton Pass.exe", "Enpass.exe",
    ];

    public static ScreenPrivacySettings Default { get; } = new(false, DefaultExcludedApps, true, true);

    public static ScreenPrivacySettings Load(Preferences preferences) => new(
        preferences.GetBool(PausedKey, false),
        preferences.GetStringArray(ExcludedAppsKey) ?? DefaultExcludedApps,
        preferences.GetBool(HidePrivateBrowsingKey, true),
        preferences.GetBool(MaskPasswordFieldsKey, true));

    public void Save(Preferences preferences)
    {
        preferences.Set(PausedKey, Paused);
        preferences.Set(ExcludedAppsKey, ExcludedApps);
        preferences.Set(HidePrivateBrowsingKey, HidePrivateBrowsing);
        preferences.Set(MaskPasswordFieldsKey, MaskPasswordFields);
    }
}

public enum ScreenWithheldReason
{
    Paused,
    ExcludedApp,
    PrivateBrowsing,
}

/// <summary>What a question may send of the screen.</summary>
public abstract record ScreenDecision
{
    private ScreenDecision() { }

    /// <summary>Send the capture with these rectangles (global physical pixels) painted over first.</summary>
    public sealed record Send(IReadOnlyList<PixelRect> Masks) : ScreenDecision;

    /// <summary>Send no image at all.</summary>
    public sealed record Withhold(ScreenWithheldReason Reason) : ScreenDecision;
}

public static class ScreenPrivacyPolicy
{
    /// <summary>The line the question's prompt gets when no image goes with it.</summary>
    public const string NoScreenPromptLine = "L'utilisateur n'a pas partagé son écran pour cette question.";

    /// <summary>Private browsing windows, by process and the words their title carries (French and English Windows).</summary>
    private static readonly (string Process, string[] TitleWords)[] PrivateBrowsingTitles =
    [
        ("msedge.exe", ["InPrivate"]),
        ("chrome.exe", ["Navigation privée", "Incognito"]),
        ("brave.exe", ["Navigation privée", "Private", "Incognito"]),
        ("firefox.exe", ["Navigation privée", "Private Browsing"]),
    ];

    /// <param name="foreground">The window in front (null when unknown).</param>
    /// <param name="visibleWindows">Visible top-level windows (any order), PleyCompanion's own left out by the caller.</param>
    /// <param name="passwordFieldBounds">Password fields of the window in front, global physical pixels.</param>
    public static ScreenDecision Decide(ScreenPrivacySettings settings, OnScreenWindowInfo? foreground,
                                        IReadOnlyList<OnScreenWindowInfo> visibleWindows, IReadOnlyList<PixelRect> passwordFieldBounds)
    {
        if (settings.Paused) return new ScreenDecision.Withhold(ScreenWithheldReason.Paused);
        if (foreground is not null)
        {
            if (IsExcluded(foreground, settings)) return new ScreenDecision.Withhold(ScreenWithheldReason.ExcludedApp);
            if (settings.HidePrivateBrowsing && IsPrivateBrowsing(foreground)) return new ScreenDecision.Withhold(ScreenWithheldReason.PrivateBrowsing);
        }
        var masks = new List<PixelRect>();
        foreach (var window in visibleWindows)
        {
            if (foreground is not null && window.Handle == foreground.Handle) continue;
            if (window.IsMinimized || window.IsCloaked || window.Bounds.IsEmpty) continue;
            // The whole window, even where another one covers part of it: better to hide too much than too little.
            if (IsExcluded(window, settings) || (settings.HidePrivateBrowsing && IsPrivateBrowsing(window))) masks.Add(window.Bounds);
        }
        if (settings.MaskPasswordFields) masks.AddRange(passwordFieldBounds.Where(field => !field.IsEmpty));
        return new ScreenDecision.Send(masks);
    }

    /// <summary>
    /// <see cref="Decide"/> with the password fields read only when they matter: not when the screen is withheld, not
    /// when the setting is off. A reading that fails leaves the fields unmasked (they show dots) and is reported.
    /// </summary>
    public static async Task<ScreenDecision> DecideAsync(ScreenPrivacySettings settings, OnScreenWindowInfo? foreground,
        IReadOnlyList<OnScreenWindowInfo> visibleWindows, Func<CancellationToken, Task<IReadOnlyList<PixelRect>>> readPasswordFields,
        Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        var decision = Decide(settings, foreground, visibleWindows, []);
        if (decision is not ScreenDecision.Send || !settings.MaskPasswordFields) return decision;
        IReadOnlyList<PixelRect> fields;
        try { fields = await readPasswordFields(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            log?.Invoke($"screen privacy: password fields unreadable ({error.GetType().Name})");
            return decision;
        }
        if (fields.Count == 0) return decision;
        log?.Invoke($"screen privacy: {fields.Count} password field{(fields.Count == 1 ? "" : "s")} found");
        return Decide(settings, foreground, visibleWindows, fields);
    }

    public static bool IsExcluded(OnScreenWindowInfo window, ScreenPrivacySettings settings) =>
        window.ProcessName is { Length: > 0 } process
        && settings.ExcludedApps.Any(app => string.Equals(Normalized(app), Normalized(process), StringComparison.OrdinalIgnoreCase));

    public static bool IsPrivateBrowsing(OnScreenWindowInfo window)
    {
        if (window.ProcessName is not { Length: > 0 } process) return false;
        foreach (var (browser, words) in PrivateBrowsingTitles)
        {
            if (!string.Equals(Normalized(process), Normalized(browser), StringComparison.OrdinalIgnoreCase)) continue;
            return words.Any(word => window.Title.Contains(word, StringComparison.OrdinalIgnoreCase));
        }
        return false;
    }

    /// <summary>What Pley says when it did not look.</summary>
    public static string SpokenSentence(ScreenWithheldReason reason) => reason switch
    {
        ScreenWithheldReason.Paused => "Je ne regarde pas votre écran en ce moment.",
        _ => "Je ne regarde pas cette application.",
    };

    /// <summary>"KeePassXC" and "keepassxc.exe" are the same app.</summary>
    private static string Normalized(string executable)
    {
        var name = executable.Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}
