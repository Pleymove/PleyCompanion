// The Windows side of the launcher's system commands (Core/SystemCommands): session, settings pages, folders, sound
// and the facts of « Informations système ». Implemented in OpenClicky.Windows/Platform/SystemControl.cs.
//
// Rules: every call is quick (a few milliseconds) and never elevated; nothing here runs a command built from what the
// person typed. Settings pages and folders come from the fixed catalog (SystemCommandCatalog), and the adapter checks
// them again (ms-settings: only, known folders only).

namespace OpenClicky.Core.Platform;

/// <summary>A folder the launcher opens by name (never a path typed by the person).</summary>
public enum SystemFolder
{
    Desktop,
    Documents,
    Downloads,
    Pictures,
    Music,
    Videos,
    Home,
    ThisPC,
    RecycleBin,
    AppData,
}

/// <summary>One sound output (speakers, headphones, a screen's speakers).</summary>
/// <param name="Id">The endpoint id given by Windows; opaque, only passed back to <see cref="ISystemControl.SetDefaultAudioOutput"/>.</param>
public sealed record AudioOutputDevice(string Id, string Name, bool IsDefault);

/// <summary>What « Informations système » shows. Null values were not available.</summary>
public sealed record SystemInfoSnapshot
{
    public string? WindowsName { get; init; }
    public string? WindowsVersion { get; init; }
    public string? Build { get; init; }
    public string? ComputerName { get; init; }
    public string? Processor { get; init; }
    public int? LogicalProcessors { get; init; }
    public long? MemoryTotalBytes { get; init; }
    public long? MemoryAvailableBytes { get; init; }
    public string? SystemDrive { get; init; }
    public long? SystemDriveFreeBytes { get; init; }
    public long? SystemDriveTotalBytes { get; init; }
    public TimeSpan? Uptime { get; init; }
    public int? Screens { get; init; }
    public string? AppVersion { get; init; }
}

public interface ISystemControl
{
    /// <summary>Locks the session (Win + L).</summary>
    bool LockSession();

    /// <summary>Puts the PC to sleep.</summary>
    bool Sleep();

    /// <summary>Signs out; apps can still ask to save their work.</summary>
    bool SignOut();

    /// <summary>Restarts the PC; apps can still ask to save their work.</summary>
    bool Restart();

    /// <summary>Shuts the PC down; apps can still ask to save their work.</summary>
    bool ShutDown();

    /// <summary>Empties the recycle bin of every drive, without Windows' own question (the launcher asked first).</summary>
    bool EmptyRecycleBin();

    /// <summary>Opens a page of the Windows Settings app. Only « ms-settings: » addresses are accepted.</summary>
    bool OpenSettingsPage(string address);

    /// <summary>Opens the Task Manager.</summary>
    bool OpenTaskManager();

    /// <summary>Opens a folder in File Explorer.</summary>
    bool OpenFolder(SystemFolder folder);

    /// <summary>The default output's volume, 0–100, or null when there is no output.</summary>
    int? GetVolume();

    /// <summary>Sets the default output's volume (0–100) and unmutes it when above 0.</summary>
    bool SetVolume(int percent);

    /// <summary>Whether the default output is muted, or null when there is no output.</summary>
    bool? IsMuted();

    bool SetMuted(bool muted);

    /// <summary>The active sound outputs, the default one marked. Can take a few milliseconds: never on the UI thread.</summary>
    IReadOnlyList<AudioOutputDevice> AudioOutputs();

    /// <summary>Makes this output the default one for every use (console, multimedia, communications).</summary>
    bool SetDefaultAudioOutput(string deviceId);

    /// <summary>Reads the facts shown by « Informations système »; quick, but kept off the UI thread when possible.</summary>
    SystemInfoSnapshot ReadSystemInfo();
}
