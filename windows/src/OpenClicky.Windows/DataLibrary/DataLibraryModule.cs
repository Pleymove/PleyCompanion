//
//  DataLibraryModule.cs
//  PleyCompanion (Mes données)
//
//  The « Mes données » window's owner: builds the DataLibrary from the stores the app already has (never a second
//  copy of a store: an import must go through the instance the windows show), opens the window on the interface
//  thread, and prunes the histories past their retention two minutes after start, then once a day, off the
//  interface thread.
//

using System.Windows.Threading;
using OpenClicky.Core.ClipHistory;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.DataLibrary;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Extensions;
using OpenClicky.Core.Notes;
using OpenClicky.Core.Quicklinks;
using OpenClicky.Core.Routines;
using OpenClicky.Core.Settings;
using OpenClicky.Core.Snippets;
using CoreDataLibrary = OpenClicky.Core.DataLibrary.DataLibrary;

namespace OpenClicky.Windows.DataLibrary;

/// <summary>What the composition hands the module (null leaves a category out).</summary>
internal sealed record DataLibraryInputs
{
    public required Preferences Preferences { get; init; }
    public required Dispatcher Dispatcher { get; init; }
    public PleyNotesStore? Notes { get; init; }
    public SnippetStore? Snippets { get; init; }
    public QuicklinkStore? Quicklinks { get; init; }
    public DictationSpaceStore? Words { get; init; }
    public Func<string>? DrawingsFolder { get; init; }
    public Func<IReadOnlyList<string>, bool>? RecycleFiles { get; init; }
    public ClipHistoryStore? ClipboardHistory { get; init; }
    public TakeStore? DictationHistory { get; init; }
    public TakeAudioStore? FailedTakes { get; init; }
    /// <summary>Built after the library in the composition: read when a category needs them.</summary>
    public Func<RoutineStore?>? Routines { get; init; }
    public Func<ActionRegistry?>? RoutineActions { get; init; }
    public Func<ConversationStore?>? Conversations { get; init; }
    /// <summary>Pley Memory (0.14): created after the library, read when « Mes données » needs it.</summary>
    public Func<OpenClicky.Core.PleyMemory.MemoryStore?>? Memory { get; init; }
}

internal sealed class DataLibraryModule : IDisposable
{
    public static readonly TimeSpan FirstPruneDelay = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan PruneInterval = TimeSpan.FromHours(24);

    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer pruneTimer;
    private readonly List<IDisposable> observations = [];
    private DataLibraryWindow? window;
    private int pruning;

    private DataLibraryModule(CoreDataLibrary library, Dispatcher dispatcher)
    {
        Library = library;
        this.dispatcher = dispatcher;
        Provider = new DataLibraryLauncherProvider(Show);
        pruneTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = FirstPruneDelay };
        pruneTimer.Tick += (_, _) =>
        {
            pruneTimer.Interval = PruneInterval;
            PruneSoon();
        };
    }

    public CoreDataLibrary Library { get; }

    /// <summary>The app's module, for the Settings row (Confidentialité › Mes données); null in probes and tests.</summary>
    public static DataLibraryModule? Current { get; private set; }

    /// <summary>« Mes données », « Sauvegarder mes données », « Restaurer une sauvegarde » in Alt + Espace.</summary>
    public DataLibraryLauncherProvider Provider { get; }

    public static DataLibraryModule Create(DataLibraryInputs inputs)
    {
        var dispatcher = inputs.Dispatcher;
        // The stores belong to the interface thread: a category runs its store calls there and waits.
        StoreThread storeThread = action =>
        {
            if (dispatcher.CheckAccess()) action();
            else dispatcher.Invoke(action);
        };
        var library = StandardCategories.Create(new StandardDataSources
        {
            Preferences = inputs.Preferences,
            StoreThread = storeThread,
            ShellSettingsChanged = OpenClickyConfiguration.Reload,
            Notes = inputs.Notes,
            Snippets = inputs.Snippets,
            Quicklinks = inputs.Quicklinks,
            Words = inputs.Words,
            DrawingsFolder = inputs.DrawingsFolder,
            RecycleFiles = inputs.RecycleFiles,
            ClipboardHistory = inputs.ClipboardHistory,
            ClipboardHistoryDirectory = inputs.ClipboardHistory is null ? null : FileClipHistoryStorage.DefaultDirectory,
            DictationHistory = inputs.DictationHistory is { } takes ? () => takes : null,
            FailedTakes = inputs.FailedTakes,
            Routines = inputs.Routines,
            RoutineActions = inputs.RoutineActions,
            Conversations = inputs.Conversations,
            Memory = inputs.Memory,
        }, AppVersion.ShortVersion);
        var module = new DataLibraryModule(library, dispatcher);
        // A retention changed (here or in the clipboard's window): prune now rather than tomorrow.
        foreach (var category in library.Categories.OfType<IRetainedDataCategory>())
            module.observations.Add(inputs.Preferences.Observe(category.RetentionKey, module.PruneSoon));
        return module;
    }

    public void Start()
    {
        Current = this;
        pruneTimer.Start();
    }

    /// <summary>Opens the window (any thread).</summary>
    public void Show(DataLibrarySection section = DataLibrarySection.Overview)
    {
        void Present()
        {
            if (window is null)
            {
                // The window is closed, not hidden: the next Show builds a fresh one.
                var created = new DataLibraryWindow(Library);
                created.Closed += (_, _) => { if (window == created) window = null; };
                window = created;
            }
            window.Present(section);
        }
        if (dispatcher.CheckAccess()) Present();
        else dispatcher.BeginInvoke(Present);
    }

    /// <summary>Prunes off the interface thread; one prune at a time.</summary>
    private void PruneSoon()
    {
        if (Interlocked.Exchange(ref pruning, 1) == 1) return;
        _ = Task.Run(() =>
        {
            try
            {
                var removed = Library.PruneHistories();
                if (removed > 0) AppLog.Write($"data: {removed} history items past their retention removed");
            }
            catch (Exception error)
            {
                AppLog.Write($"data: pruning failed: {error.GetType().Name}");
            }
            finally
            {
                Interlocked.Exchange(ref pruning, 0);
            }
        });
    }

    public void Dispose()
    {
        pruneTimer.Stop();
        if (Current == this) Current = null;
        foreach (var observation in observations) observation.Dispose();
        observations.Clear();
        window?.Close();
        window = null;
    }
}
