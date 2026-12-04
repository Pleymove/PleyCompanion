// Pley Tasks' service contract, shared by the four lots. The engine (PleyTaskService, lot 1) reads the Obsidian vault
// chosen in Pley Memory, keeps an immutable snapshot in memory, and writes every change straight into the Markdown
// files, field by field, keeping unknown properties and the rest of the note. The files stay the source of truth:
// there is no second database, and Pley Sync never carries tasks (the vault's own synchronisation does).
//
// Threads: Snapshot and PleyTaskQueries are cheap and safe on any thread (the interface reads them directly).
// Every …Async method does its file work off the calling thread. Changed is raised off the interface thread: the
// listener marshals to its dispatcher.

namespace OpenClicky.Core.PleyTasks;

public enum PleyTaskConnectionState
{
    /// <summary>Pley Tasks is off (« tasks.enabled »).</summary>
    Disabled,
    /// <summary>No Obsidian vault is chosen in Pley Memory (Paramètres › Mémoire › Assistant Obsidian).</summary>
    NoVault,
    /// <summary>A vault is chosen, but no base: show « Connecter une base » and « Créer ma base automatiquement ».</summary>
    NoBase,
    /// <summary>The vault is being read for the first time.</summary>
    Loading,
    Connected,
    /// <summary>The vault or the base can't be read right now (folder missing, disk offline…): the last snapshot stays.</summary>
    Unavailable,
}

/// <summary>Where Pley Tasks reads from, and what it can't interpret.</summary>
/// <param name="BasePath">The « .base » file inside the vault (« Pley Tasks/Pley Tasks.base »), or null.</param>
/// <param name="BaseName">Its name without « .base », for the interface.</param>
/// <param name="ViewId">The view chosen with the base (« base:…#… »), or null for the base's first view.</param>
/// <param name="Problem">Why the state is not Connected, in French, ready to show.</param>
public sealed record PleyTaskConnection(
    PleyTaskConnectionState State,
    string? VaultPath = null,
    string? BasePath = null,
    string? BaseName = null,
    string? ViewId = null,
    string? Problem = null)
{
    /// <summary>What PleyCompanion can't interpret in the base (a formula, a view type, a filter), in French, one line each.
    /// Shown as is: the base still works for the rest.</summary>
    public IReadOnlyList<string> Incompatibilities { get; init; } = [];

    public bool IsConnected => State == PleyTaskConnectionState.Connected;

    public static PleyTaskConnection Off { get; } = new(PleyTaskConnectionState.Disabled, Problem: "Pley Tasks est désactivé.");
}

/// <summary>Everything read from the vault at one moment. Immutable: a new one replaces it after each change.</summary>
public sealed record PleyTaskSnapshot(PleyTaskConnection Connection, IReadOnlyList<PleyTask> Tasks, IReadOnlyList<PleyTaskView> Views, DateTimeOffset ReadAt)
{
    /// <summary>For each interpretable base view, the identities of the tasks it shows.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<string>> ViewMembers { get; init; } = new Dictionary<string, IReadOnlySet<string>>();

    /// <summary>Tasks skipped while reading (file too large, unreadable front matter…), with why, in French. Bounded.</summary>
    public IReadOnlyList<string> Skipped { get; init; } = [];

    public static PleyTaskSnapshot Empty(PleyTaskConnection connection) => new(connection, [], PleyTaskViews.BuiltIn, DateTimeOffset.MinValue);

    public PleyTaskView? FindView(string? viewId) => Views.FirstOrDefault(view => view.Id == viewId);

    public PleyTask? Find(string? id) => id is null ? null : Tasks.FirstOrDefault(task => task.Id == id);

    /// <summary>The direct sub-tasks of a task, in file order.</summary>
    public IReadOnlyList<PleyTask> Children(string id) => Tasks.Where(task => task.ParentId == id).ToList();

    /// <summary>The projects and tags in use, for filters and auto-completion.</summary>
    public IReadOnlyList<string> Projects => Tasks.Select(task => task.Project).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    public IReadOnlyList<string> Tags => Tasks.SelectMany(task => task.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
}

public enum PleyTaskChangeOrigin
{
    /// <summary>A change made through the service (any lot).</summary>
    Local,
    /// <summary>Files changed outside PleyCompanion (Obsidian, a sync tool, another PC).</summary>
    External,
    /// <summary>The vault, the base or the settings changed.</summary>
    Connection,
}

public sealed class PleyTasksChangedEventArgs(PleyTaskSnapshot snapshot, PleyTaskChangeOrigin origin, IReadOnlyCollection<string> changedIds) : EventArgs
{
    public PleyTaskSnapshot Snapshot { get; } = snapshot;
    public PleyTaskChangeOrigin Origin { get; } = origin;

