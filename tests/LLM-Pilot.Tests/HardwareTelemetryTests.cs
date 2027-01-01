using System.Runtime.InteropServices;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Hardware.Native;
using Xunit;
using Xunit.Abstractions;

namespace LLM_Pilot.Tests;

public class HardwareTelemetryTests
{
    private readonly ITestOutputHelper _log;
    public HardwareTelemetryTests(ITestOutputHelper log) => _log = log;

    private static bool NvmlPresent =>
        NativeLibrary.TryLoad("nvml.dll", out _);

    [Fact]
    public void CpuRam_reports_values()
    {
        using var cpu = new CpuRamTelemetry();
        Assert.Null(cpu.Read().CpuUtilizationPercent); // a share needs two readings
        Thread.Sleep(100);
        var s = cpu.Read();
        _log.WriteLine($"cpu={s.CpuUtilizationPercent} cores={s.LogicalProcessorCount} ram={s.DescribeRam()} reason={s.UnavailableReason}");
        Assert.InRange(s.CpuUtilizationPercent!.Value, 0, 100);
        Assert.Equal(Environment.ProcessorCount, s.LogicalProcessorCount);
        Assert.NotNull(s.RamTotalBytes);
        Assert.True(s.RamTotalBytes > 0);
        Assert.NotNull(s.RamUsedBytes);
    }

    [Fact]
    public void Nvml_backend_does_not_throw_when_unavailable()
    {
        using var gpu = new NvmlGpuBackend();
        gpu.Open();          // must never throw
        gpu.Update();        // must never throw
        var snap = gpu.Snapshot;
        _log.WriteLine($"available={gpu.IsAvailable} count={gpu.DeviceCount} reason={gpu.UnavailableReason}");
        Assert.NotNull(snap);
        if (!gpu.IsAvailable)
        {
            Assert.Equal(0, gpu.DeviceCount);
            Assert.NotNull(gpu.UnavailableReason);
        }
    }

    [Fact]
    public void Nvml_backend_reads_the_installed_gpu()
    {
        if (!NvmlPresent) { _log.WriteLine("nvml.dll not present - skipped"); return; }

        using var gpu = new NvmlGpuBackend();
        gpu.Open();
        Assert.True(gpu.IsAvailable, gpu.UnavailableReason);
        Assert.True(gpu.DeviceCount >= 1);

        foreach (var g in gpu.Snapshot.Gpus)
        {
            _log.WriteLine($"[{g.Index}] {g.Name} uuid={g.Uuid} util={g.UtilizationPercent}% " +
                           $"vram={g.DescribeVram()} temp={g.TemperatureCelsius}C " +
                           $"power={g.PowerDrawWatts}W limit={g.PowerLimitWatts}W " +
                           $"clocks={g.GraphicsClockMhz}/{g.SmClockMhz}/{g.MemoryClockMhz}");
            foreach (var p in gpu.GetComputeProcesses(g.Index))
                _log.WriteLine($"    proc pid={p.Pid} name={p.ProcessName} used={p.UsedGpuMemoryBytes} bytes");
            Assert.False(string.IsNullOrWhiteSpace(g.Name));
            Assert.NotNull(g.UtilizationPercent);
            Assert.NotNull(g.VramTotalBytes);
            Assert.NotNull(g.VramUsedBytes);
            Assert.NotNull(g.TemperatureCelsius);
            Assert.NotNull(g.PowerDrawWatts);
            Assert.NotNull(g.GraphicsClockMhz);
            Assert.NotNull(g.MemoryClockMhz);
        }
    }

    [Fact]
    public void Simulated_missing_nvml_reports_unavailable_without_throwing()
    {
        using var gpu = new NvmlGpuBackend { LibraryName = "nvml-does-not-exist.dll" };
        gpu.Open();
        gpu.Update();
        var snap = gpu.Snapshot;
        _log.WriteLine($"available={gpu.IsAvailable} count={gpu.DeviceCount} reason={gpu.UnavailableReason}");
        Assert.False(gpu.IsAvailable);
        Assert.Equal(0, gpu.DeviceCount);
        Assert.NotNull(snap);
        Assert.Empty(snap.Gpus);
        Assert.False(string.IsNullOrWhiteSpace(gpu.UnavailableReason));
    }

    [Fact]
    public void Monitor_polls_off_the_calling_thread()
    {
        using var mon = new HardwareMonitor(intervalMs: 250);
        mon.Start();
        var first = mon.Latest.Timestamp;
        Thread.Sleep(1200);
        mon.Stop();
        _log.WriteLine($"gpus={mon.Latest.Gpus.Count} cpu={mon.Latest.CpuRam.CpuUtilizationPercent} gpuAvailable={mon.GpuAvailable}");
        Assert.NotNull(mon.Latest.CpuRam.CpuUtilizationPercent);
        Assert.True(mon.Latest.Timestamp > first, "snapshot must be refreshed while running");
    }
}
