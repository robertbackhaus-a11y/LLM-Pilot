using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LLM_Pilot.Core.Hardware.Native;

namespace LLM_Pilot.Core.Hardware;

/// <summary>
/// GPU telemetry through NVML (nvml.dll). Supports any number of NVIDIA devices
/// (nvmlDeviceGetCount_v2 + per-index handles). If the library, the driver or a single
/// metric is missing, the affected values stay null and <see cref="IHardwareBackend.IsAvailable"/>
/// / <see cref="GpuSnapshot.UnavailableReason"/> explain why - no value is ever invented.
/// </summary>
public sealed class NvmlGpuBackend : IHardwareBackend
{
    private readonly object _gate = new();
    private readonly List<IntPtr> _handles = new();
    private List<GpuSnapshot> _snapshot = new();

    private bool _open;
    private bool _initialized;
    private string? _reason;
    private int _deviceCount;

    /// <summary>Test/override hook: name of the native library to load. Defaults to nvml.dll;
    /// setting it to a non-existent name simulates a machine without NVML telemetry.</summary>
    public string LibraryName { get; set; } = NvmlNative.LibraryName;

    public string SourceName => "NVIDIA NVML";
    public bool IsAvailable { get; private set; }
    public string? UnavailableReason => _reason;
    public int DeviceCount => _deviceCount;
    public HardwareSnapshot Snapshot { get; private set; } = new();

    /// <summary>Initialise NVML. Never throws; failure is reported via IsAvailable.</summary>
    public void Open()
    {
        lock (_gate)
        {
            if (_open) return;
            _reason = null;
            IsAvailable = false;
            _deviceCount = 0;

            if (!NativeLibrary.TryLoad(LibraryName, out var handle))
            {
                _reason = $"{LibraryName} could not be loaded (no NVIDIA driver?)";
                Snapshot = new HardwareSnapshot { CpuRam = new CpuRamSnapshot { Availability = MetricAvailability.Unavailable, UnavailableReason = _reason } };
                return;
            }

            int rc;
            try { rc = NvmlNative.nvmlInit_v2(); }
            catch (Exception ex) { _reason = "nvmlInit_v2 threw: " + ex.Message; return; }

            if (rc != NvmlNative.Success)
            {
                _reason = "nvmlInit_v2 returned " + NvmlNative.DescribeError(rc);
                return;
            }

            _initialized = true;
            _open = true;
            IsAvailable = true;
            RefreshDeviceList();
            Update();
        }
    }

    private void RefreshDeviceList()
    {
        _handles.Clear();
        _deviceCount = 0;
        if (!_initialized) return;

        if (NvmlNative.nvmlDeviceGetCount_v2(out var count) != NvmlNative.Success || count == 0)
        {
            _reason = "no NVIDIA device reported by NVML";
            IsAvailable = false;
            return;
        }

        _deviceCount = (int)count;
        var snapshots = new List<GpuSnapshot>();
        for (uint i = 0; i < count; i++)
        {
            if (NvmlNative.nvmlDeviceGetHandleByIndex_v2(i, out var dev) != NvmlNative.Success) continue;
            _handles.Add(dev);
            snapshots.Add(new GpuSnapshot { Index = (int)i, Name = ReadName(dev), Uuid = ReadUuid(dev) });
        }

        if (snapshots.Count == 0)
        {
            _reason = "no NVIDIA device handle could be opened";
            IsAvailable = false;
            return;
        }

        _snapshot = snapshots;
        _reason = null;
        Publish();
    }

    private static string ReadName(IntPtr dev)
    {
        var sb = new StringBuilder(80);
        return NvmlNative.nvmlDeviceGetName(dev, sb, (uint)sb.Capacity) == NvmlNative.Success && sb.Length > 0
            ? sb.ToString()
            : "unknown NVIDIA device";
    }

    private static string ReadUuid(IntPtr dev)
    {
        var sb = new StringBuilder(96);
        return NvmlNative.nvmlDeviceGetUUID(dev, sb, (uint)sb.Capacity) == NvmlNative.Success ? sb.ToString() : string.Empty;
    }

    /// <summary>Re-read all metrics for all devices. Never throws.</summary>
    public void Update()
    {
        List<GpuSnapshot> current;
        lock (_gate)
        {
            if (!_open) return;
            current = _snapshot;
        }

        var updated = new List<GpuSnapshot>(current.Count);
        for (int i = 0; i < current.Count; i++)
            updated.Add(ReadDevice(_handles[i], current[i]));

        lock (_gate)
        {
            _snapshot = updated;
            Publish();
        }
    }

