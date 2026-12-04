// Pley Notes' data: every note in one JSON file, read once and written a moment after the last change, so a
// keystroke never waits on the disk (the same approach as the island's old NotesStore).
//
// Nothing the person wrote is ever lost:
// - The island's old notepad (Notes\notes.txt) is imported once into the « Bloc-notes » note; that file is never
//   modified or deleted, so going back to an older version still finds it.
// - A notes.json that cannot be read is copied aside (notes.json.illisible-<date>) before anything is written.
// - A notes.json written by a newer PleyCompanion is never overwritten: this version reads it and does not save.
// - Deleting moves a note to the bin; it is erased for good only 30 days later.
//
// Use it on the UI thread: the delayed write comes back on the thread that changed the note, and Changed is raised there.

using System.Text.Json;
using System.Text.Json.Serialization;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Plugins.Notes;

namespace OpenClicky.Core.Notes;

/// <summary>What happened when text was added to a note.</summary>
public enum NoteWriteResult
{
    Done,
    NotFound,
    /// <summary>The assistant tried to replace a personal note's text: refused, nothing changed.</summary>
    Refused,
}

public sealed class PleyNotesStore
{
    /// <summary>The file's format. A file with a higher number comes from a newer version and is never overwritten.</summary>
    public const int FormatVersion = 1;

    /// <summary>The note that holds the island's notepad.</summary>
    public const string ScratchpadId = "bloc-notes";
    public const string ScratchpadTitle = "Bloc-notes";

    public static readonly TimeSpan DefaultSaveDelay = TimeSpan.FromMilliseconds(600);
    public static readonly TimeSpan BinRetention = TimeSpan.FromDays(30);

