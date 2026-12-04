// The Espace personnel on Windows (0.14): the bridge that keeps Pley Notes in the Obsidian vault, and what the step 6
// page of the welcome, the Obsidian tour and the Espace personnel page need from the rest of the app. AppComposition
// creates it once (PersonalSpaceModule.Install) and disposes it on quit. The CI probe builds its own services on a
// temporary profile and vault (PersonalSpaceProbe).

using System.Windows.Threading;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Conversations;
using OpenClicky.Core.Notes;
using OpenClicky.Core.PersonalSpace;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Windows.PleyMemory;

namespace OpenClicky.Windows.PersonalSpace;

/// <summary>What the step page, the Obsidian tour and the Espace personnel page use. Every member is called on the interface thread.</summary>
internal sealed class PersonalSpaceServices
{
    public required Preferences Preferences { get; init; }
    public required NoteVaultBridge Notes { get; init; }
    public PleyMemoryService? Memory { get; init; }
    public IPleyTaskService? Tasks { get; init; }
    public Func<ConversationStore?> Conversations { get; init; } = () => null;

    /// <summary>Where Obsidian and its vaults are looked for (the probe points it at a temporary folder).</summary>
    public Func<ObsidianEnvironment> Environment { get; init; } = ObsidianLauncher.CurrentEnvironment;
    public Func<bool> HasWinget { get; init; } = ObsidianLauncher.HasWinget;
    public Func<CancellationToken, Task<bool>> InstallObsidian { get; init; } = ObsidianLauncher.InstallWithWingetAsync;
    public Func<bool> OpenDownloadPage { get; init; } = ObsidianLauncher.OpenDownloadPage;
    public Func<string, string> OpenVault { get; init; } = ObsidianLauncher.OpenVault;
    public Action<string, string> OpenNote { get; init; } = ObsidianLauncher.OpenNote;
    public Func<bool> ProtocolRegistered { get; init; } = ObsidianLauncher.IsProtocolRegistered;

    /// <summary>Opens a note's floating window.</summary>
    public Action<string> OpenNoteWindow { get; init; } = _ => { };
    public Action ShowMemoryWindow { get; init; } = () => PleyMemoryHub.Window?.Show();
    public Action ShowTasksWindow { get; init; } = () => PleyTasksHub.Window?.Show();
    public Action ShowTaskQuickAdd { get; init; } = () => PleyTasksHub.Window?.ShowQuickAdd();
    public Action ShowConversations { get; init; } = () => OpenClicky.Core.Companion.ConversationWindows.Current?.ShowHistory();
    public Action ShowSyncSettings { get; init; } = () => { };
    public Action ShowDataLibrary { get; init; } = () => { };
    public Action OpenLauncher { get; init; } = () => { };
    /// <summary>Opens the Obsidian tour (the welcome's window with its step 6 only).</summary>
    public Action ShowObsidianTour { get; init; } = () => { };
    public Action ShowPersonalSpace { get; init; } = () => { };

    public bool ReduceMotion => Preferences.GetBool(OpenClicky.Core.Dictation.DictationSettings.Keys.ReduceAnimation);

    public MemorySettings MemorySettings => MemorySettings.Load(Preferences);
    public string? VaultPath => MemorySettings.VaultPath;
}

/// <summary>The app's Espace personnel, for the pages that need it (null in tests, tools and probes that build their own).</summary>
internal static class PersonalSpaceHub
{
    public static PersonalSpaceServices? Services { get; set; }
}

internal sealed class PersonalSpaceModule : IDisposable
{
    private readonly NoteVaultBridge bridge;
    private readonly PersonalSpaceServices services;

    private PersonalSpaceModule(NoteVaultBridge bridge, PersonalSpaceServices services)
    {
        this.bridge = bridge;
        this.services = services;
    }

    public PersonalSpaceServices Services => services;

    /// <param name="create">Builds the services around the bridge, with the links to the rest of the app (windows, settings, the Obsidian tour).</param>
    public static PersonalSpaceModule Install(Preferences preferences, Dispatcher dispatcher, Func<NoteVaultBridge, PersonalSpaceServices> create)
    {
        var bridge = new NoteVaultBridge(PleyNotesStore.Shared, preferences, dispatcher);
        var services = create(bridge);
        bridge.Start();
        PersonalSpaceHub.Services = services;
        return new PersonalSpaceModule(bridge, services);
    }

    public void Dispose()
    {
        if (PersonalSpaceHub.Services == services) PersonalSpaceHub.Services = null;
        bridge.Dispose();
    }
}
