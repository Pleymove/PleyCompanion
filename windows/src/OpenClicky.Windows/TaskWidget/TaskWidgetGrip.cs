// The small handle of a passive tasks widget: while clicks go through the widget to the app behind it, this round button
// stays clickable on its top corner. A click makes the widget interactive (it goes back to passive by itself once the
// pointer has stayed away for 2 s, TaskWidgetPassive), a second click makes it passive at once. Non-activating, like
// the widget: it never takes the keyboard.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OpenClicky.Windows.Overlay;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.TaskWidget;

internal sealed class TaskWidgetGrip : Window
{
    public const double Size = 22;

    private readonly Border disc;
    private readonly TextBlock glyph;
    private bool awake;

    public TaskWidgetGrip(Action onClick)
    {
        Title = "Poignée du widget des tâches";
        FloatingWindowSupport.Configure(this, clickThrough: false, noActivate: true);
        TaskWindowActivation.RefuseMouseActivation(this, () => false);
        Width = Size;
        Height = Size;
        glyph = TaskUi.Glyph("", 10, DS.HUD.Text2Brush);
        disc = new Border
        {
            Width = Size,
            Height = Size,
            CornerRadius = new CornerRadius(Size / 2),
            Background = DS.HUD.SurfaceRaisedBrush,
            BorderBrush = DS.HUD.EdgeBrush,
            BorderThickness = new Thickness(1),
            Child = glyph,
            Cursor = Cursors.Hand,
            Opacity = 0.6,
        };
        disc.MouseEnter += (_, _) => disc.Opacity = 1;
        disc.MouseLeave += (_, _) => disc.Opacity = awake ? 1 : 0.6;
        disc.MouseLeftButtonDown += (_, eventArgs) => eventArgs.Handled = true;
        disc.MouseLeftButtonUp += (_, eventArgs) =>
        {
            eventArgs.Handled = true;
            onClick();
        };
        Content = disc;
        SetAwake(false);
    }

    /// <summary>Awake: the widget takes clicks for now (an open lock); asleep: clicks go through (a closed lock).</summary>
    public void SetAwake(bool isAwake)
    {
        awake = isAwake;
        glyph.Text = isAwake ? "" : "";
        glyph.Foreground = isAwake ? DS.HUD.PointerBrush : DS.HUD.Text2Brush;
        disc.Opacity = isAwake || disc.IsMouseOver ? 1 : 0.6;
        var label = isAwake ? "Revenir au mode passif" : "Utiliser le widget (les clics traversent le widget en mode passif)";
        disc.ToolTip = label;
        AutomationProperties.SetName(disc, label);
    }

    /// <summary>The disc (Windows probe: a real click).</summary>
    internal Border Disc => disc;
}
