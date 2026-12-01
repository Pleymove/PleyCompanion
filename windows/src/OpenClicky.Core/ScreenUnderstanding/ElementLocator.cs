// The locator chain (0.13.2, lot L1), moved out of RealtimeVoiceClient.LocateElementAsync so that every lane shares it:
// a window's caption buttons and the browser's tab strip first, then the element's visible text in the OCR of the
// screenshot, then UI Automation, then (only when the caller allows it) Claude on the same screenshot. Each step returns
// the precision it really measured; the resolution sentences are the realtime lane's log lines, unchanged.

using System.Globalization;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.ScreenUnderstanding;

/// <summary>The steps of the chain that need the OS or a network call. Every point is in the capture's pixels.</summary>
public sealed record ElementLocatorServices
{
    /// <summary>(label, text, userRequest, capture) → a window's caption button or a visible browser tab.</summary>
    public Func<string, string, string?, CompanionScreenCapture, Task<FixedElement?>>? LocateWindowControlOrTab { get; init; }

    /// <summary>(label, text, userRequest, capture) → where Claude says the element is (2–4 s, a paid call).</summary>
    public Func<string, string, string?, CompanionScreenCapture, Task<ScreenElementGrounder.Located?>>? GroundWithClaude { get; init; }

    /// <summary>The current time (tests pin it).</summary>
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.UtcNow;
}

/// <summary>An element the OS placed exactly: a window's caption button or a browser tab.</summary>
/// <param name="Title">"close button of Bloc-notes", or the tab's title (for the log).</param>
/// <param name="Bounds">Its rectangle in the capture's pixels, when known.</param>
public sealed record FixedElement(ScreenPoint Point, string Title, ElementSource Source, ScreenRect? Bounds = null);

/// <summary>What the screen says, read once per capture: the OCR lines and the foreground window's captioned controls,
/// both in the capture's pixels. The two readings start when the snapshot is made (or, lazily, at their first use) and
/// never throw: a reading that fails is empty.</summary>
public sealed class ScreenElementsSnapshot
{
    private readonly Lazy<Task<IReadOnlyList<ScreenTextLine>>> text;
    private readonly Lazy<Task<IReadOnlyList<AccessibleElementCandidate>>> controls;

    public ScreenElementsSnapshot(CompanionScreenCapture capture,
                                  Func<Task<IReadOnlyList<ScreenTextLine>>>? readText,
                                  Func<Task<IReadOnlyList<AccessibleElementCandidate>>>? readControls,
                                  bool startNow = true)
    {
        Capture = capture;
        text = new Lazy<Task<IReadOnlyList<ScreenTextLine>>>(() => Safely(readText));
        controls = new Lazy<Task<IReadOnlyList<AccessibleElementCandidate>>>(() => Safely(readControls));
        if (startNow)
        {
            _ = text.Value;
            _ = controls.Value;
        }
    }

    /// <summary>A snapshot of readings already made (tests, the pointing bench).</summary>
    public static ScreenElementsSnapshot Of(CompanionScreenCapture capture, IReadOnlyList<ScreenTextLine> lines, IReadOnlyList<AccessibleElementCandidate> candidates) =>
        new(capture, () => Task.FromResult(lines), () => Task.FromResult(candidates));

    public CompanionScreenCapture Capture { get; }

    /// <summary>The OCR lines (empty when there is no OCR engine or it failed).</summary>
    public Task<IReadOnlyList<ScreenTextLine>> Text => text.Value;

    /// <summary>The foreground window's captioned controls with their bounds (empty when UI Automation did not answer).</summary>
    public Task<IReadOnlyList<AccessibleElementCandidate>> Controls => controls.Value;

    /// <summary>Whether the OCR reading has been asked for (the realtime lane reads it only when the model names a text).</summary>
    public bool HasStartedText => text.IsValueCreated;

    private static async Task<IReadOnlyList<T>> Safely<T>(Func<Task<IReadOnlyList<T>>>? read)
    {
        if (read is null) return [];
        try { return await read().ConfigureAwait(false); }
        catch (Exception) { return []; }
    }
}

public static class ElementLocator
{
    /// <summary>How far from the estimate a match may be: 30 % of the screenshot's width (the realtime lane's radius).</summary>
    public const double SearchRadiusFraction = 0.3;
    /// <summary>Two matches closer than 10 % of the width are told apart by distance only when they are not both near.</summary>
    public const double AmbiguityFraction = 0.1;

