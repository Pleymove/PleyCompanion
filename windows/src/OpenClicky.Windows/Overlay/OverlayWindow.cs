//
//  OverlayWindow.cs
//  OpenClicky (Windows port of OverlayWindow.swift: OverlayWindow + BlueCursorView)
//
//  A full-screen, transparent, click-through window per monitor hosting the pointer buddy. Each
//  monitor's overlay checks whether the mouse is on its monitor and only shows the buddy when it
//  is. The buddy follows the mouse (35, 25 DIPs off it, on SwiftUI's 0.2 s spring), flies along a
//  quadratic Bézier arc to what it points at (0.6–1.4 s, smoothstep, the tip turned along the
//  curve, swelling to 1.3× at the apex), shows a bubble that types itself out, holds 3 s and flies
//  back; it flies into the island to dock and back out, and across monitors in legs
//  (CursorFlightPlanner). While listening it becomes a waveform, while thinking a spinner. Beside
//  it: the typewriter caption (wraps at 300, flips left near the right edge), the first-launch
//  welcome, and the Settings tour's click ripple. Frames come from CompositionTarget.Rendering.
//
//  Positions inside the window are this monitor's DIPs; the model's global positions are pixels.
//
//  0.13.0, the Éclat (PleyCursorView), redrawn in beta.2 after the 30 November mock-up: its tip is
//  the buddy's position (22, 18 off the mouse, and exactly on what it points at); it stays visible
//  in every state, with two rings while listening, an orbit while thinking and a glow that swells
//  while speaking; in flight it turns along the arc, swells 6 % and leaves a soft streak
//  (CursorTrail); it lands slightly larger and settles without a bounce, breathes once when the
//  mouse rests, and marks its target (TargetHighlight) as TargetPresentation decides: a frame round
//  a known element, a dashed zone round an estimate, a small ring under a bare point. Every shape
//  gets the graphite bubbles (fading in as they rise 4 DIPs, a soft shadow, no glow), the French
//  texts (OverlayTexts), the "not found" state, reduced motion (CursorChoreography.Reduced: no
//  flight, a 120 ms fade instead), high contrast and Narrator announcements. The frame loop stops
//  once nothing moves and the mouse has been still for half a second; a 100 ms timer or a model
//  change starts it again.
//
//  Refined motion: the Éclat flies a NaturalFlightPath (minimum-jerk pace that stops exactly on the
//  target, never past it; a new target mid-flight or a flight from following carries on with the
//  speed, heading and turn it has), and its look follows a CursorStateBlend (listening, thinking,
//  speaking and pointing eased into one another in 150 to 300 ms, at once under reduced motion).
//
//  The window is the monitor's overlay, but its HWND is a viewport around the buddy (680 × 320 DIPs,
//  kept inside the monitor) that moves with it: a WPF transparent window is a layered window
//  rendered in software and copied whole every frame, which for a 3024 × 1964 full-screen window
//  cost half a core whenever the mouse moved; the viewport costs a tenth of that. The content is
//  laid out in full-monitor coordinates and shifted by the viewport's origin, so nothing else changes.
//

using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Overlay;

/// <summary>The buddy's behavioural mode.</summary>
internal enum BuddyNavigationMode
{
    /// <summary>Follows the mouse with the spring.</summary>
    FollowingCursor,
    /// <summary>Flying toward a target (or back to the mouse).</summary>
    NavigatingToTarget,
    /// <summary>Arrived, pointing with its bubble.</summary>
    PointingAtTarget,
}

public sealed class OverlayWindow : Window
{
    private static readonly Random PhraseRandom = new();
    /// <summary>How long "not found" stays (the shake, the amber dot and its bubble).</summary>
    private const double NoticeHoldSeconds = 2.5;
    /// <summary>With the mouse still this long and nothing moving, the frame loop stops.</summary>
    private const double RestLoopAfterSeconds = 0.5;

    /// <summary>How far the viewport reaches around the buddy: the caption wraps at 300 and may flip to the left, the
    /// ripple and the glow reach above it, a caption hangs below it.</summary>
    private const double ViewportLeftReach = 340;
    private const double ViewportRightReach = 340;
    private const double ViewportTopReach = 60;
    private const double ViewportBottomReach = 260;

    /// <summary>The cursor-follow offset: the buddy sits this far right of and below the mouse (the inherited shapes'
    /// centre 35, 25 off it; the Éclat's tip 22, 18 off it, as in the mock-up).</summary>
    private Vector FollowOffset => IsEclat ? new Vector(22, 18) : new Vector(35, 25);
    /// <summary>The turn at rest, in the inherited shapes' terms (their tip up at 0°): -35° for them, -45° for the
    /// Éclat, whose own drawing already leans like a pointer (PleyCursorView turns by this + 45°).</summary>
    private double RestRotation => IsEclat ? -45 : -35;
    private const double EclatTurnFromTriangle = 45;
    /// <summary>Where the bubbles sit from the Éclat's tip (the mock-up's 30, 24, centred on the first line).</summary>
    private static readonly Vector EclatBubbleOffset = new(30, 24);

    private readonly ScreenInfo screen;
    private readonly ScreenRect screenFrame;
    private readonly OverlayModel model;
    private readonly bool isFirstAppearance;
    private readonly double screenWidth;
    private readonly double screenHeight;

    // The views.
    private readonly Canvas canvas = new();
    /// <summary>The viewport's top-left in this monitor's DIPs (whole pixels); elements are placed relative to it.</summary>
    private Point viewportOrigin;
    private readonly double viewportWidth;
    private readonly double viewportHeight;
    private PixelPoint viewportOriginPixels = new(int.MinValue, int.MinValue);
    private readonly Border welcomeBubble;
    private readonly TextBlock welcomeTextBlock;
    private readonly Border captionBubble;
    private readonly TextBlock captionTextBlock;
    private readonly Border navigationBubble;
    private readonly TextBlock navigationTextBlock;
    /// <summary>The pointing bubble rises 4 DIPs into place as it fades in (beta.2: no bounce, no glow).</summary>
    private readonly TranslateTransform navigationBubbleRise = new(0, 0);
    private readonly PointerTriangleView triangle = new();
    private readonly Ellipse clickRipple;
    private readonly ScaleTransform clickRippleScaleTransform = new(0.3, 0.3);
    private readonly WaveformView waveform = new();
    private readonly SpinnerView spinner = new();
    private readonly PleyCursorView eclat = new();
    private readonly CursorTrail trail = new();
    private readonly TargetHighlight highlight = new();
    private readonly Border noticeBubble;
    private readonly TextBlock noticeTextBlock;
    private readonly List<(Border Bubble, TextBlock Text, Ellipse Dot, Color DotColor)> bubbles = [];

    // State (BlueCursorView's @State).
    private Point cursorPosition;
    private bool isCursorOnThisScreen;
    private string welcomeText = "";
    private bool showWelcome = true;
    private BuddyNavigationMode buddyNavigationMode = BuddyNavigationMode.FollowingCursor;
    private double triangleRotationDegrees = -35;
    private readonly Tween triangleRotation = new(-35);
    private string navigationBubbleText = "";
    private Point cursorPositionWhenNavigationStarted;
    private int pointingGeneration;
    private double buddyFlightScale = 1.0;
    private bool isReturningToCursor;

    private readonly Tween cursorOpacity = new(0);
    private readonly Tween welcomeBubbleOpacity = new(1);
    private readonly Tween navigationBubbleOpacity = new(0);
    private readonly Tween navigationBubbleEntrance = new(1);
    private readonly Tween captionOpacity = new(0);
    private readonly Tween triangleGate = new(0);
    private readonly Tween waveformGate = new(0);
    private readonly Tween spinnerGate = new(0);
    private readonly Tween clickRippleScale = new(0.3);
    private readonly Tween clickRippleOpacity = new(0);
    private readonly Tween dockScale = new(1);
    private readonly Tween eclatGate = new(0);
    // The listening bars (0.13.0-beta.4) in the Éclat's place; the state blend's Bars layer is how far they have taken it.
    private readonly PleyVoiceBars voiceBars = new();
    private readonly ScaleTransform voiceBarsScale = new(1, 1);
    private double listeningSince;
    /// <summary>The Éclat's look between listening, thinking, speaking and pointing.</summary>
    private readonly CursorStateBlend stateBlend = new();
    /// <summary>The microphone level as the halo shows it, smoothed (CursorChoreography.SmoothLevel).</summary>
    private double haloLevelValue;
    /// <summary>When the answer started being spoken: the speaking glow starts from rest.</summary>
    private double respondingSince;
    private CompanionVoiceState lastRenderedVoiceState;
    private readonly Tween noticeOpacity = new(0);
    private bool? lastPresenceAllowsPointer;