    private GpuSnapshot ReadDevice(IntPtr dev, GpuSnapshot gpu)
    {
        // ST02: nvmlDeviceGetUtilizationRates returns both values in one call; the previous code
        // called it twice per device per tick, which doubled the NVML query count for this metric.
        int? util = null;
        int? memUtil = null;
        if (Try(out NvmlNative.Utilization u, () => NvmlNative.nvmlDeviceGetUtilizationRates(dev, out u)))
        {
            util = (int?)u.Gpu;
            memUtil = (int?)u.Memory;
        }

        ulong? total = null, used = null, free = null;
        if (Try(out NvmlNative.Memory m, () => NvmlNative.nvmlDeviceGetMemoryInfo(dev, out m)))
        {
            total = m.Total; used = m.Used; free = m.Free;
        }

        int? temp = Try(out uint t, () => NvmlNative.nvmlDeviceGetTemperature(dev, NvmlNative.TemperatureGpu, out t)) ? (int?)t : null;
        double? power = Try(out uint mw, () => NvmlNative.nvmlDeviceGetPowerUsage(dev, out mw)) ? mw / 1000.0 : null;
        double? limit = Try(out uint lim, () => NvmlNative.nvmlDeviceGetEnforcedPowerLimit(dev, out lim)) ? lim / 1000.0 : null;

        int? gfx = Try(out uint g, () => NvmlNative.nvmlDeviceGetClockInfo(dev, NvmlNative.ClockGraphics, out g)) ? (int?)g : null;
        int? sm = Try(out uint s, () => NvmlNative.nvmlDeviceGetClockInfo(dev, NvmlNative.ClockSm, out s)) ? (int?)s : null;
        int? mem = Try(out uint mm, () => NvmlNative.nvmlDeviceGetClockInfo(dev, NvmlNative.ClockMem, out mm)) ? (int?)mm : null;

        ulong? reasons = ReadClockReasons(dev);
        int? fan = Try(out uint f, () => NvmlNative.nvmlDeviceGetFanSpeed(dev, out f)) ? (int?)f : null;
        var pcie = ReadPcie(dev, gpu);

        bool any = util is not null || total is not null || temp is not null || power is not null;

        return gpu with
        {
            UtilizationPercent = util,
            MemoryControllerUtilizationPercent = memUtil,
            VramTotalBytes = total,
            VramUsedBytes = used,
            VramFreeBytes = free,
            TemperatureCelsius = temp,
            PowerDrawWatts = power,
            PowerLimitWatts = limit,
            GraphicsClockMhz = gfx,
            SmClockMhz = sm,
            MemoryClockMhz = mem,
            ClockLimits = reasons is ulong bits ? (GpuClockLimits)bits : null,
            FanSpeedPercent = fan,
            PcieReceiveBytesPerSecond = pcie.PcieReceiveBytesPerSecond,
            PcieTransmitBytesPerSecond = pcie.PcieTransmitBytesPerSecond,
            PcieGeneration = pcie.PcieGeneration,
            PcieWidth = pcie.PcieWidth,
            PcieMaxGeneration = pcie.PcieMaxGeneration,
            PcieMaxWidth = pcie.PcieMaxWidth,
            Availability = any ? MetricAvailability.Available : MetricAvailability.Unavailable,
            UnavailableReason = any ? null : (IsAvailable ? "no metric could be read" : _reason),
        };
    }

    private bool _oldReasonsCall;

    private ulong? ReadClockReasons(IntPtr dev)
    {
        ulong reasons;
        if (!_oldReasonsCall)
        {
            try { return NvmlNative.nvmlDeviceGetCurrentClocksEventReasons(dev, out reasons) == NvmlNative.Success ? reasons : null; }
            catch (EntryPointNotFoundException) { _oldReasonsCall = true; }
        }
        return Try(out reasons, () => NvmlNative.nvmlDeviceGetCurrentClocksThrottleReasons(dev, out reasons)) ? reasons : null;
    }

    /// <summary>Each throughput reading blocks for 20 ms, so it is taken at most every two seconds.</summary>
    private static readonly TimeSpan PcieInterval = TimeSpan.FromSeconds(2);
    private readonly Dictionary<int, long> _pcieReadAt = new();

