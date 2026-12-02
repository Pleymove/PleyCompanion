// Ports MenuBarPanelManager.swift: the tray icon (the Mac's NSStatusItem) and its plain menu, for
// either click: what OpenClicky is doing and the keys to remember, agent mode, the window, the island,
// settings, the welcome tour, and quit. Each item is raised as an event the
// composition root wires (Wired in AppComposition.WireTray: CompanionManager.setAgentModeEnabled,
// showDictationWindow(section: .words), notchHUDManager.openPanel, showSettings, firstRunTour.replay,
// quitWithFarewell). The icon is Assets\OpenClicky.ico when the app ships one, else the mark drawn here.

using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Windows.Tray;

/// <summary>What the menu shows, read each time it opens.</summary>
public sealed record TrayMenuState(
    string StatusText,
    bool IsAgentModeEnabled,
    string DictationKeyLabel)
{
    /// <summary>False for a build Velopack did not install: the menu then has no update item.</summary>
    public bool UpdatesEnabled { get; init; }

    /// <summary>The newer version found, downloading or ready to install, or null.</summary>
    public string? UpdateVersion { get; init; }

    /// <summary>« Ne pas regarder l’écran » is on (screen.paused, 0.13.2).</summary>
    public bool IsScreenPaused { get; init; }

    /// <summary>"Ready", or what OpenClicky is busy with (MenuBarPanelManager.statusText).</summary>
    public static string StatusTextFor(string voiceState, bool agentIsWorking) => voiceState switch
    {
        "listening" => "Listening",
        "processing" => "Thinking",
        "responding" => "Speaking",
        _ => agentIsWorking ? "Agent working" : "Ready",
    };
}

