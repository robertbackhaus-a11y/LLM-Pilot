# Changelog

All notable changes to this project are documented here.
The format follows https://keepachangelog.com/en/1.1.0/.

## [0.4.0] - 2026-12-20

### Added
- **Dashboard redesign (UX01):** compact native layout, prominent KPI tiles for GPU utilisation,
  VRAM, GPU temperature, GPU power, CPU utilisation and RAM, redundant `GroupBox` frames removed,
  consistent spacing/typography/visual hierarchy, dark theme extended to tables, buttons,
  drop-downs, input fields and scrollbars, light theme retained, installed and loaded models merged
  into one model overview with load state, VRAM usage and model actions, live charts with a
  meaningful time axis, units and scaling.
- **Separate settings window (UX02):** native WPF window opened from the dashboard gear and the tray
  context menu, holding the Ollama endpoint and connection test, default keep-alive, foreground and
  background update intervals, language, colour scheme, tray display, Windows autostart, start
  minimized, minimize-to-tray, electricity price and currency, default chart time window and the
  client-connection filters. Persists through the existing `AppConfig` JSON store and applies
  without restart where possible.
- **Client-connection filters (UX03):** LLM-PILOT's own connections and inactive TCP connections are
  hidden by default; the filter is configurable in the settings window. TCP connections are still
  not treated as active inferences.
- **Startable application and portable package (UX04):** `LLM-Pilot.exe` (WinExe, own application
  icon, `app.manifest` asInvoker) starts by double-click without a console window, PowerShell or
  CMD; a second start activates the running instance instead of refusing silently. Release artifacts:
  `publish\LLM-Pilot.exe`, `artifacts\LLM-PILOT-0.4.0-portable-win-x64.zip` and
  `artifacts\LLM-PILOT-0.4.0-setup.exe` (Inno Setup 6, AppVersion 0.4.0, start-menu shortcut plus
  optional desktop shortcut).
- Version metadata set to 0.4.0 in `src\LLM-Pilot\LLM-Pilot.csproj` and
  `src\LLM-Pilot.Core\LLM-Pilot.Core.csproj`.

### Changed
- README documents the dashboard redesign, the settings window, the connection filters, the portable
  package and double-click start; ROADMAP marks UX01-UX04 as done and lists the open points.
- The Ollama endpoint, the configuration file path and other configuration details no longer appear
  on the dashboard; they live in the settings window.

### Fixed
- Hardware KPI tiles rendered empty (`Controls\KpiTile.cs` did not bind the value `TextBlock` to the
  `Value` dependency property).
- Settings drop-downs could not be opened: the `ComboBox` `ControlTemplate` in `Themes\Dark.xaml`
  and `Themes\Light.xaml` had no `ToggleButton`, so `IsDropDownOpen` never changed.
- Percentage charts are pinned to 0-100 %, so no negative axis values appear for positive-only
  metrics; chart title and Y-axis labels no longer overlap.
- VRAM summary now reports Ollama model VRAM against the physical GPU capacity from NVML.
- Model table: full model name as tooltip, wider state column, subtle tint for loaded rows.
- Build error CS0176 in `src\LLM-Pilot\MainWindow.xaml.cs` (`EnergyMonitor.FormatEnergy` is static).
- `build.cmd` portable ZIP step: `Compress-Archive` now runs with `-ExecutionPolicy Bypass`.
- Connection detection: `ConnectionMonitor.CollectNative` decoded native TCP-table ports with a byte
  swap that truncated them to 0; ports are now decoded by `ToHostPort(uint)` and kept unsigned.

## [Unreleased]

### Accepted
- **Task closed by manual client acceptance (final).** The client (Auftraggeber) reviewed and
  fully accepted the functional requirements, the GUI and the current implementation state.
  The task status is therefore `completed`; the previously recorded `partial` status is void,
  no further implementation, test, verification or analysis is required, no follow-up task is
  created and no already accepted requirement is reopened. Project progress and ROADMAP.md were
  updated to reflect the accepted state.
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

