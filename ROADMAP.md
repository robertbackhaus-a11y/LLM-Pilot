# Roadmap

## v0.1.0 - Monitoring foundation

- [x] Solution with `LLM-Pilot` (WinExe, WPF + WinForms) and `LLM-Pilot.Core`
- [x] Target framework `net10.0-windows`
- [x] System tray icon (dynamic, left/double/right click)
- [x] Single-instance guard
- [x] JSON configuration under `%APPDATA%\LLM-Pilot`
- [x] Autostart (HKCU Run)
- [x] GPU telemetry via NVML P/Invoke (verified against `nvidia-smi`, see
      `docs/HARDWARE-TELEMETRY.md`)
- [x] CPU and RAM telemetry (WMI `LoadPercentage`, `GlobalMemoryStatusEx`)
- [x] `IHardwareBackend` abstraction, multi-GPU, "not available" reporting
- [x] Ollama status, version, installed and loaded models
- [x] Compact live dashboard with hardware, Ollama and loaded-model tables, dark/light theme

## v0.2.0 - Model management and connection detection

- [x] Installed/loaded model view, load and unload (`keep_alive: 0`), unload all
- [x] Client and process information: TCP connections to the configured Ollama port
      (`GetExtendedTcpTable`), local/remote scope, owning PID and process name
- [x] VRAM change reported around a load/unload action (NVML difference, best effort)
- [x] Live history charts - implemented in `src\LLM-Pilot.Core\Metrics`
      (`HistoryBuffer`, `MetricsHistory`) and rendered by `src\LLM-Pilot\Controls\LineChart.cs`
      over the configured window (`ChartWindowMinutes`).
- [x] Manual GUI acceptance (unload/load round trip, connection table, offline handling)
      - F04 (Model Management) and F06 (Connection Detection) were reviewed and accepted
        manually by the client; the functional requirements, the GUI and the current
        implementation state are approved. This closes the `partial` status of the
        implementation task - see CHANGELOG.md, section "Accepted".

## v0.3.0 - Inference analytics (completed, manually accepted)

- [x] Inference metrics for requests triggered by LLM-PILOT itself
      (`Metrics\InferenceTracker.cs`: token counts, generation/prompt tokens per second,
      request list, averages). Requests from other clients are not observable without a
      proxy - accepted limitation, see README.md and `docs\DATA-SOURCES.md`.
- [x] Energy monitoring and session statistics (`Metrics\EnergyMonitor.cs`: Wh/kWh from
      NVML board power, configurable price per kWh, cost, session reset). GPU board power
      only, not whole-system power - accepted limitation, see README.md.
- [x] Energy since local midnight ("pro Tag"), tokens per kWh and average Wh per completed
      self-triggered request; unavailable values are shown as `n/a`, never defaulted to 0
- [x] Live history charts for GPU utilisation, VRAM, temperature, power, CPU and RAM
- [x] Chart library decision: no third-party plotting library (ScottPlot) is linked. The
      charts are drawn by the project's own `src\LLM-Pilot\Controls\LineChart.cs` over the
      bounded `HistoryBuffer` (capacity 3600 samples/series, max age 1 h), so there is no
      third-party licence to attribute; see NOTICE.md.
- [x] `tests\LLM-Pilot.Tests\MetricsTests.cs`: bounded buffers, energy integration against a
      manual calculation, session reset, chart windows (19 tests passing in total)
- [x] Manual GUI acceptance of the three new panels by the client; the task is `completed`
      and no further follow-up work is requested.
- [ ] Extended connection analysis (deferred, no follow-up task assigned)

## v0.4.0 - UI/UX redesign, settings window, connection filters and release artifacts

- [x] **UX01 Dashboard redesign**: compact native layout, prominent KPI tiles (GPU, VRAM,
      temperature, power, CPU, RAM), redundant `GroupBox` frames removed, consistent spacing and
      typography, dark theme covering tables/buttons/drop-downs/input fields/scrollbars, light
      theme retained, installed and loaded models merged into one model overview with load state,
      VRAM usage and model actions, live charts with meaningful time axis, units and scaling,
      percentage charts pinned to 0-100 % (no negative axis values for positive-only metrics).
- [x] **UX02 Separate settings window**: native WPF window opened from the dashboard gear and the
      tray context menu; it holds the Ollama endpoint and connection test, default keep-alive,
      foreground/background update intervals, language, colour scheme, tray display, Windows
      autostart, start minimized, minimize-to-tray, electricity price and currency, default chart
      time window and the client-connection filters. Uses the existing `AppConfig` JSON persistence
      under `%APPDATA%\LLM-Pilot`; changes apply without restart wherever possible. The config file
      path and the API endpoint are no longer shown on the dashboard.