public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon notifyIcon;
    private readonly Func<TrayMenuState> readState;
    private Icon icon;

    public event Action? LauncherRequested;
    public event Action? LauncherShortcutRetryRequested;
    public void NotifyLauncherShortcut(string message) => notifyIcon.ShowBalloonTip(5000, "Lanceur PleyCompanion", message, ToolTipIcon.Info);
    public void NotifyShortcutConflict() => notifyIcon.ShowBalloonTip(5000, "Lanceur PleyCompanion",
        "Raccourci indisponible. Ouvrez le lanceur depuis ce menu pour le modifier.", ToolTipIcon.Info);
    public event Action? OpenWindowRequested;
    public event Action? OpenIslandRequested;
    public event Action? SettingsRequested;
    public event Action? ReplayWelcomeRequested;
    public event Action? QuitRequested;
    /// <summary>« Ne pas regarder l’écran » clicked: the new state.</summary>
    public event Action<bool>? ScreenPauseRequested;
    /// <summary>"Rechercher les mises à jour…": opens the updates panel and checks.</summary>
    public event Action? CheckForUpdatesRequested;
    /// <summary>« Diagnostic… »: the local diagnostics page (0.14).</summary>
    public event Action? DiagnosticsRequested;
    /// <summary>The "Mise à jour disponible" item or notification: opens the updates panel.</summary>
    public event Action? UpdateRequested;
    private bool isAnnouncingUpdate;
    private bool visibleBeforeAnnouncement;

    public TrayIcon(Func<TrayMenuState> readState)
    {
        this.readState = readState;
        icon = LoadIcon();
        notifyIcon = new NotifyIcon { Icon = icon, Text = AppIdentity.Name, Visible = false };
        notifyIcon.ContextMenuStrip = new ContextMenuStrip { ShowCheckMargin = true, ShowImageMargin = false };
        notifyIcon.ContextMenuStrip.Opening += (_, _) => BuildMenu(notifyIcon.ContextMenuStrip);
        notifyIcon.BalloonTipClicked += (_, _) =>
        {
            var wasUpdate = isAnnouncingUpdate;
            EndUpdateAnnouncement();
            if (wasUpdate) UpdateRequested?.Invoke();
        };
        notifyIcon.BalloonTipClosed += (_, _) => EndUpdateAnnouncement();
        // Either click opens the menu, as on the Mac.
        notifyIcon.MouseUp += (_, arguments) =>
        {
            if (arguments.Button != MouseButtons.Left) return;
            ShowContextMenuAtCursor();
        };
    }

    /// <summary>
    /// A discreet Windows notification that <paramref name="version"/> is out; a click opens the updates
    /// panel. When the tray icon is hidden it shows for the notification only, then hides again.
    /// </summary>
    public void NotifyUpdateAvailable(string version, bool iconShouldStay)
    {
        visibleBeforeAnnouncement = iconShouldStay;
        isAnnouncingUpdate = true;
        notifyIcon.Visible = true;
        notifyIcon.ShowBalloonTip(8000, $"{AppIdentity.Name} {version} est disponible",
            "Cliquez pour voir les nouveautés et installer la mise à jour.", ToolTipIcon.None);
    }

    private void EndUpdateAnnouncement()
    {
        if (!isAnnouncingUpdate) return;
        isAnnouncingUpdate = false;
        if (!visibleBeforeAnnouncement) notifyIcon.Visible = false;
    }

    /// <summary>Shown or hidden (Settings › General › Show in the tray; always shown while the island is hidden).</summary>
    public bool IsVisible
    {
        get => notifyIcon.Visible;
        set
        {
            // While an update is announced the icon stays until the notification goes; it then follows this.
            if (isAnnouncingUpdate) visibleBeforeAnnouncement = value;
            else notifyIcon.Visible = value;
        }
    }

    private void ShowContextMenuAtCursor()
    {
        // NotifyIcon opens its menu only on a right click; the private ShowContextMenu does the
        // focus dance that makes the menu close when the person clicks elsewhere.
        var method = typeof(NotifyIcon).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (method is not null) method.Invoke(notifyIcon, null);
        else notifyIcon.ContextMenuStrip?.Show(Cursor.Position);
    }

    private void BuildMenu(ContextMenuStrip menu)
    {
        var state = readState();
        menu.Items.Clear();
        menu.Items.Add(new ToolStripLabel($"● {AppIdentity.Name} — {state.StatusText}")
        {
            Font = new Font(SystemFonts.MenuFont ?? Control.DefaultFont, FontStyle.Bold),
            ForeColor = state.StatusText == "Ready" ? Color.FromArgb(0x2E, 0x9E, 0x4F) : Color.FromArgb(0xD9, 0x7A, 0x00),
        });
        menu.Items.Add(new ToolStripLabel($"Maintenez Ctrl + Win pour parler · {state.DictationKeyLabel} pour dicter") { ForeColor = SystemColors.GrayText });
        // 0.12.9: no "Agent Mode" here; it needed OpenClicky's Node agent, which PleyCompanion does not ship.
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item($"Ouvrir {AppIdentity.Name}", () => OpenWindowRequested?.Invoke()));
        menu.Items.Add(Item("Ouvrir le lanceur", () => LauncherRequested?.Invoke()));
        menu.Items.Add(Item("Réessayer le raccourci du lanceur", () => LauncherShortcutRetryRequested?.Invoke()));
        menu.Items.Add(Item("Ouvrir l’Island", () => OpenIslandRequested?.Invoke()));
        menu.Items.Add(Item("Ne pas regarder l’écran", () => ScreenPauseRequested?.Invoke(!state.IsScreenPaused), isOn: state.IsScreenPaused));
        menu.Items.Add(Item("Paramètres…", () => SettingsRequested?.Invoke(), shortcut: "Ctrl+,"));
        menu.Items.Add(Item("Revoir la visite guidée…", () => ReplayWelcomeRequested?.Invoke()));
        menu.Items.Add(Item("Diagnostic…", () => DiagnosticsRequested?.Invoke()));
        if (state.UpdatesEnabled)
        {
            menu.Items.Add(new ToolStripSeparator());
            if (state.UpdateVersion is { } version)
            {
                var update = Item($"Mise à jour disponible : {version}…", () => UpdateRequested?.Invoke());
                update.Font = new Font(SystemFonts.MenuFont ?? Control.DefaultFont, FontStyle.Bold);
                menu.Items.Add(update);
            }
            else
            {
                menu.Items.Add(Item("Rechercher les mises à jour…", () => CheckForUpdatesRequested?.Invoke()));
            }
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item($"Quitter {AppIdentity.Name}", () => QuitRequested?.Invoke()));
    }

    private static ToolStripMenuItem Item(string title, Action onClick, bool? isOn = null, string? shortcut = null)
    {
        var item = new ToolStripMenuItem(title) { ShortcutKeyDisplayString = shortcut };
        if (isOn is { } checkedState) item.Checked = checkedState;
        item.Click += (_, _) => onClick();
        return item;
    }

    /// <summary>
    /// The icon in the picked colour (Settings › General › App icon): Signal is the shipped .ico, the
    /// others the app icon drawn at the tray's size.
    /// </summary>
    public void SetColor(OpenClicky.Core.Dictation.AppIconColor color)
    {
        var newIcon = color == OpenClicky.Core.Dictation.AppIconColor.Signal ? LoadIcon() : DrawnAppIcon(color);
        var oldIcon = notifyIcon.Icon;
        notifyIcon.Icon = newIcon;
        icon = newIcon;
        oldIcon?.Dispose();
    }

    /// <summary>The window's app icon (OpenClickyMarkDrawing) in <paramref name="color"/>, as a GDI icon at the tray's size.</summary>
    private static Icon DrawnAppIcon(OpenClicky.Core.Dictation.AppIconColor color)
    {
        var side = Math.Max(16, SystemInformation.SmallIconSize.Width);
        var source = OpenClicky.Windows.AppWindow.OpenClickyMarkDrawing.AppIconBitmap(side, color);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        using var bitmap = new Bitmap(stream);
        var handle = bitmap.GetHicon();
        using var borrowed = Icon.FromHandle(handle);
        var owned = (Icon)borrowed.Clone();
        DestroyIcon(handle);
        return owned;
    }

    private static Icon LoadIcon()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "Assets", "OpenClicky.ico");
        try
        {
            if (File.Exists(shipped)) return new Icon(shipped, SystemInformation.SmallIconSize);
        }
        catch (Exception error) when (error is ArgumentException or IOException)
        {
            AppLog.Write($"tray: couldn't load {shipped}: {error.Message}");
        }
        return GeneratedMarkIcon();
    }

    /// <summary>The mark (a ring with a square top-right corner and the pointer inside), white on the orange accent, at the tray's size.</summary>
    public static Icon GeneratedMarkIcon()
    {
        var side = Math.Max(16, SystemInformation.SmallIconSize.Width);
        using var bitmap = new Bitmap(side, side);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);
            using var background = new SolidBrush(Color.FromArgb(0xD2, 0x4E, 0x2A));
            using (var rounded = RoundedRectangle(new RectangleF(0, 0, side, side), side * 0.22f)) graphics.FillPath(background, rounded);
            using var mark = MarkPath(side * 0.2f, side * 0.2f, side * 0.6f);
            graphics.FillPath(Brushes.White, mark);
        }
        var handle = bitmap.GetHicon();
        // Icon.FromHandle does not own the handle; clone it so the icon outlives the bitmap's handle.
        using var borrowed = Icon.FromHandle(handle);
        var owned = (Icon)borrowed.Clone();
        DestroyIcon(handle);
        return owned;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>OpenClickyMark's proportions (OpenClickyMark.swift), filled even-odd.</summary>
    private static GraphicsPath MarkPath(float left, float top, float side)
    {
        PointF Scaled(float x, float y) => new(left + x * side, top + y * side);
        var path = new GraphicsPath(FillMode.Alternate);
        var center = new PointF(left + side / 2, top + side / 2);
        var radius = side / 2;
        // Three quarters of the circle, clockwise from the right to the top, then the square corner.
        path.StartFigure();
        path.AddArc(center.X - radius, center.Y - radius, side, side, 0, 270);
        path.AddLine(center.X, top, left + side, top);
        path.CloseFigure();
        var inner = 0.4125f * side;
        path.AddEllipse(center.X - inner, center.Y - inner, inner * 2, inner * 2);
        path.AddPolygon([Scaled(0.3125f, 0.3125f), Scaled(0.7475f, 0.475f), Scaled(0.505f, 0.52f), Scaled(0.4775f, 0.7525f)]);
        return path;
    }

    public void Dispose()
    {
        notifyIcon.Visible = false;
        notifyIcon.Dispose();
        icon.Dispose();
    }
}
