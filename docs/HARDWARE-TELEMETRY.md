# Hardware telemetry (v0.1.0)

Sources actually used, and what was observed on the development machine
(Windows 11, Intel Core i9-13900K, 64 GB RAM, NVIDIA GeForce RTX 5090 32 GB).

## GPU: NVIDIA NVML via P/Invoke

`src/LLM-Pilot.Core/Hardware/Native/NvmlNative.cs` declares only the functions that
are needed. `nvml.dll` is loaded lazily with `NativeLibrary.TryLoad`, so a machine
without an NVIDIA driver never touches it and the backend reports
`IsAvailable = false` plus a reason string instead of inventing values.

| Metric | NVML function | Notes |
|---|---|---|
| Name | `nvmlDeviceGetName` | |
| UUID | `nvmlDeviceGetUUID` | |
| Utilisation % | `nvmlDeviceGetUtilizationRates` | `Gpu` field used; `Memory` is the frame-buffer controller utilisation |
| VRAM total/used/free | `nvmlDeviceGetMemoryInfo` | bytes |
| Temperature | `nvmlDeviceGetTemperature(GPU)` | °C |
| Power draw | `nvmlDeviceGetPowerUsage` | mW -> W |
| Power limit | `nvmlDeviceGetEnforcedPowerLimit` | mW -> W |
| Graphics / SM / memory clock | `nvmlDeviceGetClockInfo(0/1/2)` | MHz |
| Compute processes | `nvmlDeviceGetComputeRunningProcesses_v3`, fallback `_v2` | see WDDM note |

Every call is checked against the NVML status code; a non-success code turns the
corresponding metric into `null` ("not available"), never into a default number.

### Cross-check against a one-time `nvidia-smi` query

Run: `dotnet test tests\LLM-Pilot.Tests` (test
`Nvml_backend_reads_the_installed_gpu`) versus
`nvidia-smi --query-gpu=name,utilization.gpu,memory.used,memory.total,memory.free,
temperature.gpu,power.draw,power.limit,clocks.current.graphics,clocks.current.memory,
clocks.current.sm --format=csv`.

Observed on the same machine (values are instantaneous, so utilisation/power/clocks
differ between the two queries; the structural values agree exactly):

| Metric | NVML (LLM-PILOT) | nvidia-smi |
|---|---|---|
| Name | NVIDIA GeForce RTX 5090 | NVIDIA GeForce RTX 5090 |
| UUID | GPU-1efdb63a-8b65-24eb-7fea-a227b781dfb3 | (same) |
| Memory used | 29.3 GiB (29 546 MiB) | 29 546 MiB |
| Memory total | 31.8 GiB (32 607 MiB) | 32 607 MiB |
| Memory free | 2 591 MiB | 2 591 MiB |
| Temperature | 33-34 °C | 33.97 °C |
| Power draw | 68.2-68.3 W | 68.32 W |
| Power limit | 600 W | 600.00 W |
| Graphics clock | 1635-1770 MHz | 1635 MHz |
| Memory clock | 13801 MHz | 13801 MHz |
| SM clock | 1635 MHz | 1635 MHz |
| Compute processes | 35 PIDs incl. dwm, ShellHost, explorer, msedgewebview2 | 35 PIDs, same names |

### WDDM limitation: per-process VRAM

`nvml.h` states that under WDDM `usedGpuMemory` always reports
`NVML_VALUE_NOT_AVAILABLE` (0xFFFFFFFFFFFFFFFF) because the Windows kernel mode
driver manages all memory. On this machine every process entry therefore shows
`UsedGpuMemoryBytes = 18446744073709551615`. The PID and process name are reliable;
the per-process VRAM figure is reported as "not available" and must not be shown as
a measurement. Total VRAM usage comes from `nvmlDeviceGetMemoryInfo`.

## CPU and RAM: Win32

`src/LLM-Pilot.Core/Hardware/CpuRamTelemetry.cs`

- CPU utilisation: `GetSystemTimes` (kernel32), the busy share of all processors between two
  readings. The first reading after the start has no predecessor and is shown as "n/a".
- RAM: `GlobalMemoryStatusEx` (kernel32). `MEMORYSTATUSEX` must be marshalled
  exactly: `dwLength`/`dwMemoryLoad` are DWORD, the six `ull*` fields are 64-bit,
  which makes the struct 64 bytes. A wrong layout is rejected by the API with
  `ERROR_INVALID_PARAMETER` (87); the code reports that Win32 error as the
  "unavailable" reason instead of guessing.
- `dwMemoryLoad` from `GlobalMemoryStatusEx` is used as a cross-check for the
  computed RAM percentage.

LibreHardwareMonitorLib is deliberately **not** used in v0.1.0 (licence review is
recorded in `docs/ANALYSIS.md`).

## Threading

`HardwareMonitor` owns a background timer/loop that calls the backends; the GUI
thread only reads the immutable `HardwareSnapshot`. Poll interval is configurable
(`HardwareMonitor(intervalMs:)`, default 1000 ms).

## Simulated missing NVML

`NvmlGpuBackend.LibraryName` is a settable property; the test
`Simulated_missing_nvml_reports_unavailable_without_throwing` points it at a
non-existent DLL and asserts `IsAvailable == false`, `DeviceCount == 0`, an empty
GPU list and a non-empty reason, with no exception.
