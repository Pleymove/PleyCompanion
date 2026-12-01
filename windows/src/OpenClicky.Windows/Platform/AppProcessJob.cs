using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using OpenClicky.Core.Configuration;

namespace OpenClicky.Windows.Platform;

/// <summary>
/// A kill-on-close job for the long-lived processes the app owns (ProcessLaunchRequest.EndsWithApp: Pocket TTS kept
/// ready). The job's only handle is this process's, so Windows ends every process in it when the app exits, normally
/// or not: a kept-ready voice never outlives the app. Programs the person opens never join it.
/// </summary>
internal static class AppProcessJob
{
    private static readonly Lazy<IntPtr> Job = new(CreateJob, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Puts <paramref name="process"/> in the job; false (logged) when Windows refused, the process then runs on its own.</summary>
    public static bool TryAdd(Process process)
    {
        var job = Job.Value;
        if (job == IntPtr.Zero) return false;
        try
        {
            if (AssignProcessToJobObject(job, process.Handle)) return true;
            AppLog.Write($"process job: assignment refused ({new Win32Exception(Marshal.GetLastWin32Error()).NativeErrorCode})");
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            AppLog.Write($"process job: assignment failed ({error.GetType().Name})");
        }
        return false;
    }

    private static IntPtr CreateJob()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero)
        {
            AppLog.Write($"process job: not created ({Marshal.GetLastWin32Error()})");
            return IntPtr.Zero;
        }
        var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION { LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE },
        };
        var size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(limits, buffer, false);
            if (SetInformationJobObject(job, JobObjectExtendedLimitInformation, buffer, (uint)size)) return job;
            AppLog.Write($"process job: limits refused ({Marshal.GetLastWin32Error()})");
            CloseHandle(job);
            return IntPtr.Zero;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr securityAttributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
