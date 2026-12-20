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
