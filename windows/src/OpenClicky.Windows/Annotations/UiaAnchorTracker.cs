// Annotation contextuelle, lot A2 : la géométrie des éléments annotés, lue sur le PC, sans aucune capture.
//
// À l'attache, l'élément UI Automation sous l'ancre (le plus petit qui la contient : le mot d'une page web, la cellule
// d'un tableau, le bouton) est gardé avec sa fenêtre et son conteneur défilant. Ensuite chaque lecture ne demande que son
// rectangle et s'il est hors écran (une requête groupée par élément, CacheRequest), le défilement du conteneur et l'état
// de la fenêtre (Win32). Tout UI Automation passe par un seul fil MTA dédié : une application figée ne bloque que lui, et
// la boucle de Core (AnnotationTracking) abandonne une lecture trop longue.
//
// Confidentialité : les règles de la capture (ScreenPrivacyPolicy) : rien n'est suivi dans une application exclue
// (« Applications jamais regardées »), une fenêtre de navigation privée ni PleyCompanion lui-même, et les tracés se masquent
// tant qu'une telle fenêtre est au premier plan. Aucun texte d'élément n'est lu, seulement des rectangles (et le titre des
// fenêtres, comme la capture, pour reconnaître la navigation privée).
//
// Option B du suivi de secours (« annotations.fingerprint », désactivée par défaut) : une ancre aveugle garde l'empreinte de
// sa petite zone (ZoneSample, ContentFingerprint) ; après une série d'entrées dans sa fenêtre, la zone est relue une seule
// fois et les tracés reviennent si le contenu n'a pas changé. Sans le réglage, ou sur une zone presque unie, une entrée les
// masque jusqu'à la fin de l'explication (option A).

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using OpenClicky.Core.Annotations;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenUnderstanding;
using OpenClicky.Core.Pointing;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Annotations;

internal sealed class UiaAnchorTracker : IAnchorTracker, IDisposable
{
    /// <summary>L'élément gardé doit couvrir au moins cette part de l'ancre.</summary>
    private const double Covering = 0.8;
    private const int LongestClimb = 8, LongestScrollClimb = 12;

    private sealed record Entry(AutomationElement Element, AutomationElement? Scroller, IntPtr Root, bool Blind,
        BlindContentCheck? Check = null, ScreenRect Zone = default, ScreenRect WindowAtStart = default);

    private readonly BlockingCollection<Action> work = new();
    private readonly Thread thread;
    private readonly ConcurrentDictionary<int, Entry> entries = new();
    private readonly ConcurrentDictionary<int, string?> imageNames = new();
    private readonly ConcurrentDictionary<int, DateTime> unavailableSince = new();
    private readonly BlindInputWatch inputs = new();
    /// <summary>Un élément introuvable dans une fenêtre encore ouverte est masqué, puis tenu pour perdu après ce délai.</summary>
    private static readonly TimeSpan UnavailableFor = TimeSpan.FromSeconds(20);
    private readonly bool allowOwnProcess;
    private readonly Func<bool> fingerprints;
    private int samples;
    private readonly CacheRequest geometry = new();
    private readonly CacheRequest navigation = new();
    private int nextHandle;
    private Task<IReadOnlyDictionary<int, ElementSighting>>? reading;

