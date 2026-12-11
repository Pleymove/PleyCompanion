//
//  IslandViews.cs
//  OpenClicky (Windows port of the views in NotchHUD.swift, NotchHUDPanels.swift,
//  PermissionPrompt.swift, AppConnectPrompt.swift and FirstRunTour.swift)
//
//  What the island shows in each state, drawn with the HUD tokens (Pley's graphite and violet since
//  0.13.1, PleyIslandPalette): the collapsed handle and its rest gauge, the busy
//  strip and the caption strip, the composer, the connect / permission / tour cards and the open
//  panel (the band with the pointer's status, the voice pill, the tools, Settings and quit; the
//  body with (i) and the 2 × 2 shortcut grid or the engine warning, or the component the island
//  picked, home's dashboard by default). Each view refreshes its words from
//  the models (Refresh) and animates its indicators every frame (Tick).
//

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Pointing;
using OpenClicky.Windows.Overlay;
using OpenClicky.Windows.Plugins.Tasks;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.Island.IslandUi;

namespace OpenClicky.Windows.Island;

internal interface IIslandContent
{
    /// <summary>Re-read the words and states from the models.</summary>
    void Refresh();

    /// <summary>One frame of the indicators (level bars, spinner, keycaps).</summary>
    void Tick();
}

/// <summary>Content that can tell the window it has nothing left to draw: the collapsed island then stops rendering
/// (0.13.1, "0 frames at rest").</summary>
internal interface IIslandAnimating
{
    bool IsAnimating { get; }
}

// MARK: - Collapsed

/// <summary>The thin handle at the top edge (or a vertical one against a drawer's edge). Since 0.13.1 a graphite pill
/// 40 × 5 with Pley's hairline and a 30 × 2 violet line at 55 %. The line is the rest gauge (0.12.9): while the pointer
/// rests on the handle it fills light to deep violet from the centre out and the pill widens to 64, then flashes 80 ms
/// when full (IslandHoverIntent). Hovered with "open on rest" off, the handle lights up and takes the click that opens
/// the panel (no more "click to open" band). A 6-DIP dot beside it says something waits: violet an agent's result,
/// amber an action needed.</summary>
internal sealed class CollapsedHandleView : Grid, IIslandContent, IIslandAnimating
{
    private const double RestingLength = 40;
    private const double LitLength = 52;
    private const double ChargingLength = 64;
    private const double PillThickness = 5;
    private const double LineInset = 10;
    private const double FlashSeconds = 0.08;

    private readonly Func<double> restProgress;
    private readonly Func<bool> reducesMotion;
    private readonly Func<IslandBadge> badge;
    private readonly bool isVertical;
    private readonly bool isLit;
    private readonly Border? outer;
    private readonly Border? track;
    private readonly Border? fill;
    private readonly Ellipse? badgeDot;
    private readonly TextBlock? taskCount;
    private IDisposable? taskCountListener;
    private double shownProgress;
    private double shownLength = RestingLength;
    private double flashUntil;
    private IslandBadge? shownBadge;

