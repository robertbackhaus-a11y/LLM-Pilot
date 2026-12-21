# Roadmap

**Positioning:** Local AI Monitoring, Performance Analytics & Resource Management for Windows.

**Current released state: v1.0.0 "Consolidation & Stabilisation" is committed, tagged `v1.0.0` and
published as a GitHub release** (portable ZIP and Inno Setup installer in `artifacts\`:
`LLM-PILOT-1.0.0-portable-win-x64.zip`, `LLM-PILOT-1.0.0-setup.exe`).
**v0.8.0 "Multi-Backend Support" completed** (backend abstraction `IBackendClient`, configurable backend
endpoint list with per-backend status, per-value backend source labelling, backend-aware analytics;
MB01–MB04 closed, see the status note below the v0.8.0 table).
**v0.7.0 "Inference Analytics" released** ("Analytics" navigation area, inference outcomes, TTFT, p50/p95
statistics, context utilisation, reproducible model benchmarking with CSV export; IA01–IA07 closed, see the
status note below the v0.7.0 table; tag `v0.7.0`).
**v0.6.0 "Energy & Cost Monitoring" completed** ("Energy & Costs" navigation area, persistent energy history,
price-robust cost calculation, efficiency figures, day/week/month charts, CSV export; EC01–EC07 closed,
see section 0b).
v0.4.0 is the earliest tagged release; the planning thread for v0.8.0 (`docs/PROMPT-v0.8.0.md`) is closed.

This document plans only what is **not yet implemented**. Everything already shipped is listed in
section 0 as a baseline and is deliberately not scheduled again.

Legend for task markers:

- **[EVAL]** – technical evaluation task; the outcome may be "not implementable on this platform".
  No feature is promised by it.
- **[IMPL]** – implementation task with a concrete data source.
- Every task lists **Source** (where the value comes from), **Acceptance** (how it is checked)
  and **Depends on**. Data-quality rules of `docs/DATA-SOURCES.md` apply to all tasks.

---

## 0. Baseline – implemented in v0.4.0 and earlier (closed, no follow-up)

| Area | Implemented | Where |
|---|---|---|
| Application shell | WPF WinExe, no console window, app icon, single instance, tray, autostart, JSON config in `%APPDATA%\LLM-Pilot` | `src\LLM-Pilot\*`, `AutoStart.cs`, `ConfigStore.cs` |
| GPU telemetry | NVML P/Invoke: device count/handle, name, UUID, GPU + memory utilisation, VRAM total/used, temperature, board power, enforced power limit, graphics/SM/memory clock, per-process GPU memory (compute processes) | `Hardware\NvmlGpuBackend.cs`, `Hardware\Native\NvmlNative.cs` |
| CPU / RAM | WMI `Win32_Processor.LoadPercentage`, `GlobalMemoryStatusEx` | `Hardware\CpuRamTelemetry.cs` |
| Ollama | status/version, installed + loaded models, load/unload (`keep_alive: 0`), unload all, self-issued generate with token counters | `Ollama\OllamaClient.cs`, `OllamaMonitor.cs` |
| Connections | TCP table to the configured port, local/remote scope, PID + process name when attributable, UX03 filters | `Network\ConnectionMonitor.cs`, `TcpTableNative.cs` |
| Charts | own `LineChart` over bounded `HistoryBuffer`; series: GPU utilisation, VRAM %, GPU temperature, GPU power, CPU utilisation, RAM %; windows 1/5/15/60 min | `Metrics\HistoryBuffer.cs`, `MetricsHistory.cs`, `Controls\LineChart.cs` |
| Inference analytics | self-triggered requests: token counts, generation and prompt tokens/s, total + load duration, request list | `Metrics\InferenceTracker.cs`, `Ollama\OllamaGenerateResult.cs` |
| Energy | left-sum integration `Wh = Σ(W·dt)/3600` with gap skipping (>60 s), session / since-start / since-midnight Wh, cost from configurable price + currency, tokens per kWh, Wh per self-triggered request, all `n/a` when a side is missing | `Metrics\EnergyMonitor.cs` |
| UI/UX | compact dashboard, 6 KPI tiles, merged model overview, dark/light themes, separate settings window | `MainWindow.xaml`, `SettingsWindow.xaml`, `Themes\*` |
| Release | portable ZIP, Inno Setup installer, README/CHANGELOG/NOTICE, docs (`DATA-SOURCES`, `HARDWARE-TELEMETRY`, `PERFORMANCE`, `ANALYSIS`) | `artifacts\`, `installer\`, `docs\` |

**Accepted limitations that stay accepted** (documented, not roadmap items):

- Third-party client requests are not observable without a proxy → no per-client inference metrics.
- NVML reports **GPU board power only**, never whole-system power.
- TCP connections are not equated with active inferences.
- Under WDDM, per-process `usedGpuMemory` reports `NVML_VALUE_NOT_AVAILABLE`.
- No third-party plotting, database, web server, driver or background service.

---

## v0.5.0 – Advanced Hardware & Runtime Monitoring

**Goal:** deepen passive monitoring of local AI infrastructure, independent of the client in use.
**Theme:** no new UI navigation area yet – the existing dashboard gains a hardware detail area and
the existing polling loop gains two new histories.

| ID | Task | Marker | Source | Acceptance | Depends on |
|---|---|---|---|---|---|
| HW01 | Hardware detail area on the dashboard (Tab or expandable section) holding the metrics that are already collected but not surfaced: memory controller utilisation, SM clock, enforced power limit, per-process GPU memory. Overview stays the start view and stays compact. | [IMPL] | existing NVML snapshot | every field shown with its availability reason when `null`; no duplicate of an Overview KPI | – |
| HW02 | Memory controller utilisation as a chart series | [IMPL] | `nvmlDeviceGetUtilizationRates` (`.Memory`, already collected in `MemoryControllerUtilizationPercent`) | series appears in `MetricsHistory`, 0–100 % fixed range, `n/a` when unsupported | HW01 |
| HW03 | Power limit utilisation and power headroom | [IMPL] | computed: `PowerDrawWatts / PowerLimitWatts`, `PowerLimitWatts - PowerDrawWatts` | labelled as **computed**; `n/a` when either side is missing; never shown as system power | HW01 |
| HW04 | GPU throttling reasons | [EVAL] | NVML `nvmlDeviceGetClocksEventReasons` / `nvmlDeviceGetCurrentClocksThrottleReasons` (not yet declared) | evaluation note in `docs/HARDWARE-TELEMETRY.md`: available on this driver/GPU or not; if available, thermal vs. power vs. thermal-breakdown shown separately, otherwise documented as **N** | – |
| HW05 | PCIe throughput and link state | [EVAL] | NVML `nvmlDeviceGetPcieThroughput`, `nvmlDeviceGetPcieLinkGeneration`, `nvmlDeviceGetPcieLinkWidth` (not yet declared) | evaluation note: measured on this host or **N**; if measured, RX/TX in KiB/s and link gen/width displayed, gaps reported | – |
| HW06 | Process memory & RAM pressure for Ollama / runner processes | [IMPL] | OS process enumeration (`Process.WorkingSet64`, `PrivateMemorySize64`) matched to the PIDs already resolved by `ConnectionMonitor` / NVML compute processes | working set, private bytes and page-file usage per identified process; **explicitly not** equated with model offloading; unresolved PIDs shown as "not attributable" | HW01 |
| RT01 | Model lifecycle monitoring (load/unload observations) | [IMPL] | polling of `/api/ps` plus the existing load/unload actions | observed load/unload events with timestamp, model, VRAM delta and duration; polling limits documented (a load shorter than the poll interval is invisible) | – |
| RT02 | Backend availability history | [IMPL] | existing Ollama status probe | online share and response-time history over the configured window; measurement gaps are shown, not interpolated | – |

**Out of scope for v0.5.0:** new navigation tabs (v0.6.0+), any change to Ollama, hardware or driver
configuration.

---

## v0.6.0 – Energy & Cost Monitoring

**Goal:** reliable consumption and cost overview with a persistent history.

| ID | Task | Marker | Source | Acceptance | Depends on |
|---|---|---|---|---|---|
| EC01 | "Energy & Costs" area as its own navigation section; the detailed energy block moves out of the Overview, compact today-Wh / today-cost KPIs stay | [IMPL] – **done, v0.6.0** | existing `EnergyMonitor` | no duplicated energy figures; Overview keeps only the two compact KPIs | v0.5.0 |
| EC02 | Energy measurement accuracy | [EVAL] – **done, v0.6.0** | existing left-sum integration; alternative `nvmlDeviceGetTotalEnergyConsumption()` | written analysis of the GUI-acceptance finding (**0.005 Wh after several minutes at ~83 W average**) against the code path: check session reset, sample gap skipping (>60 s) and unit conversion; decide integration vs. NVML counter, with a fallback; counter resets and invalid values handled | EC01 |
| EC03 | Persistent energy history across restarts | [IMPL] – **done, v0.6.0** | local file under `%APPDATA%\LLM-Pilot` (no database server) | session/day/week/month/year values survive a restart; unobserved periods are absent, never zero-filled | EC02 |
| EC04 | Cost calculation | [IMPL] – **done, v0.6.0** | configurable price + currency (already in `AppConfig`) | historical cost stays correct after a price change (price is stored with the recorded energy); Wh and cost aggregate consistently | EC03 |
| EC05 | Energy efficiency | [IMPL] – **done, v0.6.0** | computed from own inference counters + integrated energy | Wh per measurable request, Wh per 1 000 generated tokens, tokens per kWh, cost per 1 000 / 1 M tokens; GPU-related values labelled **GPU only**; concurrent foreign GPU load noted as a caveat | EC03 |
| EC06 | Energy analytics & CSV export | [IMPL] – **done, v0.6.0** | persistent history | day/week/month consumption and cost charts, idle vs. load comparison only where reliably separable, CSV export | EC03 |
| EC07 | Extended system power evaluation | [EVAL] – **done, v0.6.0** | RAPL, vendor libraries | evaluation note: is a true total-system measurement available without a mandatory extra driver or monitoring framework; until then the UI keeps stating "GPU only" | – |

**Status v0.6.0: EC01–EC07 are all closed.** EC01 (navigation area "Energy & Costs", energy block moved
out of the Overview, only the two compact today-Wh / today-cost KPIs remain there), EC03
(`energy-history.json` under `%APPDATA%\LLM-Pilot`, retention-bounded, gaps never zero-filled), EC04
(price stored with each recorded entry, no retroactive repricing, no currency conversion), EC05
(`EnergyEfficiencyCalculator`: Wh/request, Wh/1k generated tokens, tokens/kWh, cost per 1k / 1M tokens,
all labelled **GPU only**, foreign GPU load as a caveat) and EC06 (`EnergyAnalysis` day/week/month series
with gap markers, `EnergyCsvExporter` UTF-8 with configurable separator) are implemented. The two
**[EVAL]** tasks have written outcomes: EC02 in `docs/PERFORMANCE.md` §10 (left-sum integration kept,
`nvmlDeviceGetTotalEnergyConsumption()` not used, gap rule fixed), EC07 in `docs/PERFORMANCE.md` §11
(no true total-system measurement without a mandatory extra driver – "GPU only" stays).

---

## v0.7.0 – Inference Analytics

**Goal:** measurable model performance and reproducible model comparison.

| ID | Task | Marker | Source | Acceptance | Depends on |
|---|---|---|---|---|---|
| IA01 | "Analytics" navigation section; existing self-test inference moves there | [IMPL] - **done, v0.7.0** | existing `InferenceTracker` | no functionality lost; third-party requests remain **N** | v0.6.0 |
| IA02 | Prompt cache efficiency | [EVAL] – **done, v0.7.0** | Ollama `prompt_eval_cached_count` (mapped in `OllamaGenerateResult.PromptEvalCachedCount`) | evaluated against the live server (Ollama 0.40.21): per-request KV-cache reuse, not a cumulative counter; an aggregated cache hit rate stays **N** (`docs/DATA-SOURCES.md` §8.2) | IA01 |
| IA03 | Context utilisation | [IMPL] – **done, v0.7.0** | `/api/ps` `context_length`, generate `context[]` | `ContextUsage` computes the fraction only when both bases exist; the configured context window is shown in its own column and never as used context (`docs/DATA-SOURCES.md` §8.1) | IA01 |
| IA04 | Inference outcomes | [IMPL] - **done, v0.7.0** | Ollama `done_reason` normal finish, length limit, abort and error distinguished; truncation rate and error rate per model | IA01 |
| IA05 | Performance statistics | [IMPL] - **done, v0.7.0** | own request samples | p50/p95 request duration and generation tokens/s, cold vs. warm load phase separated, sample size always visible | IA04 |
| IA06 | Time to first token | [IMPL] - **done, v0.7.0** | streaming generate/chat for own test inferences | TTFT measured from the first streamed chunk and kept separate from load duration and total duration | IA01 |
| IA07 | Model benchmarking | [IMPL] – **done, v0.7.0** | reproducible prompt set | `BenchmarkRunner` with a fixed prompt set and fixed parameters, rotating order, discarded warmup; models that did not run under the same conditions are flagged "nicht vergleichbar"; results persisted and exported as UTF-8 CSV (`docs/DATA-SOURCES.md` §9) | IA05, IA06, EC03 |

**Status v0.7.0: IA01–IA07 are all closed.** IA01 ("Analytics" navigation area, self-test inference moved
there, the Overview keeps only compact KPIs, third-party requests stay **N**), IA04 (`done_reason` mapped in
`OllamaGenerateResult` and mapped onto four outcomes in `InferenceOutcome`; unknown/missing value is `n/a`,
never "normal"; truncation and error rates per model with sample size and reference period), IA06 (TTFT from
the first streamed chunk of own test requests, kept separate from load and total duration; non-streaming calls
have no TTFT → `n/a`), IA05 (`PerformanceStats` p50/p95 for request duration and generation tokens/s, cold vs.
warm separated via `load_duration`/residence, sample size and retention visible), IA03 (`ContextUsage` fraction
only with a reliable basis, configured context window never shown as used context), IA02 (**[EVAL]** –
`prompt_eval_cached_count` verified against the live server, Ollama 0.40.21: per-request KV-cache reuse, not a
cumulative counter; an aggregated cache hit rate stays **N**, see `docs/DATA-SOURCES.md` §8.2 and
`docs/ANALYSIS.md`) and IA07 (`BenchmarkRunner` with a fixed, deterministic prompt set, rotating order,
discarded warmup, comparability flag, persisted results and UTF-8 CSV export) are implemented.

**Carried over from v0.7.0 (open, unscheduled):** an aggregated prompt-cache hit rate (IA02) stays **N** until
the provider documents the field; context utilisation is only available for own requests, because `/api/chat`
returns no `context[]`; benchmark energy/cost comparison is only valid over a documented, comparable time
window and without foreign GPU load; a live benchmark run against a real Ollama server and the rendered
"Analytics" card still need manual acceptance by the operator.

---

## v0.8.0 – Multi-Backend Support

**Goal:** keep LLM-PILOT independent of a single LLM backend.

| ID | Task | Marker | Source | Acceptance | Depends on |
|---|---|---|---|---|---|
| MB01 | Backend abstraction | [IMPL] – **done, v0.8.0** | existing `OllamaClient` | only the interface scope actually needed; all existing Ollama behaviour unchanged (regression check with the current test suite) | v0.7.0 |
| MB02 | LM Studio | [EVAL] – **done, v0.8.0 (not verifiable: no server installed)** | LM Studio local REST API | documented which status, model and metric endpoints really exist on the installed version; only supported values are shown, the rest as **N** | MB01 |
| MB03 | Multi-backend UI | [IMPL] – **done, v0.8.0** | MB01/MB02 | "Ollama" becomes "Backends", several configurable endpoints, per-backend status, shared hardware telemetry polled once | MB02 |
| MB04 | llama.cpp server and further backends | [EVAL] – **done, v0.8.0 (not scheduled)** | vendor APIs | evaluation note only; a backend is scheduled solely with concrete benefit and sufficient API support | MB01 |

**Status v0.8.0: MB01–MB04 are closed (MB02 and MB04 as evaluations, not as implementations).**
MB01 (`IBackendClient` behind the existing `OllamaClient`; `BackendKinds`/`BackendFactory` resolve only
`"ollama"`, every other type is **N** and raises `BackendNotSupportedException` instead of silently falling
back to Ollama; per-backend errors stay per-backend), MB03 (`AppConfig.BackendEndpointConfig` with
`ConfigStore.MigrateBackends` – idempotent migration of `OllamaEndpoint`, unknown fields ignored without
exception; Settings endpoint list add/change/delete with active backend; the status card names backend type
and endpoint as the source of every value; hardware telemetry stays polled once globally), MB02 (**[EVAL]** –
no LM Studio server is installed or reachable on this machine, therefore nothing is shown for it and the
backend stays functionally disabled; see `docs/ANALYSIS.md` §15) and MB04 (**[EVAL]** – a llama.cpp server
*is* running here, but only as Ollama's internal runner (`...\Ollama\lib\ollama\llama-server.exe`,
port 51502, `--offline`), so it is not an independent source; the verified endpoints are documented in
`docs/ANALYSIS.md` §17 and `docs/DATA-SOURCES.md` §11, and the backend is **not scheduled**).

**Carried over from v0.8.0 (open, unscheduled):**
- MB02: LM Studio field mapping stays **N** until a server is live-probed (endpoints, version, metrics).
- MB04: llama.cpp as its own backend is not scheduled; re-evaluate only with a user-started server on a
  stable port with `--metrics`. Streaming, unload, multi-model and auth are **not verified**.
- MB03: aggregation across backends (single combined view) stays open until a second *real* backend exists;
  today values are grouped per backend and never merged (`PerformanceStats.ByBackend`).
- Manual acceptance: a second real backend showing its own status and model list, and the rendered
  multi-backend UI, still need operator acceptance (no second backend available on this machine).

---

## v0.9.0 – Runtime Diagnostics

**Goal:** turn existing measurements into traceable operating diagnoses. Deterministic rules only,
no AI-based diagnosis.

| ID | Task | Marker | Source | Acceptance | Depends on |
|---|---|---|---|---|---|
| DG01 | "Diagnostics" navigation section + compact summary on the Overview | [DONE] – **v0.9.0** | existing measurements | no empty navigation area for unimplemented functions | v0.8.0 |
| DG02 | GPU bottleneck detection | [DONE, partly] – **v0.9.0**: `DG02.compute`, `DG02.vram`, `DG02.thermal` confirmed; `DG02.memory` and throttling reasons stay **N** (HW04 missing) | GPU utilisation, memory controller utilisation, VRAM, throttling (HW04) | compute vs. memory-bandwidth bottleneck vs. VRAM pressure separated; thermal and power limiting distinguished; **confirmed state** vs. **presumed cause** labelled | HW04, DG01 |
| DG03 | System resource diagnostics | [DONE, partly] – **v0.9.0**: `DG03.ram` confirmed; paging, PCIe (HW05) and process memory (HW06) stay **N** | RAM %, paging, PCIe (HW05), process memory (HW06) | RAM pressure and paging detected; CPU-offloading hints derived from available data only | HW05, HW06, DG01 |
| DG04 | Model lifecycle diagnostics | [DONE, wired into the UI] – **v0.9.0** rules, **v1.0.0 (ST01)** rendered in the existing "Diagnostics" area per backend: `MainWindow.xaml.cs` `RenderDiagnostics()` concatenates `BackendDiagnosticScope.Evaluate()`, so every finding carries its own backend id and is never merged across backends | RT01 history | load/unload thrashing (keep-alive) detected; unused models with high VRAM occupancy identified | RT01, DG01 |
| DG05 | Backend health | [DONE, wired into the UI] – **v0.9.0** rules, **v1.0.0 (ST01)** rendered in the existing "Diagnostics" area per backend: `MainWindow.xaml.cs` `RenderDiagnostics()` + `StartBackendMonitors()` feed `BackendAvailabilityHistory`, and the overview KPI/summary names the backends that produced findings | RT02 history | outages, elevated response times and error history evaluated; configuration changes only where reliably observable | RT02, DG01 |
| DG06 | Historical diagnostics | [DONE] – **v0.9.0**: `DiagnosticHistoryStore` (diagnostic-history.json, 30 d / 2000 transitions) + `DiagnosticCsvExporter`; no automatic change | local persistence | state changes stored with time, duration and underlying measurements; **no automatic change** of backend, model or hardware configuration | DG02–DG05 |

---

## v1.0.0 – Consolidation & Stabilisation

**Goal:** a stable, resource-efficient Windows application.

| ID | Task | Marker | Acceptance |
|---|---|---|---|
| ST01 | UI/UX consolidation | [DONE, verified] – **v1.0.0**: one shared formatting source (`src/LLM-Pilot.Core/Formatting/Format.cs`) for number formats, units, currency and culture; one navigation source for section titles; DE/EN strings completed (`src/LLM-Pilot/Strings.cs`); pinned by `tests/LLM-Pilot.Tests/FormatTests.cs`, `NavigationNamingTests.cs`, `AnalyticsNavigationStringsTests.cs` | consistent navigation and presentation across all areas, dark/light mode, complete DE/EN localisation, consistent units and number formats, sensible defaults |
| ST02 | Resource efficiency | [DONE, verified] – **v1.0.0**: `src/LLM-Pilot.Core/Metrics/PollingCadence.cs` derives UI and background cadence from the window state (hidden/minimized polls less), persisted histories bounded by the retention settings; measured baseline in `docs/PERFORMANCE.md`, pinned by `tests/LLM-Pilot.Tests/RetentionAndCadenceTests.cs` | CPU, RAM and own VRAM footprint re-measured and documented (baseline in `docs/PERFORMANCE.md`); polling and background activity optimised; no unnecessary queries while minimised; persistent histories bounded |
| ST03 | Windows integration | [DONE, verified] | tray, single instance, autostart verified end-to-end (`docs/ANALYSIS.md` section 22): single instance proven at runtime (two starts -> one process), activation via named pipe `LLM-Pilot-Activate` (`App.xaml.cs:28,129-140`); one demonstrable defect fixed - the autostart option was permanently disabled on a first install because the settings dialog gated the checkbox on `AutoStart.IsEnabled()` (`SettingsWindow.xaml.cs:34`), now gated on `AutoStart.IsAvailable()` (`AutoStart.cs:36-45`); the duplicated-launch regression is pinned by `tests/LLM-Pilot.Tests/InstallerScriptTests.cs` against `installer/LLM-Pilot.iss:79-80`; upgrade preservation proven at runtime - a real 1.0.0 silent setup run over an existing `%APPDATA%\LLM-Pilot\config.json` left the file byte-identical (SHA256 `BB2BA01B…89110EA2` before/after), and the autostart self-repair was observed at runtime. **Open for ST04:** the portable ZIP / Inno artefacts.
| ST04 | Documentation & release | [DONE, verified] – **v1.0.0**: version 1.0.0 set in `src/LLM-Pilot/LLM-Pilot.csproj:15`, `src/LLM-Pilot.Core/LLM-Pilot.Core.csproj:10`, `installer/LLM-Pilot.iss:16`; README/CHANGELOG/ROADMAP/`docs/ANALYSIS.md`/`docs/DATA-SOURCES.md`/`docs/PERFORMANCE.md` finalised; release artefacts rebuilt from the working tree (`build.cmd` -> portable ZIP, `ISCC.exe` -> Inno Setup) and named as in v0.9.x; upgrade preservation proven at runtime over an existing `%APPDATA%\LLM-Pilot\config.json` (byte-identical, SHA256 `BB2BA01B…89110EA2`), `dotnet test` 261/261 green | README and screenshots updated, architecture and data sources documented, supported backends and metrics listed, technical limits stated transparently, CHANGELOG and ROADMAP finalised, release artefacts produced |

---

## Cross-cutting development principles

- Native Windows application on the existing WPF architecture; low CPU, RAM and VRAM overhead.
- Passive monitoring is the primary use case; existing data sources and code are reused.
- No duplicate development of already existing KPIs, no speculative abstraction frameworks.
- No mandatory reverse proxy, no changes to the existing local AI infrastructure, no extra
  background service, no mandatory extra driver.
- No AI-based diagnosis while deterministic rules suffice.
- No automatic modification of models, backend settings or hardware parameters.
- No fan-control features taken from Lüfter-Pilot.
- Test suites are not separate roadmap milestones; they accompany the tasks above.
- No empty navigation area for functionality that is not implemented yet.

## Data quality and measurement limits

Rules from `docs/DATA-SOURCES.md` bind every task above:

- Unavailable measurements are shown as `n/a`; zero is never a substitute for missing data.
- Measured, computed and derived values are distinguished in the UI and in the docs.
- GPU power draw is never presented as total system power.
- TCP connections are never equated with active inferences.
- Own test inferences are separated from foreign client traffic.
- Unobserved periods are not shown as measured history.
- Backend- and driver-dependent metrics are implemented only with proven support.
- Presumed causes are not reported as confirmed diagnoses.

Third-party inference metrics stay explicitly **N** as long as no suitable data source exists.

## Open points carried over (unscheduled)
- **HW04 – Throttling reasons (`ClocksEventReasons` / `nvmlDeviceGetCurrentClocksThrottleReasons`)** –
  not declared in `src/LLM-Pilot.Core/Hardware/Native/NvmlNative.cs` (P/Invoke list ends at line 102);
  a full-text search for `Throttle` over `src` and `tests` returns **0 hits**. Until it exists, DG02 can only
  state a **presumed cause** and the throttling share stays **N** (evidence: `docs/ANALYSIS.md` §19.2).
- **HW05 – PCIe throughput / link state (`PcieThroughput`, `PcieLink*`)** – **0 hits** for `Pcie` in `src`
  and `tests`; no NVML declaration. DG03 therefore reports PCIe as **N**, never as 0 %.
- **HW06 – process memory** – only `GpuProcessInfo(Pid, UsedGpuMemoryBytes, ProcessName)` exists
  (`src/LLM-Pilot.Core/Hardware/HardwareModels.cs:51`, read in `NvmlGpuBackend.cs:205-208`); no own-process
  working set is collected anywhere. DG03 process-memory statements stay **N**.
- **Paging / page-file utilisation** – `TotalPageFile`/`AvailPageFile` exist only inside the private
  marshalling struct `src/LLM-Pilot.Core/Hardware/CpuRamTelemetry.cs:25-26` and are not mapped into
  `CpuRamSnapshot` (`HardwareModels.cs:57-79`). Paging is **N** until it is mapped and persisted.
- **RT01 – model lifecycle history** – `/api/ps` is polled into a volatile snapshot only
  (`OllamaClient.cs:94-98`, `OllamaMonitor.cs:37,130`); no load/unload event history exists, so DG04
  thrashing detection has no data basis yet. Polling limit: an unload between two polls is invisible.
- **RT02 – backend availability / response-time history** – `BackendMonitor.Latest` is a volatile
  snapshot (`BackendMonitor.cs:36,55,142`) and `BackendStatus.FailureCount` is a running counter without a
  time axis (`BackendModels.cs:78`). DG05 outage history is **N**; only response-time/error history via
  `InferenceSample.BackendId` (`InferenceSampleStore.cs:38`, `PerformanceStats.cs:129`) is supported today.- Extended connection analysis (per-process inference attribution, remote client detail) – blocked by
  the TCP-table ownership limits documented in `docs/DATA-SOURCES.md` §4.
- Screenshots and release notes for the public repository (`docs/images`).
- Signed installer / code-signing certificate.
- Self-contained or trimmed publish for machines without the .NET 10 Desktop Runtime.
- Generic metric export (CSV) beyond the energy export of EC06 and the benchmark export of IA07.
- **Total system power (CPU + board + display)** – EC07 evaluated in `docs/PERFORMANCE.md` §11: not
  achievable without a mandatory extra driver (RAPL MSR access / LibreHardwareMonitorLib) or an external
  meter; the OS-native, driver-free route (WMI) exposes no watt values on this host. Kept open until the
  operator accepts an extra driver or an external measurement.
- Idle-vs-load comparison of energy consumption (EC06) – only possible once a reliable, persisted
  idle/load state signal exists.
- Per-process / per-model energy attribution – no per-process energy counter on this driver (NVML).
- **Aggregated prompt-cache hit rate (IA02)** – `prompt_eval_cached_count` is a per-request value, not a
  cumulative counter; an aggregated hit rate would mix non-comparable requests. Stays **N** until the provider
  documents the field (evaluated in `docs/DATA-SOURCES.md` §8.2, `docs/PERFORMANCE.md` §12.1).
- **Context utilisation for `/api/chat`** – chat responses carry no `context[]`, so no utilisation can be shown
  there; the basis stays `n/a` (`docs/DATA-SOURCES.md` §8.1).
- **Benchmark energy/cost comparability (IA07)** – only valid over a documented, common time window and without
  foreign GPU load; kept as a caveat, not as a claim of equal conditions.
- **Manual acceptance of v0.7.0** – a live benchmark run against a real Ollama server and the rendered
  "Analytics" view in the running WPF application have not been checked in this change (no GUI run).