    /// <param name="allowOwnProcess">Pour la sonde seulement : suivre aussi les fenêtres de ce processus.</param>
    /// <param name="fingerprints">Si l'option B est active (par défaut : la préférence, lue à chaque attache).</param>
    public UiaAnchorTracker(bool allowOwnProcess = false, Func<bool>? fingerprints = null)
    {
        this.allowOwnProcess = allowOwnProcess;
        this.fingerprints = fingerprints ?? (() => Preferences.Shared.GetBool(AnnotationIntent.FingerprintPreferenceKey, defaultValue: false));
        geometry.Add(AutomationElement.BoundingRectangleProperty);
        geometry.Add(AutomationElement.IsOffscreenProperty);
        geometry.AutomationElementMode = AutomationElementMode.None;
        navigation.Add(AutomationElement.BoundingRectangleProperty);
        thread = new Thread(() =>
        {
            foreach (var action in work.GetConsumingEnumerable())
            {
                try { action(); }
                catch (Exception error) when (error is not OutOfMemoryException) { Debug.WriteLine($"annotation tracker: {error.GetType().Name}"); }
            }
        })
        {
            IsBackground = true,
            Name = "PleyCompanion annotation tracker",
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    private Task<T> Run<T>(Func<T> query, T fallback)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            work.Add(() =>
            {
                try { completion.TrySetResult(query()); }
                catch (Exception error) when (UiaSupport.IsUiaFailure(error)) { completion.TrySetResult(fallback); }
                catch (Exception error) { completion.TrySetException(error); }
            });
        }
        catch (InvalidOperationException) { completion.TrySetResult(fallback); } // disposed
        return completion.Task;
    }

    public Task<AnchorHold?> AttachAsync(ScreenRect globalBounds, ScreenPrivacySettings privacy, CancellationToken cancellationToken) =>
        Run<AnchorHold?>(() => Attach(globalBounds, privacy), null).WaitAsync(cancellationToken);

    private AnchorHold? Attach(ScreenRect anchor, ScreenPrivacySettings privacy)
    {
        var centre = new System.Windows.Point(anchor.X + anchor.Width / 2, anchor.Y + anchor.Height / 2);
        var hit = AutomationElement.FromPoint(centre);
        // La scène de dessin de PleyCompanion peut être au-dessus de l'élément (et la page qu'elle affiche vit dans un
        // processus WebView2) : on juge par la fenêtre racine, et l'on cherche alors l'élément dans la fenêtre au-dessous.
        if (hit is null || IsSeeThrough(RootOf(hit, centre))) hit = Beneath(centre);
        if (hit is null) return null;
        var root = RootOf(hit, centre);
        if (root == IntPtr.Zero || IsSeeThrough(root)) return null;
        if (IsProtected(root, privacy) || IsExcludedProcess(hit.Current.ProcessId, privacy)) return null;

        // Le plus petit élément, en remontant, qui couvre l'ancre : le mot, la cellule, le bouton.
        var walker = TreeWalker.ControlViewWalker;
        AutomationElement? chosen = null;
        var climbing = hit;
        for (var level = 0; climbing is not null && level <= LongestClimb; level++)
        {
            var rect = ToScreen(climbing.Current.BoundingRectangle);
            if (rect is { } bounds && CoveredPart(bounds, anchor) >= Covering) { chosen = climbing; break; }
            climbing = walker.GetParent(climbing);
        }
        chosen ??= AutomationElement.FromHandle(root);
        if (chosen is null || ToScreen(chosen.Current.BoundingRectangle) is not { } elementBounds) return null;

        // La zone qui défile, cherchée depuis l'élément le plus profond : au-dessus de l'élément gardé, elle le fait bouger
        // (le suivi le voit) ; à son niveau ou en dessous, c'est son contenu qui bouge et son rectangle ne dit rien.
        AutomationElement? scroller = null;
        var contentScrolls = false;
        var passedChosen = false;
        climbing = hit;
        for (var level = 0; climbing is not null && level <= LongestClimb + LongestScrollClimb; level++)
        {
            if (climbing.GetCurrentPropertyValue(AutomationElement.IsScrollPatternAvailableProperty) is true)
            {
                scroller = climbing;
                contentScrolls = !passedChosen;
                break;
            }
            if (Automation.Compare(climbing, chosen)) passedChosen = true;
            climbing = walker.GetParent(climbing);
        }
        var handle = Interlocked.Increment(ref nextHandle);
        // Une ancre sur un grand bloc sans zone de défilement connue est « aveugle » : une entrée dans sa fenêtre la masque.
        var blind = scroller is null && AnchorFollow.IsCoarse(anchor, elementBounds);
        if (blind) inputs.Watch(root);
        // L'empreinte de départ est une lecture de l'écran : jamais pendant une pause (« Ne pas regarder l'écran »).
        entries[handle] = blind && !privacy.Paused && fingerprints() && Reference(anchor, root) is { } reference
            ? new Entry(chosen, scroller, root, blind, reference.Check, reference.Zone, reference.Window)
            : new Entry(chosen, scroller, root, blind);
        return new AnchorHold(handle, elementBounds, scroller is null ? null : ScrollOf(scroller), contentScrolls);
    }