    /// <summary>%LOCALAPPDATA%\PleyCompanion\Notes\notes.json</summary>
    public static string DefaultFilePath => Path.Combine(OpenClickyPaths.AppDataDirectory, "Notes", "notes.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record NotesFile
    {
        public int Version { get; init; } = FormatVersion;
        public List<PleyNote> Notes { get; init; } = [];

        /// <summary>The look new notes get; absent until the person saves one (0.13.0-beta.4).</summary>
        public NoteLook? NewNoteLook { get; init; }
    }

    private readonly List<PleyNote> notes = [];
    private readonly TimeSpan saveDelay;
    private readonly Func<TimeSpan, CancellationToken, Task> delay;
    private readonly Func<DateTimeOffset> clock;
    private readonly object saveLock = new();
    private CancellationTokenSource? pendingSave;
    private bool isDirty;

    /// <param name="legacyFilePath">The island's old notes.txt, imported when notes.json does not exist yet.</param>
    public PleyNotesStore(string filePath, string? legacyFilePath = null, TimeSpan? saveDelay = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null, Func<DateTimeOffset>? clock = null)
    {
        FilePath = filePath;
        this.saveDelay = saveDelay ?? DefaultSaveDelay;
        this.delay = delay ?? Task.Delay;
        this.clock = clock ?? (() => DateTimeOffset.Now);
        Load(legacyFilePath);
    }

    /// <summary>The app's store, at the default paths. Created on first use (on the UI thread).</summary>
    public static PleyNotesStore Shared => shared ??= new PleyNotesStore(DefaultFilePath, NotesStore.DefaultFilePath);
    private static PleyNotesStore? shared;

    public string FilePath { get; }

    /// <summary>True when notes.json comes from a newer version: it is read but never written.</summary>
    public bool IsReadOnly { get; private set; }

    /// <summary>A sentence for the person when the file could not be read normally, else null.</summary>
    public string? LoadWarning { get; private set; }

    /// <summary>The notes not in the bin, most recently changed first.</summary>
    public IReadOnlyList<PleyNote> Notes => notes.Where(note => !note.IsDeleted).OrderByDescending(note => note.UpdatedAt).ToList();

    /// <summary>The notes in the bin, most recently deleted first.</summary>
    public IReadOnlyList<PleyNote> Bin => notes.Where(note => note.IsDeleted).OrderByDescending(note => note.DeletedAt).ToList();

    /// <summary>A note changed, was added, or moved in or out of the bin (its id).</summary>
    public event Action<string>? Changed;

    public bool HasPendingSave
    {
        get { lock (saveLock) return pendingSave is not null; }
    }

    public PleyNote? Find(string id) => notes.FirstOrDefault(note => note.Id == id);

    /// <summary>The look new notes get: above other applications, unless the person saved another look.</summary>
    public NoteLook NewNoteLook { get; private set; } = NoteLook.Default;

    /// <summary>A new note's window: the saved look, open or not.</summary>
    public NoteWindowState NewWindow(bool isOpen) => new NoteWindowState { IsOpen = isOpen }.WithLook(NewNoteLook).Sanitized();

    /// <summary>« Utiliser cette apparence pour les nouvelles notes ». Notes already there keep theirs.</summary>
    public void SetNewNoteLook(NoteLook look)
    {
        var sanitized = new NoteWindowState().WithLook(look).Sanitized().Look;
        if (sanitized == NewNoteLook) return;
        NewNoteLook = sanitized;
        Commit("");
    }

    // MARK: - Changes

    /// <param name="preferredId">An identity to keep (a note restored from a backup); used only when it is a plain id that no
    /// note here has, the notepad's excluded.</param>
    public PleyNote Create(string title, string content, NoteOrigin origin = NoteOrigin.Personal, bool isKept = true, NoteWindowState? window = null,
        string? preferredId = null)
    {
        var now = clock();
        var keepId = preferredId is { Length: > 0 and <= 64 } && preferredId != ScratchpadId
            && preferredId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') && notes.All(existing => existing.Id != preferredId);
        var note = new PleyNote
        {
            Id = keepId ? preferredId! : Guid.NewGuid().ToString("N"),
            Title = title.Trim(),
            Content = content,
            CreatedAt = now,
            UpdatedAt = now,
            Origin = origin,
            IsKept = isKept,
            Window = (window ?? new NoteWindowState()).Sanitized(),
        };
        notes.Add(note);
        Commit(note.Id);
        return note;
    }

    /// <summary>The person edited the title or the text in the note's window. An assistant note they edit becomes kept.</summary>
    public bool Edit(string id, string title, string content)
    {
        if (Find(id) is not { } note) return false;
        if (note.Title == title && note.Content == content) return true;
        Replace(note with { Title = title, Content = content, UpdatedAt = clock(), IsKept = true });
        return true;
    }

    /// <summary>
    /// Adds text at the end of a note, on a new paragraph: nothing already written changes. This is how the assistant
    /// completes a note the person asked it to complete.
    /// </summary>
    public NoteWriteResult Append(string id, string text)
    {
        if (Find(id) is not { } note || note.IsDeleted) return NoteWriteResult.NotFound;
        var addition = text.Trim();
        if (addition.Length == 0) return NoteWriteResult.Done;
        var content = note.Content.TrimEnd();
        content = content.Length == 0 ? addition : content + "\n\n" + addition;
        Replace(note with { Content = content, UpdatedAt = clock() });
        return NoteWriteResult.Done;
    }

    /// <summary>
    /// Replaces a note's text. The assistant may only replace the text of its own notes: a personal note is refused
    /// (it can be completed with <see cref="Append"/>, or edited by the person).
    /// </summary>
    public NoteWriteResult ReplaceContent(string id, string content, NoteOrigin author)
    {
        if (Find(id) is not { } note || note.IsDeleted) return NoteWriteResult.NotFound;
        if (author == NoteOrigin.Assistant && note.Origin == NoteOrigin.Personal) return NoteWriteResult.Refused;
        Replace(note with { Content = content, UpdatedAt = clock() });
        return NoteWriteResult.Done;
    }

    /// <summary>The assistant's next long answer replaces its temporary answer note. False when the person kept it.</summary>
    public bool ReplaceTemporaryAnswer(string id, string title, string content)
    {
        if (Find(id) is not { IsKept: false, IsDeleted: false, Origin: NoteOrigin.Assistant } note) return false;
        Replace(note with { Title = title, Content = content, UpdatedAt = clock() });
        return true;
    }

    /// <summary>A temporary answer note the person wants to keep.</summary>
    public void Keep(string id)
    {
        if (Find(id) is { IsKept: false } note) Replace(note with { IsKept = true });
    }

    /// <summary>The window moved, was resized, pinned, opened or closed. The note's date does not change.</summary>
    public void SetWindow(string id, NoteWindowState window)
    {
        if (Find(id) is not { } note) return;
        var sanitized = window.Sanitized();
        if (note.Window == sanitized) return;
        // Pinning an answer note means the person wants it around.
        var kept = note.IsKept || (sanitized.IsPinned && !note.Window.IsPinned);
        Replace(note with { Window = sanitized, IsKept = kept });
    }

    /// <summary>A favourite or not. The note's date does not change.</summary>
    public bool SetFavorite(string id, bool favorite)
    {
        if (Find(id) is not { IsDeleted: false } note) return false;
        if (note.Favorite == favorite) return true;
        Replace(note with { IsFavorite = favorite ? true : null });
        return true;
    }

    /// <summary>To the bin: hidden everywhere, erased for good after <see cref="BinRetention"/>.</summary>
    public bool MoveToBin(string id)
    {
        if (Find(id) is not { IsDeleted: false } note) return false;
        Replace(note with { DeletedAt = clock(), Window = note.Window with { IsOpen = false } });
        return true;
    }

    public bool Restore(string id)
    {
        if (Find(id) is not { IsDeleted: true } note) return false;
        Replace(note with { DeletedAt = null, UpdatedAt = clock() });
        return true;
    }

    // MARK: - The Obsidian vault (Espace personnel, 0.14)

    /// <summary>
    /// True while the notes live in the Obsidian vault: the vault is their source of truth and carries them between PCs,
    /// so Pley Sync leaves them alone (one mechanism per file). Set by the vault's bridge, not saved.
    /// </summary>
    public bool VaultIsSource { get; set; }

    /// <summary>The note's file in the vault changed place or was written. Nothing else changes, not even its date.</summary>
    public bool SetVaultLink(string id, NoteVaultLink? link)
    {
        if (Find(id) is not { } note) return false;
        if (note.Vault == link) return true;
        Replace(note with { Vault = link });
        return true;
    }

    /// <summary>
    /// The note takes its file's version (changed in Obsidian), only if <paramref name="stillAsSeen"/> says it was not
    /// changed here meanwhile: a change typed since is never overwritten (the next pass sees both changes).
    /// </summary>
    public bool ImportFromVault(string id, Func<PleyNote, bool> stillAsSeen, string title, string content, bool favorite, DateTimeOffset modified, NoteVaultLink link)
    {
        if (Find(id) is not { IsDeleted: false } note || !stillAsSeen(note)) return false;
        Replace(note with
        {
            Title = title.Trim(),
            Content = content,
            IsFavorite = favorite ? true : null,
            UpdatedAt = modified > note.UpdatedAt ? modified : clock(),
            Vault = link,
        });
        return true;
    }

    /// <summary>A note made from a vault file (written in Obsidian, or a conflict's copy). False when the id is taken.</summary>
    public PleyNote? CreateFromVault(string id, string title, string content, bool favorite, NoteOrigin origin, DateTimeOffset created, DateTimeOffset modified, NoteVaultLink link)
    {
        if (string.IsNullOrWhiteSpace(id) || notes.Any(existing => existing.Id == id)) return null;
        var note = new PleyNote
        {
            Id = id,
            Title = title.Trim(),
            Content = content,
            CreatedAt = created,
            UpdatedAt = modified,
            Origin = origin,
            IsFavorite = favorite ? true : null,
            Window = NewWindow(isOpen: false),
            Vault = link,
        };
        notes.Add(note);
        Commit(note.Id);
        return note;
    }

    // MARK: - The island's notepad

    /// <summary>The island's notepad text (the « Bloc-notes » note), or "" when there is none.</summary>
    public string ScratchpadText => Find(ScratchpadId) is { IsDeleted: false } note ? note.Content : "";

    /// <summary>The island's notepad was typed in. Creates « Bloc-notes » on the first character.</summary>
    public void UpdateScratchpad(string text)
    {
        var note = Find(ScratchpadId);
        if (note is { IsDeleted: true })
        {
            // The old one stays in the bin under another id; the notepad starts a new « Bloc-notes ».
            Replace(note with { Id = Guid.NewGuid().ToString("N") }, previousId: ScratchpadId);
            note = null;
        }
        if (note is null)
        {
            if (text.Length == 0) return;
            var now = clock();
            notes.Add(new PleyNote { Id = ScratchpadId, Title = ScratchpadTitle, Content = text, CreatedAt = now, UpdatedAt = now });
            Commit(ScratchpadId);
            return;
        }
        if (note.Content == text) return;
        Replace(note with { Content = text, UpdatedAt = clock() });
    }

    // MARK: - Reading and writing

    private void Replace(PleyNote updated, string? previousId = null)
    {
        var index = notes.FindIndex(note => note.Id == (previousId ?? updated.Id));
        if (index < 0) return;
        notes[index] = updated;
        Commit(updated.Id);
    }

    private void Commit(string id)
    {
        CancellationTokenSource cancellation;
        lock (saveLock)
        {
            isDirty = true;
            pendingSave?.Cancel();
            cancellation = new CancellationTokenSource();
            pendingSave = cancellation;
        }
        Changed?.Invoke(id);
        _ = SaveLaterAsync(cancellation);
    }

    private async Task SaveLaterAsync(CancellationTokenSource cancellation)
    {
        try { await delay(saveDelay, cancellation.Token); }
        catch (OperationCanceledException) { return; }
        lock (saveLock)
        {
            if (pendingSave != cancellation) return;
        }
        SaveNow();
    }

    /// <summary>Writes now (the delay's end, quitting, or a window closing).</summary>
    public void SaveNow()
    {
        lock (saveLock)
        {
            pendingSave?.Cancel();
            pendingSave = null;
            if (!isDirty) return;
            if (IsReadOnly)
            {
                AppLog.Write("notes: not saved, notes.json comes from a newer PleyCompanion");
                isDirty = false;
                return;
            }
            isDirty = false;
            try
            {
                var file = new NotesFile { Notes = notes.ToList(), NewNoteLook = NewNoteLook == NoteLook.Default ? null : NewNoteLook };
                AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(file, JsonOptions));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Kept dirty so the next change or quitting tries again.
                isDirty = true;
                AppLog.Write($"notes: not saved: {error.Message}");
            }
        }
    }