    public CollapsedHandleView(HUDPlacement placement, Func<double>? restProgress = null, Func<bool>? reducesMotion = null,
        bool isLit = false, Func<IslandBadge>? badge = null)
    {
        this.restProgress = restProgress ?? (() => 0);
        this.reducesMotion = reducesMotion ?? (() => false);
        this.badge = badge ?? (() => IslandBadge.None);
        this.isLit = isLit;
        // Lit (hovered, click to open): the whole handle strip takes the click; at rest nothing here is a target.
        IsHitTestVisible = isLit;
        if (isLit)
        {
            Background = DS.Brush(Colors.Black, 1 / 255.0);
            Cursor = Cursors.Hand;
            ToolTip = IslandTexts.Text(IslandTexts.HandleKey);
        }
        System.Windows.Automation.AutomationProperties.SetName(this, IslandTexts.Text(IslandTexts.HandleKey));
        if (placement == HUDPlacement.Hidden) return;
        isVertical = placement.IsSideDrawer();
        shownLength = isLit ? LitLength : RestingLength;
        var highContrast = PleyIslandPalette.HighContrast;
        outer = new Border
        {
            Width = isVertical ? PillThickness : shownLength,
            Height = isVertical ? shownLength : PillThickness,
            CornerRadius = new CornerRadius(PleyIslandPalette.RadiusHandle),
            Background = DS.HUD.IslandBrush,
            BorderBrush = DS.HUD.EdgeBrush,
            BorderThickness = new Thickness(highContrast ? 1.5 : 1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = isVertical ? VerticalAlignment.Center : VerticalAlignment.Top,
            Margin = new Thickness(0, isVertical ? 0 : 3, 0, 0),
        };
        track = new Border
        {
            Width = isVertical ? 2 : shownLength - LineInset,
            Height = isVertical ? shownLength - LineInset : 2,
            CornerRadius = new CornerRadius(1),
            Background = RestingLineBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        fill = new Border
        {
            Width = isVertical ? 2 : 0,
            Height = isVertical ? 0 : 2,
            CornerRadius = new CornerRadius(1),
            Background = PleyIslandPalette.ProgressFill(isVertical),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var line = new Grid();
        line.Children.Add(track);
        line.Children.Add(fill);
        outer.Child = line;
        Children.Add(outer);
        badgeDot = new Ellipse
        {
            Width = 6,
            Height = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = isVertical ? VerticalAlignment.Center : VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        Children.Add(badgeDot);
        if (!isVertical)
        {
            // Pley Tasks: the tasks left in the module's view, just left of the pill (nothing when the module is off).
            taskCount = new TextBlock
            {
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                Foreground = DS.HUD.Text2Brush,
                Width = 28,
                Height = 12,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                LineHeight = 12,
                TextAlignment = TextAlignment.Right,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
            };
            Children.Add(taskCount);
            Loaded += (_, _) =>
            {
                taskCountListener ??= TasksIslandCount.Listen(UpdateTaskCount);
                UpdateTaskCount();
            };
            Unloaded += (_, _) =>
            {
                taskCountListener?.Dispose();
                taskCountListener = null;
            };
        }
        UpdateBadge();
        Tick();
    }

    private void UpdateTaskCount()
    {
        if (taskCount is null) return;
        var text = taskCountListener is null ? "" : TasksIslandCount.Label;
        taskCount.Text = text;
        taskCount.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        System.Windows.Automation.AutomationProperties.SetName(taskCount, text.Length == 0 ? "" : $"{text} tâches restantes");
    }

    /// <summary>The line at rest: violet at 55 %, full violet when lit; the system text colour under high contrast.</summary>
    private Brush RestingLineBrush =>
        PleyIslandPalette.HighContrast ? SystemColors.WindowTextBrush : PleyIslandPalette.For(PleyIslandPalette.Accent, SystemColors.WindowTextBrush, isLit ? 1 : 0.55);

    public void Refresh() => UpdateBadge();

    private void UpdateBadge()
    {
        if (badgeDot is null) return;
        var current = badge();
        if (current == shownBadge) return;
        shownBadge = current;
        badgeDot.Visibility = current == IslandBadge.None ? Visibility.Collapsed : Visibility.Visible;
        badgeDot.Fill = current == IslandBadge.Attention ? DS.HUD.WarnBrush : DS.HUD.PointerBrush;
        var text = current switch
        {
            IslandBadge.Attention => IslandTexts.Text(IslandTexts.AttentionBadgeKey),
            IslandBadge.Unread => IslandTexts.Text(IslandTexts.UnreadBadgeKey),
            _ => "",
        };
        System.Windows.Automation.AutomationProperties.SetHelpText(this, text);
    }

    /// <summary>Something still moves: the gauge fills or empties, the pill changes length, or the flash runs.</summary>
    public bool IsAnimating =>
        restProgress() > 0 || shownProgress > 0 || Math.Abs(shownLength - TargetLength(0)) > 0.01 || MotionClock.Now < flashUntil;

    private double TargetLength(double progress)
    {
        var baseLength = isLit ? LitLength : RestingLength;
        if (reducesMotion() || progress <= 0) return baseLength;
        return baseLength + (ChargingLength - baseLength) * Math.Min(1, progress * 3);
    }

    /// <summary>Each frame: the gauge follows the rest's progress (it fills linearly, and empties in about 120 ms).</summary>
    public void Tick()
    {
        UpdateBadge();
        if (outer is null || track is null || fill is null) return;
        var target = restProgress();
        // Rising follows the model as it is (already linear in time); falling eases out quickly.
        var wasFull = shownProgress >= 0.999;
        shownProgress = target >= shownProgress ? target : Math.Max(target, shownProgress - 0.14);
        if (shownProgress < 0.001) shownProgress = 0;
        var calm = reducesMotion();
        if (!wasFull && shownProgress >= 0.999 && !calm) flashUntil = MotionClock.Now + FlashSeconds;
        var targetLength = TargetLength(shownProgress);
        shownLength += (targetLength - shownLength) * (calm ? 1 : 0.3);
        if (Math.Abs(shownLength - targetLength) < 0.2) shownLength = targetLength;
        var lineLength = shownLength - LineInset;
        var highContrast = PleyIslandPalette.HighContrast;
        outer.BorderBrush = MotionClock.Now < flashUntil && !highContrast ? PleyIslandPalette.For(PleyIslandPalette.Glow, SystemColors.HighlightBrush) : DS.HUD.EdgeBrush;
        // Charging: the violet line steps back to a faint track the gradient fills.
        track.Background = shownProgress > 0 && !highContrast ? PleyIslandPalette.ProgressTrack : RestingLineBrush;
        if (isVertical)
        {
            outer.Height = shownLength;
            track.Height = lineLength;
            fill.Height = lineLength * shownProgress;
        }
        else
        {
            outer.Width = shownLength;
            track.Width = lineLength;
            fill.Width = lineLength * shownProgress;
        }
        if (badgeDot is not null)
        {
            // Beside the pill (below it for a drawer).
            badgeDot.Margin = isVertical
                ? new Thickness(0, shownLength + 10, 0, 0)
                : new Thickness(shownLength + 14, 2.5, 0, 0);
        }
        // Its right edge 6 DIP left of the pill.
        if (taskCount is not null) taskCount.Margin = new Thickness(0, 0, shownLength + 40, 0);
    }
}

// MARK: - Badge

/// <summary>The voice-state indicator (NotchBuddyBadge), in Pley's vocabulary since 0.13.1: violet level bars while
/// listening, the Éclat's mark with two dots orbiting while thinking, the mark alone otherwise.</summary>
internal sealed class BuddyBadgeView : Grid
{
    private readonly IslandCompanionModel hub;
    private readonly WaveformView waveform = new(PleyIslandPalette.HighContrast ? SystemColors.HighlightColor : PleyIslandPalette.Glow);
    private readonly IslandEclatMark mark;
    private readonly Func<bool> reducesMotion;

    public BuddyBadgeView(IslandCompanionModel hub, Func<bool>? reducesMotion = null)
    {
        this.hub = hub;
        this.reducesMotion = reducesMotion ?? (() => false);
        mark = new IslandEclatMark(12, this.reducesMotion)
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        waveform.HorizontalAlignment = HorizontalAlignment.Center;
        waveform.VerticalAlignment = VerticalAlignment.Center;
        // High contrast and reduced motion: no glow round the bars.
        if (PleyIslandPalette.HighContrast) waveform.Effect = null;
        Children.Add(waveform);
        Children.Add(mark);
        Refresh();
    }

    public void Refresh()
    {
        var isListening = hub.VoiceState == CompanionVoiceState.Listening;
        waveform.Visibility = isListening ? Visibility.Visible : Visibility.Collapsed;
        mark.Visibility = isListening ? Visibility.Collapsed : Visibility.Visible;
        mark.IsThinking = hub.VoiceState == CompanionVoiceState.Processing;
    }

    public void Tick()
    {
        if (waveform.Visibility == Visibility.Visible)
        {
            // Reduced motion: the bars still follow the voice, without the idle sway.
            waveform.AudioPowerLevel = hub.CurrentAudioPowerLevel;
            if (!reducesMotion() || hub.CurrentAudioPowerLevel > 0.01) waveform.Tick();
        }
        mark.Tick();
    }
}

// MARK: - Compact

/// <summary>The busy strip (380 × 37): the indicator on the left, what is happening on the right, a stop sign while
/// speaking, and one caption line under it when there is something to read.</summary>
internal sealed class CompactStatusView : Grid, IIslandContent
{
    private readonly IslandCompanionModel hub;
    private readonly BuddyBadgeView badge;
    private readonly Func<bool> reducesMotion;
    /// <summary>An agent at work: a thin deep-violet line sweeps along the strip's bottom every 1.6 s.</summary>
    private readonly Canvas sweep = new() { Height = 2, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
    private readonly Border sweepLine = new() { Height = 2, CornerRadius = new CornerRadius(1) };
    private readonly TextBlock statusText;
    private readonly Grid stopIcon;
    private readonly TextBlock detailText;
    private readonly Border stopOverlay;

    public CompactStatusView(IslandCompanionModel hub, Func<bool>? reducesMotion = null)
    {
        this.hub = hub;
        this.reducesMotion = reducesMotion ?? (() => false);
        Margin = new Thickness(14, 0, 14, 0);
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(DS.HUD.StripHeight) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var topRow = new DockPanel { LastChildFill = true };
        badge = new BuddyBadgeView(hub, this.reducesMotion) { Width = 20, Height = 18, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(badge, Dock.Left);
        topRow.Children.Add(badge);
        stopIcon = new Grid { Width = 15, Height = 15, Margin = new Thickness(12, 0, 0, 0) };
        stopIcon.Children.Add(new Ellipse { Fill = DS.HUD.TextBrush });
        stopIcon.Children.Add(new Rectangle { Width = 5.5, Height = 5.5, RadiusX = 1, RadiusY = 1, Fill = DS.HUD.IslandBrush });
        DockPanel.SetDock(stopIcon, Dock.Right);
        topRow.Children.Add(stopIcon);
        statusText = Text("", 12, DS.HUD.Text2Brush, trimming: TextTrimming.CharacterEllipsis);
        statusText.HorizontalAlignment = HorizontalAlignment.Right;
        topRow.Children.Add(statusText);
        SetRow(topRow, 0);
        Children.Add(topRow);

        detailText = Text("", 14, DS.HUD.TextBrush, trimming: TextTrimming.CharacterEllipsis);
        detailText.HorizontalAlignment = HorizontalAlignment.Left;
        SetRow(detailText, 1);
        Children.Add(detailText);

        // Only while speaking, or while a question is on its way (the pause before sending, or a
        // guide's first step being looked up: it stops it, as esc does), so a click on the busy
        // strip otherwise still opens the panel.
        stopOverlay = Clickable(new Grid(), () =>
        {
            if (hub.IsSpeaking) hub.StopSpeakingCommand.Execute(null);
            else hub.StopAskCommand.Execute(null);
        }, IslandTexts.StopSpeakingToolTip);
        SetRowSpan(stopOverlay, 3);
        stopOverlay.Margin = new Thickness(-14, 0, -14, 0);
        Children.Add(stopOverlay);
        sweepLine.Background = PleyIslandPalette.For(PleyIslandPalette.ProgressDeep, SystemColors.HighlightBrush);
        sweep.Children.Add(sweepLine);
        SetRowSpan(sweep, 3);
        sweep.Margin = new Thickness(0, 0, 0, 1);
        Children.Add(sweep);
        Refresh();
    }

    public void Refresh()
    {
        badge.Refresh();
        statusText.Text = hub.CompactStatusText;
        var canStop = hub.IsSpeaking || hub.IsQuestionOnItsWay;
        stopIcon.Visibility = canStop ? Visibility.Visible : Visibility.Collapsed;
        stopOverlay.Visibility = canStop ? Visibility.Visible : Visibility.Collapsed;
        stopOverlay.ToolTip = hub.IsSpeaking ? IslandTexts.StopSpeakingToolTip : IslandTexts.StopAskToolTip;
        var detailLine = hub.DetailLine;
        detailText.Text = detailLine ?? "";
        detailText.Visibility = detailLine is null ? Visibility.Collapsed : Visibility.Visible;
        sweep.Visibility = hub.AgentActivityText is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Tick()
    {
        badge.Tick();
        if (sweep.Visibility != Visibility.Visible || sweep.ActualWidth <= 0) return;
        sweepLine.Width = sweep.ActualWidth * 0.28;
        // Reduced motion: the line stays still in the middle.
        var phase = reducesMotion() ? 0.5 : MotionClock.Now / 1.6 % 1;
        Canvas.SetLeft(sweepLine, -sweepLine.Width + phase * (sweep.ActualWidth + sweepLine.Width));
    }
}

/// <summary>The caption strip (the goodbye): the badge with the text typing out.</summary>
internal sealed class CaptionStripView : DockPanel, IIslandContent
{
    private readonly IslandCompanionModel hub;
    private readonly IslandModel model;
    private readonly BuddyBadgeView badge;
    private readonly TextBlock captionText;

    public CaptionStripView(IslandCompanionModel hub, IslandModel model)
    {
        this.hub = hub;
        this.model = model;
        Margin = new Thickness(14, 10, 14, 10);
        LastChildFill = true;
        badge = new BuddyBadgeView(hub) { Width = 20, Height = 20, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        SetDock(badge, Dock.Left);
        Children.Add(badge);
        captionText = Text("", 13, DS.HUD.TextBrush, wrapping: TextWrapping.Wrap, trimming: TextTrimming.CharacterEllipsis);
        captionText.VerticalAlignment = VerticalAlignment.Top;
        captionText.MaxHeight = 13 * 1.34 * 3;
        Children.Add(captionText);
        Refresh();
    }

    public void Refresh()
    {
        badge.Refresh();
        captionText.Text = model.CaptionText ?? "";
    }

    public void Tick() => badge.Tick();
}

// MARK: - Composer

/// <summary>The text composer (Ctrl tapped twice): one line, ↵ sends, esc closes. The request goes wherever a spoken one
/// would.</summary>
internal sealed class ComposerView : DockPanel, IIslandContent
{
    private readonly IslandCompanionModel hub;
    private readonly TextBox field;
    private readonly TextBlock placeholder;
    private readonly TextBlock hint;

    public ComposerView(IslandCompanionModel hub)
    {
        this.hub = hub;
        Margin = new Thickness(18, 0, 18, 0);
        LastChildFill = true;
        // SF Symbols' text.cursor: an I-beam (Segoe Fluent Icons has none).
        var cursorGlyph = new Path
        {
            Data = Geometry.Parse("M 1,0.8 Q 4.5,0.8 4.5,3.2 Q 4.5,0.8 8,0.8 M 4.5,3.2 L 4.5,9.8 M 1,12.2 Q 4.5,12.2 4.5,9.8 Q 4.5,12.2 8,12.2"),
            Stroke = DS.HUD.PointerBrush,
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 9,
            Height = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 10, 0),
        };
        SetDock(cursorGlyph, Dock.Left);
        Children.Add(cursorGlyph);

        hint = Text(IslandTexts.ComposerEscapeHint, 9.5, DS.HUD.Text2Brush, FontWeights.Medium, DS.Fonts.Mono);
        var hintBadge = new Border
        {
            Background = DS.HUD.SurfaceRaisedBrush,
            BorderBrush = DS.HUD.EdgeBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 2, 5, 2),
            Child = hint,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
        };
        SetDock(hintBadge, Dock.Right);
        Children.Add(hintBadge);

        var fieldHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        placeholder = Text(IslandTexts.ComposerPlaceholder, 13, DS.HUD.Text3Brush);
        placeholder.Margin = new Thickness(2, 0, 0, 0);
        field = MakeField(13);
        field.TextChanged += (_, _) => Refresh();
        field.PreviewKeyDown += (_, eventArgs) =>
        {
            if (eventArgs.Key == Key.Enter)
            {
                eventArgs.Handled = true;
                var text = field.Text;
                hub.SubmitComposerCommand.Execute(text);
            }
            else if (eventArgs.Key == Key.Escape)
            {
                eventArgs.Handled = true;
                hub.CloseTextComposer();
            }
        };
        fieldHost.Children.Add(placeholder);
        fieldHost.Children.Add(field);
        Children.Add(fieldHost);
        Refresh();
    }

    /// <summary>A borderless one-line field in the island's light type, a violet caret and selection.</summary>
    public static TextBox MakeField(double fontSize) => new()
    {
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        Foreground = DS.HUD.TextBrush,
        CaretBrush = DS.HUD.PointerBrush,
        SelectionBrush = DS.HUD.PointerBrush,
        FontFamily = DS.Fonts.Ui,
        FontSize = fontSize,
        VerticalAlignment = VerticalAlignment.Center,
        Padding = new Thickness(0),
        FocusVisualStyle = null,
    };

    public void FocusField()
    {
        field.Text = "";
        field.Focus();
        Keyboard.Focus(field);
    }

    public void Refresh()
    {
        placeholder.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        hint.Text = field.Text.Length == 0 ? IslandTexts.ComposerEscapeHint : IslandTexts.ComposerSendHint;
    }

    public void Tick() { }
}

// MARK: - Cards

/// <summary>The "!" disc behind a permission card's mark, or a tour symbol (56) / app icon tile (40).</summary>
internal static class CardArt
{
    public static Grid Disc(double size, UIElement content)
    {
        var grid = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(new Ellipse { Fill = DS.HUD.PointerTintBrush });
        grid.Children.Add(content);
        return grid;
    }
}

/// <summary>The permission card: the orange "!" disc, the headline and one line of copy with the progress dashes under
/// them, grant / later on the right, and the gear top-right (PermissionPromptView).</summary>
internal sealed class PermissionCardView : Grid, IIslandContent
{
    public PermissionCardView(IslandCompanionModel hub, PermissionPrompt prompt, double topInset)
    {
        Margin = new Thickness(DS.HUD.BodySidePadding, topInset + 12, DS.HUD.BodySidePadding, 16);
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        VerticalAlignment = VerticalAlignment.Top;

        var bang = Text("!", 15, DS.HUD.PointerBrush, FontWeights.Bold);
        bang.HorizontalAlignment = HorizontalAlignment.Center;
        var disc = CardArt.Disc(DS.HUD.TileSize, bang);
        disc.Margin = new Thickness(0, 0, 14, 0);
        SetColumn(disc, 0);
        Children.Add(disc);

        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(Text(prompt.Headline, 15, DS.HUD.TextBrush, FontWeights.SemiBold, DS.Fonts.Display, TextTrimming.CharacterEllipsis));
        var detail = Text(prompt.Detail, 12, DS.HUD.Text2Brush, wrapping: TextWrapping.Wrap);
        detail.Margin = new Thickness(0, 2, 0, 0);
        detail.LineHeight = 16;
        copy.Children.Add(detail);
        var dashes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var step in PermissionSteps.Relevant(prompt.Status))
        {
            var fill = prompt.Status.IsGranted(step) ? DS.HUD.LiveBrush : step == prompt.Step ? DS.HUD.PointerBrush : DS.HUD.SurfaceRaisedBrush;
            dashes.Children.Add(Dash(16, fill));
        }
        System.Windows.Automation.AutomationProperties.SetName(dashes, prompt.ProgressLabel);
        copy.Children.Add(dashes);
        SetColumn(copy, 1);
        Children.Add(copy);

        var buttons = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        buttons.Children.Add(PrimaryButton(prompt.ButtonTitle, () => hub.GrantPermissionCommand.Execute(null)));
        var later = QuietButton(IslandTexts.Text(IslandTexts.PermissionLaterKey), () => hub.PermissionLaterCommand.Execute(null), IslandTexts.PermissionLaterToolTip);
        later.Margin = new Thickness(0, 6, 0, 0);
        buttons.Children.Add(later);
        SetColumn(buttons, 2);
        Children.Add(buttons);

        // Settings, while nothing else on the island works.
        var gear = Clickable(Glyph(Icons.Settings, 10, DS.HUD.Text3Brush), () => hub.OpenPermissionSettingsCommand.Execute(null), IslandTexts.SettingsToolTip);
        gear.Width = DS.HUD.MinimumHitSize;
        gear.Height = DS.HUD.MinimumHitSize;
        gear.HorizontalAlignment = HorizontalAlignment.Right;
        gear.VerticalAlignment = VerticalAlignment.Top;
        gear.Margin = new Thickness(0, -16, -12, 0);
        SetColumn(gear, 2);
        Children.Add(gear);
    }

    public void Refresh() { }
    public void Tick() { }
}

/// <summary>The connect card: the 40 app icon with the question and one line of what it means, the example prompts as
/// whole chips, then "never for &lt;app&gt;" on the left and not now / connect on the right (AppConnectPromptView).</summary>
internal sealed class ConnectCardView : StackPanel, IIslandContent
{
    public ConnectCardView(IslandCompanionModel hub, AppConnectPrompt prompt, double topInset, double cardWidth)
    {
        Margin = new Thickness(DS.HUD.BodySidePadding, topInset + 12, DS.HUD.BodySidePadding, 16);
        VerticalAlignment = VerticalAlignment.Top;

        var header = new DockPanel { LastChildFill = true };
        var icon = AppIcon(prompt.FrontProcessPath);
        icon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        header.Children.Add(icon);
        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(Text(prompt.Headline, 15, DS.HUD.TextBrush, FontWeights.SemiBold, DS.Fonts.Display, TextTrimming.CharacterEllipsis));
        var detail = Text(prompt.Detail, 12, DS.HUD.Text2Brush, trimming: TextTrimming.CharacterEllipsis);
        detail.Margin = new Thickness(0, 2, 0, 0);
        copy.Children.Add(detail);
        header.Children.Add(copy);
        Children.Add(header);

        if (prompt.ExamplePrompts.Count > 0)
        {
            // As many whole chips as fit on one line (WholeItemsRowLayout): a chip is never cut in half.
            var chips = new StackPanel { Orientation = Orientation.Horizontal, Height = 26, Margin = new Thickness(0, 12, 0, 0), ClipToBounds = true };
            var available = cardWidth - DS.HUD.BodySidePadding * 2;
            var used = 0.0;
            foreach (var example in prompt.ExamplePrompts.Take(4))
            {
                var chip = new Border
                {
                    Background = DS.HUD.BandControlBrush,
                    BorderBrush = DS.HUD.EdgeBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(9, 5, 9, 5),
                    Child = Text($"« {example} »", 12, DS.HUD.ChipTextBrush),
                    Margin = new Thickness(0, 0, 6, 0),
                };
                chip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (used + chip.DesiredSize.Width - 6 > available + 0.5) break;
                used += chip.DesiredSize.Width;
                chips.Children.Add(chip);
            }
            Children.Add(chips);
        }

        var buttons = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
        if (prompt.Stage == AppConnectPromptStage.Ask)
        {
            var never = Clickable(Text(prompt.NeverTitle, 13, DS.HUD.Text2Brush), () => hub.AnswerConnectCommand.Execute(AppConnectAnswer.No), prompt.NeverToolTip);
            never.Height = 30;
            never.Padding = new Thickness(10, 0, 10, 0);
            DockPanel.SetDock(never, Dock.Left);
            buttons.Children.Add(never);
            var connect = AnswerButton(IslandTexts.Text(IslandTexts.ConnectKey), isPrimary: true, () => hub.AnswerConnectCommand.Execute(AppConnectAnswer.Yes));
            DockPanel.SetDock(connect, Dock.Right);
            buttons.Children.Add(connect);
            var notNow = AnswerButton(IslandTexts.Text(IslandTexts.NotNowKey), isPrimary: false, () => hub.AnswerConnectCommand.Execute(AppConnectAnswer.NotNow));
            notNow.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(notNow, Dock.Right);
            buttons.Children.Add(notNow);
        }
        else
        {
            var openSettings = AnswerButton(IslandTexts.Text(IslandTexts.OpenShellJsonKey), isPrimary: true, () => hub.AnswerConnectCommand.Execute(AppConnectAnswer.OpenSettings));
            DockPanel.SetDock(openSettings, Dock.Right);
            buttons.Children.Add(openSettings);
            var ok = AnswerButton(IslandTexts.Text(IslandTexts.OkKey), isPrimary: false, () => hub.AnswerConnectCommand.Execute(AppConnectAnswer.DismissNotice));
            ok.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(ok, Dock.Right);
            buttons.Children.Add(ok);
        }
        Children.Add(buttons);
    }

    private static Border AnswerButton(string title, bool isPrimary, Action onClick)
    {
        var label = Text(title, 13, isPrimary ? DS.HUD.OnAccentBrush : DS.HUD.TextBrush, isPrimary ? FontWeights.SemiBold : FontWeights.Normal);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var button = Clickable(label, onClick, background: isPrimary ? DS.HUD.PointerBrush : DS.HUD.SurfaceRaisedBrush, cornerRadius: new CornerRadius(9));
        if (!isPrimary)
        {
            button.BorderBrush = DS.HUD.EdgeBrush;
            button.BorderThickness = new Thickness(1);
        }
        button.Height = 30;
        button.Padding = new Thickness(14, 0, 14, 0);
        return button;
    }

    /// <summary>The front app's icon, else a globe on a raised tile.</summary>
    private static FrameworkElement AppIcon(string? processPath)
    {
        var size = DS.HUD.TileSize;
        if (processPath is not null && System.IO.File.Exists(processPath))
        {
            try
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(processPath);
                if (icon is not null)
                {
                    var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                    return new Image { Source = source, Width = size, Height = size };
                }
            }
            catch (Exception exception) when (exception is ArgumentException or System.ComponentModel.Win32Exception)
            {
            }
        }
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(DS.HUD.TileRadius),
            Background = DS.HUD.SurfaceRaisedSoftBrush,
            Child = Glyph(Icons.Globe, 18, DS.HUD.Text2Brush),
        };
    }

    public void Refresh() { }
    public void Tick() { }
}

/// <summary>The step's keys as keycaps, pressed down together and held, then let go, over and over (TourKeycaps).</summary>
internal sealed class TourKeycapsView : StackPanel
{
    private readonly List<(Border Face, Border Edge, TextBlock Label, TranslateTransform Offset)> keycaps = new();

    public TourKeycapsView(IReadOnlyList<string> keys)
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        foreach (var key in keys)
        {
            var label = Text(key, key.Length > 3 ? 13 : 15, DS.HUD.TextBrush, FontWeights.SemiBold);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var width = keys.Count > 1 ? 36 : 48;
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            width = Math.Max(width, (int)Math.Ceiling(label.DesiredSize.Width) + 14);
            var face = new Border
            {
                Width = width,
                Height = 36,
                CornerRadius = new CornerRadius(8),
                Background = DS.HUD.SurfaceRaisedBrush,
                BorderBrush = DS.HUD.EdgeBrush,
                BorderThickness = new Thickness(1),
                Child = label,
            };
            // The hard shadow under the key that the press closes (shadow radius 0, y (1 − press) · 3).
            var edge = new Border { Width = width, Height = 36, CornerRadius = new CornerRadius(8), Background = PleyIslandPalette.For(PleyIslandPalette.Shadow, SystemColors.WindowTextBrush, 0.5) };
            var offset = new TranslateTransform();
            var holder = new Grid { Width = width, Height = 42, Margin = new Thickness(0, 0, 5, 0), RenderTransform = offset };
            edge.VerticalAlignment = VerticalAlignment.Top;
            face.VerticalAlignment = VerticalAlignment.Top;
            holder.Children.Add(edge);
            holder.Children.Add(face);
            Children.Add(holder);
            keycaps.Add((face, edge, label, offset));
        }
    }

    public void Tick()
    {
        var press = FirstRunTourCards.PressAmount(MotionClock.Now);
        foreach (var (face, edge, label, offset) in keycaps)
        {
            var isDown = press > 0.5;
            face.Background = isDown ? DS.HUD.PointerBrush : DS.HUD.SurfaceRaisedBrush;
            label.Foreground = isDown ? DS.HUD.OnAccentBrush : DS.HUD.TextBrush;
            edge.Margin = new Thickness(0, (1 - press) * 3, 0, 0);
            offset.Y = press * 3;
        }
    }
}

/// <summary>A tour card: the illustration (animated keycaps or a symbol on the tinted disc), the title and copy, the
/// field / status / microphone lines, the progress dashes, and the buttons (FirstRunTourCardView).</summary>
internal sealed class TourCardView : Grid, IIslandContent
{
    private readonly IslandCompanionModel hub;
    private readonly TourKeycapsView? keycaps;
    private readonly TextBox? field;

    public TourCardView(IslandCompanionModel hub, FirstRunTourCard card, double topInset)
    {
        this.hub = hub;
        Margin = new Thickness(DS.HUD.BodySidePadding, topInset + 12, DS.HUD.BodySidePadding, 14);
        // The Mac's card is sized for three lines of copy in SF; Segoe wraps the same words in fewer lines, so the
        // content is centred in the card instead of leaving the room empty at the bottom.
        VerticalAlignment = VerticalAlignment.Center;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        FrameworkElement illustration;
        if (card.Keys.Count > 0)
        {
            keycaps = new TourKeycapsView(card.Keys);
            illustration = keycaps;
        }
        else
        {
            illustration = CardArt.Disc(56, Glyph(Icons.ForTourSymbol(card.Symbol), 24, DS.HUD.PointerBrush));
            illustration.HorizontalAlignment = HorizontalAlignment.Center;
        }
        var illustrationHost = new Grid { Width = 84, Height = 56, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        illustrationHost.Children.Add(illustration);
        SetColumn(illustrationHost, 0);
        Children.Add(illustrationHost);
        ColumnDefinitions[0].Width = new GridLength(84 + 14);

        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(Text(card.Title, 15, DS.HUD.TextBrush, FontWeights.SemiBold, DS.Fonts.Display, TextTrimming.CharacterEllipsis));
        var detail = Text(card.Detail, 12, DS.HUD.Text2Brush, wrapping: TextWrapping.Wrap, trimming: TextTrimming.CharacterEllipsis);
        detail.Margin = new Thickness(0, 3, 0, 0);
        detail.LineHeight = 16;
        detail.MaxHeight = 16 * 3 + 1;
        copy.Children.Add(detail);
        if (card.Field is { } fieldKind)
        {
            var fieldHost = new Grid();
            var placeholder = Text(fieldKind == FirstRunTourFieldKind.Email ? "vous@exemple.fr" : "code à 6 chiffres", 13, DS.HUD.Text3Brush);
            field = ComposerView.MakeField(13);
            field.Text = hub.TourFieldText;
            placeholder.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            field.TextChanged += (_, _) =>
            {
                hub.TourFieldText = field.Text;
                placeholder.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            };
            field.PreviewKeyDown += (_, eventArgs) =>
            {
                if (eventArgs.Key != Key.Enter) return;
                eventArgs.Handled = true;
                hub.SubmitTourFieldCommand.Execute(null);
            };
            fieldHost.Children.Add(placeholder);
            fieldHost.Children.Add(field);
            copy.Children.Add(new Border
            {
                Background = DS.HUD.SurfaceRaisedBrush,
                BorderBrush = DS.HUD.EdgeBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 4, 10, 4),
                Height = 30,
                Margin = new Thickness(0, 4, 0, 0),
                Child = fieldHost,
            });
        }
        if (card.Status is { } status)
        {
            var statusLine = Text(status, 12, card.StatusIsGood ? DS.HUD.GoodBrush : DS.HUD.WarnBrush, FontWeights.Medium, wrapping: TextWrapping.Wrap);
            statusLine.Margin = new Thickness(0, 2, 0, 0);
            statusLine.MaxHeight = 34;
            copy.Children.Add(statusLine);
        }
        if (card.MicrophoneName is { } microphoneName)
        {
            var weight = card.MicrophoneNeedsAttention ? FontWeights.SemiBold : FontWeights.Normal;
            var brush = card.MicrophoneNeedsAttention ? DS.HUD.TextBrush : DS.HUD.Text3Brush;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            var micGlyph = Glyph(Icons.Microphone, 10, brush);
            micGlyph.Margin = new Thickness(0, 0, 4, 0);
            line.Children.Add(micGlyph);
            var name = Text(IslandTexts.MicrophoneLine(microphoneName), 12, brush, weight, trimming: TextTrimming.CharacterEllipsis);
            name.MaxWidth = 230;
            line.Children.Add(name);
            var change = Text(IslandTexts.Text(IslandTexts.ChangeKey), 12, brush, weight);
            change.TextDecorations = TextDecorations.Underline;
            line.Children.Add(change);
            var button = Clickable(line, () => hub.TourChangeMicrophoneCommand.Execute(null));
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 2, 0, 0);
            copy.Children.Add(button);
        }
        if (card.PracticeIndex is { } practiceIndex)
        {
            var dashes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            for (var index = 0; index < 3; index++) dashes.Children.Add(Dash(18, index <= practiceIndex ? DS.HUD.PointerBrush : DS.HUD.SurfaceRaisedBrush));
            copy.Children.Add(dashes);
        }
        SetColumn(copy, 1);
        Children.Add(copy);

        var buttons = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        if (card.PrimaryTitle is { } primaryTitle)
        {
            var primary = PrimaryButton(primaryTitle, () => hub.TourPrimaryCommand.Execute(null));
            primary.Margin = new Thickness(0, 0, 0, 6);
            buttons.Children.Add(primary);
        }
        buttons.Children.Add(QuietButton(card.SecondaryTitle, () => hub.TourSecondaryCommand.Execute(null)));
        SetColumn(buttons, 2);
        Children.Add(buttons);
    }

    public void FocusField()
    {
        if (field is null) return;
        field.Focus();
        Keyboard.Focus(field);
    }

    public void Refresh() { }

    public void Tick() => keycaps?.Tick();
}

// MARK: - Full panel

/// <summary>The open island, one short panel: the band (the pointer's status; the voice pill, Settings, quit) over one
/// row ((i), the four shortcuts or what the dictation engine is missing). A side drawer stacks them.</summary>
internal sealed class FullPanelView : Grid, IIslandContent
{
    private readonly IslandCompanionModel hub;
    private readonly IslandModel model;
    private readonly IslandEclatMark statusMark = new(12);
    /// <summary>A small violet dot beside the mark while the panel is pinned open (clicked): it stays until a click elsewhere.</summary>
    private readonly Ellipse pinDot = new() { Width = 5, Height = 5, Margin = new Thickness(0, 0, 6, 0), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>A closed eye beside the status while Pley does not look at the screen (screen privacy, 0.13.2).</summary>
    private readonly TextBlock screenPausedEye = IslandUi.Glyph(Icons.HidePointer, 11, DS.HUD.Text2Brush);
    private readonly TextBlock statusText;
    private readonly Grid voicePillHost = new();

    private readonly ContentControl shortcutsOrWarning = new() { Focusable = false };

    public FullPanelView(IslandCompanionModel hub, IslandModel model)
    {
        this.hub = hub;
        this.model = model;
        var layout = model.Layout;
        var isSideDrawer = model.Placement.IsSideDrawer();
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(layout.BandRowHeight) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // The band.
        var band = new DockPanel { LastChildFill = true, Margin = new Thickness(16, 6, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(voicePillHost);
        // One round button per tool that is on (shelf, clipboard, notes, timer).
        controls.Children.Add(IslandComponentViews.ToolButtons(model));
        // Mission G : « Personnaliser votre expérience », seulement quand une suggestion attend (Paramètres › Général).
        if (Setup.SetupIslandButton.Make(() => { model.Dismiss(); hub.OpenSettingsCommand.Execute(IslandSettingsDestination.General); }) is { } setup)
            controls.Children.Add(setup);
        // Settings and quit are round buttons that light up under the pointer, like the tools (IslandIconButtonStyle).
        var gear = new IslandIconButton(Icons.Settings, 12, IslandTexts.SettingsToolTip, () =>
        {
            model.Dismiss();
            hub.OpenSettingsCommand.Execute(IslandSettingsDestination.General);
        });
        gear.Margin = new Thickness(6, 0, 0, 0);
        controls.Children.Add(gear);
        // Quick action: hide the pointer, or bring it back.
        var eye = new IslandIconButton(hub.IsClickyCursorEnabled ? Icons.HidePointer : Icons.ShowPointer, 12,
            IslandTexts.Text(hub.IsClickyCursorEnabled ? IslandTexts.HidePointerKey : IslandTexts.ShowPointerKey), () =>
            {
                model.Dismiss();
                hub.TogglePointerCommand.Execute(null);
            });
        eye.Margin = new Thickness(6, 0, 0, 0);
        controls.Children.Add(eye);
        // Quick action: mark part of the screen, then ask about it.
        var markKeys = MarkerShortcuts.Wanted(OpenClicky.Core.Configuration.OpenClickyConfiguration.Settings.MarkerShortcut,
            OpenClicky.Core.Plugins.DrawStage.DrawStageLesson.IsEnabled(OpenClicky.Core.Configuration.Preferences.Shared, OpenClicky.Core.Plugins.Teacher.TeacherPlugin.IsEnabled));
        var marker = new IslandIconButton(Icons.Marker, 12,
            IslandTexts.Text(IslandTexts.MarkAreaKey) + (markKeys is { } keys ? $" ({MarkerShortcuts.Title(keys)})" : ""), () =>
        {
            model.Dismiss();
            hub.MarkAreaCommand.Execute(null);
        });
        marker.Margin = new Thickness(6, 0, 0, 0);
        controls.Children.Add(marker);
        var power = new IslandIconButton(Icons.Power, 11, IslandTexts.QuitToolTip, () => hub.QuitCommand.Execute(null));
        power.Margin = new Thickness(6, 0, 0, 0);
        controls.Children.Add(power);
        DockPanel.SetDock(controls, Dock.Right);
        band.Children.Add(controls);
        var markHolder = new Grid { Width = 14, Height = 14, Margin = new Thickness(0, 0, 8, 0) };
        statusMark.HorizontalAlignment = HorizontalAlignment.Center;
        statusMark.VerticalAlignment = VerticalAlignment.Center;
        markHolder.Children.Add(statusMark);
        pinDot.Fill = DS.HUD.PointerBrush;
        pinDot.ToolTip = IslandTexts.Text(IslandTexts.PinnedKey);
        System.Windows.Automation.AutomationProperties.SetName(pinDot, IslandTexts.Text(IslandTexts.PinnedKey));
        statusText = Text("", 12, DS.HUD.Text2Brush, trimming: TextTrimming.CharacterEllipsis);
        var status = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        status.Children.Add(pinDot);
        status.Children.Add(markHolder);
        screenPausedEye.Margin = new Thickness(0, 0, 6, 0);
        screenPausedEye.VerticalAlignment = VerticalAlignment.Center;
        screenPausedEye.ToolTip = IslandTexts.Text(IslandTexts.ScreenPausedKey);
        System.Windows.Automation.AutomationProperties.SetName(screenPausedEye, IslandTexts.Text(IslandTexts.ScreenPausedKey));
        screenPausedEye.Visibility = model.IsScreenPaused ? Visibility.Visible : Visibility.Collapsed;
        status.Children.Add(screenPausedEye);
        status.Children.Add(statusText);
        band.Children.Add(status);
        SetRow(band, 0);
        Children.Add(band);

        // The body.

        var info = Text("i", 17, DS.HUD.TextBrush, family: DS.Fonts.Serif);
        info.FontStyle = FontStyles.Italic;
        info.HorizontalAlignment = HorizontalAlignment.Center;
        var infoButton = Clickable(info, () =>
        {
            model.Close();
            hub.ExplainCommand.Execute(null);
        }, IslandTexts.InfoToolTip, DS.HUD.SurfaceRaisedSoftBrush, new CornerRadius(DS.HUD.TileRadius));
        infoButton.Width = 30;
        infoButton.Height = 30;

        FrameworkElement body;
        if (isSideDrawer)
        {
            var stack = new StackPanel();
            infoButton.HorizontalAlignment = HorizontalAlignment.Left;
            stack.Children.Add(infoButton);
            shortcutsOrWarning.Margin = new Thickness(0, 10, 0, 0);
            stack.Children.Add(shortcutsOrWarning);
            body = stack;
        }
        else
        {
            var row = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Top };

            infoButton.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(infoButton, Dock.Left);
            row.Children.Add(infoButton);
            row.Children.Add(shortcutsOrWarning);
            body = row;
        }
        body.Margin = new Thickness(DS.HUD.BodySidePadding, isSideDrawer ? 6 : 2, DS.HUD.BodySidePadding, 0);
        // The slot: the shortcuts row above, or the component the island picked (a plugin) in its place.
        if (IslandComponentViews.Make(model.ActiveComponent, hub, model) is { } componentView)
        {
            slotContent = componentView as IIslandContent;
            body = componentView;
            // Home's row sits a little further in, with a breath of air above its tiles.
            body.Margin = componentView is IslandHomeView
                ? new Thickness(IslandDash.SidePadding, IslandHomeLayout.RowTopPadding, IslandDash.SidePadding, 0)
                : new Thickness(DS.HUD.BodySidePadding, 0, DS.HUD.BodySidePadding, 6);
        }
        SetRow(body, 1);
        Children.Add(body);
        // More than one component to show: the capsule takes the status line's place in the band.
        if (model.ShowsCapsule)
        {
            status.Children.Remove(statusText);
            status.Children.Add(IslandComponentViews.Capsule(model));
        }
        Refresh();
    }

    /// <summary>The component in the slot when it is not the shortcuts row.</summary>
    private readonly IIslandContent? slotContent;

    public void Refresh()
    {
        statusText.Text = hub.PointerStatusText;
        voicePillHost.Children.Clear();
        voicePillHost.Children.Add(VoicePill());
        shortcutsOrWarning.Content = hub.EngineWarning is { } warning ? EngineWarningView(warning) : ShortcutGrid();
        slotContent?.Refresh();
    }

    /// <summary>Where dictated words go: a green microphone while the engine can run, an orange "!" when it can't.</summary>
    private Border VoicePill()
    {
        var isBlocked = hub.EngineBlockedPillLabel is not null;
        var glyph = isBlocked ? Text("!", 11, DS.HUD.OnAccentBrush, FontWeights.Bold) : Glyph(Icons.Microphone, 10, DS.HUD.LiveBrush);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        // Blocked: amber (an action is needed), no longer the inherited red.
        var pill = Clickable(glyph, () => hub.OpenEngineSetupCommand.Execute(null), hub.VoicePillToolTip,
            isBlocked ? DS.HUD.WarnBrush : DS.HUD.BandControlBrush, new CornerRadius(DS.HUD.PillHeight / 2));
        pill.MinWidth = DS.HUD.PillHeight;
        pill.Height = DS.HUD.PillHeight;
        if (!isBlocked)
        {
            pill.BorderBrush = DS.HUD.EdgeBrush;
            pill.BorderThickness = new Thickness(1);
        }
        System.Windows.Automation.AutomationProperties.SetName(pill, hub.EngineBlockedPillLabel ?? IslandTexts.VoicePillName(hub.DictationEngineName));
        return pill;
    }

    /// <summary>The four shortcuts as a 2 × 2 grid with no heading (NotchShortcutGrid); auto-sized columns 12 apart.</summary>
    private Grid ShortcutGrid()
    {
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        // The left column takes what talk / dictate need, the right one the rest: "R Ctrl" + "Ctrl" make "mains libres" the
        // widest cell, where the Mac's single-glyph keys left two equal columns room enough.
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
        var shortcuts = hub.ShortcutGrid;
        for (var index = 0; index < shortcuts.Count; index++)
        {
            var cell = ShortcutCell(shortcuts[index]);
            SetRow(cell, index / 2 * 2);
            SetColumn(cell, index % 2 * 2);
            grid.Children.Add(cell);
        }
        return grid;
    }

    private static DockPanel ShortcutCell(IslandShortcut shortcut)
    {
        var cell = new DockPanel { LastChildFill = false, Height = 14 };
        var title = Text(shortcut.Title, 12, DS.HUD.TextBrush);
        DockPanel.SetDock(title, Dock.Left);
        cell.Children.Add(title);
        if (shortcut.IsLive)
        {
            var dot = new Ellipse { Width = 6, Height = 6, Fill = DS.HUD.LiveBrush, Margin = new Thickness(4, 0, 0, 0), ToolTip = IslandTexts.Text(IslandTexts.HandsFreeOnKey) };
            DockPanel.SetDock(dot, Dock.Left);
            cell.Children.Add(dot);
        }
        var keys = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 0) };
        foreach (var key in shortcut.Keys)
        {
            var keycap = Keycap(key, isSmall: true);
            keycap.Margin = new Thickness(0, 0, 3, 0);
            keys.Children.Add(keycap);
        }
        keys.Children.Add(Text(shortcut.Gesture, 10, DS.HUD.Text3Brush, family: DS.Fonts.Mono));
        DockPanel.SetDock(keys, Dock.Right);
        cell.Children.Add(keys);
        System.Windows.Automation.AutomationProperties.SetName(cell, $"{shortcut.Title}: {string.Join(" + ", shortcut.Keys)} {shortcut.Gesture}");
        return cell;
    }

