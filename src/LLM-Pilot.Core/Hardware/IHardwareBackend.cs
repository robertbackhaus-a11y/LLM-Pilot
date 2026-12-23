namespace LLM_Pilot.Core.Hardware;

/// <summary>
/// Read-only access to hardware telemetry.
/// Pattern taken from LuefterPilot.Core.Hardware.IHardwareBackend: <c>Open()</c> once,
/// <c>Update()</c> on every poll, results pulled as an immutable snapshot. Differences:
/// LLM-PILOT only reads (no fan control), supports several GPUs of one vendor and
/// reports "not available" per metric instead of throwing.
/// </summary>
public interface IHardwareBackend : IDisposable
{
    /// <summary>Vendor/source name, e.g. "NVIDIA NVML".</summary>
    string SourceName { get; }

    /// <summary>False when the source could not be initialised (missing driver, no permission).</summary>
    bool IsAvailable { get; }

    /// <summary>Reason why the source is unavailable; null while available.</summary>
    string? UnavailableReason { get; }

    /// <summary>Number of devices this backend can address (0 when unavailable).</summary>
    int DeviceCount { get; }

    /// <summary>Initialise the source. Never throws.</summary>
    void Open();

    /// <summary>Refresh the underlying values. Never throws.</summary>
    void Update();

    /// <summary>Immutable snapshot of the last successful update.</summary>
    HardwareSnapshot Snapshot { get; }

    /// <summary>
    /// EC05: processes that currently hold GPU memory on the given device, used only for the
    /// foreign-GPU-load caveat. Backends that cannot report it return an empty list.
    /// </summary>
    System.Collections.Generic.IReadOnlyList<GpuProcessInfo> GetComputeProcesses(int deviceIndex) => System.Array.Empty<GpuProcessInfo>();

    /// <summary>Power limit range of a device; null when it is not reported.</summary>
    GpuPowerLimits? GetPowerLimits(int deviceIndex) => null;

    /// <summary>Sets the enforced power limit in watts. Only called for an explicitly started measurement.</summary>
    PowerLimitResult SetPowerLimit(int deviceIndex, double watts) => new(false, false, "not supported");
}