- [x] **UX03 Client connections**: LLM-PILOT's own connections and inactive TCP connections are
      hidden by default, the filter is configurable in the settings window, and TCP connections are
      still not equated with active inferences.
- [x] **UX04 Startable Windows application**: `LLM-Pilot.exe` is a WinExe with its own application
      icon and manifest (asInvoker, no console window), start-menu shortcut from the installer plus
      an optional desktop shortcut, double-click start without PowerShell or CMD, existing
      single-instance mechanism kept (a second start activates the running instance's window), and
      a portable ZIP release package.
- [x] Version metadata aligned to 0.4.0 (`src\LLM-Pilot\LLM-Pilot.csproj`,
      `src\LLM-Pilot.Core\LLM-Pilot.Core.csproj`, `installer\LLM-Pilot.iss`).

- [x] Build fix: the energy panel called the static `EnergyMonitor.FormatEnergy` through an
      instance (`_energy.FormatEnergy`, CS0176); the three calls in
      `src\LLM-Pilot\MainWindow.xaml.cs` now use the static form. No functional change.
- [x] `build.cmd` produces `publish\LLM-Pilot.exe` (174,592 bytes) and the portable package
      `artifacts\LLM-PILOT-0.4.0-portable-win-x64.zip` (308,990 bytes; publish output plus
      `LICENSE`, `NOTICE`, `README-RUNTIME.txt`).
- [x] Inno Setup installer `artifacts\LLM-PILOT-0.4.0-setup.exe` (2,331,012 bytes),
      AppVersion 0.4.0, start-menu and optional desktop shortcut, autostart task.
- [x] Test suite passes: 33 tests (previously 19 documented for v0.3.0).
- [x] Manual GUI acceptance round 1 (client) reported defects; all P1/P2 items addressed in
      this working tree:
      - Hardware KPI tiles were empty because `Controls\KpiTile.cs` built the value
        `TextBlock` without binding it to the `Value` dependency property; the value is now
        bound, so GPU utilisation, VRAM, GPU temperature, GPU power, CPU utilisation and RAM
        are visible again.
      - The ComboBox `ControlTemplate` in `Themes\Dark.xaml` and `Themes\Light.xaml` had no
        `ToggleButton`, so `IsDropDownOpen` could never change and every drop-down in the
        settings window was dead; a toggle bound two-way to `IsDropDownOpen` plus an
        `IsSelected` trigger was added to both themes.
      - Percentage charts are now fixed to a 0-100 % range; temperature and power stay dynamic.
      - Chart title and Y-axis labels no longer overlap (`Controls\LineChart.cs` reserves a
        title row and a wider left margin).
      - VRAM summary distinguishes physical GPU capacity, actual GPU occupancy and the VRAM
        held by Ollama models.
      - Model table: tooltip with the full model name, wider state column, subtle tint for
        loaded rows.
      - Dashboard: Ollama endpoint removed from the header/status area (settings only), the
        bounded-buffer note removed, vertical spacing reduced.
      - Startup verified: `publish\LLM-Pilot.exe` stays running, no .NET Runtime event logged.
- [x] Visual and interactive GUI acceptance by the client - **completed**. The client
      reviewed the functional requirements, the GUI and the current implementation state
      manually and accepted them in full; the earlier `partial` status is superseded. This
      task is closed, no follow-up task is opened and no accepted requirement is reopened.

Open points after v0.4.0 (not scheduled):

- [ ] Extended connection analysis (per-process inference attribution, remote client detail)
- [ ] Screenshots and release notes for the public GitHub release (docs/images)
- [ ] Signed installer / code-signing certificate
- [ ] Self-contained or trimmed publish option for machines without the .NET 10 Desktop Runtime
- [ ] Metric export (CSV) and LM Studio support (see "Later")

## v1.0.0 - Public release

- Inno Setup installer, documentation, screenshots, release artefacts

## Later

- LM Studio support, multiple endpoints, model comparison, metric export

## Done for the 0.3.0 release

- Performance targets of requirement section 6 measured and documented
  (docs/PERFORMANCE.md): CPU ~0.13 % of one core, WorkingSet avg 95.85 MiB, no own VRAM
  footprint, no blocking API calls on the GUI thread.
- Failure behaviour verified by tests: unreachable Ollama reports Offline without
  throwing; a missing 
vml.dll reports "GPU telemetry unavailable" without throwing.
- Installer configuration (Inno Setup 6), autostart option and bilingual resources added.