    public Task<IReadOnlyDictionary<int, ElementSighting>> ReadAsync(IReadOnlyCollection<int> handles, CancellationToken cancellationToken)
    {
        // Une lecture encore en cours (application lente) n'est pas doublée : la suivante attend la même.
        var pending = reading;
        if (pending is { IsCompleted: false }) return pending.WaitAsync(cancellationToken);
        var list = handles.ToArray();
        var started = Run<IReadOnlyDictionary<int, ElementSighting>>(() => Read(list), new Dictionary<int, ElementSighting>());
        reading = started;
        return started.WaitAsync(cancellationToken);
    }

    private IReadOnlyDictionary<int, ElementSighting> Read(int[] handles)
    {
        var result = new Dictionary<int, ElementSighting>();
        foreach (var handle in handles)
        {
            if (!entries.TryGetValue(handle, out var entry)) continue;
            if (entry.Root != IntPtr.Zero && !IsWindow(entry.Root)) { result[handle] = new ElementSighting(SightingState.Gone, null); continue; }
            if (entry.Root != IntPtr.Zero && IsIconic(entry.Root)) { result[handle] = new ElementSighting(SightingState.Minimized, null); continue; }
            if (entry.Blind && (entry.Check is { } check
                    ? !check.Shows(inputs.LastInput(entry.Root), DateTimeOffset.UtcNow, () => Resample(entry))
                    : inputs.WasTouched(entry.Root)))
            {
                result[handle] = new ElementSighting(SightingState.Offscreen, null);
                continue;
            }
            try
            {
                var fresh = entry.Element.GetUpdatedCache(geometry);
                var bounds = ToScreen((System.Windows.Rect)fresh.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty));
                var offscreen = fresh.GetCachedPropertyValue(AutomationElement.IsOffscreenProperty) is true;
                var scroll = entry.Scroller is null ? (ScrollMark?)null : ScrollOf(entry.Scroller);
                result[handle] = offscreen || bounds is null
                    ? new ElementSighting(SightingState.Offscreen, null, scroll)
                    : new ElementSighting(SightingState.Shown, bounds, scroll);
                unavailableSince.TryRemove(handle, out _);
            }
            catch (ElementNotAvailableException)
            {
                // Les grilles et listes virtualisées (Excel, pages web longues, listes WinUI) libèrent l'élément d'une cellule
                // qui sort de la vue : tant que sa fenêtre vit, les tracés se masquent au lieu d'être retirés, et ne sont
                // retirés qu'après un moment sans élément (une page qui a changé, un dialogue refermé).
                var since = unavailableSince.GetOrAdd(handle, _ => DateTime.UtcNow);
                result[handle] = DateTime.UtcNow - since > UnavailableFor
                    ? new ElementSighting(SightingState.Gone, null)
                    : new ElementSighting(SightingState.Offscreen, null);
            }
            catch (Exception error) when (UiaSupport.IsUiaFailure(error))
            {
                // Une erreur passagère (application occupée) : pas de lecture cette fois-ci.
            }
        }
        return result;
    }

    /// <summary>Combien de fois une zone a été relue (option B), pour la sonde.</summary>
    internal int Samples => Volatile.Read(ref samples);

    /// <summary>La durée de la dernière relecture d'une zone, en millisecondes, pour la sonde.</summary>
    internal double LastSampleMs { get; private set; }

    /// <summary>L'empreinte de départ d'une ancre aveugle : null si la zone touche une autre fenêtre ou est presque unie.</summary>
    private (BlindContentCheck Check, ScreenRect Zone, ScreenRect Window)? Reference(ScreenRect anchor, IntPtr root)
    {
        if (ZoneSample.Around(anchor, root) is not { } zone || WindowRect(root) is not { } window || !IsReadable(root, zone)) return null;
        var fingerprint = Sample(zone);
        return fingerprint is { IsReliable: true } ? (new BlindContentCheck(fingerprint), zone, window) : null;
    }

    /// <summary>La zone de l'ancre relue là où sa fenêtre est maintenant ; null si la fenêtre a changé de taille (Core masque
    /// alors l'ancre) ou si une autre fenêtre touche la zone.</summary>
    private ContentFingerprint? Resample(Entry entry)
    {
        if (WindowRect(entry.Root) is not { } now) return null;
        var then = entry.WindowAtStart;
        if (Math.Abs(now.Width - then.Width) > 2 || Math.Abs(now.Height - then.Height) > 2) return null;
        var zone = entry.Zone with { X = entry.Zone.X + now.X - then.X, Y = entry.Zone.Y + now.Y - then.Y };
        return IsReadable(entry.Root, zone) ? Sample(zone) : null;
    }

    /// <summary>Une zone qu'aucune autre fenêtre ne touche et où aucun champ de mot de passe n'apparaît : un champ protégé
    /// n'est jamais lu, même réduit en empreinte, quel que soit le réglage de masquage de la capture.</summary>
    private static bool IsReadable(IntPtr root, ScreenRect zone) => ZoneSample.IsClear(root, zone) && !TouchesPasswordField(root, zone);

    /// <summary>Vrai si un champ de mot de passe de la fenêtre (ou le champ qui a le focus) touche la zone, ou si la
    /// recherche a échoué : dans le doute, la zone n'est pas lue.</summary>
    private static bool TouchesPasswordField(IntPtr root, ScreenRect zone)
    {
        bool Touches(System.Windows.Rect r) =>
            !r.IsEmpty && r.Right > zone.X && r.Left < zone.X + zone.Width && r.Bottom > zone.Y && r.Top < zone.Y + zone.Height;
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is not null && focused.Current.IsPassword && Touches(focused.Current.BoundingRectangle)) return true;
            var window = AutomationElement.FromHandle(root);
            if (window is null) return true;
            var request = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.None };
            request.Add(AutomationElement.BoundingRectangleProperty);
            AutomationElementCollection found;
            using (request.Activate())
            {
                found = window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsPasswordProperty, true));
            }
            foreach (AutomationElement field in found)
            {
                if (Touches((System.Windows.Rect)field.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty))) return true;
            }
            return false;
        }
        catch (Exception error) when (UiaSupport.IsUiaFailure(error)) { return true; }
    }

    private ContentFingerprint? Sample(ScreenRect zone)
    {
        var clock = Stopwatch.StartNew();
        var fingerprint = ZoneSample.Take(zone);
        LastSampleMs = clock.Elapsed.TotalMilliseconds;
        Interlocked.Increment(ref samples);
        return fingerprint;
    }

    private static ScreenRect? WindowRect(IntPtr window) =>
        GetWindowRect(window, out var r) ? new ScreenRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : null;

    public bool IsCovered(int handle, ScreenRect bounds)
    {
        if (!entries.TryGetValue(handle, out var entry) || entry.Root == IntPtr.Zero) return false;
        var area = Math.Max(bounds.Width * bounds.Height, 1);
        var own = (uint)Environment.ProcessId;
        // Les fenêtres au-dessus de celle de l'élément, dans l'ordre Z : une fenêtre visible d'une autre application qui
        // couvre plus de la moitié de l'ancre la cache.
        for (var above = GetWindow(entry.Root, GW_HWNDPREV); above != IntPtr.Zero; above = GetWindow(above, GW_HWNDPREV))
        {
            if (!IsWindowVisible(above) || IsIconic(above) || IsCloaked(above)) continue;
            GetWindowThreadProcessId(above, out var processId);
            if (processId == own && !allowOwnProcess) continue; // la scène, le curseur, l'encoche : jamais un obstacle
            if (IsClickThrough(above)) continue; // superpositions traversables
            if (!GetWindowRect(above, out var r)) continue;
            var w = Math.Min(bounds.X + bounds.Width, r.Right) - Math.Max(bounds.X, r.Left);
            var h = Math.Min(bounds.Y + bounds.Height, r.Bottom) - Math.Max(bounds.Y, r.Top);
            if (w > 0 && h > 0 && w * h > area * 0.5) return true;
        }
        return false;
    }

    public void Release(int handle)
    {
        if (entries.TryRemove(handle, out var entry) && entry.Blind) inputs.Unwatch(entry.Root);
        unavailableSince.TryRemove(handle, out _);
    }

    public void Dispose()
    {
        entries.Clear();
        inputs.Dispose();
        work.CompleteAdding();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Une fenêtre à travers laquelle on regarde : une de PleyCompanion (la scène, le curseur) ou, pour la sonde
    /// qui suit ses propres fenêtres, une de ses superpositions traversables.</summary>
    private bool IsSeeThrough(IntPtr root)
    {
        if (root == IntPtr.Zero) return false;
        GetWindowThreadProcessId(root, out var processId);
        if (processId != (uint)Environment.ProcessId) return false;
        return !allowOwnProcess || IsClickThrough(root);
    }

    private static bool IsClickThrough(IntPtr window) => (GetWindowLongPtr(window, GWL_EXSTYLE).ToInt64() & WS_EX_TRANSPARENT) != 0;

    /// <summary>L'élément au point, dans la plus haute fenêtre visible qui n'est pas une superposition traversable.</summary>
    private AutomationElement? Beneath(System.Windows.Point centre)
    {
        var point = new POINT { X = (int)Math.Round(centre.X), Y = (int)Math.Round(centre.Y) };
        for (var window = GetTopWindow(IntPtr.Zero); window != IntPtr.Zero; window = GetWindow(window, GW_HWNDNEXT))
        {
            if (!IsWindowVisible(window) || IsIconic(window) || IsCloaked(window) || IsSeeThrough(window) || IsClickThrough(window)) continue;
            if (!GetWindowRect(window, out var r) || point.X < r.Left || point.X >= r.Right || point.Y < r.Top || point.Y >= r.Bottom) continue;
            return Descend(AutomationElement.FromHandle(window), centre);
        }
        return null;
    }

    /// <summary>Du haut de la fenêtre vers le plus petit élément qui contient le point (borné : une page web peut être grande).</summary>
    private AutomationElement Descend(AutomationElement top, System.Windows.Point centre)
    {
        var walker = TreeWalker.ControlViewWalker;
        var current = top;
        var budget = 400;
        for (var depth = 0; depth < 40 && budget > 0; depth++)
        {
            AutomationElement? inside = null;
            for (var child = walker.GetFirstChild(current, navigation); child is not null && budget > 0; child = walker.GetNextSibling(child, navigation), budget--)
            {
                if (ToScreen(child.Cached.BoundingRectangle) is { } r && centre.X >= r.X && centre.X < r.X + r.Width && centre.Y >= r.Y && centre.Y < r.Y + r.Height)
                {
                    inside = child;
                    break;
                }
            }
            if (inside is null) break;
            current = inside;
        }
        return current;
    }

    private static ScreenRect? ToScreen(System.Windows.Rect rect) =>
        rect.IsEmpty || double.IsInfinity(rect.Width) || rect.Width <= 0 || rect.Height <= 0 ? null : new ScreenRect(rect.X, rect.Y, rect.Width, rect.Height);

    private static double CoveredPart(ScreenRect element, ScreenRect anchor)
    {
        var w = Math.Min(element.X + element.Width, anchor.X + anchor.Width) - Math.Max(element.X, anchor.X);
        var h = Math.Min(element.Y + element.Height, anchor.Y + anchor.Height) - Math.Max(element.Y, anchor.Y);
        return w <= 0 || h <= 0 ? 0 : w * h / Math.Max(anchor.Width * anchor.Height, 1);
    }

    private static ScrollMark? ScrollOf(AutomationElement scroller)
    {
        try
        {
            var horizontal = scroller.GetCurrentPropertyValue(ScrollPattern.HorizontalScrollPercentProperty) is double h ? h : -1;
            var vertical = scroller.GetCurrentPropertyValue(ScrollPattern.VerticalScrollPercentProperty) is double v ? v : -1;
            return new ScrollMark(horizontal, vertical);
        }
        catch (Exception error) when (UiaSupport.IsUiaFailure(error)) { return null; }
    }

    private static IntPtr RootOf(AutomationElement element, System.Windows.Point centre)
    {
        var walker = TreeWalker.ControlViewWalker;
        var climbing = element;
        for (var level = 0; climbing is not null && level < 30; level++)
        {
            var native = climbing.Current.NativeWindowHandle;
            if (native != 0) return GetAncestor(new IntPtr(native), GA_ROOT);
            climbing = walker.GetParent(climbing);
        }
        var below = WindowFromPoint(new POINT { X = (int)centre.X, Y = (int)centre.Y });
        return below == IntPtr.Zero ? IntPtr.Zero : GetAncestor(below, GA_ROOT);
    }

    /// <summary>A window the capture would refuse: an excluded app, or private browsing (the rules of ScreenPrivacyPolicy).</summary>
    private bool IsProtected(IntPtr window, ScreenPrivacySettings privacy)
    {
        if (window == IntPtr.Zero) return false;
        GetWindowThreadProcessId(window, out var processId);
        var title = new StringBuilder(256);
        GetWindowText(window, title, title.Capacity);
        var info = new OnScreenWindowInfo(window, (int)processId, ImageName((int)processId), title.ToString(), "", default, false, false, false, false, 0);
        return ScreenPrivacyPolicy.IsExcluded(info, privacy) || (privacy.HidePrivateBrowsing && ScreenPrivacyPolicy.IsPrivateBrowsing(info));
    }

    private bool IsExcludedProcess(int processId, ScreenPrivacySettings privacy) =>
        ScreenPrivacyPolicy.IsExcluded(new OnScreenWindowInfo(0, processId, ImageName(processId), "", "", default, false, false, false, false, 0), privacy);

    /// <summary>The image name of a process (« msedge.exe »), kept per process: the foreground is checked at every reading.</summary>
    private string? ImageName(int processId) => imageNames.GetOrAdd(processId, id => ProcessDescriber.ImageName(id));

    public bool IsProtected(int handle, ScreenPrivacySettings privacy) =>
        entries.TryGetValue(handle, out var entry) && entry.Root != IntPtr.Zero && IsWindow(entry.Root) && IsProtected(entry.Root, privacy);

    public bool IsWithheld(ScreenPrivacySettings privacy)
    {
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero) return false;
        var root = GetAncestor(front, GA_ROOT);
        GetWindowThreadProcessId(root, out var processId);
        return processId != (uint)Environment.ProcessId && IsProtected(root, privacy);
    }

    private static bool IsCloaked(IntPtr window) =>
        DwmGetWindowAttribute(window, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private const uint GA_ROOT = 2, GW_HWNDNEXT = 2, GW_HWNDPREV = 3;
    private const int GWL_EXSTYLE = -20, DWMWA_CLOAKED = 14;
    private const long WS_EX_TRANSPARENT = 0x20;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern IntPtr GetTopWindow(IntPtr parent);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