    /// <summary>The tasks added, changed or removed (empty when unknown: re-read everything).</summary>
    public IReadOnlyCollection<string> ChangedIds { get; } = changedIds;
}

/// <summary>How to take back one change: hand it to <see cref="IPleyTaskService.UndoAsync"/>. Opaque for the
/// interface; it holds what is needed (the previous task, or the deleted note in Obsidian's « .trash »).</summary>
public sealed record PleyTaskUndo(string Description)
{
    /// <summary>The task as it was before the change (null for a creation).</summary>
    internal PleyTask? Before { get; init; }

    /// <summary>The task the change created or changed (its new identity and version).</summary>
    internal PleyTask? After { get; init; }

    /// <summary>For a deleted note: where it was put in the vault's « .trash ».</summary>
    internal string? TrashedRelativePath { get; init; }

    /// <summary>For a deleted checkbox: the lines removed, and the note they were in.</summary>
    internal IReadOnlyList<string>? RemovedLines { get; init; }

    /// <summary>The next occurrence created by completing a repeating task (removed again by undo).</summary>
    internal PleyTask? CreatedOccurrence { get; init; }
}

public enum PleyTaskOutcome
{
    Succeeded,
    /// <summary>The same field was changed in Obsidian since the version given: nothing was written. <see cref="PleyTaskResult.Task"/>
    /// is the current task; show it and let the person choose again.</summary>
    Conflict,
    /// <summary>The task no longer exists (removed or moved in Obsidian).</summary>
    NotFound,
    /// <summary>The task can't be written (read-only, folder not allowed, no base…).</summary>
    Refused,
    /// <summary>The file could not be written (locked, disk full…): try again later.</summary>
    Failed,
}

/// <param name="Task">The task after the change (or the current one, on a conflict).</param>
/// <param name="Problem">Why it failed, in French, ready to show.</param>
/// <param name="Undo">How to take the change back, when it succeeded.</param>
public sealed record PleyTaskResult(PleyTaskOutcome Outcome, PleyTask? Task = null, string? Problem = null, PleyTaskUndo? Undo = null)
{
    public bool Succeeded => Outcome == PleyTaskOutcome.Succeeded;

    /// <summary>For a completed repeating task: its next occurrence, already written.</summary>
    public PleyTask? NextOccurrence { get; init; }

    /// <summary>On a conflict, the fields changed on both sides (French names).</summary>
    public IReadOnlyList<string> ConflictingFields { get; init; } = [];

    public static PleyTaskResult Refused(string problem) => new(PleyTaskOutcome.Refused, Problem: problem);
    public static PleyTaskResult NotFound() => new(PleyTaskOutcome.NotFound, Problem: "Cette tâche n’existe plus dans le coffre.");
}

/// <summary>An Obsidian base found in the vault, for the « Connecter une base » list.</summary>
/// <param name="RelativePath">Its path inside the vault (« Projets/Tâches.base »).</param>
/// <param name="IsCompatible">Its global filters can be evaluated (else <paramref name="Problem"/> says why).</param>
public sealed record PleyTaskBaseInfo(string RelativePath, string Name, bool IsCompatible, string? Problem, IReadOnlyList<PleyTaskView> Views)
{
    public IReadOnlyList<string> Incompatibilities { get; init; } = [];

    /// <summary>The note properties the base uses (filters, columns, sorts), for the mapping screen.</summary>
    public IReadOnlyList<string> Properties { get; init; } = [];
}

public interface IPleyTaskService
{
    /// <summary>The last snapshot read. Never null; cheap; safe on any thread.</summary>
    PleyTaskSnapshot Snapshot { get; }

    PleyTaskConnection Connection => Snapshot.Connection;

    /// <summary>Raised off the interface thread after each new snapshot.</summary>
    event EventHandler<PleyTasksChangedEventArgs>? Changed;