    /// <summary>
    /// Where <paramref name="query"/>'s element is on the snapshot's capture. Null only when nothing confirmed it and the
    /// query gave no estimate; with an estimate and nothing found, <see cref="FoundElement.Estimate"/> (Low, a Zone).
    /// </summary>
    public static async Task<FoundElement?> LocateAsync(ElementQuery query, ScreenElementsSnapshot snapshot, ElementLocatorServices? services = null,
                                                        Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        services ??= new ElementLocatorServices();
        var capture = snapshot.Capture;
        var label = (query.Label ?? "").Trim();
        if (label.Length == 0) label = query.Text.Trim();
        var elementText = query.Text.Trim();
        var displayLabel = label.Length > 0 ? label : null;
        var radius = capture.ScreenshotWidthInPixels * SearchRadiusFraction;
        // Repeated captions ("Edit" on every row) are the case snapping gets wrong: two candidates closer together than
        // the model's own error cannot be told apart by distance.
        var ambiguityMargin = capture.ScreenshotWidthInPixels * AmbiguityFraction;

        // A browser tab is a favicon plus a truncated title, which no screenshot model reads reliably; the browser's own
        // tab strip does. A window's caption buttons ride in the same step (they run first, as on the Mac).
        if (services.LocateWindowControlOrTab is { } locateFixed)
        {
            try
            {
                if (await locateFixed(label, elementText, query.UserRequest, capture).ConfigureAwait(false) is { } fixedElement)
                {
                    var point = fixedElement.Point;
                    return FoundElement.Make(capture, point, fixedElement.Bounds, fixedElement.Source, PointingConfidence.High,
                        $"browser tab \"{Prefix(fixedElement.Title, 40)}\" ({Formatted(point.X)}, {Formatted(point.Y)})", fixedElement.Title, displayLabel);
                }
            }
            catch (Exception error)
            {
                log?.Invoke($"point_at: browser tabs unreadable ({error.GetType().Name})");
            }
        }
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<ScreenTextLine> lines = [];
        if (!query.TargetsPicture && elementText.Length > 0)
        {
            lines = await snapshot.Text.ConfigureAwait(false);
            if (lines.Count > 0 && LocateText(query, elementText, lines, radius, ambiguityMargin) is { } match)
            {
                var point = match.Center;
                var bounds = match.Box.IsEmpty ? (ScreenRect?)null : match.Box;
                // The text sits in a control UI Automation already read: frame the control (the whole button), not
                // only its caption. Only a reading that is done is used; the OCR never waits for UI Automation.
                if (snapshot.Controls.IsCompletedSuccessfully
                    && ControlAround(point, elementText, snapshot.Controls.Result) is { } control) bounds = control;
                var confidence = match.MatchesWholeHint ? PointingConfidence.High : PointingConfidence.Medium;
                var resolution = query.Near is { } && query.Nth <= 0
                    ? $"snapped to \"{match.Text}\" ({Formatted(point.X)}, {Formatted(point.Y)}, {Formatted(match.Distance)} px away)"
                    : $"read \"{match.Text}\" ({Formatted(point.X)}, {Formatted(point.Y)})";
                return FoundElement.Make(capture, point, bounds, ElementSource.Ocr, confidence, resolution, match.Text, displayLabel);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();

        // UI Automation knows what the pixels cannot: the control's role, and the title of the row it sits in. It costs
        // nothing, so it runs before paying for a Claude round trip.
        if (!query.TargetsPicture)
        {
            var candidates = await snapshot.Controls.ConfigureAwait(false);
            if (candidates.Count > 0 && LocateControl(query, label, elementText, candidates, radius, ambiguityMargin) is { } element)
            {
                var point = element.Center;
                var container = element.ContainerTitles.Count > 0 ? $" in \"{Prefix(element.ContainerTitles[0], 30)}\"" : "";
                return FoundElement.Make(capture, point, element.Bounds, ElementSource.Accessibility, PointingConfidence.High,
                    $"accessibility \"{Prefix(element.Title, 40)}\"{container} ({Formatted(point.X)}, {Formatted(point.Y)})", element.Title, displayLabel);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();

        var guessResolution = "using the guess";
        if (query.AllowGrounding)
        {
            var started = services.Now();
            ScreenElementGrounder.Located? located = null;
            if (services.GroundWithClaude is { } groundWithClaude)
            {
                try { located = await groundWithClaude(label, elementText, query.UserRequest, capture).ConfigureAwait(false); }
                catch (Exception) { located = null; }
            }
            if (located is not null)
            {
                var point = located.Point;
                var resolution = $"located by Claude ({Formatted(point.X)}, {Formatted(point.Y)}) in {(int)(services.Now() - started).TotalMilliseconds} ms";
                // Claude picks the right element and misplaces it by up to ~150 px; the text it named has an exact box in
                // the OCR of the same screenshot, with a tighter margin. Not for a picture, whose caption is not the thing.
                if (!query.TargetsPicture && located.VisibleText is { } visibleText)
                {
                    if (lines.Count == 0) lines = await snapshot.Text.ConfigureAwait(false);
                    if (lines.Count > 0 && ScreenTextLocator.Locate(visibleText, located.Point, lines, radius * 0.6, ambiguityMargin * 0.5) is { } match)
                    {
                        point = match.Center;
                        resolution += $", snapped to \"{match.Text}\" ({Formatted(point.X)}, {Formatted(point.Y)}, {Formatted(match.Distance)} px from Claude's)";
                        return FoundElement.Make(capture, point, match.Box.IsEmpty ? null : match.Box, ElementSource.GroundingSnappedToOcr,
                            PointingConfidence.Medium, resolution, match.Text, displayLabel);
                    }
                }
                // Located, as on the Mac since 5602681: Claude found the element on the same screenshot. Its point has no
                // measured rectangle, so the cursor touches it without drawing a frame.
                return FoundElement.Make(capture, point, null, ElementSource.Grounding, PointingConfidence.Medium, resolution, located.VisibleText, displayLabel);
            }
            guessResolution = "Claude could not locate it; using the guess";
        }

        return query.Near is { } guess ? FoundElement.Estimate(capture, guess, guessResolution, displayLabel) : null;
    }

    /// <summary>The OCR step. With an estimate and no n-th: the nearest unambiguous occurrence within the radius (the
    /// realtime lane's snap). Otherwise the n-th occurrence in reading order, or the only one.</summary>
    internal static ScreenTextMatch? LocateText(ElementQuery query, string text, IReadOnlyList<ScreenTextLine> lines, double radius, double ambiguityMargin)
    {
        if (query.Nth <= 0 && query.Near is { } guess) return ScreenTextLocator.Locate(text, guess, lines, radius, ambiguityMargin);
        var all = ScreenTextLocator.AllMatches(text, lines);
        if (all.Count == 0) return null;
        if (query.Nth > 0)
        {
            // Reading order over every occurrence, whether or not the line is the caption on its own.
            var ordered = ScreenTextLocator.ReadingOrder(all).ToList();
            return query.Nth <= ordered.Count ? Measured(ordered[query.Nth - 1], query.Near) : null;
        }
        // No estimate: only an occurrence that is unique (as a whole line first) can be trusted.
        var wholeLines = all.Where(match => SameCaption(match.Text, text)).ToList();
        if (wholeLines.Count == 1) return Measured(wholeLines[0], null);
        if (wholeLines.Count == 0 && all.Count == 1) return Measured(all[0], null);
        return null;
    }

    /// <summary>The smallest control whose rectangle holds <paramref name="point"/> and whose caption is
    /// <paramref name="text"/> (or carries it as a word), no larger than a quarter of the screen.</summary>
    internal static ScreenRect? ControlAround(ScreenPoint point, string text, IReadOnlyList<AccessibleElementCandidate> controls)
    {
        var needle = AccessibleElementLocator.Normalize(text);
        if (needle.Length == 0) return null;
        return controls
            .Where(control => control.Bounds is { IsEmpty: false } rect && rect.Contains(point)
                              && AccessibleElementLocator.CandidateCarriesCaption(control, needle))
            .Select(control => control.Bounds!.Value)
            .OrderBy(rect => rect.Width * rect.Height)
            .Cast<ScreenRect?>()
            .FirstOrDefault();
    }

    private static ScreenTextMatch Measured(ScreenTextMatch match, ScreenPoint? near) =>
        match with { Distance = near is { } point ? match.Center.DistanceTo(point) : 0 };

    private static bool SameCaption(string line, string text) =>
        AccessibleElementLocator.Normalize(line) == AccessibleElementLocator.Normalize(text);

    /// <summary>The UI Automation step: the control carrying the caption, narrowed by role and container when they are
    /// given (and only when that leaves something), then ranked by <see cref="AccessibleElementLocator.BestMatch"/>
    /// around the estimate, or taken in reading order for an n-th, or alone.</summary>
    internal static AccessibleElementCandidate? LocateControl(ElementQuery query, string label, string text, IReadOnlyList<AccessibleElementCandidate> candidates,
                                                              double radius, double ambiguityMargin)
    {
        var caption = AccessibleElementLocator.CaptionHint(label, text);
        var needle = AccessibleElementLocator.Normalize(caption);
        if (needle.Length < 3 || ScreenTextLocator.GenericWords.Contains(needle)) return null;
        IReadOnlyList<AccessibleElementCandidate> pool = candidates;
        if (ElementRoles.ControlTypesFor(query.Role) is { } roles)
        {
            var ofRole = pool.Where(candidate => roles.Contains(candidate.Role)).ToList();
            if (ofRole.Any(candidate => AccessibleElementLocator.CandidateCarriesCaption(candidate, needle))) pool = ofRole;
        }
        if (query.Within is { Length: > 0 } within)
        {
            var withinWords = AccessibleElementLocator.Words(within).Where(word => word.Length >= 2).ToList();
            var inside = pool.Where(candidate =>
                withinWords.Count > 0
                && withinWords.All(word => candidate.ContainerTitles.SelectMany(AccessibleElementLocator.Words).Contains(word))).ToList();
            if (inside.Any(candidate => AccessibleElementLocator.CandidateCarriesCaption(candidate, needle))) pool = inside;
        }
        if (query.Nth <= 0 && query.Near is { } guess)
            return AccessibleElementLocator.BestMatch(caption, query.UserRequest, guess, pool, radius, ambiguityMargin);

        var carrying = pool.Where(candidate => AccessibleElementLocator.CandidateCarriesCaption(candidate, needle))
            .OrderBy(candidate => candidate.Center.Y).ThenBy(candidate => candidate.Center.X).ToList();
        if (query.Nth > 0) return query.Nth <= carrying.Count ? carrying[query.Nth - 1] : null;
        if (carrying.Count == 1) return carrying[0];
        // Several with the caption and no estimate: an actionable one alone among them still decides it.
        var actionable = carrying.Where(candidate => AccessibleElementLocator.ActionableRoles.Contains(candidate.Role)).ToList();
        return actionable.Count == 1 ? actionable[0] : null;
    }

    private static string Prefix(string text, int length) => text.Length <= length ? text : text[..length];

    private static string Formatted(double value) => value.ToString("0", CultureInfo.InvariantCulture);
}

/// <summary>The annotation roles (button, link, text…) as UI Automation control types.</summary>
public static class ElementRoles
{
    private static readonly Dictionary<string, string[]> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["button"] = ["Button", "SplitButton", "MenuItem", "CheckBox", "RadioButton", "AXButton", "AXMenuButton"],
        ["link"] = ["Hyperlink", "AXLink"],
        ["text"] = ["Text", "AXStaticText"],
        ["header"] = ["Header", "HeaderItem", "AXHeading"],
        ["cell"] = ["DataItem", "Custom", "ListItem", "TreeItem", "AXCell"],
        ["tab"] = ["TabItem", "AXTab"],
        ["menu"] = ["MenuItem", "Menu", "MenuBar", "AXMenuItem"],
        ["field"] = ["Edit", "ComboBox", "Document", "AXTextField", "AXTextArea"],
        ["image"] = ["Image", "AXImage"],
    };

    /// <summary>The control types for <paramref name="role"/>: an annotation role, or a control type name as is. Null
    /// for no role.</summary>
    public static IReadOnlySet<string>? ControlTypesFor(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return null;
        return Map.TryGetValue(role.Trim(), out var types)
            ? new HashSet<string>(types, StringComparer.Ordinal)
            : new HashSet<string>([role.Trim()], StringComparer.Ordinal);
    }
}
