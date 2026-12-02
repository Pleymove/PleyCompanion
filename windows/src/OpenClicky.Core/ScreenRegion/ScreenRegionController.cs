// Screen region selection (0.14): Alt + Maj + S (or a launcher row) freezes the screen under the pointer, the person
// drags a rectangle over it, picks an action in a menu shaped like the launcher's Ctrl + K, and the action runs:
//
// - on this PC: read the text with the OCR of Windows (show it, copy it, make a note of it), or save the zone as a PNG;
// - with the AI provider: explain the zone, translate it, summarise it, explain a chart or a table, annotate it. These
//   go through the ask lane like a typed question about a marked area (ScreenMarker), so the provider, the screen
//   privacy, the pause before sending and the written answers are the same as for any other question.
//
// Screen privacy is decided before anything is captured (ScreenPrivacyPolicy): an excluded app or a private window in
// front refuses the selection; « Ne pas regarder l'écran » leaves only the actions that stay on this PC; password fields
// and excluded windows behind are painted over in the frozen image itself. The frozen image lives in memory only while
// the selection is open; nothing is written unless the person picks « Enregistrer une capture ». Nothing of what is read
// is logged, only sizes and outcomes.
//
// The window is the platform's (IScreenRegionSurface), the OS services are the host's (IScreenRegionHost).

using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.ScreenRegion;

/// <summary>What the selection window is given: the frozen screen and the menu for it.</summary>
/// <param name="Capture">The monitor under the pointer at its native size (PNG), private parts already painted over.</param>
/// <param name="PresetAction">Run as soon as a zone is selected, without the menu (a launcher row or its shortcut).</param>
public sealed record RegionSelectionRequest(CompanionScreenCapture Capture, IReadOnlyList<RegionMenuEntry> Menu, RegionActionKind? PresetAction);

/// <summary>The zone, in the frozen image's pixels, and the action chosen for it.</summary>
public sealed record RegionSelectionResult(PixelRect InImage, RegionActionKind Action);

/// <summary>The selection window (OpenClicky.Windows/ScreenRegion/RegionSelectionWindow).</summary>
public interface IScreenRegionSurface
{
    bool IsOpen { get; }

    /// <summary>Shows the frozen screen and lets the person select and choose. <paramref name="done"/> gets the result, or null
    /// when they gave up (Esc, a right click). Called on the UI thread.</summary>
    void Begin(RegionSelectionRequest request, Action<RegionSelectionResult?> done);
}

/// <summary>What the actions need from the OS and the rest of the app. Its methods may be called from any thread.</summary>
public interface IScreenRegionHost
{
    /// <summary>The screen privacy for the windows on screen now: the pause, and the protections decided as if it were off.</summary>
    Task<RegionPrivacy> DecidePrivacyAsync(CancellationToken cancellationToken);

    /// <summary>The monitor under the pointer, native size, PNG, with <paramref name="masks"/> painted over.</summary>
    Task<CompanionScreenCapture?> CaptureCursorScreenAsync(IReadOnlyList<PixelRect> masks, CancellationToken cancellationToken);

    /// <summary><paramref name="area"/> (the image's pixels) cut out of an encoded image as a PNG, or null.</summary>
    byte[]? CropPng(byte[] image, PixelRect area);

    /// <summary>Something can answer (a key, a plan or an account).</summary>
    bool AiAvailable { get; }

    bool CopyText(string text);

    /// <summary>Saves a PNG in Pictures › PleyCompanion; its full path, or null when it failed.</summary>
    string? SaveCapture(byte[] png, DateTimeOffset now);

    /// <summary>A short sentence beside the pointer or in a notification.</summary>
    void ShowNotice(string sentence);

    /// <summary>Text shown in a temporary floating note (the written answers' window), which the person can keep.</summary>
    void ShowText(string title, string text);

    void CreateNote(string title, string content);

    /// <summary>Asks the AI provider <paramref name="question"/> about <paramref name="onScreen"/> (global physical pixels).</summary>
    void Ask(PixelRect onScreen, string question);
}

public sealed class ScreenRegionController
{
    private readonly IScreenRegionHost host;
    private readonly IScreenRegionSurface surface;
    private readonly IScreenTextRecognizer recognizer;
    private readonly Action<string> log;
    private readonly Func<DateTimeOffset> clock;
    private int starting;

    public ScreenRegionController(IScreenRegionHost host, IScreenRegionSurface surface, IScreenTextRecognizer recognizer,
        Action<string>? log = null, Func<DateTimeOffset>? clock = null)
    {
        this.host = host;
        this.surface = surface;
        this.recognizer = recognizer;
        this.log = log ?? (_ => { });
        this.clock = clock ?? (() => DateTimeOffset.Now);
    }

    /// <summary>The last action's work, for the probe and the tests.</summary>
    public Task LastRun { get; private set; } = Task.CompletedTask;

