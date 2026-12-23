using System.Runtime.InteropServices;
using System.Text;

namespace LLM_Pilot.Core.Hardware.Native;

/// <summary>
/// P/Invoke declarations for NVIDIA Management Library (nvml.dll).
/// Only the functions that are actually needed for F02/F07 are declared; every call
/// returns an NVML status code that the caller maps to "metric not available" instead
/// of inventing a value. The library is loaded lazily, so a machine without an NVIDIA
/// driver never touches it.
/// </summary>
internal static class NvmlNative
{
    public const string LibraryName = "nvml.dll";

    // Status codes used below (nvmlReturn_t).
    public const int Success = 0;
    public const int Uninitialized = 1;
    public const int InvalidArgument = 2;
    // nvmlReturn_t: NOT_SUPPORTED = 3, NO_PERMISSION = 4.
    public const int NotSupported = 3;
    public const int NoPermission = 4;
    public const int UnknownError = 999;

    // nvmlTemperatureSensors_t
    public const int TemperatureGpu = 0;
    // nvmlClockType_t
    public const int ClockGraphics = 0;
    public const int ClockSm = 1;
    public const int ClockMem = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct Utilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Memory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    /// <summary>nvmlProcessInfo_v2_t / _v3_t (nvml.h): pid, pad, usedGpuMemory,
    /// gpuInstanceId, computeInstanceId. Under WDDM usedGpuMemory reports
    /// NVML_VALUE_NOT_AVAILABLE (0xFFFFFFFFFFFFFFFF) on Windows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ProcessInfo
    {
        public uint Pid;
        public uint Pad0;
        public ulong UsedGpuMemory;
        public uint GpuInstanceId;
        public uint ComputeInstanceId;
    }

    public const ulong ValueNotAvailable = 0xFFFFFFFFFFFFFFFFUL;

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlInit_v2();

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlShutdown();

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetCount_v2(out uint deviceCount);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetUUID(IntPtr device, System.Text.StringBuilder uuid, uint length);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization utilization);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Memory memory);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetTemperature(IntPtr device, int sensorType, out uint temperature);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr device, out uint milliwatts);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetPowerManagementLimitConstraints(IntPtr device, out uint minMilliwatts, out uint maxMilliwatts);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetPowerManagementDefaultLimit(IntPtr device, out uint milliwatts);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetPowerManagementLimit(IntPtr device, out uint milliwatts);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceSetPowerManagementLimit(IntPtr device, uint milliwatts);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetClockInfo(IntPtr device, int clockType, out uint mhz);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetComputeRunningProcesses_v3(IntPtr device, ref uint infoCount, IntPtr infos);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetComputeRunningProcesses_v2(IntPtr device, ref uint infoCount, IntPtr infos);

    // nvmlPcieUtilCounter_t
    public const int PcieTxBytes = 0;
    public const int PcieRxBytes = 1;

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetCurrentClocksEventReasons(IntPtr device, out ulong reasons);

    /// <summary>Name of the call above in drivers before R535.</summary>
    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr device, out ulong reasons);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint percent);

    /// <summary>KB/s over a 20 ms interval; the call blocks for that time.</summary>
    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetPcieThroughput(IntPtr device, int counter, out uint kilobytesPerSecond);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetCurrPcieLinkGeneration(IntPtr device, out uint generation);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetCurrPcieLinkWidth(IntPtr device, out uint width);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetMaxPcieLinkGeneration(IntPtr device, out uint generation);

    [DllImport(LibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    public static extern int nvmlDeviceGetMaxPcieLinkWidth(IntPtr device, out uint width);

    /// <summary>Human readable text for an NVML status code (used for the "unavailable" reason).</summary>
    public static string DescribeError(int code) => code switch
    {
        Success => "success",
        Uninitialized => "NVML not initialised",
        InvalidArgument => "invalid argument",
        NotSupported => "not supported by this driver/device",
        NoPermission => "no permission",
        _ => $"NVML error {code}",
    };
}
