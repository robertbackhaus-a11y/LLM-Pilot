using System;
using System.Collections.Generic;
using System.Linq;
using LLM_Pilot.Core.Hardware;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Chart series identity, also the persisted configuration key.</summary>
public enum MetricSeriesId
{
    GpuUtilization,
    VramUsed,
    GpuTemperature,
    GpuPower,
    CpuUtilization,
    RamUsed,
    MemoryController,
    PcieThroughput,
    FanSpeed,
    /// <summary>100 while the power limit holds the clocks down, otherwise 0; the mean is the share of time.</summary>
    PowerLimited,
    /// <summary>100 while the temperature holds the clocks down, otherwise 0.</summary>
    ThermalLimited,
    /// <summary>Committed memory in percent of RAM plus page files.</summary>
    CommittedMemory,
    /// <summary>100 while an Ollama model computes for any program, otherwise 0.</summary>
    ModelBusy,
    /// <summary>RAM of the Ollama processes.</summary>
    OllamaMemory,
    /// <summary>Read speed of the drive that holds the models.</summary>
    ModelDriveRead,
}

/// <summary>Selectable visible time windows (minutes).</summary>
public static class ChartWindows
{
    public static readonly int[] Minutes = { 1, 5, 15, 60 };

    public static TimeSpan ToWindow(int minutes) => TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 60));

    public static string Label(int minutes) => minutes switch
    {
        1 => "60 s",
        5 => "5 min",
        15 => "15 min",
        60 => "60 min",
        _ => minutes + " min",
    };
}

/// <summary>
/// Bounded sample buffers for every charted metric. Sampling happens once per hardware poll on the
/// monitor thread (never in the UI), and each buffer is pruned by age and by capacity, so the
/// memory footprint stays constant even for the 60 minute window.
/// Capacity per buffer = 60 min at the fastest supported sampling rate (250 ms) rounded up, but at
/// least the 60 min window at 1 s; both bounds are enforced inside <see cref="HistoryBuffer"/>.
/// </summary>
public sealed class MetricsHistory
{
    private readonly Dictionary<MetricSeriesId, HistoryBuffer> _buffers = new();
    private readonly object _gate = new();

    public MetricsHistory()
    {
        // 3600 samples per hour at 1 s sampling; the buffer also prunes by age, so a faster
        // sampling rate simply replaces the oldest entries instead of growing the list.
        foreach (var id in Enum.GetValues<MetricSeriesId>())
            // Power keeps the full hour even at 250 ms sampling: request energy is read back from it.
            _buffers[id] = new HistoryBuffer(Describe(id), UnitOf(id),
                capacity: id == MetricSeriesId.GpuPower ? 14400 : 3600, maxAge: TimeSpan.FromHours(1));
    }

    public static string Describe(MetricSeriesId id) => id switch
    {
        MetricSeriesId.GpuUtilization => "GPU utilisation",
        MetricSeriesId.VramUsed => "VRAM used",
        MetricSeriesId.GpuTemperature => "GPU temperature",
        MetricSeriesId.GpuPower => "GPU power",
        MetricSeriesId.CpuUtilization => "CPU utilisation",
        MetricSeriesId.RamUsed => "RAM used",
        MetricSeriesId.MemoryController => "Memory controller",
        MetricSeriesId.PcieThroughput => "PCIe throughput",
        MetricSeriesId.FanSpeed => "GPU fan",
        MetricSeriesId.PowerLimited => "Slowed by power limit",
        MetricSeriesId.ThermalLimited => "Slowed by temperature",
        MetricSeriesId.CommittedMemory => "Committed memory",
        MetricSeriesId.ModelBusy => "Model busy",
        MetricSeriesId.OllamaMemory => "Ollama RAM",
        MetricSeriesId.ModelDriveRead => "Model drive read",
        _ => id.ToString(),
    };

    public static string UnitOf(MetricSeriesId id) => id switch
    {
        MetricSeriesId.VramUsed => "%",
        MetricSeriesId.RamUsed => "%",
        MetricSeriesId.GpuTemperature => "°C",
        MetricSeriesId.GpuPower => "W",
        MetricSeriesId.PcieThroughput or MetricSeriesId.ModelDriveRead => "MB/s",
        MetricSeriesId.OllamaMemory => "GiB",
        _ => "%",
    };

    public IReadOnlyCollection<MetricSeriesId> Series => Enum.GetValues<MetricSeriesId>();

    public HistoryBuffer Buffer(MetricSeriesId id)
    {
        lock (_gate) return _buffers[id];
    }

    /// <summary>Record one hardware snapshot. Missing values are skipped, never invented.</summary>
    public void Record(HardwareSnapshot snapshot)
    {
        var gpu = snapshot.Gpus.FirstOrDefault();
        if (gpu is not null)
        {
            if (gpu.UtilizationPercent is int u) _buffers[MetricSeriesId.GpuUtilization].Add(u, snapshot.Timestamp);
            if (gpu.VramUsedPercent is double v) _buffers[MetricSeriesId.VramUsed].Add(v, snapshot.Timestamp);
            if (gpu.TemperatureCelsius is double t) _buffers[MetricSeriesId.GpuTemperature].Add(t, snapshot.Timestamp);
            if (gpu.PowerDrawWatts is double p) _buffers[MetricSeriesId.GpuPower].Add(p, snapshot.Timestamp);
            Add(MetricSeriesId.MemoryController, gpu.MemoryControllerUtilizationPercent, snapshot.Timestamp);
            Add(MetricSeriesId.FanSpeed, gpu.FanSpeedPercent, snapshot.Timestamp);
            Add(MetricSeriesId.PowerLimited, Share(gpu.PowerLimited), snapshot.Timestamp);
            Add(MetricSeriesId.ThermalLimited, Share(gpu.ThermalLimited), snapshot.Timestamp);
            Add(MetricSeriesId.PcieThroughput, (gpu.PcieReceiveBytesPerSecond + gpu.PcieTransmitBytesPerSecond) / 1e6, snapshot.Timestamp);
        }
        if (snapshot.CpuRam.CpuUtilizationPercent is double c) _buffers[MetricSeriesId.CpuUtilization].Add(c, snapshot.Timestamp);
        if (snapshot.CpuRam.RamUsedPercent is double r) _buffers[MetricSeriesId.RamUsed].Add(r, snapshot.Timestamp);
        Add(MetricSeriesId.CommittedMemory, snapshot.CpuRam.CommittedPercent, snapshot.Timestamp);
    }

    /// <summary>Record one snapshot of the host monitor. Missing values are skipped, never invented.</summary>
    public void Record(HostSnapshot snapshot)
    {
        Add(MetricSeriesId.ModelBusy, Share(snapshot.Activity.Busy), snapshot.Timestamp);
        Add(MetricSeriesId.OllamaMemory, snapshot.OllamaWorkingSetBytes / 1073741824.0, snapshot.Timestamp);
        Add(MetricSeriesId.ModelDriveRead, snapshot.DriveReadBytesPerSecond / 1e6, snapshot.Timestamp);
    }

    private void Add(MetricSeriesId id, double? value, DateTimeOffset at)
    {
        if (value is double v) _buffers[id].Add(v, at);
    }

    private static double? Share(bool? active) => active is bool a ? (a ? 100 : 0) : null;

    public void ClearAll()
    {
        lock (_gate)
            foreach (var b in _buffers.Values) b.Clear();
    }
}
