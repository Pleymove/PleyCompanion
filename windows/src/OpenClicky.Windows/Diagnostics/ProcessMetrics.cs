// Mission 9 (0.14): what this process costs right now, and the processes it started (the Sherpa voice helpers,
// Pocket TTS kept ready, the WebView2 drawing stage). Read by the diagnostics page and by the robustness probe's
// leak loop. Counters only: no command line, no window title, no file name.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OpenClicky.Windows.Diagnostics;

/// <summary>One process at one moment.</summary>
internal sealed record ProcessSample(
    int ProcessId,
    string Name,
    long WorkingSetBytes,
    long PrivateBytes,
    TimeSpan CpuTime,
    int Threads,
    int Handles,
    int GdiObjects,
    int UserObjects,
    DateTime? StartedAt);

internal static class ProcessMetrics
{
    private const uint GrGdiObjects = 0;
    private const uint GrUserObjects = 1;

    /// <summary>This process: memory, CPU time, threads, kernel handles and GDI/USER objects (the leak counters).</summary>
    public static ProcessSample Current()
    {
        using var process = Process.GetCurrentProcess();
        return Sample(process) ?? throw new InvalidOperationException("the current process could not be read");
    }

    /// <summary>Every live process whose parent is this one (direct children only).</summary>
    public static IReadOnlyList<ProcessSample> Children() => ChildrenOf(Environment.ProcessId);

    public static IReadOnlyList<ProcessSample> ChildrenOf(int parentId)
    {
        var samples = new List<ProcessSample>();
        foreach (var childId in ChildProcessIds(parentId))
        {
            try
            {
                using var child = Process.GetProcessById(childId);
                if (Sample(child) is { } sample) samples.Add(sample);
            }
            catch (ArgumentException)
            {
                // Ended between the snapshot and now.
            }
        }
        return samples;
    }

    public static ProcessSample? Sample(Process process)
    {
        try
        {
            process.Refresh();
            DateTime? started = null;
            try { started = process.StartTime; } catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }
            var handle = process.Handle;
            return new ProcessSample(process.Id, process.ProcessName, process.WorkingSet64, process.PrivateMemorySize64,
                process.TotalProcessorTime, process.Threads.Count, process.HandleCount,
                (int)GetGuiResources(handle, GrGdiObjects), (int)GetGuiResources(handle, GrUserObjects), started);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // Another user's process, or one that just ended.
            return null;
        }
    }

    /// <summary>The ids of the processes whose parent is <paramref name="parentId"/>, from a Toolhelp snapshot.</summary>
    public static IReadOnlyList<int> ChildProcessIds(int parentId)
    {
        var children = new List<int>();
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == InvalidHandleValue) return children;
        try
        {
            var entry = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (!Process32First(snapshot, ref entry)) return children;
            do
            {
                if (entry.ParentProcessId == parentId && entry.ProcessId != parentId) children.Add((int)entry.ProcessId);
            }
            while (Process32Next(snapshot, ref entry));
        }
        finally
        {
            CloseHandle(snapshot);
        }
        return children;
    }

    public static string Megabytes(long bytes) => $"{bytes / (1024.0 * 1024.0):0.0} Mo";

    private const uint Th32csSnapProcess = 0x00000002;
    private static readonly nint InvalidHandleValue = -1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public nint DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW", SetLastError = true)]
    private static extern bool Process32First(nint snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW", SetLastError = true)]
    private static extern bool Process32Next(nint snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint process, uint flags);
}
