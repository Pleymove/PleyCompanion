//
//  ScreenRegionModule.cs
//  PleyCompanion (Windows, 0.14)
//
//  Wires the screen region selection (Core/ScreenRegion) to Windows: the selection window, the global shortcut
//  (Alt + Maj + S unless the settings pick another or none), the launcher rows, and the host the actions use (native
//  PNG capture with the screen privacy's masks, the OCR of Windows, the clipboard, Pictures › PleyCompanion, Pley Notes
//  and the ask lane). Built once by AppComposition.
//

using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using OpenClicky.Core.Companion;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenRegion;
using OpenClicky.Core.ScreenUnderstanding;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.ScreenRegion;

public sealed class ScreenRegionModule : IDisposable
{
    /// <summary>Time for the launcher to close before the screen is captured.</summary>
    private static readonly TimeSpan LauncherCloseDelay = TimeSpan.FromMilliseconds(220);

    private readonly Dispatcher dispatcher;
    private readonly Preferences preferences;
    private readonly IDisposable shortcutObservation;
    private HwndSource? hotkeyWindow;
    private bool hotkeyRegistered;
    private RegionShortcutChoice? appliedChoice;

    private ScreenRegionModule(Dispatcher dispatcher, Preferences preferences, RegionSelectionWindow window, ScreenRegionController controller)
    {
        this.dispatcher = dispatcher;
        this.preferences = preferences;
        Window = window;
        Controller = controller;
        LauncherProvider = new ScreenRegionLauncherProvider(StartFromLauncher, () => RegionShortcut.Hotkey(RegionShortcut.Load(preferences))?.Label);
        shortcutObservation = preferences.Observe(RegionShortcut.PreferenceKey, () => dispatcher.BeginInvoke(RefreshHotkey));
        RefreshHotkey();
    }

    public RegionSelectionWindow Window { get; }

    public ScreenRegionController Controller { get; }

    public ScreenRegionLauncherProvider LauncherProvider { get; }

    /// <summary>Whether the global shortcut is held now (false when none is chosen or another app has it).</summary>
    public bool HasShortcut => hotkeyRegistered;

    public static ScreenRegionModule Create(PlatformServices platform, Preferences preferences, CompanionManager companion, PleyNotesService notes,
        Dispatcher dispatcher)
    {
        var window = new RegionSelectionWindow(platform.Screens);
        var host = new Host(platform, companion, notes, dispatcher);
        var controller = new ScreenRegionController(host, window, platform.TextRecognizer, AppLog.Write);
        return new ScreenRegionModule(dispatcher, preferences, window, controller);
    }

    /// <summary>Opens the selection (the shortcut, the tray, a launcher row). Call on the UI thread.</summary>
    public void Start(RegionActionKind? preset = null) => _ = Controller.StartAsync(preset);

