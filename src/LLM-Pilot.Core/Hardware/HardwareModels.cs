namespace LLM_Pilot.Core.Hardware;

/// <summary>
/// Availability of a single metric. Values are reported as <c>null</c> whenever the
/// underlying source did not deliver them; <see cref="MetricAvailability"/> exists only
/// to explain *why* a value is missing ("unavailable" instead of a fabricated number).
/// </summary>
public enum MetricAvailability { Available, NotSupported, Unavailable, Error }

/// <summary>One NVIDIA GPU as reported by NVML. Null members mean "not reported".</summary>
public sealed record GpuSnapshot
{
    public required int Index { get; init; }
    public required string Name { get; init; }
    public required string Uuid { get; init; }

    /// <summary>GPU core utilisation in percent (0..100).</summary>
    public int? UtilizationPercent { get; init; }
    /// <summary>GPU memory controller utilisation in percent.</summary>
    public int? MemoryControllerUtilizationPercent { get; init; }

    public ulong? VramTotalBytes { get; init; }
    public ulong? VramUsedBytes { get; init; }
    public ulong? VramFreeBytes { get; init; }

    public double? TemperatureCelsius { get; init; }
    /// <summary>Instantaneous board power draw in watts.</summary>
    public double? PowerDrawWatts { get; init; }
    /// <summary>Enforced power limit in watts.</summary>
    public double? PowerLimitWatts { get; init; }

    public int? GraphicsClockMhz { get; init; }
    public int? SmClockMhz { get; init; }
    public int? MemoryClockMhz { get; init; }

    public MetricAvailability Availability { get; init; } = MetricAvailability.Available;
    public string? UnavailableReason { get; init; }

    /// <summary>VRAM used in percent of total; null when either value is missing.</summary>
    public double? VramUsedPercent =>
        VramTotalBytes is > 0 && VramUsedBytes is ulong used ? used * 100.0 / VramTotalBytes.Value : null;

    public string DescribeVram() => VramTotalBytes is ulong total
        ? $"{GiB(VramUsedBytes)}/{GiB(total)} GiB"
        : "n/a";

    private static string GiB(ulong? bytes) => bytes is ulong b ? (b / 1073741824.0).ToString("0.0") : "n/a";
}

/// <summary>A process that holds GPU memory on a device (NVML compute processes).</summary>
public sealed record GpuProcessInfo(int Pid, ulong UsedGpuMemoryBytes, string? ProcessName)
{
    public string Describe() => ProcessName is null ? $"pid {Pid}" : $"{ProcessName} (pid {Pid})";
}

/// <summary>Power limits of one GPU in watts, as reported by the driver.</summary>
public sealed record GpuPowerLimits(double MinWatts, double MaxWatts, double DefaultWatts, double CurrentWatts);

/// <summary>Outcome of setting a power limit. <paramref name="NeedsAdmin"/>: the driver refused for lack of rights.</summary>
public sealed record PowerLimitResult(bool Success, bool NeedsAdmin, string Message);

/// <summary>Host CPU and main memory usage.</summary>
public sealed record CpuRamSnapshot
{
    /// <summary>Total CPU utilisation in percent (0..100).</summary>
    public double? CpuUtilizationPercent { get; init; }
    public int? LogicalProcessorCount { get; init; }

    public ulong? RamTotalBytes { get; init; }
    public ulong? RamFreeBytes { get; init; }
    public ulong? RamUsedBytes { get; init; }

    public MetricAvailability Availability { get; init; } = MetricAvailability.Available;
    public string? UnavailableReason { get; init; }

    public double? RamUsedPercent =>
        RamTotalBytes is > 0 && RamUsedBytes is ulong used ? used * 100.0 / RamTotalBytes.Value : null;

    public string DescribeRam() => RamTotalBytes is ulong total
        ? $"{GiB(RamUsedBytes)}/{GiB(total)} GiB"
        : "n/a";

    private static string GiB(ulong? bytes) => bytes is ulong b ? (b / 1073741824.0).ToString("0.0") : "n/a";
}

/// <summary>One consistent poll of all hardware sources.</summary>
public sealed record HardwareSnapshot
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public IReadOnlyList<GpuSnapshot> Gpus { get; init; } = Array.Empty<GpuSnapshot>();
    public CpuRamSnapshot CpuRam { get; init; } = new();

    public bool HasGpuTelemetry => Gpus.Any(g => g.Availability == MetricAvailability.Available);
}