    /// <summary>Fits the body's one row: the message in two lines at most, the way to fix it beside it.</summary>
    private FrameworkElement EngineWarningView(IslandEngineWarning warning)
    {
        var row = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
        var label = Text(warning.ButtonTitle, 12, DS.HUD.TextBrush, FontWeights.Medium);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var button = Clickable(label, () => hub.OpenEngineSetupCommand.Execute(null), background: DS.HUD.SurfaceRaisedBrush, cornerRadius: new CornerRadius(8));
        button.Height = 26;
        button.Padding = new Thickness(10, 0, 10, 0);
        button.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        var message = Text(warning.Message, 11, DS.HUD.Text2Brush, wrapping: TextWrapping.Wrap, trimming: TextTrimming.CharacterEllipsis);
        message.MaxHeight = 30;
        message.ToolTip = warning.Message;
        row.Children.Add(message);
        System.Windows.Automation.AutomationProperties.SetName(row, warning.Heading);
        return row;
    }

    public void Tick()
    {
        pinDot.Visibility = model.IsPinnedOpen ? Visibility.Visible : Visibility.Collapsed;
        screenPausedEye.Visibility = model.IsScreenPaused ? Visibility.Visible : Visibility.Collapsed;
        statusMark.Tick();
        slotContent?.Tick();
    }
}
