using System.Runtime.InteropServices;
using System.Management;

namespace LLM_Pilot.Core.Hardware;

/// <summary>
/// CPU and main-memory usage for F02.
/// CPU: WMI <c>Win32_Processor.LoadPercentage</c> (already normalised to percent,
/// no extra dependency). RAM: <c>GlobalMemoryStatusEx</c> (in-box, allocation free).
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
        int? cores = null;
        ulong? total = null, free = null, commitLimit = null, committed = null;

        try
        {
            var searcher = new ManagementObjectSearcher("SELECT LoadPercentage, NumberOfCores FROM Win32_Processor");
            double sum = 0; int count = 0;
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    var lp = o["LoadPercentage"];
                    if (lp != null)
                    {
                        double v = Convert.ToDouble(lp);
                        if (v >= 0) { sum += v; count++; }
                    }
                    var nc = o["NumberOfCores"];
                    if (nc != null) cores = Convert.ToInt32(nc);
                }
            }
            if (count > 0) cpu = Math.Clamp(sum / count, 0, 100);
            else reasons.Add("Win32_Processor.LoadPercentage not reported");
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
            LogicalProcessorCount = cores,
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

    public void Dispose()
    {
        _disposed = true;
    }
}
