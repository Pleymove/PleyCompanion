// Annotation contextuelle, lot A2 : les tracés restent attachés à leurs éléments. Quand la page défile, que la fenêtre
// bouge ou change de taille, chaque ancre suit l'élément UI Automation qui la porte ; quand l'élément disparaît, est
// caché par une autre fenêtre ou ne peut plus être suivi sûrement, ses tracés sont masqués (et reviennent s'il revient).
//
// Aucune nouvelle capture ni aucun appel distant : le suivi ne lit que la géométrie des éléments (UI Automation) et des
// fenêtres (Win32), sur le PC, à un rythme adapté (vite pendant un mouvement, lentement au repos). La partie Windows est
// IAnchorTracker (OpenClicky.Windows/Annotations/UiaAnchorTracker.cs) ; ici la décision, pure et testée, et la boucle.

using System.Text.Json.Nodes;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.Annotations;

/// <summary>Où en est l'élément suivi.</summary>
public enum SightingState
{
    /// <summary>Lu, à l'écran.</summary>
    Shown,
    /// <summary>Hors de la partie visible (défilé hors de la vue, onglet caché) : UI Automation le dit hors écran.</summary>
    Offscreen,
    /// <summary>Sa fenêtre est réduite.</summary>
    Minimized,
    /// <summary>L'élément n'existe plus (page changée, ligne supprimée, fenêtre fermée).</summary>
    Gone,
}

/// <summary>Le défilement du conteneur le plus proche (ScrollPattern), en pourcentages ; null sans conteneur défilant.</summary>
public readonly record struct ScrollMark(double Horizontal, double Vertical)
{
    public bool Differs(ScrollMark other) => Math.Abs(Horizontal - other.Horizontal) > 0.01 || Math.Abs(Vertical - other.Vertical) > 0.01;
}

/// <summary>Une lecture de l'élément qui porte une ancre : son rectangle en pixels écran globaux.</summary>
public sealed record ElementSighting(SightingState State, ScreenRect? Bounds, ScrollMark? Scroll = null);

/// <summary>Ce que le suivi a trouvé sous une ancre au moment de l'attacher : l'élément et son rectangle de départ.
/// <paramref name="ContentScrolls"/> : l'élément est lui-même la zone qui défile (ou la contient) ; son contenu bouge sans
/// que son rectangle bouge, et un défilement doit masquer l'ancre au lieu de la laisser en place.</summary>
public sealed record AnchorHold(int Handle, ScreenRect ElementBounds, ScrollMark? Scroll, bool ContentScrolls = false);

/// <summary>La lecture de la géométrie des éléments, côté Windows (UI Automation et Win32, aucune capture).</summary>
public interface IAnchorTracker
{
    /// <summary>L'élément sous <paramref name="globalBounds"/> à suivre, ou null (rien à suivre, application exclue ou
    /// navigation privée selon <paramref name="privacy"/>, fenêtre de PleyCompanion lui-même).</summary>
    Task<AnchorHold?> AttachAsync(ScreenRect globalBounds, ScreenPrivacySettings privacy, CancellationToken cancellationToken);

    /// <summary>Vrai quand la fenêtre au premier plan est de celles que la capture refuse (application exclue, navigation
    /// privée) : la même règle que <see cref="ScreenPrivacyPolicy.Decide"/>, lue en Win32 seulement.</summary>
    bool IsWithheld(ScreenPrivacySettings privacy);

    /// <summary>Vrai quand la fenêtre de l'élément suivi est devenue l'une de celles que la capture refuse (application
    /// ajoutée aux exclusions, onglet passé en navigation privée) : elle n'est plus lue.</summary>
    bool IsProtected(int handle, ScreenPrivacySettings privacy);

    /// <summary>La lecture actuelle de chaque élément suivi (un appel UI Automation groupé par élément).</summary>
    Task<IReadOnlyDictionary<int, ElementSighting>> ReadAsync(IReadOnlyCollection<int> handles, CancellationToken cancellationToken);

    /// <summary>Si une autre fenêtre couvre la plus grande partie de <paramref name="globalBounds"/> au-dessus de la fenêtre de
    /// l'élément (Win32 seulement, sans UI Automation).</summary>
    bool IsCovered(int handle, ScreenRect globalBounds);

    void Release(int handle);
}

/// <summary>Ce qu'une ancre devient après une lecture.</summary>
public enum FollowState
{
    Visible,
    /// <summary>Masquée pour l'instant (hors écran, couverte, incertaine) : elle revient si l'élément revient.</summary>
    Hidden,
    /// <summary>Perdue pour de bon : ses tracés sont retirés et elle n'est plus suivie.</summary>
    Lost,
}

