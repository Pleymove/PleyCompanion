// IScreenElementFinder over the platform's OCR (Windows.Media.Ocr) and UI Automation: one reading per capture, started
// by Begin, shared by every query of the answer. Local only: it never calls Claude unless a query allows it and the
// finder was given a grounding service.

using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.Speech;

namespace OpenClicky.Core.ScreenUnderstanding;

public sealed class ScreenElementFinder : IScreenElementFinder
{
    private readonly IScreenTextRecognizer? textRecognizer;
    private readonly IFocusedElementReader? focusedElements;
    private readonly Func<ElementLocatorServices>? services;
    private readonly Action<string>? log;

    /// <param name="textRecognizer">The OCR; null: no text step.</param>
    /// <param name="focusedElements">UI Automation; null: no accessibility step.</param>
    /// <param name="services">Window controls, browser tabs and Claude grounding, read at each query; null: local steps only.</param>
    /// <param name="log">Where the finder's own lines go (no screen content).</param>
    public ScreenElementFinder(IScreenTextRecognizer? textRecognizer, IFocusedElementReader? focusedElements,
                               Func<ElementLocatorServices>? services = null, Action<string>? log = null)
    {
        this.textRecognizer = textRecognizer;
        this.focusedElements = focusedElements;
        this.services = services;
        this.log = log;
    }

    public IScreenElementSession Begin(CompanionScreenCapture capture, CancellationToken cancellationToken = default)
    {
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = cancellation.Token;
        var snapshot = new ScreenElementsSnapshot(
            capture,
            textRecognizer is null ? null : () => ReadTextAsync(textRecognizer, capture, token),
            focusedElements is null ? null : () => ReadControlsAsync(focusedElements, capture, token));
        return new Session(snapshot, cancellation, services?.Invoke(), log);
    }

    /// <summary>The OCR lines of the capture, with per-word boxes, in the capture's pixels.</summary>
    public static async Task<IReadOnlyList<ScreenTextLine>> ReadTextAsync(IScreenTextRecognizer recognizer, CompanionScreenCapture capture, CancellationToken cancellationToken)
    {
        if (!recognizer.IsAvailable()) return [];
        var recognized = await recognizer.RecognizeAsync(capture.ImageData, 2, null, cancellationToken).ConfigureAwait(false);
        return RealtimeScreenText.ToScreenTextLines(recognized);
    }

    /// <summary>The foreground window's captioned controls whose centre is on the capture, with their bounds, in the
    /// capture's pixels.</summary>
    public static async Task<IReadOnlyList<AccessibleElementCandidate>> ReadControlsAsync(IFocusedElementReader reader, CompanionScreenCapture capture, CancellationToken cancellationToken)
    {
        var controls = await reader.CaptionedControlsInForegroundWindowAsync(cancellationToken).ConfigureAwait(false);
        return Candidates(controls, capture);
    }

    /// <summary>UI Automation controls (global physical pixels) → candidates in the capture's pixels; controls whose
    /// centre is off the capture are left out.</summary>
    public static IReadOnlyList<AccessibleElementCandidate> Candidates(IReadOnlyList<AccessibleControl> controls, CompanionScreenCapture capture)
    {
        var candidates = new List<AccessibleElementCandidate>();
        foreach (var control in controls)
        {
            var (centerX, centerY) = capture.ScreenshotPoint(control.Bounds.Center);
            if (!capture.ContainsScreenshotPoint(centerX, centerY)) continue;
            var bounds = control.Bounds.IsEmpty ? (ScreenRect?)null : ScreenshotGeometry.ToScreenshot(capture, control.Bounds);
            candidates.Add(new AccessibleElementCandidate(control.Role, control.Title, control.ContainerTitles, new ScreenPoint(centerX, centerY), bounds));
        }
        return candidates;
    }

    private sealed class Session(ScreenElementsSnapshot snapshot, CancellationTokenSource cancellation, ElementLocatorServices? services, Action<string>? log)
        : IScreenElementSession
    {
        private int disposed;

        public CompanionScreenCapture Capture => snapshot.Capture;

        public async Task<FoundElement?> FindAsync(ElementQuery query, CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref disposed) != 0) return null;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token, cancellationToken);
            try
            {
                return await ElementLocator.LocateAsync(query, snapshot, services, log, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            cancellation.Cancel();
            cancellation.Dispose();
        }
    }
}