    private GpuSnapshot ReadPcie(IntPtr dev, GpuSnapshot previous)
    {
        if (_pcieReadAt.TryGetValue(previous.Index, out var at) && Stopwatch.GetElapsedTime(at) < PcieInterval) return previous;
        _pcieReadAt[previous.Index] = Stopwatch.GetTimestamp();
        // KB/s in NVML are units of 1000 bytes.
        long? Bytes(int counter) => Try(out uint kb, () => NvmlNative.nvmlDeviceGetPcieThroughput(dev, counter, out kb)) ? kb * 1000L : null;
        return previous with
        {
            PcieReceiveBytesPerSecond = Bytes(NvmlNative.PcieRxBytes),
            PcieTransmitBytesPerSecond = Bytes(NvmlNative.PcieTxBytes),
            PcieGeneration = Try(out uint gen, () => NvmlNative.nvmlDeviceGetCurrPcieLinkGeneration(dev, out gen)) ? (int)gen : null,
            PcieWidth = Try(out uint width, () => NvmlNative.nvmlDeviceGetCurrPcieLinkWidth(dev, out width)) ? (int)width : null,
            PcieMaxGeneration = Try(out uint maxGen, () => NvmlNative.nvmlDeviceGetMaxPcieLinkGeneration(dev, out maxGen)) ? (int)maxGen : null,
            PcieMaxWidth = Try(out uint maxWidth, () => NvmlNative.nvmlDeviceGetMaxPcieLinkWidth(dev, out maxWidth)) ? (int)maxWidth : null,
        };
    }

    private static bool Try<T>(out T value, Func<int> call) where T : struct
    {
        value = default;
        try { return call() == NvmlNative.Success; }
        catch (Exception) { return false; }
    }

    private void Publish() => Snapshot = new HardwareSnapshot { Gpus = _snapshot.ToList() };

    /// <summary>Compute processes per device index (empty when unavailable).</summary>
    public IReadOnlyList<GpuProcessInfo> GetComputeProcesses(int deviceIndex)
    {
        lock (_gate)
        {
            if (!_open || deviceIndex < 0 || deviceIndex >= _handles.Count) return Array.Empty<GpuProcessInfo>();
            var dev = _handles[deviceIndex];
            uint count = 64;
            var buffer = Marshal.AllocHGlobal(Marshal.SizeOf<NvmlNative.ProcessInfo>() * (int)count);
            try
            {
                int rc = NvmlNative.nvmlDeviceGetComputeRunningProcesses_v3(dev, ref count, buffer);
                if (rc != NvmlNative.Success && rc == NvmlNative.NotSupported)
                    rc = NvmlNative.nvmlDeviceGetComputeRunningProcesses_v2(dev, ref count, buffer);
                if (rc != NvmlNative.Success) return Array.Empty<GpuProcessInfo>();

                var list = new List<GpuProcessInfo>((int)count);
                for (uint i = 0; i < count; i++)
                {
                    var info = Marshal.PtrToStructure<NvmlNative.ProcessInfo>(IntPtr.Add(buffer, (int)i * Marshal.SizeOf<NvmlNative.ProcessInfo>()));
                    list.Add(new GpuProcessInfo((int)info.Pid, info.UsedGpuMemory, TryProcessName((int)info.Pid)));
                }
                return list;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    public GpuPowerLimits? GetPowerLimits(int deviceIndex)
    {
        lock (_gate)
        {
            if (!_open || deviceIndex < 0 || deviceIndex >= _handles.Count) return null;
            var dev = _handles[deviceIndex];
            try
            {
                if (NvmlNative.nvmlDeviceGetPowerManagementLimitConstraints(dev, out var min, out var max) != NvmlNative.Success
                    || NvmlNative.nvmlDeviceGetPowerManagementDefaultLimit(dev, out var standard) != NvmlNative.Success
                    // The configured limit, not the enforced one: this value is written back after a sweep.
                    || NvmlNative.nvmlDeviceGetPowerManagementLimit(dev, out var current) != NvmlNative.Success) return null;
                return new GpuPowerLimits(min / 1000.0, max / 1000.0, standard / 1000.0, current / 1000.0);
            }
            catch (Exception) { return null; }
        }
    }

    public PowerLimitResult SetPowerLimit(int deviceIndex, double watts)
    {
        lock (_gate)
        {
            if (!_open || deviceIndex < 0 || deviceIndex >= _handles.Count) return new(false, false, "GPU not available");
            try
            {
                int rc = NvmlNative.nvmlDeviceSetPowerManagementLimit(_handles[deviceIndex], (uint)Math.Round(watts * 1000));
                return new(rc == NvmlNative.Success, rc == NvmlNative.NoPermission, NvmlNative.DescribeError(rc));
            }
            catch (Exception ex) { return new(false, false, ex.Message); }
        }
    }

    private static string? TryProcessName(int pid)
    {
        try { return Process.GetProcessById(pid).ProcessName; } catch { return null; }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (!_open) return;
            _open = false;
            IsAvailable = false;
            _handles.Clear();
            if (_initialized)
            {
                try { NvmlNative.nvmlShutdown(); } catch { /* ignore */ }
                _initialized = false;
            }
        }
    }
}