/// <summary>Une ancre suivie : son rectangle et celui de son élément au départ, en pixels écran globaux.</summary>
public sealed record FollowedAnchor(string Id, ScreenRect AnchorAtStart, AnchorHold Hold)
{
    /// <summary>L'élément est un grand conteneur (un document, un volet) et pas la chose elle-même : son rectangle ne bouge pas
    /// quand son contenu défile, donc l'ancre ne le suit que tant que ni sa taille ni son défilement ne changent.</summary>
    public bool Coarse => Hold.ContentScrolls || AnchorFollow.IsCoarse(AnchorAtStart, Hold.ElementBounds);
}

public static class AnchorFollow
{
    /// <summary>Au-delà, l'élément a changé de taille trop fort pour que les tracés restent justes (texte replié, colonne
    /// écrasée) : ils sont masqués jusqu'à ce qu'il revienne à une taille proche.</summary>
    public const double LargestScale = 2, SmallestScale = 0.5;

    public static bool IsCoarse(ScreenRect anchor, ScreenRect element)
    {
        var anchorArea = Math.Max(anchor.Width * anchor.Height, 1);
        return element.Width * element.Height > 12 * anchorArea && (element.Width > 4 * anchor.Width || element.Height > 4 * anchor.Height);
    }

    /// <summary>Le rectangle de l'ancre (pixels écran globaux) d'après la lecture de son élément, et si elle se montre.
    /// <paramref name="display"/> est l'écran de la scène de dessin : une ancre partie sur un autre écran est masquée.</summary>
    public static (FollowState State, ScreenRect? Rect) Next(FollowedAnchor anchor, ElementSighting sighting, ScreenRect display)
    {
        switch (sighting.State)
        {
            case SightingState.Gone: return (FollowState.Lost, null);
            case SightingState.Offscreen or SightingState.Minimized: return (FollowState.Hidden, null);
        }
        if (sighting.Bounds is not { Width: > 0, Height: > 0 } now) return (FollowState.Hidden, null);
        var then = anchor.Hold.ElementBounds;
        var start = anchor.AnchorAtStart;
        ScreenRect rect;
        if (anchor.Coarse)
        {
            // Un grand bloc (un paragraphe, un volet) : un déplacement d'un seul tenant se suit (le paragraphe d'une page qui
            // défile bouge avec elle, comme une fenêtre déplacée). Mais un bloc qui change de taille se réorganise, et un
            // défilement qui ne le fait pas bouger veut dire que c'est son contenu qui défile, invisible dans son rectangle :
            // l'ancre est alors masquée.
            var resized = Math.Abs(now.Width - then.Width) > 2 || Math.Abs(now.Height - then.Height) > 2;
            var scrolled = anchor.Hold.Scroll is { } before && sighting.Scroll is { } after && before.Differs(after);
            var moved = Math.Abs(now.X - then.X) > 1 || Math.Abs(now.Y - then.Y) > 1;
            // Quand l'élément est lui-même la zone qui défile, tout défilement depuis le départ décale son contenu, même si la
            // fenêtre a bougé entre-temps (le Bloc-notes déplacé puis défilé).
            if (resized || (scrolled && (anchor.Hold.ContentScrolls || !moved))) return (FollowState.Hidden, null);
            rect = new ScreenRect(start.X + now.X - then.X, start.Y + now.Y - then.Y, start.Width, start.Height);
        }
        else
        {
            var sx = then.Width > 0 ? now.Width / then.Width : 1;
            var sy = then.Height > 0 ? now.Height / then.Height : 1;
            if (sx is < SmallestScale or > LargestScale || sy is < SmallestScale or > LargestScale) return (FollowState.Hidden, null);
            rect = new ScreenRect(now.X + (start.X - then.X) * sx, now.Y + (start.Y - then.Y) * sy, start.Width * sx, start.Height * sy);
        }
        var centre = new ScreenPoint(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        var onDisplay = centre.X >= display.X && centre.Y >= display.Y && centre.X <= display.X + display.Width && centre.Y <= display.Y + display.Height;
        return onDisplay ? (FollowState.Visible, rect) : (FollowState.Hidden, null);
    }

    /// <summary>Le message pour la page : les ancres qui ont bougé, apparu ou disparu, en unités du canevas.</summary>
    public static string Message(IEnumerable<(string Id, FollowState State, ScreenRect? RectInScreenshot)> changes)
    {
        var list = new JsonArray();
        foreach (var (id, state, rect) in changes)
        {
            var entry = new JsonObject { ["id"] = id, ["state"] = state.ToString().ToLowerInvariant() };
            if (rect is { } r)
            {
                entry["x"] = Math.Round(r.X, 1);
                entry["y"] = Math.Round(r.Y, 1);
                entry["w"] = Math.Round(r.Width, 1);
                entry["h"] = Math.Round(r.Height, 1);
            }
            list.Add(entry);
        }
        return new JsonObject { ["type"] = "anchorsMoved", ["anchors"] = list }.ToJsonString();
    }
}

/// <summary>
/// Le suivi des ancres d'une explication annotée, tant qu'elle est à l'écran. Les ancres retrouvées lui sont confiées une à
/// une (<see cref="Attach"/>) ; il lit leurs éléments à un rythme adapté et envoie à la page ce qui a changé.
/// </summary>
public sealed class AnnotationTracking : IDisposable
{
    /// <summary>Le rythme des lectures pendant un mouvement (environ 15 par seconde), puis au repos.</summary>
    public static readonly TimeSpan FastPeriod = TimeSpan.FromMilliseconds(66), IdlePeriod = TimeSpan.FromMilliseconds(300);
    /// <summary>Combien de temps le rythme reste rapide après le dernier mouvement vu.</summary>
    public static readonly TimeSpan FastFor = TimeSpan.FromSeconds(1.5);
    /// <summary>Une lecture qui ne revient pas (application figée) est abandonnée ; la suivante réessaie.</summary>
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromMilliseconds(800);
    /// <summary>Au-delà, le suivi s'arrête de lui-même (une explication gardée très longtemps redevient fixe).</summary>
    public static readonly TimeSpan LongestFollow = TimeSpan.FromMinutes(15);

