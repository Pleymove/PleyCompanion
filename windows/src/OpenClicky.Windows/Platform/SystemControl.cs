// The Windows side of the launcher's system commands (Core/SystemCommands, Core/Platform/ISystemControl.cs).
//
// Nothing here runs a command built from what the person typed: settings pages must be « ms-settings: » addresses
// made of plain letters, folders come from a fixed list, and the only programs started are Windows' own
// (shutdown.exe, taskmgr.exe, explorer.exe) with fixed arguments. Nothing asks for elevation: the Task Manager
// elevates itself when Windows decides so, and a refused UAC prompt only returns false.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Platform;
using static OpenClicky.Windows.Platform.NativeMethods;

namespace OpenClicky.Windows.Platform;

public sealed class SystemControl : ISystemControl
{
    private static readonly Guid FOLDERID_Pictures = new("33E28130-4E1E-4676-835A-98395C3BC3BB");
    private static readonly Guid FOLDERID_Music = new("4BD8D571-6D19-48D3-BE97-422220080E43");
    private static readonly Guid FOLDERID_Videos = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC");

    public bool LockSession() => LockWorkStation();

    public bool Sleep() => SetSuspendState(false, false, false);

    public bool SignOut() => ExitWindowsEx(EWX_LOGOFF, SHTDN_REASON_FLAG_PLANNED);

    public bool Restart() => RunShutdown("/r");

    public bool ShutDown() => RunShutdown("/s");

    public bool EmptyRecycleBin()
    {
        var result = SHEmptyRecycleBin(0, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        // E_UNEXPECTED when the bin was already empty: nothing left to do, so it is done.
        return result == 0 || unchecked((uint)result) == 0x8000FFFF;
    }

    public bool OpenSettingsPage(string address)
    {
        if (!IsSettingsAddress(address)) return false;
        return Shell(address);
    }

    /// <summary>« ms-settings: » followed only by letters, digits and dashes: never a path, an argument or another scheme.</summary>
    internal static bool IsSettingsAddress(string address) =>
        address.StartsWith("ms-settings:", StringComparison.Ordinal) && address.Length <= 64 &&
        address["ms-settings:".Length..].All(letter => letter is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    public bool OpenTaskManager() => Shell("taskmgr.exe");

    public bool OpenFolder(SystemFolder folder)
    {
        var target = folder switch
        {
            SystemFolder.Desktop => KnownFolder(FOLDERID_Desktop),
            SystemFolder.Documents => KnownFolder(FOLDERID_Documents),
            SystemFolder.Downloads => KnownFolder(FOLDERID_Downloads),
            SystemFolder.Pictures => KnownFolder(FOLDERID_Pictures),
            SystemFolder.Music => KnownFolder(FOLDERID_Music),
            SystemFolder.Videos => KnownFolder(FOLDERID_Videos),
            SystemFolder.Home => KnownFolder(FOLDERID_Profile) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            SystemFolder.ThisPC => "shell:MyComputerFolder",
            SystemFolder.RecycleBin => "shell:RecycleBinFolder",
            SystemFolder.AppData => OpenClickyPaths.AppDataDirectory,
            _ => null,
        };
        if (string.IsNullOrEmpty(target)) return false;
        if (!target.StartsWith("shell:", StringComparison.Ordinal) && !Directory.Exists(target)) return false;
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
            {
                UseShellExecute = false,
            };
            start.ArgumentList.Add(target);
            using var process = Process.Start(start);
            return true;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            AppLog.Write($"system: opening a folder failed: {error.Message}");
            return false;
        }
    }

    // ------------------------------------------------------------------ sound

    public int? GetVolume()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return (int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
        }
        catch (COMException) { return null; }
    }