    // 0.13.0: the Éclat's choreography and what the loop needs to know to rest.
    private CursorChoreography choreography = CursorChoreography.Default;
    private TargetPresentation? presentation;
    private Point targetLocalPoint;
    /// <summary>sin(progress · π) during a flight: 0 at either end, 1 halfway.</summary>
    private double flightPulse;
    /// <summary>1 except while a reduced-motion "flight" fades out and in.</summary>
    private double flightFade = 1;
    private double landedAt = double.NegativeInfinity;
    private double shakeStartedAt = double.NegativeInfinity;
    private double warnUntil = double.NegativeInfinity;
    private double lastMouseMoveAt;
    private PixelPoint lastMousePixel;
    private double lastSparkleAt = double.NegativeInfinity;
    private double sparkleRestStartedAt = double.NaN;
    private bool sparkleAllowed;
    private string noticeText = "";
    private int noticeGeneration;
    private bool isLoopRunning;
    private readonly DispatcherTimer idleTimer;
    private PixelPoint idleMousePixel;

    /// <summary>The triangle follows on the spring only while following the mouse; the bubbles always do.</summary>
    private readonly Spring2D triangleSpring = new(0.2, 0.6);
    private readonly Spring2D bubbleSpring = new(0.2, 0.6);

    private BezierFlight? currentFlight;
    private double lastFrameTime;
    private bool isClosed;

    /// <summary>A flight; <paramref name="Teleport"/> is reduced motion's: fade out where it is, fade in at the end.
    /// <paramref name="Path"/>: the Éclat's planned flight, which drives position, turn and stretch.</summary>
    private sealed record BezierFlight(Point Start, Point Control, Point End, double DurationSeconds, double StartTime, Action OnComplete, bool Teleport = false, bool Natural = false,
        NaturalFlightPath? Path = null);

    public ScreenRect ScreenFrame => screenFrame;

    public OverlayWindow(ScreenInfo screen, OverlayModel model, bool isFirstAppearance)
    {
        this.screen = screen;
        this.model = model;
        this.isFirstAppearance = isFirstAppearance;
        screenFrame = screen.FrameInPixels();
        screenWidth = screen.BoundsInDips.Width;
        screenHeight = screen.BoundsInDips.Height;
        Title = OverlayTexts.WindowTitle;
        FloatingWindowSupport.Configure(this, clickThrough: true);
        viewportWidth = Math.Min(ViewportLeftReach + ViewportRightReach, screenWidth);
        viewportHeight = Math.Min(ViewportTopReach + ViewportBottomReach, screenHeight);
        Width = viewportWidth;
        Height = viewportHeight;
        Left = screen.BoundsInDips.X;
        Top = screen.BoundsInDips.Y;

        canvas.Width = viewportWidth;
        canvas.Height = viewportHeight;
        canvas.IsHitTestVisible = false;
        canvas.Background = Brushes.Transparent;
        canvas.ClipToBounds = true;
        Content = canvas;

        (welcomeBubble, welcomeTextBlock) = MakeBubble(wraps: false, verticalPadding: 4, PleyCursorPalette.Glow);
        (captionBubble, captionTextBlock) = MakeBubble(wraps: true, verticalPadding: 5, PleyCursorPalette.Glow);
        (navigationBubble, navigationTextBlock) = MakeBubble(wraps: false, verticalPadding: 4, PleyCursorPalette.Glow);
        (noticeBubble, noticeTextBlock) = MakeBubble(wraps: false, verticalPadding: 4, PleyCursorPalette.Warn);
        navigationBubble.RenderTransform = navigationBubbleRise;
        // Room for the caption bubble's padding inside the 300 frame.
        captionBubble.MaxWidth = 300;
        // The spoken answer reads as text (0.13.0-beta.4): a little larger, regular weight, airy lines, roomier padding;
        // the short labels (here, not found, hello) stay 12 medium.
        captionTextBlock.FontSize = 12.5;
        captionTextBlock.FontWeight = FontWeights.Normal;
        captionTextBlock.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        captionTextBlock.LineHeight = 18;
        captionBubble.Padding = new Thickness(10, 7, 12, 7);
        captionBubble.CornerRadius = new CornerRadius(10);

        clickRipple = new Ellipse
        {
            Width = 34,
            Height = 34,
            Stroke = DS.Colors.OverlayCursorBrush,
            StrokeThickness = 2.5,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = clickRippleScaleTransform,
            Opacity = 0,
        };

        // Z order as in the SwiftUI ZStack; the target's frame and ring under everything, the trail under the pointer.
        var elements = new List<UIElement>();
        elements.AddRange(highlight.UnderElements);
        elements.AddRange(trail.Elements);
        elements.AddRange(new UIElement[] { triangle, eclat, voiceBars, clickRipple });
        elements.AddRange(highlight.OverElements);
        elements.AddRange(new UIElement[] { welcomeBubble, captionBubble, navigationBubble, noticeBubble });
        elements.AddRange(new UIElement[] { waveform, spinner });
        foreach (var element in elements)
        {
            element.Opacity = 0;
            canvas.Children.Add(element);
        }
        choreography = CursorChoreography.For(model.ReduceMotion);
        ApplyAppearance();

        // Seed the position from the mouse so the buddy doesn't flash at the corner before the first frame.
        var mouse = MouseInLocalDips();
        cursorPosition = mouse + FollowOffset;
        isCursorOnThisScreen = IsMouseOnThisScreen();
        triangleSpring.Snap(cursorPosition.X, cursorPosition.Y);
        bubbleSpring.Snap(cursorPosition.X, cursorPosition.Y);

        SourceInitialized += (_, _) => MoveViewport(cursorPosition, force: true);
        // Moved onto a monitor of another scale, WPF re-sizes the window for the new DPI; put it back on its monitor.
        DpiChanged += (_, _) => MoveViewport(cursorPosition, force: true);
        Loaded += (_, _) => OnAppear();
        Closed += (_, _) => TearDown();
        model.PropertyChanged += OnModelPropertyChanged;
        PointerTriangleView.LookChanged += OnLookChanged;
        lastMouseMoveAt = MotionClock.Now;
        lastMousePixel = FloatingWindowSupport.CursorPixel();
        idleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        idleTimer.Tick += OnIdleTick;
        EnsureLoop();
    }

