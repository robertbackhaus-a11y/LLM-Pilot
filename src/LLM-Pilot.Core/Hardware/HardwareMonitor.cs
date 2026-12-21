namespace LLM_Pilot.Core.Hardware;

/// <summary>
/// Polls the configured hardware backends on a dedicated background thread and publishes
/// immutable snapshots. The GUI only reads <see cref="Latest"/> (a volatile field), so no
/// NVML or WMI call ever runs on the UI thread.
/// </summary>
public sealed class HardwareMonitor : IDisposable
{
    private readonly IHardwareBackend _gpu;
    private readonly CpuRamTelemetry _cpuRam;
    private readonly System.Threading.Timer _timer;
    private readonly object _gate = new();
    private volatile HardwareSnapshot _latest = new();
    private int _polling;
    private int _intervalMs;

    public HardwareMonitor(IHardwareBackend? gpu = null, CpuRamTelemetry? cpuRam = null, int intervalMs = 1000)
    {
        _gpu = gpu ?? new NvmlGpuBackend();
        _cpuRam = cpuRam ?? new CpuRamTelemetry();
        IntervalMs = intervalMs;
        _timer = new System.Threading.Timer(_ => Tick(), null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
    }

    public HardwareSnapshot Latest => _latest;

    /// <summary>
    /// Raised on the monitor thread after every successful poll. Consumers (history buffers) must
    /// treat it as a background callback and never touch UI objects.
    /// </summary>
    public event Action<HardwareSnapshot>? Sampled;

    /// <summary>Poll interval; changing it restarts the timer.</summary>
    public int IntervalMs
    {
        get => Volatile.Read(ref _intervalMs);
        set
        {
            var v = Math.Clamp(value, 200, 3600_000);
            if (Volatile.Read(ref _intervalMs) == v) return;
            Volatile.Write(ref _intervalMs, v);
            lock (_gate)
            {
                if (_running) _timer.Change(v, v);
            }
        }
    }

    private volatile bool _running;

    public void Start()
    {
        lock (_gate)
        {
            if (_running) return;
            _running = true;
        }
        _gpu.Open();
        Tick();
        _timer.Change(IntervalMs, IntervalMs);
    }

    public void Stop()
    {
        lock (_gate) { if (!_running) return; _running = false; }
        _timer.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
    }

    /// <summary>Number of GPUs the backend could address (0 = no NVML telemetry).</summary>
    public int GpuCount => _gpu.DeviceCount;
    public bool GpuAvailable => _gpu.IsAvailable;
    public string? GpuUnavailableReason => _gpu.UnavailableReason;

    /// <summary>EC05: processes holding GPU memory on a device (empty when unavailable), for the foreign-load caveat.</summary>
    public System.Collections.Generic.IReadOnlyList<GpuProcessInfo> ComputeProcesses(int deviceIndex) => _gpu.GetComputeProcesses(deviceIndex);

    private void Tick()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1) return; // never overlap
        try
        {
            _gpu.Update();
            var cpu = _cpuRam.Read();
            var gpuSnapshot = _gpu.Snapshot;
            _latest = gpuSnapshot with { CpuRam = cpu, Timestamp = DateTimeOffset.Now };
            try { Sampled?.Invoke(_latest); } catch { /* a consumer must never break polling */ }
        }
        catch (Exception)
        {
            // Telemetry must never take the application down; keep the previous snapshot.
        }
        finally { Volatile.Write(ref _polling, 0); }
    }

    public void Dispose()
    {
        Stop();
        _timer.Dispose();
        _gpu.Dispose();
        _cpuRam.Dispose();
    }
}