    private void StartFromLauncher(RegionActionKind? preset)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = LauncherCloseDelay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Start(preset);
        };
        timer.Start();
    }

    // MARK: - The global shortcut

    private const int HotkeyId = 0x5253; // "RS"
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;

    /// <summary>Holds the shortcut the settings pick, or none. Called at start and whenever the setting changes.</summary>
    public void RefreshHotkey()
    {
        var choice = RegionShortcut.Load(preferences);
        if (appliedChoice == choice && (hotkeyRegistered || choice == RegionShortcutChoice.Off)) return;
        appliedChoice = choice;
        if (hotkeyWindow is null)
        {
            // A message-only window to receive WM_HOTKEY on the UI thread.
            hotkeyWindow = new HwndSource(new HwndSourceParameters("PleyCompanion screen region hotkey") { ParentWindow = new nint(-3), WindowStyle = 0 });
            hotkeyWindow.AddHook((nint hwnd, int message, nint wParam, nint lParam, ref bool handled) =>
            {
                if (message == WM_HOTKEY && wParam == HotkeyId)
                {
                    handled = true;
                    Start();
                }
                return 0;
            });
        }
        if (hotkeyRegistered)
        {
            UnregisterHotKey(hotkeyWindow.Handle, HotkeyId);
            hotkeyRegistered = false;
        }
        if (RegionShortcut.Hotkey(choice) is not { } hotkey)
        {
            AppLog.Write("screen region: no shortcut (settings say none); the launcher still opens it");
            return;
        }
        hotkeyRegistered = RegisterHotKey(hotkeyWindow.Handle, HotkeyId, (uint)hotkey.Modifiers | MOD_NOREPEAT, (uint)hotkey.VirtualKey);
        AppLog.Write(hotkeyRegistered
            ? $"screen region: {hotkey.Label} selects a zone"
            : $"screen region: {hotkey.Label} is taken by another app (error {Marshal.GetLastWin32Error()}); the launcher still opens it");
    }

    public void Dispose()
    {
        shortcutObservation.Dispose();
        if (hotkeyWindow is not null)
        {
            if (hotkeyRegistered) UnregisterHotKey(hotkeyWindow.Handle, HotkeyId);
            hotkeyRegistered = false;
            hotkeyWindow.Dispose();
            hotkeyWindow = null;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);

    // MARK: - The host

    /// <summary>What the actions need, on Windows. Every call that touches WPF or the companion goes to the UI thread.</summary>
    internal sealed class Host(PlatformServices platform, CompanionManager companion, PleyNotesService notes, Dispatcher dispatcher) : IScreenRegionHost
    {
        public bool AiAvailable => true;

        public Task<ScreenDecision> DecidePrivacyAsync(CancellationToken cancellationToken) => companion.DecideScreenPrivacyForRegionAsync(cancellationToken);

        public Task<CompanionScreenCapture?> CaptureCursorScreenAsync(IReadOnlyList<PixelRect> masks, CancellationToken cancellationToken) =>
            platform.ScreenCapture.CaptureCursorScreenAsync(new ScreenCaptureOptions
            {
                MaxDimension = 0, Format = ScreenImageFormat.Png, CursorScreenOnly = true, Masks = masks,
            }, cancellationToken);

        public byte[]? CropPng(byte[] image, PixelRect area) => Crop(image, area);

        public bool CopyText(string text) => dispatcher.Invoke(() => platform.Clipboard.SetText(text));

        public string? SaveCapture(byte[] png, DateTimeOffset now)
        {
            try
            {
                var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), RegionCaptureFiles.FolderName);
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, RegionCaptureFiles.FileName(now, name => File.Exists(Path.Combine(folder, name))));
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) file.Write(png);
                return path;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                AppLog.Write($"screen region: capture not saved ({error.GetType().Name})");
                return null;
            }
        }

        public void ShowNotice(string sentence) => dispatcher.BeginInvoke(() => companion.ShowQuietNotice(sentence));

        public void ShowText(string title, string text) => dispatcher.BeginInvoke(() =>
        {
            try { notes.ShowAnswer(title, text); }
            catch (Exception error) { AppLog.Write($"screen region: text window failed ({error.GetType().Name})"); }
        });

        public void CreateNote(string title, string content) => dispatcher.Invoke(() => notes.Create(content, title, open: true));

        public void Ask(PixelRect onScreen, string question) => dispatcher.BeginInvoke(() => companion.AskAboutScreenRegion(onScreen, question));
    }

    /// <summary><paramref name="area"/> (the image's pixels) cut out of an encoded image, as a PNG; null when it cannot be.</summary>
    internal static byte[]? Crop(byte[] image, PixelRect area)
    {
        try
        {
            using var stream = new MemoryStream(image);
            using var bitmap = new Bitmap(stream);
            var cropArea = Rectangle.Intersect(new Rectangle(area.Left, area.Top, area.Width, area.Height), new Rectangle(0, 0, bitmap.Width, bitmap.Height));
            if (cropArea.Width <= 0 || cropArea.Height <= 0) return null;
            using var cropped = bitmap.Clone(cropArea, PixelFormat.Format24bppRgb);
            using var output = new MemoryStream();
            cropped.Save(output, ImageFormat.Png);
            return output.ToArray();
        }
        catch (Exception error) when (error is ArgumentException or OutOfMemoryException or ExternalException)
        {
            return null;
        }
    }
}