    /// <summary>Opens the selection on the monitor under the pointer. A second press while it is opening or open does nothing.
    /// Call on the UI thread: the surface is opened from the same context.</summary>
    public async Task StartAsync(RegionActionKind? preset = null, CancellationToken cancellationToken = default)
    {
        if (surface.IsOpen || Interlocked.Exchange(ref starting, 1) == 1) return;
        try
        {
            var privacy = await host.DecidePrivacyAsync(cancellationToken);
            var access = privacy.Access;
            if (access == RegionAccess.Refused)
            {
                log($"screen region: refused ({(privacy.Protection as ScreenDecision.Withhold)?.Reason})");
                host.ShowNotice(RegionActions.RefusedSentence);
                return;
            }
            var menu = RegionActions.Menu(access, host.AiAvailable, SafeOcrAvailable());
            if (preset is { } wanted && menu.First(entry => entry.Action.Kind == wanted) is { IsEnabled: false } disabled)
            {
                log($"screen region: {disabled.Action.Id} unavailable");
                host.ShowNotice(disabled.DisabledReason!);
                return;
            }
            // The masks hold during a pause too: a saved capture or a copied text never shows a protected window.
            var masks = privacy.Masks;
            var capture = await host.CaptureCursorScreenAsync(masks, cancellationToken);
            if (capture is null)
            {
                log("screen region: nothing captured");
                host.ShowNotice("La capture de l'écran a échoué.");
                return;
            }
            log($"screen region: open ({capture.ScreenshotWidthInPixels}×{capture.ScreenshotHeightInPixels}, {masks.Count} masked, {access})");
            surface.Begin(new RegionSelectionRequest(capture, menu, preset), result =>
            {
                if (result is null)
                {
                    log("screen region: given up");
                    return;
                }
                LastRun = RunAsync(capture, result, access);
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            log($"screen region: failed to open ({error.GetType().Name})");
            host.ShowNotice("La sélection de zone n'a pas pu s'ouvrir.");
        }
        finally
        {
            Interlocked.Exchange(ref starting, 0);
        }
    }

    /// <summary>Runs the chosen action on the selected zone. Never throws: a failure is said.</summary>
    public async Task RunAsync(CompanionScreenCapture capture, RegionSelectionResult result, RegionAccess access)
    {
        var action = RegionActions.Info(result.Action);
        var zone = Clip(result.InImage, capture.ScreenshotWidthInPixels, capture.ScreenshotHeightInPixels);
        if (zone is not { } area)
        {
            host.ShowNotice("La zone sélectionnée est vide.");
            return;
        }
        if (RegionActions.Reason(action, access, host.AiAvailable, ocrAvailable: true) is { } refused)
        {
            log($"screen region: {action.Id} refused");
            host.ShowNotice(refused);
            return;
        }
        log($"screen region: {action.Id} on {area.Width}×{area.Height}");
        try
        {
            switch (result.Action)
            {
                case RegionActionKind.ExtractText:
                    if (await ReadTextAsync(capture, area) is { } extracted) host.ShowText(RegionText.ExtractedTitle, extracted);
                    break;
                case RegionActionKind.CopyText:
                    if (await ReadTextAsync(capture, area) is { } copied)
                        host.ShowNotice(host.CopyText(copied) ? RegionText.CopiedSentence(copied) : "Le presse-papiers est occupé par une autre application.");
                    break;
                case RegionActionKind.ToNote:
                    if (await ReadTextAsync(capture, area) is { } noted)
                    {
                        host.CreateNote(RegionText.NoteTitle(noted, clock()), noted);
                        host.ShowNotice("Note créée dans Pley Notes.");
                    }
                    break;
                case RegionActionKind.SaveCapture:
                    // Decoding, cropping, encoding and the disk stay off the UI thread, which called this.
                    var now = clock();
                    var path = await Task.Run(() => host.CropPng(capture.ImageData, area) is { } png ? host.SaveCapture(png, now) : null)
                        .ConfigureAwait(false);
                    log($"screen region: capture {(path is null ? "not saved" : "saved")}");
                    host.ShowNotice(path is null ? RegionCaptureFiles.FailedSentence : RegionCaptureFiles.SavedSentence);
                    break;
                default:
                    host.Ask(RegionSelection.OnScreen(capture, area), RegionPrompts.Question(result.Action)!);
                    break;
            }
        }
        catch (Exception error)
        {
            log($"screen region: {action.Id} failed ({error.GetType().Name})");
            host.ShowNotice("L'action n'a pas pu aboutir.");
        }
    }

    /// <summary>The zone's text by the local OCR, or null (said) when there is none or it failed.</summary>
    private async Task<string?> ReadTextAsync(CompanionScreenCapture capture, PixelRect area)
    {
        var crop = await Task.Run(() => host.CropPng(capture.ImageData, area)).ConfigureAwait(false);
        if (crop is null)
        {
            host.ShowNotice(RegionText.OcrFailedSentence);
            return null;
        }
        IReadOnlyList<RecognizedTextLine> lines;
        try
        {
            lines = await recognizer.RecognizeAsync(crop, RegionText.OcrUpscale(area.Width, area.Height)).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            log($"screen region: ocr failed ({error.GetType().Name})");
            host.ShowNotice(error is ScreenTextRecognizerException ? RegionActions.NoOcrReason : RegionText.OcrFailedSentence);
            return null;
        }
        var text = RegionText.Compose(lines);
        log($"screen region: ocr read {lines.Count} line(s), {text.Length} chars");
        if (text.Length == 0)
        {
            host.ShowNotice(RegionText.NoTextSentence);
            return null;
        }
        return text;
    }

    private bool SafeOcrAvailable()
    {
        try { return recognizer.IsAvailable(); }
        catch { return false; }
    }

    /// <summary>The zone kept inside the image; null when nothing of it is left.</summary>
    public static PixelRect? Clip(PixelRect zone, int imageWidth, int imageHeight)
    {
        var left = Math.Max(0, zone.Left);
        var top = Math.Max(0, zone.Top);
        var right = Math.Min(imageWidth, zone.Right);
        var bottom = Math.Min(imageHeight, zone.Bottom);
        return right - left < 1 || bottom - top < 1 ? null : PixelRect.FromEdges(left, top, right, bottom);
    }
}
