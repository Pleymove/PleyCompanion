//
//  CompanionManager.ScreenRegion.cs
//  PleyCompanion (Windows; 0.14): the companion's side of the screen region selection (ScreenRegion/ScreenRegionController).
//
//  The AI actions on a selected zone (explain, translate, summarise, explain a chart, annotate) are asked as a typed
//  question about a marked area: the zone becomes the ScreenMarker's mark without being drawn, and the ask lane sends
//  the screenshot with a close-up of it, under the same provider, screen privacy, pause before sending and written
//  answers as any other question. The fast voice is not used here, because only the ask lane knows marks.
//

using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Companion;

public sealed partial class CompanionManager
{
    /// <summary>The screen privacy decision for the windows on screen now, for the region selection.</summary>
    public Task<ScreenDecision> DecideScreenPrivacyForRegionAsync(CancellationToken cancellationToken) => DecideScreenPrivacyAsync(cancellationToken);

    /// <summary>Asks <paramref name="question"/> about <paramref name="onScreen"/> (global physical pixels) on the ask lane. Call on
    /// the UI thread.</summary>
    public void AskAboutScreenRegion(PixelRect onScreen, string question)
    {
        var trimmed = question.Trim();
        if (trimmed.Length == 0 || onScreen.IsEmpty) return;
        ScreenMarker.Shared.SetWithoutDrawing(onScreen, DateTimeOffset.Now);
        Overlay.CancelTransientHide();
        if (!IsClickyCursorEnabled && !Overlay.IsOverlayVisible) Overlay.ShowOverlayOnAllScreens();
        InterruptCurrentAnswer(includingAgentWork: true);
        Overlay.ClearDetectedElementLocation();
        Overlay.DismissCursorCaption();
        lastQuestionWasTyped = true;
        LastTranscript = trimmed;
        AppLog.Write($"ask: question about a selected zone ({onScreen.Width}×{onScreen.Height} px)");
        SendTranscriptToClaudeWithScreenshot(trimmed);
    }
}
