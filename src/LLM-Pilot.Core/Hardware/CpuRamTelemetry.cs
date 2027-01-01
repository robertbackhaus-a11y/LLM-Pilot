using System.Runtime.InteropServices;

namespace LLM_Pilot.Core.Hardware;

/// <summary>
/// CPU and main-memory usage for F02.
/// CPU: <c>GetSystemTimes</c>, the busy share since the previous reading; the first reading has none yet.
/// It replaced WMI, which took about as long as the polling interval itself. RAM: <c>GlobalMemoryStatusEx</c> (in-box, allocation free).
/// Both are wrapped so that a failure yields <c>null</c> plus a reason instead of an
/// invented value.
/// </summary>
public sealed class CpuRamTelemetry : IDisposable
{
    /// <summary>Win32 MEMORYSTATUSEX: dwLength, dwMemoryLoad (DWORD) followed by seven
    /// DWORDLONG size fields - 64 bytes. A wrong layout makes the API fail with
    /// ERROR_INVALID_PARAMETER (87).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoadPercent;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    private (long Idle, long Total)? _times;

    private string? _reason;
    private CpuRamSnapshot _last = new();
    private bool _disposed;

    public CpuRamSnapshot Last => _last;
    public string? UnavailableReason => _reason;

    /// <summary>Read CPU and RAM once. Never throws.</summary>
    public CpuRamSnapshot Read()
    {
        if (_disposed) { _last = new CpuRamSnapshot { Availability = MetricAvailability.Unavailable, UnavailableReason = "disposed" }; return _last; }

        var reasons = new List<string>();
        uint wmiMemoryLoad = 0;
        double? cpu = null;
        ulong? total = null, free = null, commitLimit = null, committed = null;

        try
        {
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                var now = (Idle: idle, Total: kernel + user); // the kernel time contains the idle time
                if (_times is { } before) cpu = BusyPercent(now.Idle - before.Idle, now.Total - before.Total);
                _times = now;
            }
            else reasons.Add($"GetSystemTimes failed (Win32 error {Marshal.GetLastWin32Error()})");
        }
        catch (Exception ex) { reasons.Add("CPU: " + ex.Message); }

        try
        {
            var m = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (GlobalMemoryStatusEx(ref m))
            {
                total = m.TotalPhys;
                free = m.AvailPhys;
                wmiMemoryLoad = m.MemoryLoadPercent;
                // Despite their names these two are the commit limit and what is left of it (RAM + page files).
                commitLimit = m.TotalPageFile;
                committed = m.TotalPageFile - Math.Min(m.AvailPageFile, m.TotalPageFile);
            }
            else reasons.Add($"GlobalMemoryStatusEx failed (Win32 error {Marshal.GetLastWin32Error()})");
        }
        catch (Exception ex) { reasons.Add("RAM: " + ex.Message); }

        ulong? used = total is ulong t && free is ulong f ? t - f : null;

        _last = new CpuRamSnapshot
        {
            CpuUtilizationPercent = cpu,
            LogicalProcessorCount = Environment.ProcessorCount,
            RamTotalBytes = total,
            RamFreeBytes = free,
            RamUsedBytes = used,
            CommitLimitBytes = commitLimit,
            CommittedBytes = committed,
            Availability = (cpu is not null || total is not null) ? MetricAvailability.Available : MetricAvailability.Unavailable,
            UnavailableReason = reasons.Count == 0 ? null : string.Join("; ", reasons),
        };
        _reason = _last.UnavailableReason;
        return _last;
    }

    /// <summary>Null when no time has passed between the two readings.</summary>
    internal static double? BusyPercent(long idle, long total)
        => total > 0 ? Math.Clamp(100.0 * (total - idle) / total, 0, 100) : null;

    public void Dispose()
    {
        _disposed = true;
    }
}
