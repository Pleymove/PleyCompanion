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
            window = new NoteWindow(Store, this, note, preferences) { ShowActivated = activate };
            if (note.Window.Left is null || note.Window.Top is null) PlaceNew(window);
            else KeepOnScreen(window);
            windows[noteId] = window;
            window.Show();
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
