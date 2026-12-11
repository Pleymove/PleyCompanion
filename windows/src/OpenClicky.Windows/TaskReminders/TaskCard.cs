// Pley Tasks (0.14, lot 4): the card of a task reminder or of a proposal waiting for the person's « oui ». The same
// graphite card as PleyToast (PleyTheme.ToastContent), at the bottom right of the work area above PleyToast's own
// notifications, but with several buttons and no timer for a reminder: it stays until the person answers or closes it,
// because a reminder that disappears by itself is a missed reminder. It never takes the focus (WS_EX_NOACTIVATE),
// stays out of Alt + Tab, fades only when animations are allowed and follows high contrast. Nothing is logged.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.TaskReminders;

/// <summary>A button of a card: its text, its spoken name and what it does (the card closes first).</summary>
internal sealed record TaskCardButton(string Label, Action Run, bool IsPrimary = false, string? SpokenName = null);

internal sealed class TaskCard : Window
{
    private static readonly List<TaskCard> shown = [];
    private readonly DispatcherTimer? timer;
    private readonly bool motion;
    private bool closing;

    /// <summary>The cards on screen, oldest first.</summary>
    public static IReadOnlyList<TaskCard> Shown => shown;

    /// <summary>What the card is about (a task id, or « proposal »), to close it when it no longer applies.</summary>
    public string Key { get; }

    public string Heading { get; }

    /// <summary>The card's body, for the probe's captures.</summary>
    internal FrameworkElement Card { get; }

    private TaskCard(string key, PleyMessageKind kind, string title, string? detail, IReadOnlyList<TaskCardButton> buttons, TimeSpan? lifetime, bool reduceMotion)
    {
        Key = key;
        Heading = title;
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

        var close = PleyTheme.MakeButton("Pley.Button.Icon", "", "Fermer");
        close.Width = 28;
        close.Height = 28;
        close.FontSize = 10;
        close.Click += (_, _) => Dismiss();

        var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var definition in buttons)
        {
            var button = PleyTheme.MakeButton(definition.IsPrimary ? "Pley.Button.Primary" : "Pley.Button.Secondary", definition.Label, definition.SpokenName);
            button.Padding = new Thickness(12, 5, 12, 5);
            button.Margin = new Thickness(0, 6, 6, 0);
            button.Click += (_, _) =>
            {
                Dismiss();
                try { definition.Run(); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    OpenClicky.Core.Configuration.AppLog.Write($"tasks: card button failed ({error.GetType().Name})");
                }
            };
            row.Children.Add(button);
        }
        var card = PleyTheme.ToastContent(kind, title, detail, buttons.Count == 0 ? null : row, close);
        card.MaxWidth = 380;
        card.Margin = new Thickness(8);
        Card = card;
        Content = card;

        if (lifetime is { } duration)
        {
            timer = new DispatcherTimer { Interval = duration };
            timer.Tick += (_, _) => Dismiss();
            MouseEnter += (_, _) => timer.Stop();
            MouseLeave += (_, _) => { if (!closing) timer.Start(); };
        }
        SourceInitialized += (_, _) => KeepOutOfFocus();
        Closed += (_, _) =>
        {
            timer?.Stop();
            shown.Remove(this);
            Restack();
        };
    }

    /// <summary>Shows a card on the UI thread. <paramref name="lifetime"/> null: it stays until answered or closed.</summary>
    public static TaskCard Show(string key, PleyMessageKind kind, string title, string? detail, IReadOnlyList<TaskCardButton> buttons,
        TimeSpan? lifetime = null, bool reduceMotion = false)
    {
        var card = new TaskCard(key, kind, title, detail, buttons, lifetime, reduceMotion);
        shown.Add(card);
        card.Opacity = card.motion ? 0 : 1;
        card.Left = -10000;
        card.Top = -10000;
        card.Show();
        Restack();
        if (card.motion)
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, (Duration)card.FindResource("Pley.Motion.Toast")));
        card.timer?.Start();
        return card;
    }

    /// <summary>Closes the card (fading out when animations are allowed).</summary>
    public void Dismiss(bool immediately = false)
    {
        if (closing) return;
        closing = true;
        timer?.Stop();
        shown.Remove(this);
        Restack();
        if (!motion || immediately)
        {
            Close();
            return;
        }
        var fade = new DoubleAnimation(Opacity, 0, (Duration)FindResource("Pley.Motion.Toast"));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Bottom right of the work area, above PleyToast's notifications, newest at the bottom, 4 DIPs apart.</summary>
    private static void Restack()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom - 8;
        foreach (var toast in PleyToast.Shown)
            if (toast.IsVisible && toast.Top > area.Top) bottom = Math.Min(bottom, toast.Top + 4);
        for (var i = shown.Count - 1; i >= 0; i--)
        {
            var card = shown[i];
            card.UpdateLayout();
            card.Left = area.Right - card.ActualWidth - 8;
            card.Top = Math.Max(area.Top, bottom - card.ActualHeight);
            bottom = card.Top + 4;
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
