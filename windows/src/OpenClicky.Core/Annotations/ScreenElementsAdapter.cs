// Annotation contextuelle : les ancres sont cherchées par la chaîne de compréhension de l'écran (0.13.2,
// ScreenUnderstanding : fenêtres, UI Automation, OCR), sans appel à Claude (AllowGrounding reste faux). Cet adaptateur
// traduit les questions des annotations dans son contrat et ses réponses dans le leur ; il remplace la recherche
// provisoire par l'OCR seul.

using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;
using Screen = OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Annotations;

public sealed class ScreenElementsAdapter(Screen.IScreenElementFinder finder) : IScreenElementFinder
{
    public IScreenElementSession Begin(CompanionScreenCapture capture, CancellationToken cancellationToken) =>
        new Session(finder.Begin(capture, cancellationToken));

    /// <summary>La question des annotations dans le contrat de la compréhension de l'écran. Une zone « dans » (within) y
    /// devient le point près duquel chercher ; le résultat est ensuite vérifié par <see cref="Accept"/>.</summary>
    public static Screen.ElementQuery Translate(ElementQuery query) => new(
        query.Text,
        Role: query.Role,
        Near: query.Near ?? (query.Within is { } zone ? ScreenTextMatching.Centre(zone) : null),
        // Ici, nth compte à partir de 0 (« {nth: 1} » est le deuxième) ; là-bas, à partir de 1, et 0 veut dire « le plus proche ».
        Nth: query.Nth > 0 ? query.Nth + 1 : 0,
        Label: query.Text,
        AllowGrounding: false);

    /// <summary>La réponse dans le contrat des annotations, ou null quand elle n'est qu'une estimation (les annotations
    /// font leur propre zone autour du point de Claude) ou qu'elle tombe hors de la zone demandée.</summary>
    public static FoundElement? Accept(ElementQuery query, Screen.FoundElement? found)
    {
        if (found is null || !found.IsLocated) return null;
        if (query.Within is { } zone)
        {
            var grown = new ScreenRect(zone.X - ScreenTextMatching.WithinMargin, zone.Y - ScreenTextMatching.WithinMargin,
                zone.Width + 2 * ScreenTextMatching.WithinMargin, zone.Height + 2 * ScreenTextMatching.WithinMargin);
            var point = found.BoundsInScreenshot is { } bounds ? ScreenTextMatching.Centre(bounds) : found.PointInScreenshot;
            if (point.X < grown.X || point.Y < grown.Y || point.X > grown.X + grown.Width || point.Y > grown.Y + grown.Height) return null;
        }
        return new FoundElement(found.Target, found.BoundsInScreenshot, SourceName(found.Source));
    }

    public static string SourceName(Screen.ElementSource source) => source switch
    {
        Screen.ElementSource.WindowControl => "window",
        Screen.ElementSource.BrowserTab => "tab",
        Screen.ElementSource.Ocr => "ocr",
        Screen.ElementSource.Accessibility => "uia",
        Screen.ElementSource.Grounding => "grounding",
        Screen.ElementSource.GroundingSnappedToOcr => "grounding-ocr",
        _ => "estimate",
    };

    private sealed class Session(Screen.IScreenElementSession inner) : IScreenElementSession
    {
        public async Task<FoundElement?> FindAsync(ElementQuery query, CancellationToken cancellationToken) =>
            Accept(query, await inner.FindAsync(Translate(query), cancellationToken).ConfigureAwait(false));

        public void Dispose() => inner.Dispose();
    }
}
