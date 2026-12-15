// Pley Local : la lecture du matériel de ce PC pour l’assistant local, sans droits particuliers et hors du fil de
// l’interface. Processeur (registre), architecture, AVX2, mémoire vive (GlobalMemoryStatusEx), toutes les cartes
// graphiques avec leur fabricant (registre des cartes d’affichage, identifiant PCI) et l’espace libre du dossier des
// modèles. Une valeur illisible reste inconnue (0 ou null) : rien n’est deviné.

using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.LocalLlm;

namespace OpenClicky.Windows.LocalLlm;

internal static class WindowsLocalHardware
{
    private const string DisplayAdapters = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static Task<LocalHardware> DetectAsync(string modelsFolder) => Task.Run(() => Detect(modelsFolder));

    public static LocalHardware Detect(string modelsFolder)
    {
        long ram = 0, available = 0;
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref status))
        {
            ram = (long)status.TotalPhysical;
            available = (long)status.AvailablePhysical;
        }
        var architecture = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => CpuArchitecture.X64,
            Architecture.Arm64 => CpuArchitecture.Arm64,
            _ => CpuArchitecture.Other,
        };
        var avx2 = architecture == CpuArchitecture.X64 && System.Runtime.Intrinsics.X86.Avx2.IsSupported;
        return new LocalHardware(CpuName(), architecture, Environment.ProcessorCount, avx2, ram, available, Gpus(), FreeSpace(modelsFolder));
    }

    private static string? CpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (key?.GetValue("ProcessorNameString") as string)?.Trim();
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static IReadOnlyList<GpuInfo> Gpus()
    {
        var gpus = new List<GpuInfo>();
        try
        {
            using var adapters = Registry.LocalMachine.OpenSubKey(DisplayAdapters);
            foreach (var id in adapters?.GetSubKeyNames() ?? [])
            {
                if (id.Length != 4 || !id.All(char.IsDigit)) continue;
                using var adapter = adapters!.OpenSubKey(id);
                if (adapter?.GetValue("DriverDesc") is not string name || string.IsNullOrWhiteSpace(name)) continue;
                var bytes = Bytes(adapter.GetValue("HardwareInformation.qwMemorySize")) ?? Bytes(adapter.GetValue("HardwareInformation.MemorySize")) ?? 0;
                var vendor = VendorId(adapter.GetValue("MatchingDeviceId") as string);
                // Le même modèle de carte apparaît parfois deux fois (ancien pilote) : on ne garde que la première.
                if (gpus.Any(gpu => gpu.Name == name.Trim() && gpu.DedicatedBytes == bytes)) continue;
                gpus.Add(new GpuInfo(name.Trim(), bytes, vendor, (adapter.GetValue("DriverVersion") as string)?.Trim()));
            }
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            AppLog.Write($"pley local: graphics cards unreadable ({error.GetType().Name})");
        }
        return gpus;
    }

    /// <summary>« PCI\VEN_10DE&amp;DEV_2684 » → « 10DE ».</summary>
    internal static string? VendorId(string? matchingDeviceId)
    {
        if (string.IsNullOrEmpty(matchingDeviceId)) return null;
        var index = matchingDeviceId.IndexOf("VEN_", StringComparison.OrdinalIgnoreCase);
        return index >= 0 && matchingDeviceId.Length >= index + 8 ? matchingDeviceId.Substring(index + 4, 4).ToUpperInvariant() : null;
    }

    private static long FreeSpace(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            return string.IsNullOrEmpty(root) ? 0 : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return 0;
        }
    }

    private static long? Bytes(object? value) => value switch
    {
        long number => number,
        int number => (uint)number,
        byte[] { Length: >= 8 } raw => BitConverter.ToInt64(raw, 0),
        byte[] { Length: >= 4 } raw => BitConverter.ToUInt32(raw, 0),
        _ => null,
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);
}