    /// <summary>Reads the vault again now (also done on its own when files change).</summary>
    Task RefreshAsync(CancellationToken cancellationToken = default);

    // Writing. Every change goes into the Markdown file at once; « expectedVersion » is the PleyTask.Version the
    // interface showed: what changed in Obsidian since is merged field by field, a field changed on both sides is a
    // Conflict and nothing is written.

    Task<PleyTaskResult> CreateAsync(PleyTaskDraft draft, CancellationToken cancellationToken = default);

    /// <summary>Writes the fields of <paramref name="changed"/> that differ from the version it was read at
    /// (<see cref="PleyTask.Version"/> of <paramref name="changed"/>). Unknown properties and the rest of the note are kept.</summary>
    Task<PleyTaskResult> UpdateAsync(PleyTask changed, CancellationToken cancellationToken = default);

    /// <summary>Marks done (« ✅ date »). A repeating task gets its next occurrence (<see cref="PleyTaskResult.NextOccurrence"/>).</summary>
    Task<PleyTaskResult> CompleteAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Back to « À faire » (the next occurrence a completion created is kept: undo removes it).</summary>
    Task<PleyTaskResult> ReopenAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>A note task goes to the vault's « .trash » (as Obsidian does); a checkbox line is removed from its note,
    /// with its indented lines. Sub-tasks of a note task are not removed.</summary>
    Task<PleyTaskResult> DeleteAsync(string id, string expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>Takes back a change (one level per call: the interface keeps its own stack of PleyTaskUndo).</summary>
    Task<PleyTaskResult> UndoAsync(PleyTaskUndo undo, CancellationToken cancellationToken = default);

    // The base.

    /// <summary>The « .base » files of the vault (bounded), read off the interface thread.</summary>
    Task<IReadOnlyList<PleyTaskBaseInfo>> FindBasesAsync(CancellationToken cancellationToken = default);

    /// <summary>Uses this base (and view) from now on, with this property mapping (null: the mapping guessed from the base).</summary>
    Task<PleyTaskConnection> ConnectBaseAsync(string baseRelativePath, string? viewId, PleyTaskFieldMap? map = null, CancellationToken cancellationToken = default);

    /// <summary>Creates « Pley Tasks/Pley Tasks.base » and its « Tâches » folder in the vault (never replacing an existing
    /// file), then connects it.</summary>
    Task<PleyTaskConnection> CreateDefaultBaseAsync(CancellationToken cancellationToken = default);
}

/// <summary>Opens Pley Tasks' windows; implemented by OpenClicky.Windows (lot 2), called by the notch, the widget, the
/// launcher and the assistant. Every method is called on the interface thread.</summary>
public interface IPleyTasksWindow
{
    /// <summary>The manager, on a view (null: the last one used).</summary>
    void Show(string? viewId = null);

    /// <summary>The manager, with one task open.</summary>
    void ShowTask(string id);

    /// <summary>The manager's quick add field, focused.</summary>
    void ShowQuickAdd();

    /// <summary>The « Connecter une base » screen (list of bases, view, mapping).</summary>
    void ShowConnectBase();
}

/// <summary>Where every lot finds Pley Tasks (the notch views are created by id, without injection). Null in tests and
/// while Pley Tasks is not started.</summary>
public static class PleyTasksHub
{
    public static IPleyTaskService? Service { get; set; }
    public static IPleyTasksWindow? Window { get; set; }
}

/// <summary>Links to open a task in Obsidian.</summary>
public static class PleyTaskLinks
{
    /// <summary>« obsidian://open?path=… » for the task's note (Obsidian opens the vault that holds it). Checkbox tasks
    /// open their note; Obsidian has no link to a line, a « ^bloc » is added only when PleyCompanion writes the line.</summary>
    public static Uri? ObsidianUri(PleyTask task, string vaultPath)
    {
        if (string.IsNullOrWhiteSpace(vaultPath)) return null;
        try
        {
            var full = Path.GetFullPath(Path.Combine([vaultPath, .. task.Source.RelativePath.Split('/')]));
            if (!PleyMemory.ObsidianVault.IsInside(full, Path.GetFullPath(vaultPath))) return null;
            return new Uri("obsidian://open?path=" + Uri.EscapeDataString(full));
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or UriFormatException or PathTooLongException)
        {
            return null;
        }
    }
}