    private void Load(string? legacyFilePath)
    {
        if (File.Exists(FilePath))
        {
            try
            {
                var text = File.ReadAllText(FilePath);
                var file = JsonSerializer.Deserialize<NotesFile>(text, JsonOptions) ?? throw new JsonException("empty");
                if (file.Version > FormatVersion)
                {
                    IsReadOnly = true;
                    LoadWarning = "Ces notes viennent d’une version plus récente de PleyCompanion. Elles sont affichées, mais vos modifications ne seront pas enregistrées.";
                    AppLog.Write($"notes: notes.json is format {file.Version}, newer than {FormatVersion}: read-only");
                }
                foreach (var note in file.Notes)
                {
                    if (string.IsNullOrWhiteSpace(note.Id) || notes.Any(existing => existing.Id == note.Id)) continue;
                    notes.Add(note with { Title = note.Title ?? "", Content = note.Content ?? "", Window = (note.Window ?? new()).Sanitized() });
                }
                if (file.NewNoteLook is { } look) NewNoteLook = new NoteWindowState().WithLook(look).Sanitized().Look;
                PurgeBin();
                return;
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                var copy = SetAside();
                LoadWarning = copy is null
                    ? "Le fichier des notes est illisible. Il n’a pas été modifié."
                    : $"Le fichier des notes était illisible. Une copie a été gardée : {Path.GetFileName(copy)}.";
                AppLog.Write($"notes: notes.json unreadable ({error.GetType().Name}), copy: {copy ?? "none"}");
                // Without a copy, writing could lose what is in the file: stay read-only.
                if (copy is null) IsReadOnly = true;
                return;
            }
        }
        ImportLegacy(legacyFilePath);
    }

