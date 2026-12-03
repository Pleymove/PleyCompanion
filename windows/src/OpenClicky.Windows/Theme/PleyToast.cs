// The premium notification (Mission 8, refonte visuelle, 2 December 2026): a small graphite card at the bottom right
// of the work area, above the taskbar, instead of a Windows balloon. It never takes the focus (WS_EX_NOACTIVATE, never
// activated), stays out of Alt + Tab, closes itself after a few seconds (the timer pauses while the mouse is on it),
// keeps at most three on screen, fades in and out only when animations are allowed (PleyAppearance), and follows high
// contrast. Text in plain French: what happened, then what to do. Nothing is logged.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace OpenClicky.Windows.Theme;

public sealed class PleyToast : Window
{
    /// <summary>At most this many notifications on screen: the oldest closes when another comes.</summary>
    public const int MaximumShown = 3;

    private static readonly List<PleyToast> shown = [];
    private readonly DispatcherTimer timer;
    private readonly bool motion;
    private bool closing;

    /// <summary>The notifications on screen, oldest first (for the probe).</summary>
    internal static IReadOnlyList<PleyToast> Shown => shown;

    public PleyMessageKind Kind { get; }

    private PleyToast(PleyMessageKind kind, string title, string? detail, string? actionLabel, Action? action, TimeSpan duration, bool reduceMotion)
    {
        Kind = kind;
        Title = title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        PleyTheme.Install(this, reduceMotion);
        motion = PleyAppearance.GetMotionEnabled(this);

        var close = PleyTheme.MakeButton("Pley.Button.Icon", "", "Fermer la notification");
        close.Width = 28;
        close.Height = 28;
        close.FontSize = 10;
        close.Click += (_, _) => Dismiss();

        Button? actionButton = null;
        if (actionLabel is not null && action is not null)
        {
            actionButton = PleyTheme.MakeButton("Pley.Button.Secondary", actionLabel);
            actionButton.Padding = new Thickness(12, 5, 12, 5);
            actionButton.Click += (_, _) => { Dismiss(); action(); };
        }
        var card = PleyTheme.ToastContent(kind, title, detail, actionButton, close);
        card.Margin = new Thickness(8);
        Content = card;

        timer = new DispatcherTimer { Interval = duration };
        timer.Tick += (_, _) => Dismiss();
        MouseEnter += (_, _) => timer.Stop();
        MouseLeave += (_, _) => { if (!closing) timer.Start(); };
        SourceInitialized += (_, _) => KeepOutOfFocus();
        Closed += (_, _) =>
        {
            timer.Stop();
            shown.Remove(this);
            Restack();
        };
    }

    /// <summary>
    /// Shows a notification on the UI thread. Returns the window (closed by itself after <paramref name="duration"/>,
    /// 6 seconds by default, 10 with an action).
    /// </summary>
    public static PleyToast Show(PleyMessageKind kind, string title, string? detail = null, string? actionLabel = null, Action? action = null,
        TimeSpan? duration = null, bool reduceMotion = false)
    {
        var toast = new PleyToast(kind, title, detail, actionLabel, action,
            duration ?? TimeSpan.FromSeconds(action is null ? 6 : 10), reduceMotion);
        while (shown.Count >= MaximumShown) shown[0].Dismiss(immediately: true);
        shown.Add(toast);
        toast.Opacity = toast.motion ? 0 : 1;
        toast.Left = -10000;
        toast.Top = -10000;
        toast.Show();
        Restack();
        if (toast.motion)
            toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, (Duration)toast.FindResource("Pley.Motion.Toast")));
        toast.timer.Start();
        return toast;
    }

    /// <summary>Closes the notification (fading out when animations are allowed).</summary>
    public void Dismiss(bool immediately = false)
    {
        if (closing) return;
        closing = true;
        timer.Stop();
        shown.Remove(this);
        if (!motion || immediately)
        {
            Close();
            return;
        }
        var fade = new DoubleAnimation(Opacity, 0, (Duration)FindResource("Pley.Motion.Toast"));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Bottom right of the work area, newest at the bottom, 4 DIPs apart.</summary>
    private static void Restack()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom - 8;
        for (var i = shown.Count - 1; i >= 0; i--)
        {
            var toast = shown[i];
            toast.UpdateLayout();
            var size = new Size(toast.ActualWidth, toast.ActualHeight);
            toast.Left = area.Right - size.Width - 8;
            toast.Top = bottom - size.Height;
            bottom = toast.Top + 4;
        }
    }

    private void KeepOutOfFocus()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var style = GetWindowLongPtr(handle, ExtendedStyle).ToInt64();
        SetWindowLongPtr(handle, ExtendedStyle, new IntPtr(style | NoActivate | ToolWindow));
    }

    private const int ExtendedStyle = -20;
    private const long NoActivate = 0x08000000;
    private const long ToolWindow = 0x00000080;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
}
