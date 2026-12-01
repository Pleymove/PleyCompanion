// Screen understanding (0.13.2): the companion's element finder, shared by the ask lane's [POINT] tags and the
// voice-synced annotations. Local steps only (window controls, browser tabs, OCR, UI Automation); Claude grounding is
// added only for queries that allow it.

using OpenClicky.Core.Answers;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Companion;

public sealed partial class CompanionManager
{
    private IScreenElementFinder? screenElements;

    /// <summary>Finds named elements on a capture: call Begin right after the capture, then FindAsync for each element of
    /// the answer. See ScreenUnderstanding/ScreenElementContracts.cs.</summary>
    public IScreenElementFinder ScreenElements => screenElements ??= new ScreenElementFinder(
        services.TextRecognizer,
        services.FocusedElements,
        () => new ElementLocatorServices
        {
            LocateWindowControlOrTab = (label, text, userRequest, capture) => Task.Run(() => LocateWindowControlOrTab(label, text, userRequest, capture)),
            GroundWithClaude = (label, text, userRequest, capture) =>
                ScreenElementGrounding.LocateAsync(label, text, userRequest, capture.ImageData, capture.ScreenshotWidthInPixels, capture.ScreenshotHeightInPixels),
        });
}