    /// <summary>The island's notes.txt becomes « Bloc-notes ». The text file itself is left as it is.</summary>
    private void ImportLegacy(string? legacyFilePath)
    {
        if (legacyFilePath is null || !File.Exists(legacyFilePath)) return;
        string text;
        try { text = File.ReadAllText(legacyFilePath); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"notes: notes.txt not read for import: {error.Message}");
            return;
        }
        if (string.IsNullOrWhiteSpace(text)) return;
        var changedAt = clock();
        try { changedAt = new DateTimeOffset(File.GetLastWriteTime(legacyFilePath)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { }
        notes.Add(new PleyNote
        {
            Id = ScratchpadId,
            Title = ScratchpadTitle,
            Content = text,
            CreatedAt = changedAt,
            UpdatedAt = changedAt,
        });
        AppLog.Write($"notes: imported notes.txt ({text.Length} chars) into « {ScratchpadTitle} »");
        lock (saveLock) isDirty = true;
        SaveNow();
    }

    private void PurgeBin()
    {
        var limit = clock() - BinRetention;
        var removed = notes.RemoveAll(note => note.DeletedAt is { } deletedAt && deletedAt < limit);
        if (removed == 0) return;
        AppLog.Write($"notes: {removed} note(s) erased from the bin after {BinRetention.TotalDays:0} days");
        lock (saveLock) isDirty = true;
        SaveNow();
    }

    private string? SetAside()
    {
        try
        {
            var copy = $"{FilePath}.illisible-{clock():yyyyMMdd-HHmmss}";
            File.Copy(FilePath, copy, overwrite: false);
            return copy;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"notes: copy of the unreadable file failed: {error.Message}");
            return null;
        }
    }
}