    public bool SetVolume(int percent)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return false;
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var level = Math.Clamp(percent, 0, 100);
            device.AudioEndpointVolume.MasterVolumeLevelScalar = level / 100f;
            if (level > 0 && device.AudioEndpointVolume.Mute) device.AudioEndpointVolume.Mute = false;
            return true;
        }
        catch (COMException) { return false; }
    }

    public bool? IsMuted()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.AudioEndpointVolume.Mute;
        }
        catch (COMException) { return null; }
    }

    public bool SetMuted(bool muted)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return false;
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            device.AudioEndpointVolume.Mute = muted;
            return true;
        }
        catch (COMException) { return false; }
    }

    public IReadOnlyList<AudioOutputDevice> AudioOutputs()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            string? defaultId = null;
            if (enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                using var current = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                defaultId = current.ID;
            }
            var outputs = new List<AudioOutputDevice>();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    string name;
                    try { name = device.FriendlyName; }
                    catch (COMException) { name = "Sortie audio"; }
                    outputs.Add(new AudioOutputDevice(device.ID, name, device.ID == defaultId));
                }
            }
            return outputs;
        }
        catch (COMException error)
        {
            AppLog.Write($"system: listing sound outputs failed: 0x{error.HResult:X8}");
            return [];
        }
    }

    public bool SetDefaultAudioOutput(string deviceId)
    {
        // Only an active output Windows itself listed, never an arbitrary string.
        if (!AudioOutputs().Any(device => device.Id == deviceId)) return false;
        object? instance = null;
        try
        {
            instance = Activator.CreateInstance(Type.GetTypeFromCLSID(PolicyConfigClass, throwOnError: true)!);
            if (instance is not IPolicyConfig policy) return false;
            foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications })
                if (policy.SetDefaultEndpoint(deviceId, role) != 0) return false;
            return true;
        }
        catch (Exception error) when (error is COMException or InvalidCastException or TypeLoadException)
        {
            AppLog.Write($"system: changing the sound output failed: {error.GetType().Name}");
            return false;
        }
        finally
        {
            if (instance != null && Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance);
        }
    }

    // ------------------------------------------------------------------ information

    public SystemInfoSnapshot ReadSystemInfo()
    {
        string? productName = null, displayVersion = null, build = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            productName = key?.GetValue("ProductName") as string;
            displayVersion = key?.GetValue("DisplayVersion") as string;
            var currentBuild = key?.GetValue("CurrentBuild") as string;
            var revision = key?.GetValue("UBR") is int ubr ? ubr.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            build = currentBuild is null ? null : revision is null ? currentBuild : $"{currentBuild}.{revision}";
            // Windows 11 still says « Windows 10 » in ProductName: its builds start at 22000.
            if (productName != null && int.TryParse(currentBuild, out var number) && number >= 22000)
                productName = productName.Replace("Windows 10", "Windows 11", StringComparison.Ordinal);
        }
        catch (Exception error) when (error is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }

        string? processor = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            processor = (key?.GetValue("ProcessorNameString") as string)?.Trim();
        }
        catch (Exception error) when (error is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }

        long? memoryTotal = null, memoryAvailable = null;
        var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref memory))
        {
            memoryTotal = (long)memory.ullTotalPhys;
            memoryAvailable = (long)memory.ullAvailPhys;
        }

        string? drive = null;
        long? driveFree = null, driveTotal = null;
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            if (!string.IsNullOrEmpty(root))
            {
                var info = new DriveInfo(root);
                drive = root.TrimEnd('\\');
                driveFree = info.AvailableFreeSpace;
                driveTotal = info.TotalSize;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { }

        var appVersion = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (appVersion?.IndexOf('+') is int plus and > 0) appVersion = appVersion[..plus];

        return new SystemInfoSnapshot
        {
            WindowsName = productName,
            WindowsVersion = displayVersion,
            Build = build,
            ComputerName = Environment.MachineName,
            Processor = processor,
            LogicalProcessors = Environment.ProcessorCount,
            MemoryTotalBytes = memoryTotal,
            MemoryAvailableBytes = memoryAvailable,
            SystemDrive = drive,
            SystemDriveFreeBytes = driveFree,
            SystemDriveTotalBytes = driveTotal,
            Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64),
            Screens = GetSystemMetrics(SM_CMONITORS),
            AppVersion = appVersion,
        };
    }

    // ------------------------------------------------------------------ helpers

    private static bool RunShutdown(string mode)
    {
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            // No /f: apps can still ask to save their work.
            start.ArgumentList.Add(mode);
            start.ArgumentList.Add("/t");
            start.ArgumentList.Add("0");
            using var process = Process.Start(start);
            return process != null;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            AppLog.Write($"system: shutdown.exe {mode} failed: {error.Message}");
            return false;
        }
    }

    private static bool Shell(string target)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            // A refused UAC prompt (ERROR_CANCELLED) lands here too.
            AppLog.Write($"system: opening {target} failed: {error.Message}");
            return false;
        }
    }

    private const uint EWX_LOGOFF = 0x00000000;
    private const uint SHTDN_REASON_FLAG_PLANNED = 0x80000000;
    private const uint SHERB_NOCONFIRMATION = 0x00000001;
    private const uint SHERB_NOPROGRESSUI = 0x00000002;
    private const uint SHERB_NOSOUND = 0x00000004;
    private const int SM_CMONITORS = 80;

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ExitWindowsEx(uint flags, uint reason);

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState(
        [MarshalAs(UnmanagedType.U1)] bool hibernate,
        [MarshalAs(UnmanagedType.U1)] bool forceCritical,
        [MarshalAs(UnmanagedType.U1)] bool disableWakeEvent);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(nint hwnd, string? rootPath, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    // The Windows audio policy object used by the Sound control panel to change the default output (no public API).
    private static readonly Guid PolicyConfigClass = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");

    [ComImport]
    [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, out nint format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int defaultFormat, out nint format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, nint endpointFormat, nint mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int defaultPeriod, out long defaultPeriodValue, out long minimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, nint period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, nint mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, nint mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int store, nint key, nint value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int store, nint key, nint value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, Role role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int visible);
    }
}