    private readonly CompanionScreenCapture capture;
    private readonly IAnchorTracker tracker;
    private readonly Action<string> post;
    private readonly Action<string> log;
    private readonly Func<bool> stillWanted;
    private readonly Func<ScreenPrivacySettings> privacy;
    private readonly CancellationTokenSource cancellation = new();
    private readonly object gate = new();
    private readonly Dictionary<string, Followed> anchors = new();
    private DateTimeOffset lastMovement = DateTimeOffset.MinValue;
    private readonly DateTimeOffset startedAt = DateTimeOffset.UtcNow;
    private Task? loop;

    private sealed class Followed(FollowedAnchor anchor)
    {
        public FollowedAnchor Anchor { get; } = anchor;
        public FollowState Sent { get; set; } = FollowState.Visible;
        public ScreenRect? SentRect { get; set; } = anchor.AnchorAtStart;
    }

    /// <param name="post">Envoie un message à la page (appelé hors du thread de l'interface : à l'appelant de s'y ramener).</param>
    /// <param name="stillWanted">Faux quand l'explication n'est plus à l'écran ou que l'écran ne doit plus être regardé.</param>
    public AnnotationTracking(CompanionScreenCapture capture, IAnchorTracker tracker, Action<string> post, Action<string> log,
                              Func<bool> stillWanted, Func<ScreenPrivacySettings> privacy)
    {
        this.capture = capture;
        this.tracker = tracker;
        this.post = post;
        this.log = log;
        this.stillWanted = stillWanted;
        this.privacy = privacy;
    }

    public int Count { get { lock (gate) return anchors.Count; } }

    /// <summary>Une ancre retrouvée (rectangle dans la capture) à suivre. Le suivi démarre avec la première.</summary>
    public void Attach(string id, ScreenRect rectInScreenshot) => _ = AttachAsync(id, rectInScreenshot);