    /// <summary>A graphite bubble (Pley.Bubble.*): 1 px border, radius 9, a 6 px dot, Segoe UI Variable 12.</summary>
    private (Border Bubble, TextBlock Text) MakeBubble(bool wraps, double verticalPadding, Color dotColor)
    {
        var text = new TextBlock
        {
            FontFamily = DS.Fonts.Ui,
            FontSize = 12,
            FontWeight = DS.Fonts.Medium,
            TextWrapping = wraps ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextAlignment = TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var dot = new Ellipse
        {
            Width = 6,
            Height = 6,
            Margin = new Thickness(0, wraps ? 6 : 0, 7, 0),
            VerticalAlignment = wraps ? VerticalAlignment.Top : VerticalAlignment.Center,
        };
        var content = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(dot, Dock.Left);
        content.Children.Add(dot);
        content.Children.Add(text);
        var bubble = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, verticalPadding + 1, 11, verticalPadding + 1),
            Child = content,
            IsHitTestVisible = false,
        };
        bubbles.Add((bubble, text, dot, dotColor));
        return (bubble, text);
    }

    // MARK: - Appearance (0.13.0)

    private void OnLookChanged()
    {
        if (isClosed) return;
        ApplyAppearance();
        EnsureLoop();
    }

    /// <summary>Colours for the picked look and high contrast: the Éclat, its trail, the target marks and the bubbles.</summary>
    private void ApplyAppearance()
    {
        var highContrast = model.HighContrast;
        var picked = PointerTriangleView.CurrentColor;
        eclat.ApplyColors(picked, highContrast);
        voiceBars.ApplyColors(picked, highContrast);
        highlight.ApplyColors(PointerTriangleView.CurrentStyle == PointerStyle.Eclat ? picked : PleyCursorPalette.Glow, highContrast);
        trail.SetColor(PleyCursorPalette.GradientFor(picked).Glow);
        // Following the mouse: OpenClicky's lively spring overshoots by about 9 % when the mouse stops; the Éclat follows
        // with a nearly critically damped one, so it glides in and settles without a wobble (0.13.0-beta.4).
        var (response, damping) = IsEclat ? (EclatFollowResponse, EclatFollowDamping) : (0.2, 0.6);
        triangleSpring.Tune(response, damping);
        bubbleSpring.Tune(response, damping);
        // The rest turn depends on the shape; follow it when the shape changes while following the mouse.
        if (buddyNavigationMode == BuddyNavigationMode.FollowingCursor)
        {
            triangleRotationDegrees = RestRotation;
            triangleRotation.Snap(RestRotation);
        }
        foreach (var (bubble, text, dot, dotColor) in bubbles)
        {
            var (background, border, foreground, dotBrush) = PleyCursorPalette.Bubble(highContrast, dotColor);
            bubble.Background = background;
            bubble.BorderBrush = border;
            text.Foreground = foreground;
            dot.Fill = dotBrush;
        }
        // A soft shadow under the graphite bubbles, as in the mock-up; none in high contrast.
        foreach (var (bubble, _, _, _) in bubbles) bubble.Effect = highContrast ? null : BubbleShadow;
    }

    private bool IsEclat => PointerTriangleView.CurrentStyle == PointerStyle.Eclat;
    private const double EclatFollowResponse = 0.18;
    private const int AccompanyHoldMilliseconds = 1600;
    private const double EclatFollowDamping = 0.88;

    private static readonly DropShadowEffect BubbleShadow = MakeBubbleShadow();

    private static DropShadowEffect MakeBubbleShadow()
    {
        var shadow = new DropShadowEffect { Color = Colors.Black, ShadowDepth = 2, Direction = 270, BlurRadius = 10, Opacity = 0.35, RenderingBias = RenderingBias.Performance };
        shadow.Freeze();
        return shadow;
    }

    /// <summary>Tells Narrator (and other screen readers) what the bubble says.</summary>
    private void Announce(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var peer = UIElementAutomationPeer.FromElement(this) ?? UIElementAutomationPeer.CreatePeerForElement(this);
            peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, text, "PleyCompanion.Pointer");
        }
        catch (Exception error)
        {
            AppLog.Write($"pointer: announcement failed: {error.Message}");
        }
    }

    // MARK: - The frame loop (0.13.0: it rests when nothing moves)

    /// <summary>Starts drawing every frame (again).</summary>
    private void EnsureLoop()
    {
        if (isLoopRunning || isClosed) return;
        isLoopRunning = true;
        idleTimer.Stop();
        lastFrameTime = MotionClock.Now;
        System.Windows.Media.CompositionTarget.Rendering += OnRendering;
    }

    /// <summary>Stops drawing; a 100 ms check of the mouse (or a model change) starts it again.</summary>
    private void RestLoop()
    {
        if (!isLoopRunning) return;
        isLoopRunning = false;
        System.Windows.Media.CompositionTarget.Rendering -= OnRendering;
        idleMousePixel = FloatingWindowSupport.CursorPixel();
        if (!isClosed) idleTimer.Start();
    }

    private void OnIdleTick(object? sender, EventArgs eventArgs)
    {
        if (isClosed) { idleTimer.Stop(); return; }
        if (FloatingWindowSupport.CursorPixel() != idleMousePixel) EnsureLoop();
    }

    /// <summary>Whether the frame loop is running (for the probe).</summary>
    internal bool IsDrawingFrames => isLoopRunning;

    /// <summary>Nothing left to draw: following a still mouse, no voice state, every animation finished.</summary>
    private bool CanRest(double now)
    {
        if (buddyNavigationMode != BuddyNavigationMode.FollowingCursor || currentFlight is not null) return false;
        if (model.VoiceState != CompanionVoiceState.Idle || showWelcome || noticeText.Length > 0) return false;
        if (now - lastMouseMoveAt < RestLoopAfterSeconds) return false;
        // The Éclat breathes once when the mouse rests.
        if (IsEclat && choreography.BreathAmplitude > 0 && now - lastMouseMoveAt < choreography.RestAfterSeconds + choreography.BreathPeriodSeconds) return false;
        if (now - landedAt < choreography.LandingSeconds || now < warnUntil || trail.IsVisible) return false;
        if (highlight.IsActive(now, choreography)) return false;
        if (stateBlend.IsAnimating(now)) return false;
        if (!triangleSpring.IsSettled || !bubbleSpring.IsSettled) return false;
        foreach (var tween in new[] { cursorOpacity, welcomeBubbleOpacity, navigationBubbleOpacity, captionOpacity, triangleGate, waveformGate, spinnerGate,
                     clickRippleScale, clickRippleOpacity, dockScale, eclatGate, noticeOpacity, triangleRotation, navigationBubbleEntrance })
        {
            if (tween.IsAnimating) return false;
        }
        return true;
    }

    // MARK: - Coordinates

    /// <summary>A global pixel point → this overlay's DIPs (convertScreenPointToSwiftUICoordinates).</summary>
    private Point ToLocal(ScreenPoint pixelPoint) =>
        new((pixelPoint.X - screen.Bounds.Left) / screen.Scale, (pixelPoint.Y - screen.Bounds.Top) / screen.Scale);

    private Point MouseInLocalDips() => ToLocal(FloatingWindowSupport.CursorScreenPoint());

    private bool IsMouseOnThisScreen() => screen.Bounds.Contains(FloatingWindowSupport.CursorPixel());

    // MARK: - Appearing

    private async void OnAppear()
    {
        isCursorOnThisScreen = IsMouseOnThisScreen();
        var mouse = MouseInLocalDips();
        cursorPosition = mouse + FollowOffset;
        triangleSpring.Snap(cursorPosition.X, cursorPosition.Y);
        bubbleSpring.Snap(cursorPosition.X, cursorPosition.Y);
        UpdateCaptionOpacityTarget();

        // Coming out of the island (the tour's hello, a hidden pointer launching to point): start there and fly out.
        if (model.CursorLaunchOriginScreenLocation is { } launchOrigin && screenFrame.Contains(launchOrigin))
        {
            cursorPosition = ToLocal(launchOrigin);
            triangleSpring.Snap(cursorPosition.X, cursorPosition.Y);
            cursorOpacity.Snap(1.0);
            model.CursorLaunchOriginScreenLocation = null;
            showWelcome = false;
            if (model.DetectedElementScreenLocation is null)
            {
                StartFlyingBackToCursor();
            }
            else
            {
                // The point arrived before this overlay existed: fly to it now.
                OnDetectedElementPointTokenChanged();
            }
            return;
        }

        if (isFirstAppearance && isCursorOnThisScreen)
        {
            cursorOpacity.AnimateTo(1.0, 2.0, Easing.EaseIn);
            await Task.Delay(2000);
            if (isClosed) return;
            welcomeBubbleOpacity.Snap(0.0);
            StartWelcomeAnimation();
        }
        else
        {
            showWelcome = false;
            cursorOpacity.Snap(1.0);
            if (model.DetectedElementScreenLocation is not null) OnDetectedElementPointTokenChanged();
        }
    }

    private async void StartWelcomeAnimation()
    {
        welcomeBubbleOpacity.AnimateTo(1.0, 0.4, Easing.EaseIn);
        var welcomeMessage = OverlayTexts.Welcome(AssistantName.Current);
        await Typewriter.TypeAsync(welcomeMessage, typed =>
        {
            if (isClosed) return;
            welcomeText = typed;
            welcomeTextBlock.Text = typed;
        }, Task.Delay, CancellationToken.None);
        if (isClosed) return;
        Announce(welcomeMessage);
        // Hold the text for 2 seconds, then fade it out.
        await Task.Delay(2000);
        if (isClosed) return;
        welcomeBubbleOpacity.AnimateTo(0.0, 0.5, Easing.EaseOut);
        await Task.Delay(500);
        if (isClosed) return;
        showWelcome = false;
        model.NoteWelcomeFinished();
    }

    // MARK: - Model changes

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (isClosed) return;
        // The microphone level alone only matters while listening, when the loop runs anyway.
        if (eventArgs.PropertyName != nameof(OverlayModel.CurrentAudioPowerLevel)) EnsureLoop();
        switch (eventArgs.PropertyName)
        {
            case nameof(OverlayModel.DetectedElementPointToken):
                OnDetectedElementPointTokenChanged();
                break;
            case nameof(OverlayModel.PointerClickToken):
                // A guess is never "clicked" (no demonstration click in low confidence).
                if (model.TargetConfidence == PointingConfidence.Low) break;
                if (IsEclat)
                {
                    // From the Éclat's tip, which is exactly on the target.
                    highlight.StartClick(new Point(triangleSpring.X, triangleSpring.Y), MotionClock.Now);
                    break;
                }
                clickRippleScale.Snap(choreography.RippleGrows ? 0.3 : 1.0);
                clickRippleOpacity.Snap(0.9);
                clickRippleScale.AnimateTo(choreography.RippleGrows ? 1.4 : 1.0, 0.45, Easing.EaseOut);
                clickRippleOpacity.AnimateTo(0, 0.45, Easing.EaseOut);
                break;
            case nameof(OverlayModel.TargetNotFoundToken):
                ShowNotFound();
                break;
            case nameof(OverlayModel.ReduceMotion):
                choreography = CursorChoreography.For(model.ReduceMotion);
                break;
            case nameof(OverlayModel.HighContrast):
                ApplyAppearance();
                break;
            case nameof(OverlayModel.CursorFlightLeg):
                if (model.CursorFlightLeg is { } flightLeg && flightLeg.ScreenFrame == screenFrame) PerformFlightLeg(flightLeg);
                break;
            case nameof(OverlayModel.CursorCaptionOpacity):
            case nameof(OverlayModel.IsCursorCaptionVisible):
                UpdateCaptionOpacityTarget();
                break;
        }
    }

    private void UpdateCaptionOpacityTarget()
    {
        var target = model.IsCursorCaptionVisible ? model.CursorCaptionOpacity : 0;
        // The caption fades in with the manager's easeIn 0.4 s and out with its easeOut 0.3 s.
        if (target > captionOpacity.Target) captionOpacity.AnimateTo(target, 0.4, Easing.EaseIn);
        else captionOpacity.AnimateTo(target, 0.3, Easing.EaseOut);
    }

    private void OnDetectedElementPointTokenChanged()
    {
        // Every point bumps the token, so repeated coordinates re-fly too; the location is set before the token.
        if (model.DetectedElementScreenLocation is not { } screenLocation || model.DetectedElementDisplayFrame is not { } displayFrame) return;
        // Only navigate if the target is on THIS screen.
        if (!screenFrame.Contains(displayFrame.Center) && displayFrame != screenFrame) return;
        StartNavigatingToElement(screenLocation);
    }

    /// <summary>The presence setting only governs plain following: flying, pointing or talking always shows.</summary>
    private bool PresenceAllowsPointer =>
        buddyNavigationMode != BuddyNavigationMode.FollowingCursor || model.VoiceState != CompanionVoiceState.Idle || model.IsPointerAwake;

    /// <summary>Whether the buddy should be visible on this screen: only one buddy is ever visible at a time.</summary>
    private bool BuddyIsVisibleOnThisScreen
    {
        get
        {
            switch (buddyNavigationMode)
            {
                case BuddyNavigationMode.FollowingCursor:
                    // Another screen's overlay is navigating to an element: no duplicate here.
                    if (model.DetectedElementScreenLocation is not null) return false;
                    // Likewise while another screen's overlay is flying the buddy.
                    if (model.CursorFlightLeg is { } flightLeg && flightLeg.ScreenFrame != screenFrame) return false;
                    return isCursorOnThisScreen;
                default:
                    return true;
            }
        }
    }

    // MARK: - Frames

    private void OnRendering(object? sender, EventArgs eventArgs)
    {
        if (isClosed) return;
        var now = MotionClock.Now;
        var deltaSeconds = Math.Clamp(now - lastFrameTime, 0, 0.1);
        lastFrameTime = now;

        TrackCursor(now);
        AdvanceFlight(now);

        // During following: the fast spring. During navigation the arc drives the position directly.
        if (buddyNavigationMode == BuddyNavigationMode.FollowingCursor)
        {
            triangleSpring.SetTarget(cursorPosition.X, cursorPosition.Y);
            triangleSpring.Step(deltaSeconds);
        }
        else
        {
            triangleSpring.Snap(cursorPosition.X, cursorPosition.Y);
        }
        bubbleSpring.SetTarget(cursorPosition.X, cursorPosition.Y);
        bubbleSpring.Step(deltaSeconds);

        Render(now, deltaSeconds);
        if (CanRest(now)) RestLoop();
    }

    /// <summary>The Mac's 16 ms tracking timer.</summary>
    private void TrackCursor(double now)
    {
        var mousePixel = FloatingWindowSupport.CursorPixel();
        if (mousePixel != lastMousePixel)
        {
            lastMousePixel = mousePixel;
            lastMouseMoveAt = now;
        }
        var mouseOnThisScreen = IsMouseOnThisScreen();
        isCursorOnThisScreen = mouseOnThisScreen;

        // During the forward flight or pointing the buddy is not interrupted by the mouse; only the RETURN flight may be
        // cancelled by moving it (the buddy then snaps to following).
        if (buddyNavigationMode == BuddyNavigationMode.NavigatingToTarget && isReturningToCursor)
        {
            var mouse = MouseInLocalDips();
            var distanceFromNavigationStart = Math.Sqrt(Math.Pow(mouse.X - cursorPositionWhenNavigationStarted.X, 2) + Math.Pow(mouse.Y - cursorPositionWhenNavigationStarted.Y, 2));
            if (distanceFromNavigationStart > 100) CancelNavigationAndResumeFollowing();
            return;
        }
        if (buddyNavigationMode != BuddyNavigationMode.FollowingCursor) return;
        var mouseInDips = MouseInLocalDips();
        cursorPosition = mouseInDips + FollowOffset;
    }

    /// <summary>Keeps the viewport around <paramref name="anchor"/> (the buddy), inside the monitor, on whole pixels. While
    /// the buddy only follows the mouse its place in the viewport stays the same, so the window moves and nothing redraws.</summary>
    private void MoveViewport(Point anchor, bool force = false)
    {
        var scale = screen.Scale;
        var anchorPixelsX = Math.Round(anchor.X * scale);
        var anchorPixelsY = Math.Round(anchor.Y * scale);
        var originPixelsX = Math.Clamp(anchorPixelsX - Math.Round(ViewportLeftReach * scale), 0, Math.Max(0, Math.Round((screenWidth - viewportWidth) * scale)));
        var originPixelsY = Math.Clamp(anchorPixelsY - Math.Round(ViewportTopReach * scale), 0, Math.Max(0, Math.Round((screenHeight - viewportHeight) * scale)));
        var originPixels = new PixelPoint((int)originPixelsX, (int)originPixelsY);
        if (!force && originPixels == viewportOriginPixels) return;
        viewportOriginPixels = originPixels;
        viewportOrigin = new Point(originPixels.X / scale, originPixels.Y / scale);
        var left = screen.Bounds.Left + originPixels.X;
        var top = screen.Bounds.Top + originPixels.Y;
        if (force)
        {
            FloatingWindowSupport.PlaceInPixels(this, new PixelRect(left, top, (int)Math.Round(viewportWidth * screen.Scale), (int)Math.Round(viewportHeight * screen.Scale)));
        }
        else
        {
            FloatingWindowSupport.MoveInPixels(this, left, top);
        }
    }

    private void Render(double now, double deltaSeconds)
    {
        MoveViewport(new Point(triangleSpring.X, triangleSpring.Y));
        var buddyVisible = BuddyIsVisibleOnThisScreen;
        var voiceState = model.VoiceState;
        if (voiceState == CompanionVoiceState.Responding && lastRenderedVoiceState != CompanionVoiceState.Responding) respondingSince = now;
        if (voiceState == CompanionVoiceState.Listening && lastRenderedVoiceState != CompanionVoiceState.Listening) listeningSince = now;
        lastRenderedVoiceState = voiceState;
        var eclatStyle = IsEclat;

        // Gates fade like the SwiftUI view's implicit animations: the voice state eases in over 0.25 s (0.15 s for the
        // waveform and spinner); the presence setting over 0.2 s waking, 0.6 s resting. The Éclat stays visible in every
        // voice state; its halo and orbit take the waveform's and the spinner's place.
        var presenceAllowsPointer = PresenceAllowsPointer;
        var triangleShows = !eclatStyle && buddyVisible && presenceAllowsPointer && voiceState is CompanionVoiceState.Idle or CompanionVoiceState.Responding;
        var eclatShows = eclatStyle && buddyVisible && presenceAllowsPointer;
        if (lastPresenceAllowsPointer is { } previousPresence && previousPresence != presenceAllowsPointer)
        {
            triangleGate.AnimateTo(triangleShows ? 1 : 0, model.IsPointerAwake ? 0.2 : 0.6, Easing.EaseInOut);
            eclatGate.AnimateTo(eclatShows ? 1 : 0, model.IsPointerAwake ? 0.2 : 0.6, Easing.EaseInOut);
        }
        else
        {
            triangleGate.AnimateTo(triangleShows ? 1 : 0, 0.25, Easing.EaseIn);
            eclatGate.AnimateTo(eclatShows ? 1 : 0, 0.25, Easing.EaseIn);
        }
        lastPresenceAllowsPointer = presenceAllowsPointer;
        waveformGate.AnimateTo(!eclatStyle && buddyVisible && voiceState == CompanionVoiceState.Listening ? 1 : 0, 0.15, Easing.EaseIn);
        spinnerGate.AnimateTo(!eclatStyle && buddyVisible && voiceState == CompanionVoiceState.Processing ? 1 : 0, 0.15, Easing.EaseIn);
        // The Éclat's look: listening, thinking, speaking and pointing eased into one another; the bars
        // and the arrow take each other's place, the dots and the glow come and go. Its visibility stays in eclatGate.
        var layers = stateBlend.Update(CursorChoreography.ActivityFor(voiceState, buddyNavigationMode != BuddyNavigationMode.FollowingCursor), now, choreography);

        var cursorOpacityValue = cursorOpacity.Value * flightFade;
        var trianglePosition = new Point(triangleSpring.X, triangleSpring.Y);
        var bubblePosition = new Point(bubbleSpring.X, bubbleSpring.Y);
        var rotationDegrees = buddyNavigationMode == BuddyNavigationMode.NavigatingToTarget ? triangleRotationDegrees : RotationTweened();
        var shake = choreography.ShakeOffset(now - shakeStartedAt);

        // The triangle.
        triangle.Opacity = triangleGate.Value * cursorOpacityValue;
        if (triangle.Opacity > 0.001)
        {
            triangle.RotationDegrees = rotationDegrees;
            triangle.FlightScale = buddyFlightScale * dockScale.Value;
            Place(triangle, trianglePosition.X - 8 + shake, trianglePosition.Y - 8);
        }

        // The Éclat: its tip is the buddy's position, exactly on what it points at.
        eclat.Opacity = eclatGate.Value * cursorOpacityValue;
        var eclatRotation = rotationDegrees + EclatTurnFromTriangle;
        var eclatScale = 1.0;
        if (eclat.Opacity > 0.001)
        {
            var (breath, sparkle) = RestMotion(now);
            var listening = layers.Bars;
            eclatScale = dockScale.Value * choreography.LandingSettle(now - landedAt) * breath * (1 + choreography.FlightStretch * flightPulse);
            eclat.RotationDegrees = eclatRotation;
            // While listening the arrow shrinks a little and fades as the bars take its place.
            eclat.FlightScale = eclatScale * layers.ArrowScale;
            eclat.ArrowOpacity = layers.ArrowOpacity;
            // The speaking glow swells and fades, and comes and goes with its layer instead of switching.
            eclat.GlowLevel = choreography.SpeakingGlow(now - respondingSince, layers.Glow);
            // Listening: OpenClicky's bars, in violet, centred where the arrow's body is; they rise out of a row of dots
            // and flatten back into it.
            eclat.SetHalo(0, 0);
            voiceBars.Opacity = listening * eclat.Opacity;
            if (voiceBars.Opacity > 0.001)
            {
                haloLevelValue = choreography.SmoothLevel(haloLevelValue, EasedLevel(model.CurrentAudioPowerLevel), deltaSeconds);
                voiceBars.SetHeights(choreography, haloLevelValue, now - listeningSince, listening);
                var barsScale = layers.BarsScale;
                if (voiceBarsScale.ScaleX != barsScale)
                {
                    voiceBarsScale.ScaleX = voiceBarsScale.ScaleY = barsScale;
                    voiceBarsScale.CenterX = voiceBars.Width / 2;
                    voiceBarsScale.CenterY = voiceBars.Height / 2;
                    voiceBars.RenderTransform = voiceBarsScale;
                }
                var body = trianglePosition + PleyCursorView.Turned(PleyCursorView.BodyCenter, eclatRotation, eclatScale);
                Place(voiceBars, body.X - voiceBars.Width / 2 + shake, body.Y - voiceBars.Height / 2);
            }
            else
            {
                haloLevelValue = 0;
            }
            // Thinking: the dots come out of the arrow's middle (PleyCursorView.SetOrbit) and go back into it.
            if (layers.Orbit > 0.001)
            {
                var angle = 2 * Math.PI * (now % choreography.OrbitPeriodSeconds) / choreography.OrbitPeriodSeconds;
                eclat.SetOrbit(layers.Orbit, angle, choreography.OrbitRadius, choreography.OrbitMoves ? -1 : (int)(now / 0.4) % 3);
            }
            else
            {
                eclat.SetOrbit(0, 0, 0);
            }
            eclat.SparkleLevel = sparkle;
            eclat.ShowsWarning = now < warnUntil;
            Place(eclat, trianglePosition.X - PleyCursorView.Tip + shake, trianglePosition.Y - PleyCursorView.Tip);
        }
        else if (voiceBars.Opacity != 0)
        {
            voiceBars.Opacity = 0;
        }

        // The streak behind a flight, out of the notch; after landing it shrinks into the arrow.
        var streakOn = eclatStyle && choreography.StreakSeconds > 0 && !model.HighContrast && eclat.Opacity > 0.001;
        if (streakOn && (currentFlight is { Teleport: false } || trail.IsVisible))
        {
            var notch = trianglePosition + PleyCursorView.Turned(PleyCursorView.Notch, eclatRotation, eclatScale);
            if (currentFlight is { Teleport: false }) trail.Record(now, notch);
            trail.Update(now, notch, choreography, eclat.Opacity, Place);
        }
        else
        {
            // Forget the samples too, so the next flight does not start from where this one ended.
            trail.Clear();
        }

        // The target's frame, zone or point ring, and the click rings.
        if (highlight.IsActive(now, choreography)) highlight.Update(now, choreography, Place);

        // The click ripple of the inherited shapes: 8 left of and 12 above the pointer, where its tip touches the target.
        clickRipple.Opacity = buddyVisible ? clickRippleOpacity.Value : 0;
        if (clickRipple.Opacity > 0.001)
        {
            clickRippleScaleTransform.ScaleX = clickRippleScale.Value;
            clickRippleScaleTransform.ScaleY = clickRippleScale.Value;
            Place(clickRipple, cursorPosition.X - 8 - 17, cursorPosition.Y - 12 - 17);
        }

        // The waveform and the spinner take the triangle's place.
        waveform.Opacity = waveformGate.Value * cursorOpacityValue;
        if (waveform.Opacity > 0.001)
        {
            waveform.AudioPowerLevel = model.CurrentAudioPowerLevel;
            waveform.Tick();
            Place(waveform, bubblePosition.X - waveform.Width / 2, bubblePosition.Y - waveform.Height / 2);
        }
        spinner.Opacity = spinnerGate.Value * cursorOpacityValue;
        if (spinner.Opacity > 0.001)
        {
            spinner.Tick();
            Place(spinner, bubblePosition.X - 7, bubblePosition.Y - 7);
        }

        // The welcome bubble (first launch only).
        var welcomeShows = isCursorOnThisScreen && showWelcome && welcomeText.Length > 0;
        welcomeBubble.Opacity = welcomeShows ? welcomeBubbleOpacity.Value : 0;
        if (welcomeShows) PlaceBesideBuddy(welcomeBubble, bubblePosition, eclatStyle);

        // "Not found".
        var noticeShows = isCursorOnThisScreen && noticeText.Length > 0;
        noticeBubble.Opacity = noticeShows ? noticeOpacity.Value : 0;
        if (noticeShows)
        {
            if (noticeTextBlock.Text != noticeText) noticeTextBlock.Text = noticeText;
            PlaceBesideBuddy(noticeBubble, bubblePosition, eclatStyle);
        }

        // The caption: wraps at 300 and flips to the buddy's left when it would run off the screen.
        var captionText = model.CursorCaptionText;
        var captionShows = isCursorOnThisScreen && model.IsCursorCaptionVisible && captionText.Length > 0;
        captionBubble.Opacity = captionShows ? captionOpacity.Value : 0;
        if (captionShows)
        {
            if (captionTextBlock.Text != captionText) captionTextBlock.Text = captionText;
            var size = Measure(captionBubble);
            if (eclatStyle)
            {
                var left = bubblePosition.X + EclatBubbleOffset.X + size.Width <= screenWidth - 12
                    ? bubblePosition.X + EclatBubbleOffset.X
                    : bubblePosition.X - 16 - size.Width;
                // The first line centred where a one-line bubble would be.
                Place(captionBubble, left, bubblePosition.Y + EclatBubbleOffset.Y - 15);
            }
            else
            {
                var fitsToTheRight = bubblePosition.X + 10 + size.Width <= screenWidth - 12;
                var left = fitsToTheRight ? bubblePosition.X + 10 : bubblePosition.X - 10 - size.Width;
                Place(captionBubble, left, bubblePosition.Y + 12);
            }
        }

        // The pointing bubble: fades in while rising 4 DIPs into place.
        var navigationShows = buddyNavigationMode == BuddyNavigationMode.PointingAtTarget && navigationBubbleText.Length > 0;
        navigationBubble.Opacity = navigationShows ? navigationBubbleOpacity.Value * navigationBubbleEntrance.Value : 0;
        if (navigationShows)
        {
            if (navigationTextBlock.Text != navigationBubbleText) navigationTextBlock.Text = navigationBubbleText;
            navigationBubbleRise.Y = 4 * (1 - navigationBubbleEntrance.Value);
            PlaceBesideBuddy(navigationBubble, bubblePosition, eclatStyle);
        }
    }

    /// <summary>A one-line bubble beside the buddy: for the Éclat 30 right of and 24 below its tip (16 left of it when
    /// there is no room), centred on that line; for the inherited shapes where they always were.</summary>
    private void PlaceBesideBuddy(FrameworkElement bubble, Point buddy, bool eclatStyle)
    {
        var size = Measure(bubble);
        if (eclatStyle)
        {
            var right = buddy.X + EclatBubbleOffset.X;
            var left = right + size.Width <= screenWidth - 12 ? right : buddy.X - 16 - size.Width;
            Place(bubble, left, buddy.Y + EclatBubbleOffset.Y - size.Height / 2);
            return;
        }
        var fitsToTheRight = buddy.X + 14 + size.Width <= screenWidth - 12;
        Place(bubble, fitsToTheRight ? buddy.X + 10 : buddy.X - 14 - size.Width, buddy.Y + 18 - size.Height / 2);
    }

    /// <summary>The microphone level as the waveform eases it, 0…1.</summary>
    private static double EasedLevel(double level) => Math.Pow(Math.Min(Math.Max(level - 0.008, 0) * 2.85, 1), 0.76);

    /// <summary>The Éclat's one breath when the mouse rests (after RestAfterSeconds), with a twinkle of the sparkle at
    /// its height, at most every SparkleIntervalSeconds. Then it is still, so the loop can stop.</summary>
    private (double Scale, double Sparkle) RestMotion(double now)
    {
        if (buddyNavigationMode != BuddyNavigationMode.FollowingCursor || model.VoiceState != CompanionVoiceState.Idle) return (1, 0);
        var restStartedAt = lastMouseMoveAt + choreography.RestAfterSeconds;
        var restFor = now - restStartedAt;
        if (restFor < 0 || restFor >= choreography.BreathPeriodSeconds) return (1, 0);
        if (restStartedAt != sparkleRestStartedAt)
        {
            sparkleRestStartedAt = restStartedAt;
            sparkleAllowed = choreography.SparkleIntervalSeconds > 0 && restStartedAt - lastSparkleAt >= choreography.SparkleIntervalSeconds;
            if (sparkleAllowed) lastSparkleAt = restStartedAt;
        }
        var twinkle = restFor - (choreography.BreathPeriodSeconds / 2 - 0.3);
        var sparkle = sparkleAllowed && twinkle is >= 0 and < 0.6 ? Math.Sin(Math.PI * twinkle / 0.6) : 0;
        return (choreography.BreathScale(restFor), sparkle);
    }

    /// <summary>Outside the arc the rotation eases over 0.3 s (back to the rest turn on landing).</summary>
    private double RotationTweened()
    {
        if (triangleRotation.Target != triangleRotationDegrees) triangleRotation.AnimateTo(triangleRotationDegrees, 0.3, Easing.EaseInOut);
        return triangleRotation.Value;
    }

    private static Size Measure(FrameworkElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize;
    }

    /// <summary>Puts an element at a monitor position, relative to the viewport, on whole device pixels (an unchanged
    /// position leaves the element alone, so following the mouse redraws nothing).</summary>
    private void Place(UIElement element, double left, double top)
    {
        var scale = screen.Scale;
        Canvas.SetLeft(element, Math.Round((left - viewportOrigin.X) * scale) / scale);
        Canvas.SetTop(element, Math.Round((top - viewportOrigin.Y) * scale) / scale);
    }

    // MARK: - Element navigation

    private void StartNavigatingToElement(ScreenPoint screenLocation)
    {
        // Don't interrupt the welcome animation.
        if (showWelcome && welcomeText.Length > 0) return;

        var targetLocal = ToLocal(screenLocation);
        targetLocalPoint = targetLocal;
        highlight.Hide(MotionClock.Now);
        // The Éclat's tip lands exactly on the target; the inherited shapes land beside it, 8 right and 12 below.
        var offsetTarget = IsEclat ? targetLocal : new Point(targetLocal.X + 8, targetLocal.Y + 12);
        var clampedTarget = new Point(
            Math.Max(20, Math.Min(offsetTarget.X, screenWidth - 20)),
            Math.Max(20, Math.Min(offsetTarget.Y, screenHeight - 20)));

        cursorPositionWhenNavigationStarted = MouseInLocalDips();

        // The Éclat takes off from where it is drawn (the follow spring trails the mouse) and with the spring's speed,
        // so it does not jump to the mouse first.
        var takesOffFromFollowing = buddyNavigationMode == BuddyNavigationMode.FollowingCursor && IsEclat;
        if (takesOffFromFollowing) cursorPosition = new Point(triangleSpring.X, triangleSpring.Y);

        // Retarget while already pointing (the next step of a walkthrough): drop the bubble and invalidate the pending
        // fly-back, then fly on from where the buddy is now.
        if (buddyNavigationMode == BuddyNavigationMode.PointingAtTarget)
        {
            pointingGeneration++;
            navigationBubbleText = "";
            navigationBubbleOpacity.Snap(0);
            navigationBubbleEntrance.Snap(1.0);
        }

        cursorOpacity.Snap(Math.Max(cursorOpacity.Value, 1.0));
        buddyNavigationMode = BuddyNavigationMode.NavigatingToTarget;
        isReturningToCursor = false;
        AnimateBezierFlightArc(clampedTarget, () =>
        {
            if (buddyNavigationMode != BuddyNavigationMode.NavigatingToTarget) return;
            StartPointingAtElement();
        }, takesOffFromFollowing);
    }

    /// <summary>A quadratic Bézier arc from where the buddy is to <paramref name="destination"/>: the tip turns along the
    /// curve, the buddy swells at the midpoint, the glow brightens with it. <paramref name="fromFollowing"/>: the Éclat
    /// leaves the mouse with the follow spring's speed.</summary>
    private void AnimateBezierFlightArc(Point destination, Action onComplete, bool fromFollowing = false)
    {
        var startPosition = cursorPosition;
        if (!choreography.AnimatesFlights)
        {
            // Reduced motion: no travel; fade out here, fade in there.
            currentFlight = new BezierFlight(startPosition, startPosition, destination, Math.Max(2 * choreography.ReducedFlightFadeSeconds, 1.0 / 60.0), MotionClock.Now, onComplete, Teleport: true);
            return;
        }
        var deltaX = destination.X - startPosition.X;
        var deltaY = destination.Y - startPosition.Y;
        var distance = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
        if (IsEclat)
        {
            // The Éclat's natural flight (NaturalFlightPath): a reach's pace and length, a bow to the side,
            // a turn eased in and out, a soft stop exactly on the target. Sent on mid-flight, or leaving the mouse it followed,
            // it carries the speed, heading and turn it has, so nothing jumps.
            var now = MotionClock.Now;
            var (velocityX, velocityY, turnWeight, travel) = (0.0, 0.0, 0.0, double.NaN);
            if (currentFlight is { Path: { } previousPath } previousFlight)
            {
                var moment = previousPath.Sample(now - previousFlight.StartTime);
                startPosition = new Point(moment.Position.X, moment.Position.Y);
                (velocityX, velocityY, turnWeight, travel) = (moment.VelocityX, moment.VelocityY, moment.TurnWeight, moment.TravelDegrees);
            }
            else if (fromFollowing)
            {
                (velocityX, velocityY) = (triangleSpring.VelocityX, triangleSpring.VelocityY);
            }
            var path = NaturalFlightPath.Plan(new ScreenPoint(startPosition.X, startPosition.Y), new ScreenPoint(destination.X, destination.Y), choreography,
                velocityX, velocityY, turnWeight, travel, RestRotation);
            currentFlight = new BezierFlight(startPosition, new Point(path.Control.X, path.Control.Y), destination, Math.Max(path.DurationSeconds, 1.0 / 60.0), now,
                onComplete, Natural: true, Path: path);
            return;
        }
        // Short hops are quick, long flights more dramatic: 0.6 s – 1.4 s.
        var flightDurationSeconds = Math.Min(Math.Max(distance / 800.0, 0.6), 1.4);
        // The Mac counts whole 60 fps frames; the same length here, on the clock.
        var totalFrames = (int)(flightDurationSeconds / (1.0 / 60.0));
        var midPoint = new Point((startPosition.X + destination.X) / 2.0, (startPosition.Y + destination.Y) / 2.0);
        // The arc rises (negative y) by a fifth of the distance, at most 80.
        var arcHeight = Math.Min(distance * 0.2, 80.0);
        var controlPoint = new Point(midPoint.X, midPoint.Y - arcHeight);
        currentFlight = new BezierFlight(startPosition, controlPoint, destination, Math.Max(totalFrames, 1) / 60.0, MotionClock.Now, onComplete);
    }

    private void AdvanceFlight(double now)
    {
        if (currentFlight is not { } flight) return;
        var linearProgress = (now - flight.StartTime) / flight.DurationSeconds;
        if (linearProgress >= 1)
        {
            currentFlight = null;
            cursorPosition = flight.End;
            buddyFlightScale = 1.0;
            flightPulse = 0;
            flightFade = 1;
            flight.OnComplete();
            return;
        }
        linearProgress = Math.Max(linearProgress, 0);
        if (flight.Teleport)
        {
            cursorPosition = linearProgress < 0.5 ? flight.Start : flight.End;
            flightFade = linearProgress < 0.5 ? 1 - 2 * linearProgress : 2 * linearProgress - 1;
            triangleRotationDegrees = RestRotation;
            triangleRotation.Snap(triangleRotationDegrees);
            buddyFlightScale = 1.0;
            flightPulse = 0;
            return;
        }
        if (flight.Path is { } path)
        {
            // The Éclat's planned flight: position, turn and stretch (with its speed), continuous from take-off to landing.
            var moment = path.Sample(now - flight.StartTime);
            cursorPosition = new Point(moment.Position.X, moment.Position.Y);
            triangleRotationDegrees = moment.TurnDegrees;
            buddyFlightScale = 1.0;
            flightPulse = moment.Pulse;
            triangleRotation.Snap(triangleRotationDegrees);
            return;
        }
        // Smoothstep easeInOut: 3t² − 2t³; the Éclat's natural pace (a brisk start, a long soft approach).
        var t = flight.Natural ? NaturalFlight.Progress(linearProgress) : linearProgress * linearProgress * (3.0 - 2.0 * linearProgress);
        // B(t) = (1−t)²·P0 + 2(1−t)t·P1 + t²·P2
        var oneMinusT = 1.0 - t;
        var bezierX = oneMinusT * oneMinusT * flight.Start.X + 2.0 * oneMinusT * t * flight.Control.X + t * t * flight.End.X;
        var bezierY = oneMinusT * oneMinusT * flight.Start.Y + 2.0 * oneMinusT * t * flight.Control.Y + t * t * flight.End.Y;
        cursorPosition = new Point(bezierX, bezierY);
        // Face the direction of travel: B'(t) = 2(1−t)(P1−P0) + 2t(P2−P1); +90° because the tip points up at 0°.
        var tangentX = 2.0 * oneMinusT * (flight.Control.X - flight.Start.X) + 2.0 * t * (flight.End.X - flight.Control.X);
        var tangentY = 2.0 * oneMinusT * (flight.Control.Y - flight.Start.Y) + 2.0 * t * (flight.End.Y - flight.Control.Y);
        var travelDegrees = Math.Atan2(tangentY, tangentX) * (180.0 / Math.PI) + 90.0;
        // The Éclat turns into its direction of travel and back to rest gradually, never snapping round.
        triangleRotationDegrees = flight.Natural && (tangentX != 0 || tangentY != 0)
            ? NaturalFlight.BlendDegrees(RestRotation, travelDegrees, NaturalFlight.TurnWeight(linearProgress))
            : travelDegrees;
        // The swoop: sin peaks at the midpoint, 1.0 → 1.3 → 1.0.
        var scalePulse = Math.Sin(linearProgress * Math.PI);
        buddyFlightScale = 1.0 + scalePulse * 0.3;
        // The Éclat stretches along its path instead of swelling.
        flightPulse = scalePulse;
        // During the arc there is no implicit rotation animation.
        triangleRotation.Snap(triangleRotationDegrees);
    }

    /// <summary>Arrived: the bubble pops in and types itself out (30–60 ms a character), holds 3 s, then the buddy flies
    /// back, unless something retargeted it since.</summary>
    private async void StartPointingAtElement()
    {
        buddyNavigationMode = BuddyNavigationMode.PointingAtTarget;
        pointingGeneration++;
        var generation = pointingGeneration;
        triangleRotationDegrees = RestRotation;
        navigationBubbleText = "";
        navigationBubbleOpacity.Snap(1.0);
        navigationBubbleEntrance.Snap(0);
        var now = MotionClock.Now;
        if (IsEclat) landedAt = now;

        // What to show on the target (TargetPresentation), never more precise than the finder said: a frame round a
        // known rectangle, a dashed zone round an estimate, a small ring under the tip for a bare point.
        var current = TargetPresentation.Decide(model.DetectedElementBubbleText, model.TargetBounds, model.TargetConfidence, screenFrame,
            screen.Scale, PhraseRandom.Next(OverlayTexts.PointPhraseKeys.Count), zoneRadius: model.TargetZoneRadius);
        presentation = current;
        // Following speech (PointingTarget.Accompany): no mark, no bubble, a short pause, then back unless sent on.
        var accompanies = model.TargetAccompanies;
        switch (accompanies ? (TargetMark?)null : current.Mark)
        {
            case TargetMark.Frame when current.FrameRect is { } frameRect:
                var topLeft = ToLocal(new ScreenPoint(frameRect.X, frameRect.Y));
                highlight.ShowFrame(new Rect(topLeft.X, topLeft.Y, frameRect.Width / screen.Scale, frameRect.Height / screen.Scale), targetLocalPoint, current.Emphasis, now);
                break;
            case TargetMark.Zone:
                highlight.ShowZone(targetLocalPoint, current.ZoneRadius, now);
                break;
            case TargetMark.Point when IsEclat:
                // The inherited shapes land as they always did.
                highlight.ShowPoint(targetLocalPoint, current.Emphasis, now);
                break;
        }

        var pointerPhrase = accompanies ? "" : current.BubbleText;
        var enumerator = System.Globalization.StringInfo.GetTextElementEnumerator(pointerPhrase);
        var isFirstCharacter = true;
        while (enumerator.MoveNext())
        {
            if (isClosed || buddyNavigationMode != BuddyNavigationMode.PointingAtTarget || pointingGeneration != generation) return;
            navigationBubbleText += enumerator.GetTextElement();
            if (isFirstCharacter)
            {
                // Fades in while rising into place (beta.2: no bounce).
                navigationBubbleEntrance.AnimateTo(1.0, choreography.AnimatesFlights ? 0.2 : 0, Easing.EaseOut);
                isFirstCharacter = false;
            }
            await Task.Delay(TimeSpan.FromSeconds(0.03 + PhraseRandom.NextDouble() * 0.03));
        }
        if (pointerPhrase.Length > 0) Announce(pointerPhrase);

        // Hold 3 s (1.6 s when following speech), then fly back (unless retargeted since).
        await Task.Delay(accompanies ? AccompanyHoldMilliseconds : 3000);
        if (isClosed || buddyNavigationMode != BuddyNavigationMode.PointingAtTarget || pointingGeneration != generation) return;
        // The Settings tour keeps the pointer on each row while its line is said.
        if (model.PointerStaysOnTarget) return;
        navigationBubbleOpacity.AnimateTo(0.0, 0.5, Easing.EaseOut);
        highlight.Hide(MotionClock.Now);
        EnsureLoop();
        await Task.Delay(500);
        if (isClosed || buddyNavigationMode != BuddyNavigationMode.PointingAtTarget || pointingGeneration != generation) return;
        StartFlyingBackToCursor();
    }

    /// <summary>Back to the mouse after pointing.</summary>
    private void StartFlyingBackToCursor()
    {
        highlight.Hide(MotionClock.Now);
        if (!IsMouseOnThisScreen())
        {
            // The mouse is on another display: fly to this display's edge, then across that one.
            navigationBubbleText = "";
            navigationBubbleOpacity.Snap(0.0);
            model.BeginCursorFlight(CursorFlightPurpose.ToMouse, screenFrame);
            return;
        }
        var mouse = MouseInLocalDips();
        var cursorWithTrackingOffset = mouse + FollowOffset;
        cursorPositionWhenNavigationStarted = mouse;
        buddyNavigationMode = BuddyNavigationMode.NavigatingToTarget;
        isReturningToCursor = true;
        AnimateBezierFlightArc(cursorWithTrackingOffset, FinishNavigationAndResumeFollowing);
    }

    // MARK: - Flights between displays

    /// <summary>One leg of a flight back to a mouse on another display. A non-final leg ends at this display's edge and
    /// hands over to the destination display's overlay.</summary>
    private void PerformFlightLeg(CursorFlightLeg flightLeg)
    {
        if (showWelcome && welcomeText.Length > 0) return;
        currentFlight = null;
        highlight.Hide(MotionClock.Now);
        flightFade = 1;
        pointingGeneration++;
        navigationBubbleText = "";
        navigationBubbleOpacity.Snap(0.0);
        navigationBubbleEntrance.Snap(1.0);
        showWelcome = false;

        if (flightLeg.StartScreenLocation is { } startScreenLocation)
        {
            // Continuing a flight from another display: appear at the edge it left from.
            cursorPosition = ToLocal(startScreenLocation);
            triangleSpring.Snap(cursorPosition.X, cursorPosition.Y);
        }
        cursorOpacity.Snap(1.0);
        dockScale.Snap(1.0);

        var destination = ToLocal(flightLeg.EndScreenLocation);
        if (flightLeg.IsFinalLeg)
        {
            // Land where cursor following would put the buddy; a big mouse move cancels it.
            destination += FollowOffset;
            cursorPositionWhenNavigationStarted = MouseInLocalDips();
        }
        buddyNavigationMode = BuddyNavigationMode.NavigatingToTarget;
        isReturningToCursor = flightLeg.IsFinalLeg;

        AnimateBezierFlightArc(destination, () =>
        {
            if (model.CursorFlightLeg != flightLeg) return;
            if (!flightLeg.IsFinalLeg)
            {
                // Slip off this display's edge; the destination display's overlay continues.
                buddyNavigationMode = BuddyNavigationMode.FollowingCursor;
                isReturningToCursor = false;
                triangleRotationDegrees = RestRotation;
                model.ContinueCursorFlight(flightLeg);
                return;
            }
            FinishNavigationAndResumeFollowing();
        });
    }

    private void CancelNavigationAndResumeFollowing()
    {
        // Following takes over with the flight's speed, so the pointer does not stop dead.
        if (currentFlight is { Path: { } path } flight)
        {
            var moment = path.Sample(MotionClock.Now - flight.StartTime);
            triangleSpring.Snap(cursorPosition.X, cursorPosition.Y, moment.VelocityX, moment.VelocityY);
        }
        currentFlight = null;
        flightFade = 1;
        flightPulse = 0;
        navigationBubbleText = "";
        navigationBubbleOpacity.Snap(0.0);
        navigationBubbleEntrance.Snap(1.0);
        buddyFlightScale = 1.0;
        FinishNavigationAndResumeFollowing();
    }

    private void FinishNavigationAndResumeFollowing()
    {
        currentFlight = null;
        buddyNavigationMode = BuddyNavigationMode.FollowingCursor;
        isReturningToCursor = false;
        triangleRotationDegrees = RestRotation;
        buddyFlightScale = 1.0;
        navigationBubbleText = "";
        navigationBubbleOpacity.Snap(0.0);
        navigationBubbleEntrance.Snap(1.0);
        flightPulse = 0;
        flightFade = 1;
        highlight.Hide(MotionClock.Now);
        if (IsEclat) landedAt = MotionClock.Now;
        model.ClearDetectedElementLocation();
        model.FinishCursorFlight(screenFrame);
        // Back at the mouse: stay a moment so the landing is seen, then rest away as usual.
        model.WakePointer();
    }

    // MARK: - Not found (0.13.0)

    /// <summary>"I can't find it": a short shake, the amber dot and a bubble, on the screen with the mouse.</summary>
    private async void ShowNotFound()
    {
        if (!IsMouseOnThisScreen() || (showWelcome && welcomeText.Length > 0)) return;
        var now = MotionClock.Now;
        var generation = ++noticeGeneration;
        shakeStartedAt = now;
        warnUntil = now + NoticeHoldSeconds;
        noticeText = OverlayTexts.NotFound;
        noticeOpacity.Snap(0);
        noticeOpacity.AnimateTo(1, choreography.AnimatesFlights ? 0.15 : 0, Easing.EaseOut);
        model.WakePointer();
        EnsureLoop();
        Announce(noticeText);
        await Task.Delay(TimeSpan.FromSeconds(NoticeHoldSeconds));
        if (isClosed || generation != noticeGeneration) return;
        noticeOpacity.AnimateTo(0, 0.4, Easing.EaseOut);
        EnsureLoop();
        await Task.Delay(400);
        if (isClosed || generation != noticeGeneration) return;
        noticeText = "";
    }

    // MARK: - Teardown

    /// <summary>Fades the whole window out over <paramref name="durationSeconds"/> (easeIn), then closes it.</summary>
    public async void FadeOutAndClose(double durationSeconds = 0.4)
    {
        var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromSeconds(durationSeconds))
        {
            EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn },
        };
        BeginAnimation(OpacityProperty, fade);
        await Task.Delay(TimeSpan.FromSeconds(durationSeconds));
        Close();
    }

    private void TearDown()
    {
        isClosed = true;
        RestLoop();
        idleTimer.Stop();
        PointerTriangleView.LookChanged -= OnLookChanged;
        model.PropertyChanged -= OnModelPropertyChanged;
    }
}
