using System.Runtime.InteropServices;

namespace SysPulse.Sensors;

/// <summary>CPU / 内存 / 网速 的原生调用封装。</summary>
internal static class NativeMetrics
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    private static long _prevIdle, _prevKernel, _prevUser;
    private static double _lastCpu;

    /// <summary>两次采样之间的 CPU 总占用率（0-100）。</summary>
    public static double CpuUsage()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user))
            return _lastCpu;

        long dIdle = idle - _prevIdle;
        long dKernel = kernel - _prevKernel;
        long dUser = user - _prevUser;
        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        long total = dKernel + dUser;
        if (total <= 0 || dIdle < 0 || total < dIdle)
            return _lastCpu;

        double busy = (total - dIdle) * 100.0 / total;
        _lastCpu = Math.Clamp(busy, 0, 100);
        return _lastCpu;
    }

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

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    public static (double Percent, ulong Used, ulong Total) Memory()
    {
        var st = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref st))
            return (0, 0, 0);
        return (st.dwMemoryLoad, st.ullTotalPhys - st.ullAvailPhys, st.ullTotalPhys);
    }

    /// <summary>CPU 当前频率（MHz），来自 CallNtPowerInformation，失败返回 null。</summary>
    public static double? CpuFrequencyMHz()
    {
        try
        {
            var buffer = PowerBuffer;
            int status = CallNtPowerInformation(11 /* ProcessorInformation */, IntPtr.Zero, 0, buffer, buffer.Length);
            if (status != 0)
                return null;

            // PROCESSOR_POWER_INFORMATION { ULONG Number; ULONG MaxMhz; ULONG CurrentMhz; ULONG MhzLimit; ULONG MaxIdleState; ULONG CurrentIdleState; }
            int maxMhz = BitConverter.ToInt32(buffer, 4);
            int curMhz = BitConverter.ToInt32(buffer, 8);
            if (curMhz <= 0)
                return null;
            return Math.Min(curMhz, maxMhz > 0 ? maxMhz : curMhz);
        }
        catch
        {
            return null;
        }
    }

    private static readonly byte[] PowerBuffer = new byte[4096];

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern int CallNtPowerInformation(int informationLevel, IntPtr inputBuffer, int inputBufferLength,
        [Out] byte[] outputBuffer, int outputBufferLength);
}