    public async Task AttachAsync(string id, ScreenRect rectInScreenshot)
    {
        if (cancellation.IsCancellationRequested) return;
        var global = AnchorGeometry.ToGlobal(capture, rectInScreenshot);
        AnchorHold? hold;
        try { hold = await tracker.AttachAsync(global, privacy(), cancellation.Token).WaitAsync(ReadTimeout, cancellation.Token).ConfigureAwait(false); }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException) { hold = null; }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            log($"annotation: anchor {id} cannot be followed ({error.GetType().Name})");
            hold = null;
        }
        if (hold is null)
        {
            log($"annotation: anchor {id} stays where it was drawn (no element to follow)");
            return;
        }
        lock (gate)
        {
            if (cancellation.IsCancellationRequested) { tracker.Release(hold.Handle); return; }
            anchors[id] = new Followed(new FollowedAnchor(id, global, hold));
            loop ??= Task.Run(RunAsync);
        }
    }

    private async Task RunAsync()
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var fast = DateTimeOffset.UtcNow - lastMovement < FastFor;
                await Task.Delay(fast ? FastPeriod : IdlePeriod, cancellation.Token).ConfigureAwait(false);
                if (!stillWanted() || privacy().Paused || DateTimeOffset.UtcNow - startedAt > LongestFollow)
                {
                    log("annotation: following stopped (the explanation is gone, or looking at the screen is paused)");
                    break;
                }
                await PollAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            log($"annotation: following failed ({error.GetType().Name})");
        }
        finally
        {
            ReleaseAll();
        }
    }

    /// <summary>Une lecture de tous les éléments suivis et l'envoi de ce qui a changé. Public pour les tests.</summary>
    public async Task PollAsync()
    {
        Followed[] list;
        lock (gate) list = [.. anchors.Values];
        if (list.Length == 0) return;
        var settings = privacy();
        if (tracker.IsWithheld(settings))
        {
            // Une application exclue ou une fenêtre privée au premier plan : rien n'est lu, les tracés se masquent.
            var hidden = list.Where(item => item.Sent == FollowState.Visible).ToList();
            foreach (var item in hidden) (item.Sent, item.SentRect) = (FollowState.Hidden, null);
            if (hidden.Count > 0) post(AnchorFollow.Message(hidden.Select(item => (item.Anchor.Id, FollowState.Hidden, (ScreenRect?)null))));
            return;
        }
        // Une fenêtre suivie devenue protégée (ajoutée aux exclusions, passée en navigation privée) n'est plus lue.
        var handles = list.Select(item => item.Anchor.Hold.Handle).Distinct().ToList();
        var shielded = handles.Where(handle => tracker.IsProtected(handle, settings)).ToHashSet();
        var readable = handles.Where(handle => !shielded.Contains(handle)).ToList();
        var sightings = new Dictionary<int, ElementSighting>();
        foreach (var handle in shielded) sightings[handle] = new ElementSighting(SightingState.Offscreen, null);
        if (readable.Count > 0)
        {
            try
            {
                var read = await tracker.ReadAsync(readable, cancellation.Token).WaitAsync(ReadTimeout, cancellation.Token).ConfigureAwait(false);
                foreach (var (handle, sighting) in read) sightings[handle] = sighting;
            }
            catch (TimeoutException) { return; }
        }
        var display = AnchorGeometry.DisplayFrame(capture);
        var changes = new List<(string, FollowState, ScreenRect?)>();
        foreach (var item in list)
        {
            if (!sightings.TryGetValue(item.Anchor.Hold.Handle, out var sighting)) continue;
            var (state, rect) = AnchorFollow.Next(item.Anchor, sighting, display);
            if (state == FollowState.Visible && rect is { } shown && tracker.IsCovered(item.Anchor.Hold.Handle, shown)) (state, rect) = (FollowState.Hidden, null);
            var moved = state == FollowState.Visible && (item.SentRect is not { } before || rect is not { } after || Distance(before, after) > 0.75);
            if (state == item.Sent && !moved) continue;
            item.Sent = state;
            item.SentRect = rect;
            changes.Add((item.Anchor.Id, state, rect is { } r ? AnchorGeometry.ToScreenshot(capture, r) : null));
            if (state == FollowState.Lost)
            {
                lock (gate) anchors.Remove(item.Anchor.Id);
                if (!list.Any(other => other != item && other.Anchor.Hold.Handle == item.Anchor.Hold.Handle && other.Sent != FollowState.Lost))
                    tracker.Release(item.Anchor.Hold.Handle);
            }
        }
        if (changes.Count == 0) return;
        lastMovement = DateTimeOffset.UtcNow;
        post(AnchorFollow.Message(changes));
    }

    private static double Distance(ScreenRect a, ScreenRect b) =>
        Math.Max(Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)), Math.Max(Math.Abs(a.Width - b.Width), Math.Abs(a.Height - b.Height)));

    private void ReleaseAll()
    {
        int[] handles;
        lock (gate)
        {
            handles = [.. anchors.Values.Select(item => item.Anchor.Hold.Handle).Distinct()];
            anchors.Clear();
        }
        foreach (var handle in handles)
        {
            try { tracker.Release(handle); }
            catch (Exception error) when (error is not OutOfMemoryException) { }
        }
    }

    public void Dispose()
    {
        try { cancellation.Cancel(); }
        catch (ObjectDisposedException) { }
        if (loop is null) ReleaseAll();
    }
}
