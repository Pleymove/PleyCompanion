using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Tests.SystemCommands;

internal sealed class FakeSystemControl : ISystemControl
{
    public List<string> Calls { get; } = [];
    public int? Volume { get; set; } = 37;
    public bool? Muted { get; set; } = false;
    public bool Refuse { get; set; }
    public bool Throw { get; set; }
    public List<AudioOutputDevice> Outputs { get; } =
    [
        new("{0.0.0}.{speakers}", "Haut-parleurs (Realtek)", true),
        new("{0.0.0}.{headset}", "Casque Bluetooth", false),
    ];
    public SystemInfoSnapshot Info { get; set; } = new()
    {
        WindowsName = "Windows 11 Pro",
        WindowsVersion = "24H2",
        Build = "26100.2314",
        ComputerName = "PC-TEST",
        Processor = "Processeur de test",
        LogicalProcessors = 16,
        MemoryTotalBytes = 32L * 1024 * 1024 * 1024,
        MemoryAvailableBytes = 20L * 1024 * 1024 * 1024,
        SystemDrive = "C:",
        SystemDriveFreeBytes = 200L * 1024 * 1024 * 1024,
        SystemDriveTotalBytes = 1024L * 1024 * 1024 * 1024,
        Uptime = TimeSpan.FromHours(27.5),
        Screens = 2,
        AppVersion = "0.14.0-beta.1",
    };

    private bool Do(string call)
    {
        if (Throw) throw new InvalidOperationException("panne");
        Calls.Add(call);
        return !Refuse;
    }

    public bool LockSession() => Do("lock");
    public bool Sleep() => Do("sleep");
    public bool SignOut() => Do("sign-out");
    public bool Restart() => Do("restart");
    public bool ShutDown() => Do("shutdown");
    public bool EmptyRecycleBin() => Do("empty-bin");
    public bool OpenSettingsPage(string address) => Do("settings " + address);
    public bool OpenTaskManager() => Do("task-manager");
    public bool OpenFolder(SystemFolder folder) => Do("folder " + folder);
    public int? GetVolume() { Do("get-volume"); return Volume; }
    public bool SetVolume(int percent) { var done = Do($"set-volume {percent}"); if (done) Volume = percent; return done; }
    public bool? IsMuted() { Do("is-muted"); return Muted; }
    public bool SetMuted(bool muted) { var done = Do($"set-muted {muted}"); if (done) Muted = muted; return done; }
    public IReadOnlyList<AudioOutputDevice> AudioOutputs() { Do("outputs"); return Outputs; }
    public bool SetDefaultAudioOutput(string deviceId) => Do("default-output " + deviceId);
    public SystemInfoSnapshot ReadSystemInfo() { Do("info"); return Info; }
}
