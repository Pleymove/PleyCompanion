// Annotation contextuelle : recherche provisoire, par l'OCR seul, en attendant la chaîne de localisation de la 0.13.2
// (OCR + UI Automation + recalage), qui fournira sa propre implémentation d'IScreenElementFinder. Elle n'utilise que
// l'existant : la reconnaissance de texte de la plateforme, lancée une fois par question, pendant que Claude écrit.
// Un élément sans texte lisible (une icône) n'est pas retrouvé : la scène le montre alors en zone estimée.

using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Annotations;

public sealed class InterimTextElementFinder(IScreenTextRecognizer recognizer, Action<string>? log = null) : IScreenElementFinder
{
    /// <summary>Le plus longtemps qu'une ancre attend la fin de l'OCR.</summary>
    public static readonly TimeSpan RecognitionLimit = TimeSpan.FromSeconds(4);

    public IScreenElementSession Begin(CompanionScreenCapture capture, CancellationToken cancellationToken) =>
        new Session(capture, recognizer, log, cancellationToken);

    private sealed class Session : IScreenElementSession
    {
        private readonly CompanionScreenCapture capture;
        private readonly CancellationTokenSource cancellation;
        private readonly Task<IReadOnlyList<RecognizedTextLine>> lines;

        public Session(CompanionScreenCapture capture, IScreenTextRecognizer recognizer, Action<string>? log, CancellationToken cancellationToken)
        {
            this.capture = capture;
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var startedAt = DateTimeOffset.UtcNow;
            lines = Task.Run(async () =>
            {
                try
                {
                    if (!recognizer.IsAvailable()) { log?.Invoke("annotation: no OCR engine for this profile's languages"); return (IReadOnlyList<RecognizedTextLine>)[]; }
                    var read = await recognizer.RecognizeAsync(capture.ImageData, cancellationToken: cancellation.Token).ConfigureAwait(false);
                    log?.Invoke($"annotation: OCR read {read.Count} lines in {(DateTimeOffset.UtcNow - startedAt).TotalMilliseconds:0} ms");
                    return read;
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    log?.Invoke($"annotation: OCR failed ({error.GetType().Name})");
                    return (IReadOnlyList<RecognizedTextLine>)[];
                }
            });
        }

        public async Task<FoundElement?> FindAsync(ElementQuery query, CancellationToken cancellationToken)
        {
            IReadOnlyList<RecognizedTextLine> read;
            try
            {
                read = await lines.WaitAsync(RecognitionLimit, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return null;
            }
            var match = ScreenTextMatching.Choose(ScreenTextMatching.Matches(query.Text, read, query.Within), query.Near, query.Nth);
            if (match is null) return null;
            var confidence = match.Exact ? PointingConfidence.High : PointingConfidence.Medium;
            return new FoundElement(AnchorGeometry.TargetFor(capture, match.Bounds, confidence), match.Bounds, match.Exact ? "ocr" : "ocr-approx");
        }

        public void Dispose()
        {
            try { cancellation.Cancel(); }
            catch (ObjectDisposedException) { }
            cancellation.Dispose();
        }
    }
}