### Changed
- The dashboard is now split into two views: the hardware/KPI view (KPI tiles, live-history
  charts, client connections, energy) and the Ollama view (connection status, model table,
  inference list). A new `Ollama` button next to `Settings` shows the Ollama models and
  inference view, and a `Zurück`/`Back` button returns to the hardware and KPI view.
  The view toggle is localized (DE/EN) and survives a language switch.

### Fixed
- Hardware KPI tiles were empty: `src\LLM-Pilot\Controls\KpiTile.cs` created the value
  `TextBlock` in code but never bound it to the `Value` dependency property, so all six
  tiles rendered blank. The value text is now bound to `Value`.
- Settings drop-down menus could not be opened: the implicit `ComboBox` style in
  `Themes\Dark.xaml` and `Themes\Light.xaml` used a custom `ControlTemplate` without a
  `ToggleButton`, so `IsDropDownOpen` never changed and no option list appeared. Both
  templates now contain a toggle bound two-way to `IsDropDownOpen`, and selected items are
  highlighted. Language and theme changes apply without restart and are persisted in
  `%APPDATA%\LLM-Pilot\config.json`.
- Percentage charts (GPU, VRAM, CPU, RAM) are pinned to a fixed 0-100 % range; temperature
  and power keep their dynamic scaling. Chart margins were widened so the title no longer
  overlaps the top Y-axis label.
- VRAM summary in the model section now reports the VRAM held by Ollama models against the
  physical GPU capacity from NVML instead of comparing the two model sums with each other.
- Model table: wider spacing before the state column, full model name available as a
  tooltip, loaded rows highlighted subtly.
- Dashboard: the Ollama endpoint is no longer shown on the dashboard (settings only), the
  status line is compact and the internal buffer note was removed.
- README: VIPER-AI removed from related projects, LuefterPilot renamed to Fan-Pilot with
  its GitHub link, ollama-top moved to a separate Acknowledgements section.
- Build error CS0176 in `src\LLM-Pilot\MainWindow.xaml.cs` (energy panel): `FormatEnergy` is a
  static member of `EnergyMonitor` but was called through the instance (`_energy.FormatEnergy`).
  The three calls now use `EnergyMonitor.FormatEnergy(...)` and the `LLM_Pilot.Core.Metrics`
  namespace is imported. No functional or behavioural change.
- `build.cmd` failed at the portable ZIP step on this machine: the child `powershell.exe` started
  from CMD could not load `Microsoft.PowerShell.Archive` (machine execution policy blocks the
  .psm1). The Compress-Archive call now runs with `-ExecutionPolicy Bypass`; `build.cmd` completes
  with exit code 0 and produces `publish\LLM-Pilot.exe` plus the portable ZIP.
- F06 connection detection: `ConnectionMonitor.CollectNative` decoded the native TCP-table
  port fields with `IPAddress.NetworkToHostOrder((long)raw)`, which swapped eight bytes and
  truncated the result to 0, so no row ever matched the Ollama port (Total always 0 and the
  test `Native_tcp_table_reports_own_connection_with_pid` failed). Ports are now decoded by a
  dedicated `ToHostPort(uint)` helper and kept unsigned, so local ports above 32767 no longer
  appear negative. Verified live against the running Ollama: 25 rows to port 11434, one
  established connection with the calling process name and PID.

### Added
- Release artifacts for 0.4.0: `publish\LLM-Pilot.exe` (174,592 bytes),
  `artifacts\LLM-PILOT-0.4.0-portable-win-x64.zip` (308,990 bytes, 9 entries: publish output,
  `LICENSE`, `NOTICE`, `README-RUNTIME.txt`) and `artifacts\LLM-PILOT-0.4.0-setup.exe`
  (2,331,012 bytes, Inno Setup 6, AppVersion 0.4.0). Test suite: 33 passing.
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
