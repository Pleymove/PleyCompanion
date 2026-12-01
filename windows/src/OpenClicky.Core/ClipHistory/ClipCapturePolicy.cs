//
//  ClipCapturePolicy.cs
//  PleyCompanion (Historique du presse-papiers)
//
//  Whether a copy may be recorded. Checked in this order, the first match wins:
//  1. the history is off;
//  2. the copy carries Windows' "do not record" markers (ExcludeClipboardContentFromMonitorProcessing,
//     Clipboard Viewer Ignore, CanIncludeInClipboardHistory = 0), which password managers and
//     PleyCompanion's own dictation paste set;
//  3. PleyCompanion just pasted or put the previous clipboard back (dictation, an inserted snippet);
//  4. it comes from a password manager, an app in « Applications ignorées », or an app the screen never looks at;
//  5. a private browsing window is in front;
//  6. it is empty, too big, or an image while images are off;
//  7. it looks like a secret (ClipSecrets): a key, a token, a private key.
//  Nothing here reads the clipboard or any window: the caller passes what it saw.
//

using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.ClipHistory;

public enum ClipSkipReason
{
    None,
    Disabled,
    MarkedPrivate,
    OwnPaste,
    ExcludedApp,
    PrivateBrowsing,
    Empty,
    TooLarge,
    ImagesOff,
    LooksLikeSecret,
    /// <summary>The clipboard changed while it was read: the checks would not match the content, so it is read again.</summary>
    ChangedWhileReading,
}

/// <summary>What was known when the clipboard changed.</summary>
/// <param name="IsMarkedPrivate">Windows' "do not record" markers are on the clipboard.</param>
/// <param name="SourceApp">The clipboard owner's executable, else the app in front ("chrome.exe").</param>
/// <param name="ForegroundApp">The app in front.</param>
/// <param name="ForegroundTitle">Its window title (for private browsing).</param>
/// <param name="SinceOwnPaste">Time since PleyCompanion last pasted or restored the clipboard.</param>
public sealed record ClipCaptureContext(
    bool IsMarkedPrivate,
    string? SourceApp,
    string? ForegroundApp,
    string? ForegroundTitle,
    TimeSpan SinceOwnPaste);

public static class ClipCapturePolicy
{
    /// <summary>A paste puts the text on the clipboard, sends Ctrl + V, then puts the previous clipboard back 0.6 s later.</summary>
    public static readonly TimeSpan OwnPasteWindow = TimeSpan.FromSeconds(1.5);

    /// <summary>Longer texts are not kept (a whole book copied): they would weigh on every save.</summary>
    public const int MaxTextLength = 100_000;

    /// <summary>Bigger images are not kept (an 8K capture as PNG).</summary>
    public const long MaxImageBytes = 20L * 1024 * 1024;

    /// <summary>No file list longer than this.</summary>
    public const int MaxPaths = 500;

    /// <param name="screenExcludedApps">The screen's « Applications jamais regardées » (screen.excludedApps).</param>
    public static ClipSkipReason Decide(ClipCapture capture, ClipCaptureContext context, ClipHistorySettings settings,
                                        IReadOnlyList<string>? screenExcludedApps = null)
    {
        var source = DecideSource(context, settings, screenExcludedApps);
        if (source != ClipSkipReason.None) return source;
        switch (capture.Kind)
        {
            case ClipKind.Text or ClipKind.Link:
                if (string.IsNullOrWhiteSpace(capture.Text)) return ClipSkipReason.Empty;
                if (capture.Text.Length > MaxTextLength) return ClipSkipReason.TooLarge;
                if (settings.SkipSecrets && ClipSecrets.LooksLikeSecret(capture.Text)) return ClipSkipReason.LooksLikeSecret;
                break;
            case ClipKind.Files:
                if (capture.Paths is not { Count: > 0 }) return ClipSkipReason.Empty;
                if (capture.Paths.Count > MaxPaths) return ClipSkipReason.TooLarge;
                break;
            case ClipKind.Image:
                if (!settings.KeepImages) return ClipSkipReason.ImagesOff;
                if (capture.Png is not { Length: > 0 }) return ClipSkipReason.Empty;
                if (capture.Png.LongLength > MaxImageBytes) return ClipSkipReason.TooLarge;
                break;
        }
        return ClipSkipReason.None;
    }

    /// <summary>
    /// Steps 1 to 5, which need no content: checked before the clipboard's content is even read, so nothing copied in
    /// a password manager or a private window is ever read into PleyCompanion's memory.
    /// </summary>
    public static ClipSkipReason DecideSource(ClipCaptureContext context, ClipHistorySettings settings, IReadOnlyList<string>? screenExcludedApps = null)
    {
        if (!settings.Enabled) return ClipSkipReason.Disabled;
        if (context.IsMarkedPrivate) return ClipSkipReason.MarkedPrivate;
        if (context.SinceOwnPaste >= TimeSpan.Zero && context.SinceOwnPaste < OwnPasteWindow) return ClipSkipReason.OwnPaste;
        if (IsExcluded(context.SourceApp, settings, screenExcludedApps) || IsExcluded(context.ForegroundApp, settings, screenExcludedApps))
            return ClipSkipReason.ExcludedApp;
        if (settings.SkipPrivateBrowsing && IsPrivateBrowsing(context.ForegroundApp, context.ForegroundTitle)) return ClipSkipReason.PrivateBrowsing;
        return ClipSkipReason.None;
    }

    /// <summary>Password managers always; then the person's list and the screen's list (case and ".exe" ignored).</summary>
    public static bool IsExcluded(string? app, ClipHistorySettings settings, IReadOnlyList<string>? screenExcludedApps = null)
    {
        if (string.IsNullOrWhiteSpace(app)) return false;
        var name = WithExe(FileName(app));
        if (ClipHistorySettings.AlwaysExcludedApps.Contains(name)) return true;
        return settings.ExcludedApps.Concat(screenExcludedApps ?? [])
            .Any(excluded => string.Equals(WithExe(excluded.Trim()), name, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsPrivateBrowsing(string? app, string? title) =>
        app is { Length: > 0 } && title is { Length: > 0 } &&
        ScreenPrivacyPolicy.IsPrivateBrowsing(new OnScreenWindowInfo(0, 0, WithExe(FileName(app)), title, "", default, false, false, false, false, 0));

    /// <summary>A short French sentence for the log and the probe (never the content).</summary>
    public static string Explain(ClipSkipReason reason) => reason switch
    {
        ClipSkipReason.Disabled => "historique désactivé",
        ClipSkipReason.MarkedPrivate => "copie marquée privée",
        ClipSkipReason.OwnPaste => "collage de PleyCompanion",
        ClipSkipReason.ExcludedApp => "application ignorée",
        ClipSkipReason.PrivateBrowsing => "navigation privée",
        ClipSkipReason.Empty => "vide",
        ClipSkipReason.TooLarge => "trop volumineux",
        ClipSkipReason.ImagesOff => "images désactivées",
        ClipSkipReason.LooksLikeSecret => "ressemble à un secret",
        ClipSkipReason.ChangedWhileReading => "changé pendant la lecture, relu",
        _ => "gardé",
    };

    /// <summary>The executable's name from a name or a full path (either separator).</summary>
    private static string FileName(string app)
    {
        var trimmed = app.Trim().Trim('"');
        var slash = trimmed.LastIndexOfAny(['\\', '/']);
        return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
    }

    private static string WithExe(string app) => app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app : app + ".exe";
}
