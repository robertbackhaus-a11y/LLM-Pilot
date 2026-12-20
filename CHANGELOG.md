# Changelog

All notable changes to this project are documented here.
The format follows https://keepachangelog.com/en/1.1.0/.

## [Unreleased]

### Accepted
- F04 (Model Management) and F06 (Connection Detection) were reviewed and accepted
  manually by the client: the functional requirements are met, the GUI is approved and
  the current implementation state is accepted as-is. The earlier `partial` status of the
  implementation task is thereby superseded; no further implementation, test or analysis
  work is requested for it.
- The three new analytics panels (live history charts, inference metrics, energy/cost
  accounting) were manually reviewed and accepted by the client in the GUI; the task is
  `completed`. The following blockers are resolved accordingly and none remains open:
  - visual verification - satisfied by the manual GUI acceptance;
  - additional unit tests for `HistoryBuffer`, `EnergyMonitor` and `InferenceTracker` -
    not required for the completion of this task;
  - inference metrics limited to requests that LLM-PILOT itself issues - known and
    accepted (a proxy in front of Ollama would be required to observe foreign traffic);
  - energy accounting based exclusively on GPU telemetry - known and accepted (it is
    not whole-system power draw).

### Fixed
- F06 connection detection: `ConnectionMonitor.CollectNative` decoded the native TCP-table
  port fields with `IPAddress.NetworkToHostOrder((long)raw)`, which swapped eight bytes and
  truncated the result to 0, so no row ever matched the Ollama port (Total always 0 and the
  test `Native_tcp_table_reports_own_connection_with_pid` failed). Ports are now decoded by a
  dedicated `ToHostPort(uint)` helper and kept unsigned, so local ports above 32767 no longer
  appear negative. Verified live against the running Ollama: 25 rows to port 11434, one
  established connection with the calling process name and PID.

### Added
- F07 energy accounting extended: energy since local midnight ("pro Tag"), tokens per kWh
  and average Wh per completed self-triggered request are computed in `EnergyMonitor`
  (`TodayWh`, `IntegrateWh`, `FormatTokensPerKwh`, `FormatWhPerInference`) and shown in a new
  detail line of the energy panel. Missing values stay `n/a` instead of being defaulted to 0.
- `tests\LLM-Pilot.Tests\MetricsTests.cs` (8 tests): buffer capacity and age pruning, NaN
  rejection, energy integration against a manual calculation, gap handling, session reset,
  chart windows and inference counters. Suite total is now 19 passing.
- Inference analytics in LLM-Pilot.Core\Metrics: `HistoryBuffer` / `MetricsHistory`
  (time-windowed samples for the live charts), `EnergyMonitor` (Wh/kWh and cost from NVML
  board power, configurable price per kWh, session reset) and `InferenceTracker`
  (token counts and throughput for requests LLM-PILOT issues itself).
- Dashboard panels "Live history" (`src\LLM-Pilot\Controls\LineChart.cs`), "Inference
  (requests triggered by LLM-PILOT only)" and "Energy (GPU telemetry only)".
- Ollama monitoring in LLM-Pilot.Core\Ollama: OllamaClient (HttpClient, configurable
  endpoint, timeouts, fully asynchronous), OllamaMonitor (background polling with reduced
  rate while the dashboard is closed) and OllamaStatus with an explicit offline state.
- WPF dashboard MainWindow: hardware overview, Ollama status and version, installed and
  loaded models, dark/light theme, configurable refresh interval, minimise/close to tray.
- Tray status text carries the configured metric (GPU / VRAM / temperature / power / Ollama).
- Tests 	ests\LLM-Pilot.Tests\OllamaClientTests.cs (offline handling, live endpoint probe).
- --selftest command-line diagnostic that prints the live telemetry and Ollama values.
- Solution `LLM-Pilot.sln` with `src\LLM-Pilot` (WinExe, net10.0-windows, WPF +
  Windows Forms) and `src\LLM-Pilot.Core` (class library).
- `AppConfig` / `ConfigStore`: JSON configuration in `%APPDATA%\LLM-Pilot`,
  sanitised on load, written atomically, kept as `.defekt` when unparsable.
- `TrayIcon` adapted from LuefterPilot: dynamic icon, left click = compact
  window, double click = dashboard, right click = context menu with Exit.
- `AutoStart` via the HKCU Run value `LLM-Pilot`.
- Single-instance guard (named mutex) and full shutdown.
- `OverviewSlots` as the pattern for the compact status tiles.
- `build.cmd`, `.gitignore`, README, ROADMAP, CHANGELOG, LICENSE, NOTICE.
- `docs\ANALYSIS.md`, `docs\DATA-SOURCES.md` (reference and data-source analysis).
- Hardware telemetry in `LLM-Pilot.Core\Hardware`:
  - `Native\NvmlNative.cs`: P/Invoke against `nvml.dll` (init, device count,
    handle by index, name, UUID, utilisation, memory info, temperature, power
    usage/enforced limit, clocks, compute processes v3 with v2 fallback).
  - `NvmlGpuBackend.cs`: multi-GPU backend; every NVML status code is checked and
    a failing metric is reported as "not available", never as a default value.
  - `CpuRamTelemetry.cs`: WMI `Win32_Processor.LoadPercentage` plus
    `GlobalMemoryStatusEx` (with a WMI fallback and Win32 error reporting).
  - `IHardwareBackend.cs` / `HardwareModels.cs`: backend abstraction, snapshot
    records (`GpuSnapshot`, `GpuProcessInfo`, `CpuRamSnapshot`,
    `HardwareSnapshot`).
  - `HardwareMonitor.cs`: configurable poll interval, sampling off the GUI thread.
- `tests\LLM-Pilot.Tests` (xUnit): real NVML read, CPU/RAM values, background
  polling, and a simulated missing `nvml.dll` that must not throw.
- `docs\HARDWARE-TELEMETRY.md`: data sources and the `nvidia-smi` cross-check,
  including the WDDM limitation for per-process VRAM.

## 0.3.0 (release preparation)

- Performance measured over 10 minutes of tray operation: WorkingSet avg 95.85 MiB
  (min 94.05 / max 96.39), private commit avg 40.99 MiB, 0.80 s CPU over 600 s (~0.13 %
  of one core), no handle/thread growth, window responding throughout. See
  docs/PERFORMANCE.md.
- Removed the blocking UI-thread wait around model load/unload: DescribeVramDelta became
  DescribeVramDeltaAsync (no Thread.Sleep on the GUI thread).
- Bilingual UI resources (English/German) in src/LLM-Pilot/Strings.cs with a Language
  button and AppConfig.Language persistence.
- Autostart option in the dashboard and as an installer option (HKCU Run value).
- Inno Setup installer configuration installer/LLM-Pilot.iss (per-user, EN/DE setup UI).
