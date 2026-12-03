// Screen understanding (0.13.2): the companion's element finder, shared by the ask lane's [POINT] tags and the
// voice-synced annotations. Local steps only (window controls, browser tabs, OCR, UI Automation); Claude grounding is
// added only for queries that allow it (the ask lane's click, as the realtime lane's click always did).
//
// The ask lane: the screen is read (OCR, UI Automation) right after the capture, while Claude writes. When the answer's
// [POINT] tag arrives the pointer flies to Claude's estimate at once, then lands on the element the reading found, with
// its rectangle and confidence; when nothing confirms it, the estimate is shown as a zone, never as a precise target.

using OpenClicky.Core.Answers;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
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
            GroundWithClaude = GroundWithClaudeCounted,
        });

    /// <summary>Claude's grounding, counted in the log (the only paid step of the chain).</summary>
    private static Task<ScreenElementGrounder.Located?> GroundWithClaudeCounted(string label, string text, string? userRequest, CompanionScreenCapture capture)
    {
        AppLog.Write(GroundingCounter.LogLine(GroundingCounter.Shared.Record()));
        return ScreenElementGrounding.LocateAsync(label, text, userRequest, capture.ImageData, capture.ScreenshotWidthInPixels, capture.ScreenshotHeightInPixels);
    }

    /// <summary>At most this many screens are read for an answer (the cursor's first).</summary>
    public const int AskScreensRead = 2;

    /// <summary>Claude's grounding for the ask lane's click gets this long; past it the estimate stays unconfirmed.</summary>
    public static readonly TimeSpan AskClickGroundingBudget = TimeSpan.FromSeconds(4);

    /// <summary>The readings of the screens sent with the question under way, by capture label.</summary>
    private readonly Dictionary<string, IScreenElementSession> askScreenReadings = new(StringComparer.Ordinal);
    private string? askScreenReadingRequest;
    /// <summary>Bumped by every [POINT] tag and every new question: a late refinement never moves the pointer.</summary>
    private int askPointingGeneration;
    /// <summary>The rectangle of what the pointer points at for the step under way (global physical pixels), when
    /// measured; the click that finishes a guided step is checked against it.</summary>
    private ScreenRect? guidedStepPointedBounds;

    /// <summary>Starts reading the screens of a question (OCR and UI Automation, cursor screen first), in parallel with
    /// the call to Claude. The previous question's readings are dropped.</summary>
    private void BeginAskScreenReading(IReadOnlyList<CompanionScreenCapture> screenCaptures, string transcript)
    {
        EndAskScreenReading();
        askScreenReadingRequest = transcript;
        var cursorFirst = screenCaptures.Where(capture => capture.IsCursorScreen).Concat(screenCaptures.Where(capture => !capture.IsCursorScreen));
        foreach (var capture in cursorFirst.Take(AskScreensRead))
        {
            if (askScreenReadings.ContainsKey(capture.Label)) continue;
            try { askScreenReadings[capture.Label] = ScreenElements.Begin(capture); }
            catch (Exception error) { AppLog.Write($"point: screen reading not started ({error.GetType().Name})"); }
        }
    }

    /// <summary>Drops the readings (a [POINT:none] answer, a new question): the OCR still running is cancelled.</summary>
    private void EndAskScreenReading()
    {
        askPointingGeneration++;
        guidedStepPointedBounds = null;
        foreach (var reading in askScreenReadings.Values) reading.Dispose();
        askScreenReadings.Clear();
    }

    /// <summary>The reading of <paramref name="capture"/>, started now when it was not among the screens read.</summary>
    private IScreenElementSession ReadingFor(CompanionScreenCapture capture)
    {
        if (askScreenReadings.TryGetValue(capture.Label, out var reading) && ReferenceEquals(reading.Capture, capture)) return reading;
        reading = ScreenElements.Begin(capture);
        askScreenReadings[capture.Label] = reading;
        return reading;
    }

    /// <summary>
    /// After the pointer left for Claude's estimate: finds the element on the reading and re-aims at it, with the rectangle
    /// and confidence that were measured. Local steps only (no paid call for pointing).
    /// </summary>
    private void RefineAnswerPoint(PointingParseResult parseResult, ScreenPoint guess, CompanionScreenCapture capture)
    {
        var generation = ++askPointingGeneration;
        guidedStepPointedBounds = null;
        if (!askScreenReadings.TryGetValue(capture.Label, out var reading) || !ReferenceEquals(reading.Capture, capture)) return;
        var label = parseResult.ElementLabel is { Length: > 0 } named && named != "none" ? named : null;
        var query = new ElementQuery(parseResult.ElementText, Near: guess, Label: label, UserRequest: askScreenReadingRequest);
        var started = DateTimeOffset.UtcNow;
        _ = Task.Run(async () =>
        {
            FoundElement? found;
            try { found = await reading.FindAsync(query); }
            catch (Exception error)
            {
                AppLog.Write($"point: not refined ({error.GetType().Name})");
                return;
            }
            if (found is null) return;
            var milliseconds = (int)(DateTimeOffset.UtcNow - started).TotalMilliseconds;
            services.MainThread.Post(() =>
            {
                if (generation != askPointingGeneration) return;
                ShowFoundElement(found, label);
                AppLog.Write($"point: \"{label ?? "element"}\" {found.Resolution} → {Describe(found)} in {milliseconds} ms");
            });
        });
    }

    /// <summary>Points at what the screen understanding found, with exactly the precision it measured. False when the
    /// place is on a system prompt.</summary>
    private bool ShowFoundElement(FoundElement found, string? label)
    {
        var target = found.Target with { Label = label };
        if (SystemPromptGuard.IsOnSystemPrompt(target.Location, OnScreenPromptWindows))
        {
            AppLog.Write("point: not shown, it was on a windows permission prompt");
            return false;
        }
        if (VoiceState == CompanionVoiceState.Processing) VoiceState = CompanionVoiceState.Idle;
        Overlay.PointAt(target);
        guidedStepPointedLocation = target.Location;
        guidedStepPointedBounds = found.IsLocated ? target.Bounds : null;
        return true;
    }

    /// <summary>
    /// The ask lane's click target: Claude's point checked against the reading of the screen, then (when nothing local
    /// confirmed it) Claude's grounding on the same screenshot, at most <see cref="AskClickGroundingBudget"/>.
    /// </summary>
    private async Task<FoundElement> LocateForAskClickAsync(Actions.AskLaneClickRequest request, CompanionScreenCapture capture, CancellationToken cancellationToken)
    {
        var guess = new ScreenPoint(request.X, request.Y);
        var reading = ReadingFor(capture);
        var local = await reading.FindAsync(new ElementQuery(request.Text, Near: guess, Label: request.Label, UserRequest: askScreenReadingRequest), cancellationToken);
        if (local is { IsLocated: true }) return local;
        var grounded = reading.FindAsync(new ElementQuery(request.Text, Near: guess, Label: request.Label, UserRequest: askScreenReadingRequest, AllowGrounding: true), cancellationToken);
        var finished = await Task.WhenAny(grounded, Task.Delay(AskClickGroundingBudget, cancellationToken));
        if (finished == grounded && await grounded is { } found) return found;
        return local ?? FoundElement.Estimate(capture, guess, "Claude did not answer in time; using the guess");
    }

    // MARK: - Screen privacy (0.13.2, L5)

    /// <summary>What a question may send of the screen now: decided before any capture from the windows on screen
    /// (PleyCompanion's own left out), the password fields of the window in front and the settings in preferences.json.</summary>
    private async Task<ScreenDecision> DecideScreenPrivacyAsync(CancellationToken cancellationToken, bool ignoringPause = false)
    {
        var settings = ScreenPrivacySettings.Load(preferences);
        if (ignoringPause) settings = settings with { Paused = false };
        IReadOnlyList<OnScreenWindowInfo> visible;
        try
        {
            var ownProcess = services.WindowList.OwnProcessId;
            visible = services.WindowList.VisibleWindows().Where(window => window.ProcessId != ownProcess).ToList();
        }
        catch (Exception error)
        {
            AppLog.Write($"screen privacy: windows unreadable ({error.GetType().Name})");
            visible = [];
        }
        OnScreenWindowInfo? foreground = null;
        try
        {
            if (services.FrontmostApp.CurrentWithoutUrl() is { WindowHandle: not 0 } front)
                foreground = visible.FirstOrDefault(window => window.Handle == front.WindowHandle);
        }
        catch (Exception) { }
        foreground ??= visible.Where(window => !window.IsToolWindow).OrderBy(window => window.ZOrder).FirstOrDefault();
        return await ScreenPrivacyPolicy.DecideAsync(settings, foreground, visible,
            services.FocusedElements.PasswordFieldsInForegroundWindowAsync, AppLog.Write, cancellationToken);
    }

    /// <summary>The screens a question sends, after the privacy decision: none when withheld (with the reason), else the
    /// capture with excluded and private windows, and password fields, painted over.</summary>
    private async Task<(IReadOnlyList<CompanionScreenCapture> Captures, ScreenWithheldReason? Withheld)> CaptureScreensPrivatelyAsync(
        string lane, bool cursorScreenOnly, CancellationToken cancellationToken)
    {
        var decision = await DecideScreenPrivacyAsync(cancellationToken);
        if (decision is ScreenDecision.Withhold withhold)
        {
            AppLog.Write($"{lane}: screen not sent ({withhold.Reason})");
            return ([], withhold.Reason);
        }
        var masks = decision is ScreenDecision.Send send ? send.Masks : [];
        if (masks.Count > 0) AppLog.Write($"{lane}: {masks.Count} private area{(masks.Count == 1 ? "" : "s")} masked");
        var options = new ScreenCaptureOptions { CursorScreenOnly = cursorScreenOnly, Masks = masks };
        return (await services.ScreenCapture.CaptureAllScreensAsync(options, cancellationToken), null);
    }

    /// <summary>The prompt lines for a question that goes without the screen: say so first, in French, then answer.</summary>
    public static string NoScreenPromptLines(ScreenWithheldReason reason) =>
        $"\n\n{ScreenPrivacyPolicy.NoScreenPromptLine} no screenshot comes with this question, on purpose: never point, never draw, "
        + $"never describe the screen. start your reply with \"{ScreenPrivacyPolicy.SpokenSentence(reason)}\" then answer from what they said.";

    /// <summary>What the fast voice is told on a turn that does not share the screen (screen privacy).</summary>
    public static string RealtimeNoScreenNotice(ScreenWithheldReason reason) =>
        $"{ScreenPrivacyPolicy.NoScreenPromptLine} No screenshot comes with this turn, on purpose, and earlier screenshots no longer "
        + $"show what is on screen: never point, never click, never describe the screen. Start your reply with \"{ScreenPrivacyPolicy.SpokenSentence(reason)}\" then answer from what they said.";

    /// <summary>
    /// Screen privacy (0.13.2): the text a "rephrase this" would use (the focused text box, else the highlight) is read
    /// only when the screen is shared. An excluded app or a private window in front is not read in any way.
    /// </summary>
    internal static async Task<(WritingTarget? Target, string? SelectedText)> ReadFrontAppTextAsync(ScreenWithheldReason? withheld,
        Func<Task<WritingTarget?>> readWritingTarget, Func<Task<string?>> readSelectedText, Action<string>? log = null)
    {
        if (withheld is { } reason)
        {
            log?.Invoke($"ask: app in front not read ({reason})");
            return (null, null);
        }
        var target = await readWritingTarget();
        return (target, target is null ? await readSelectedText() : null);
    }

    /// <summary>For the log: "element (high)", "point (medium)", "zone (low)".</summary>
    private static string Describe(FoundElement found) =>
        $"{found.Target.Precision.ToString().ToLowerInvariant()} ({found.Confidence.ToString().ToLowerInvariant()})";
}
