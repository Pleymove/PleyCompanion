// Annotation contextuelle : une réponse annotée en cours. Elle tient la recherche d'éléments de la capture de la
// question, répond aux ancres que la page demande et transmet au curseur où se poser. Créée par le compagnon pour chaque
// réponse dessinée, branchée sur la scène (DrawStageController.Annotations), oubliée à la fin de la réponse.

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Annotations;

public sealed class AnnotationSession : IDisposable
{
    /// <summary>Le plus d'ancres résolues pour une réponse (la page en demande au plus autant, comme l'étude le prévoit).</summary>
    public const int MaximumAnchors = 40;

    private readonly CompanionScreenCapture capture;
    private readonly IScreenElementSession? elements;
    private readonly Action<Action> onMainThread;
    private readonly Action<string> log;
    private readonly CancellationTokenSource cancellation = new();
    private readonly ConcurrentDictionary<string, AnchorReply> replies = new();
    private readonly Action<string, ScreenRect>? anchored;
    private int asked;

    /// <param name="onMainThread">Exécute une action sur le thread de l'interface (les réponses à la page y sont envoyées).</param>
    /// <param name="anchored">Une ancre retrouvée (son rectangle dans la capture), à suivre ensuite (AnnotationTracking).</param>
    public AnnotationSession(CompanionScreenCapture capture, IScreenElementFinder? finder, Action<Action> onMainThread, Action<string> log,
                             Action<string, ScreenRect>? anchored = null)
    {
        this.anchored = anchored;
        this.capture = capture;
        this.onMainThread = onMainThread;
        this.log = log;
        try { elements = finder?.Begin(capture, cancellation.Token); }
        catch (Exception error) when (error is not OutOfMemoryException) { log($"annotation: element search could not start ({error.GetType().Name})"); }
    }

    public CompanionScreenCapture Capture => capture;

    /// <summary>Le curseur doit se poser là (pixels écran globaux), avec ce mot dans sa bulle.</summary>
    public event Action<PointingTarget>? CursorWanted;

    /// <summary>Les ancres résolues, dans l'ordre où elles ont été demandées (pour le journal et les tests).</summary>
    public IReadOnlyDictionary<string, AnchorReply> Replies => replies;

    /// <summary>Un message de la page qui concerne l'annotation ; false pour les autres.</summary>
    public bool Receive(string type, JsonObject message, Action<string> post)
    {
        switch (type)
        {
            case "anchorWanted":
                if (AnnotationMessages.ParseAnchorRequest(message) is { } request) _ = ResolveAsync(request, post);
                return true;
            case "cursorTo":
                if (AnnotationMessages.ParseCursorTo(message) is { } cursor)
                {
                    var global = AnchorGeometry.ToGlobal(capture, cursor.Point);
                    CursorWanted?.Invoke(new PointingTarget(global, AnchorGeometry.DisplayFrame(capture), cursor.Label));
                }
                return true;
            default:
                return false;
        }
    }

    private async Task ResolveAsync(AnchorRequest request, Action<string> post)
    {
        var startedAt = DateTimeOffset.UtcNow;
        FoundElement? found = null;
        if (Interlocked.Increment(ref asked) > MaximumAnchors)
        {
            log($"annotation: anchor {request.Id} refused (more than {MaximumAnchors})");
        }
        else if (request.Zone is null && elements is not null && request.Query.Text.Length > 0)
        {
            try
            {
                found = await elements.FindAsync(request.Query, cancellation.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (!cancellation.IsCancellationRequested) log($"annotation: anchor {request.Id} search failed ({error.GetType().Name})");
            }
        }
        if (cancellation.IsCancellationRequested) return;
        var reply = AnnotationMessages.Decide(request, found, capture);
        replies[request.Id] = reply;
        // Le texte cherché n'est pas journalisé : il vient de l'écran de la personne.
        log($"annotation: anchor {request.Id} → {reply.Precision.ToString().ToLowerInvariant()} ({reply.Source}) in {(DateTimeOffset.UtcNow - startedAt).TotalMilliseconds:0} ms");
        if (reply.Precision != AnchorPrecision.Lost && reply.Rect is { } rect)
        {
            try { anchored?.Invoke(request.Id, rect); }
            catch (Exception error) when (error is not OutOfMemoryException) { log($"annotation: anchor {request.Id} not followed ({error.GetType().Name})"); }
        }
        var json = reply.ToJson();
        onMainThread(() => post(json));
    }

    public void Dispose()
    {
        try { cancellation.Cancel(); }
        catch (ObjectDisposedException) { }
        elements?.Dispose();
        cancellation.Dispose();
    }
}
