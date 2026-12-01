// The notes' floating windows (Core's INoteWindows): one window per open note, reopened at the next start where they
// were, closed without deleting anything. Quitting PleyCompanion (or Windows signing out) keeps them marked open.

using System.Windows;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Notes;

namespace OpenClicky.Windows.Notes;

internal sealed class NoteWindowManager : INoteWindows, IDisposable
{
    private const double CascadeStep = 28;

    private readonly PleyNotesService service;
    private readonly Preferences preferences;
    private readonly Dictionary<string, NoteWindow> windows = new(StringComparer.Ordinal);
    private bool shuttingDown;
    private int cascade;

    public NoteWindowManager(PleyNotesService service, Preferences preferences)
    {
        this.service = service;
        this.preferences = preferences;
        service.Store.Changed += OnNoteChanged;
        if (Application.Current is { } application) application.SessionEnding += (_, _) => PrepareForExit();
    }

    private PleyNotesStore Store => service.Store;

    /// <summary>The notes that were open when PleyCompanion last quit, without taking the focus.</summary>
    public void RestoreOpenNotes()
    {
        foreach (var note in Store.Notes.Where(note => note.Window.IsOpen).Reverse())
        {
            // A temporary answer from the last session is not brought back.
            if (note is { IsKept: false, Origin: NoteOrigin.Assistant }) { service.WindowClosed(note.Id); continue; }
            Open(note.Id, activate: false);
        }
    }

    public void Open(string noteId, bool activate)
    {
        if (Store.Find(noteId) is not { IsDeleted: false } note) return;
        if (!windows.TryGetValue(noteId, out var window))
        {
            // An assistant's answer shown while the person works elsewhere never takes the keyboard (Mission 1).
            var isQuietAnswer = !activate && note.Origin == NoteOrigin.Assistant;
            window = new NoteWindow(Store, this, note, preferences) { ShowActivated = activate, OpensWithoutActivation = isQuietAnswer };
            var placeAnswer = isQuietAnswer && (note.Window.Left is null || note.Window.Top is null);
            if (placeAnswer) PlaceAnswer(window, note);
            else if (note.Window.Left is null || note.Window.Top is null) PlaceNew(window);
            else KeepOnScreen(window);
            windows[noteId] = window;
            window.Show();
            if (placeAnswer) MoveToTheMouseScreen(window);
        }
        else if (!window.IsVisible) window.Show();
        if (!note.Window.IsOpen) Store.SetWindow(noteId, note.Window with { IsOpen = true });
        if (activate)
        {
            window.Activate();
            window.FocusText();
        }
    }

    public void Close(string noteId)
    {
        if (windows.TryGetValue(noteId, out var window)) window.Close();
    }

    /// <summary>A new empty note, opened and ready to type in (Ctrl + N in a note).</summary>
    public void CreateAndOpen() => service.Create("");

    /// <summary>Called by a note's window as it closes.</summary>
    public void WindowClosing(NoteWindow window, bool closedByPerson)
    {
        windows.Remove(window.NoteId);
        Store.SaveNow();
        if (shuttingDown && !closedByPerson) return;
        if (Store.Find(window.NoteId) is { } note && note.Window.IsOpen) Store.SetWindow(note.Id, note.Window with { IsOpen = false });
        service.WindowClosed(window.NoteId);
    }

    /// <summary>Quitting or signing out: the open notes stay marked open, to come back at the next start.</summary>
    public void PrepareForExit()
    {
        shuttingDown = true;
        Store.SaveNow();
    }

    public void Dispose()
    {
        PrepareForExit();
        Store.Changed -= OnNoteChanged;
        foreach (var window in windows.Values.ToList()) window.Close();
        Store.SaveNow();
    }

    private void OnNoteChanged(string noteId)
    {
        if (!windows.TryGetValue(noteId, out var window)) return;
        if (Store.Find(noteId) is not { IsDeleted: false } note) { window.Close(); return; }
        window.ApplyFromStore(note);
    }

    /// <summary>A new note opens near the middle of the screen, each one a little lower and to the right of the last.</summary>
    private void PlaceNew(NoteWindow window)
    {
        var work = SystemParameters.WorkArea;
        var offset = cascade++ % 8 * CascadeStep;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = work.Left + Math.Max(0, (work.Width - window.Width) / 2 + offset - 3 * CascadeStep);
        window.Top = work.Top + Math.Max(0, (work.Height - window.Height) / 2 + offset - 3 * CascadeStep);
    }

    /// <summary>
    /// A new answer opens at the right of the screen, below the top edge (where the island and browser tabs are), sized
    /// to its text: wider for a table, taller for a long answer, never more than 70 % of the screen's height.
    /// </summary>
    private static void PlaceAnswer(NoteWindow window, PleyNote note)
    {
        var work = SystemParameters.WorkArea;
        var text = note.Content;
        var width = text.Contains("|---", StringComparison.Ordinal) || text.Contains("| ---", StringComparison.Ordinal) ? 520.0 : 440.0;
        var charactersPerLine = Math.Max(30, (width - 40) / (note.Window.FontSize * 0.5));
        var lines = text.Replace("\r", "").Split('\n').Sum(line => Math.Max(1, Math.Ceiling(line.Length / charactersPerLine)));
        var height = 40 + 24 + lines * note.Window.FontSize * 1.55;
        window.Width = Math.Max(NoteWindowState.MinimumWidth, width);
        window.Height = Math.Clamp(height, 200, Math.Max(200, work.Height * 0.7));
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = work.Right - window.Width - AnswerMargin;
        window.Top = work.Top + AnswerTop;
    }

    private const double AnswerMargin = 24;
    private const double AnswerTop = 88;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    /// <summary>On a computer with several screens, the answer moves to the screen the mouse is on, at the same place.</summary>
    private static void MoveToTheMouseScreen(NoteWindow window)
    {
        try
        {
            var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
            if (screen.Primary) return;
            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (handle == 0) return;
            var scale = System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleX;
            var area = screen.WorkingArea;
            var widthInPixels = (int)Math.Round(window.ActualWidth * scale);
            const uint noSizeNoZOrderNoActivate = 0x0001 | 0x0004 | 0x0010;
            SetWindowPos(handle, 0, area.Right - widthInPixels - (int)Math.Round(AnswerMargin * scale), area.Top + (int)Math.Round(AnswerTop * scale), 0, 0, noSizeNoZOrderNoActivate);
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Write($"notes: answer kept on the main screen ({error.GetType().Name})");
        }
    }

    /// <summary>A note saved on a screen that is no longer there comes back on the main screen.</summary>
    private void KeepOnScreen(NoteWindow window)
    {
        var desktop = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var header = new Rect(window.Left, window.Top, window.Width, 40);
        header.Intersect(desktop);
        if (header.IsEmpty || header.Width < 80 || header.Height < 20) PlaceNew(window);
        else window.WindowStartupLocation = WindowStartupLocation.Manual;
    }
}
