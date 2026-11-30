// How sure the pointing is (0.13.0 contract with the 0.13.2 screen-understanding mission): the cursor draws a frame round a
// sure target and a dashed "I think it is here" ring round a guess. Nothing fills it before 0.13.2: a point without a
// confidence is drawn as it always was.

namespace OpenClicky.Core.Pointing;

public enum PointingConfidence
{
    /// <summary>A bare estimate from the model, not checked against the screen.</summary>
    Low,
    /// <summary>The model's point, refined by OCR, or the model alone on a clear screenshot.</summary>
    Medium,
    /// <summary>A window button, a browser tab, UI Automation or an exact OCR match.</summary>
    High,
}
