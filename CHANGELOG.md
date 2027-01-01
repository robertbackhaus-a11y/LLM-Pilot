# Changelog

All notable changes to this project are documented here.
The format follows https://keepachangelog.com/en/1.1.0/.

## [1.7.0] - 2027-01-01

### Fixed
- A data file that is locked while LLM-PILOT starts is no longer replaced by an empty one. It is left alone and a notification
  names it. All files are written to disk completely before they replace the previous version.
- When the settings cannot be saved, the dialog stays open and says why.
- An aborted benchmark keeps the measurements made so far, and a timeout only fails that one request.
- An update no longer changes the autostart, and the settings show its real state.
- Other computers that use a model server on this PC now appear in the connection list, also over IPv6.
- A short energy history retention no longer lowers the costs of the running month; its days are always kept.
- "1.5h" as keep-alive means one and a half hours on a German Windows as well, not 15. An unreadable time is reported
  instead of becoming 5 minutes.
- The energy chart no longer shows a gap after the end of daylight saving time.
- A streamed answer that stalls ends with the time limit instead of blocking LLM-PILOT until a restart.
- The context utilisation of own requests is shown; the column was always empty.
- Backend addresses without "http://" get it added. Before, "pc1:11434" and "pc2:11434" shared one history.
- Two Windows users signed in at the same time no longer interfere with each other when LLM-PILOT is started again.
- Settings of a backend written by a newer version survive saving in an older one.
- The CPU load is measured with `GetSystemTimes` instead of WMI, which skipped samples. The number of logical processors is right.

### Changed
- Both update intervals are limited to 10 seconds, longer ones are reduced to that. They silently switched off the
  warnings.
- The energy history file no longer contains calculated values and is smaller.

### Removed
- The preset of the connection filter, which contradicted the two switches next to it. The switches take over what the
  list showed before.
- "Show status" in the tray menu, which opened the same window as "Open dashboard". A left click opens the dashboard.

## [1.6.0] - 2027-01-01

### Added
- **Tokens and costs by source**: "Energy & Costs" has the tabs Energy, Local, Anthropic and OpenAI. The last three split the
  tokens by program, model or day, for today, 7 days, the current month, the last month or all recorded months. A click on a line shows its details.
- **Usage billed by Anthropic and OpenAI** per API key and model, with costs in USD. It is off until an admin key is entered
  in the settings. The key is stored encrypted for the Windows user and is only sent to its provider.
- The tokens of Claude Code and Codex are split by project folder and model, those of the local models by backend and model.
  Worktrees of Claude Code count for the project they were made from.
- **All recorded months** in one table. Anthropic and OpenAI are asked once for up to a year back, and the logs of Claude Code
  and Codex are read in full once. The sums per day then stay on this computer, even when a provider or Claude Code deletes
  its own.
- API costs also in the currency of the electricity price, at the daily rate of the European Central Bank.
- Remaining API credit, estimated from an entered amount and the costs since then, and the limits and credits of the ChatGPT
  plan as reported by Codex.

### Changed
- The overview shows one tile each for the local models, Anthropic and OpenAI. Plan and API usage are added up there; a
  program that uses an API key can be marked in the settings so that it is not counted twice.
- The tokens of the local models are kept permanently instead of for 90 days.

### Known limits
- The providers only know API keys: two programs with the same key are one line.
- OpenAI does not report the costs per API key for every organization. Costs that cannot be assigned to one key for certain
  are then shown for the project.
- Costs of OpenAI exist per UTC day only, and the figures of Anthropic usually arrive within a few hours.
- The split of the local tokens by model starts with this version.

## [1.5.0] - 2027-01-01

### Added
- **Tokens of today in the overview**, one tile each for the local models, Claude Code and Codex, split into input and
  output. Tokens from the prompt cache are named separately and are not part of the sum.
- The tokens of Claude Code and Codex come from the session logs of both programs on this computer. No API key is needed and
  nothing is sent. The two tiles can be switched off in the settings.

### Changed
- **Diagnostics in plain words**: each check has a name instead of a rule number (now in the tooltip), shows the measured
  value next to its limit, and says "no issue" instead of "not met". Backends are shown with their name.
- Findings of a backend that is offline and not the active one are hidden; the line above the table names it. An outage
  of the active backend is still reported.

### Fixed
- The diagnostics no longer mention Ollama for a Basalt server.

### Known limits
- Claude and ChatGPT in the browser, in the apps, on other computers (also in WSL) or through an API key in other
  programs are not included.
- The tokens of the local models are counted while LLM-PILOT is running; very short requests can be missed.

## [1.4.0] - 2026-12-28

### Added
- **Basalt as a second backend** ([Basalt](https://github.com/jesdga95/basalt), checked with 0.11.0): status, model list,
  load and unload, live activity, requests, benchmark, load test, power limit measurement and energy per token. Add it in
  the settings with "Add Basalt"; the address is usually `http://127.0.0.1:8080`.
- **One tile per backend** at the top of the window: it shows which backend is online, how many models are loaded and
  which one is active. A click on a tile switches.
- The Basalt server can be started and stopped from the Backends view. Starting needs the Basalt folder in the settings.

### Changed
- After a change of the active backend its values no longer show those of the previous one until the first answer.
- Downloading, updating and deleting models and the VRAM estimate are hidden for Basalt, which offers none of them.

### Known limits
- The VRAM of a Basalt model is a lower bound, because Basalt reports only its expert and KV cache memory.
- A Basalt server with an API key is not supported.

## [1.3.0] - 2026-12-27

### Added
- The settings window shows the installed version at the top right.
- **Windows notifications** when the GPU is too hot, the VRAM is almost full, Ollama stops responding, or 80 % and 100 % of
  the monthly budget are used. Each one can be switched off in the settings, where the two limits can be changed too. A
  lasting condition is reported once, and stopping the server with the button is not reported.
- **Download, update and delete models** in the Backends view, with progress and cancel. A cancelled download continues
  where it stopped.
- **VRAM estimate before loading**: the model table shows whether a model fits, fits after unloading others, or is too
  large, and how much context still fits.
- **Hint about a new version** in the window and once as a Windows notification. GitHub is asked once a day; nothing is
  downloaded or installed, and the check can be switched off in the settings.
- Size and position of the main window are remembered.

### Changed
- Loaded models have a background of their own and bold text; before they looked like every second row.
- The title bar follows the dark theme.
- LM Studio and llama.cpp can no longer be chosen as a backend, because only Ollama is supported.
- Less work in the background: only the visible view is drawn, nothing is drawn while the window is hidden, and the
  active Ollama server is asked once per interval instead of twice.
- "Test connection" checks the marked row and names the address. A double click only edits the row.

### Fixed
- LLM-PILOT ended when an Ollama server did not answer a load or unload request in time.
- The window froze for some seconds at the start when a server could not be reached.
- "Unload all" did not say how many models were unloaded.
- The request table showed the time of the last redraw instead of the time of the request, and was rebuilt all the time
  after more than 50 requests.
- After a change of the active backend, model changes were still assigned to the previous one.
- Loading a model from the dashboard failed: Ollama refuses the format in which the keep-alive time was sent.
- Drop-downs: the selected value became unreadable under the mouse, and the marked entry of an open list was white on
  a pale background.
- The currency field was always empty and could not be edited. It is now a list; a code from the configuration file
  that is not in the list is kept.
- The light theme kept the dark cards, tables and buttons, because they were tied to the theme loaded first.
- The settings window stayed English in the German interface, including the entries of its drop-downs. Switching from
  German back to English left German texts.
- Numbers followed a changed language only after a restart.
- The active navigation tab had no coloured border.
- White double frames around the groups of the settings window in the dark theme.
- A long error message pushed the Save button out of the settings window.
- With autostart on, every start reported that the autostart entry had been changed.
- After a change of the currency the cost charts added both currencies into one number. Amounts are now kept apart; a
  month with two currencies has no forecast.
- Many texts stayed English in the German interface: tray menu, status lines, charts, analytics, diagnostics, tool tips.
- Some energy and cost values ignored the number format of the chosen language.
- Cut off in German: the button that unloads all models and several column headers. Horizontal scroll bars were unusable.
- Closing the window with "minimize to tray" switched off could end in an error instead of a clean exit.

### Known limits
- The VRAM estimate is a rough upper bound and is not shown for servers on other computers.
- The automated tests do not cover a model download from the real Ollama library, loading on a real NVIDIA card or the
  look of the Windows notifications.

## [1.2.0] - 2026-12-23

### Added
- **Bottlenecks and details** on the overview: what slows the GPU down (power limit, temperature), memory controller,
  PCIe traffic and link, fan, RAM of the Ollama processes, page file, read speed and free space of the model drive,
  ACPI board temperature.
- **Model activity of all programs**: busy or idle, generation speed and a lower bound of the request count, read from
  the slots of Ollama's local `llama-server` runner. Contents of requests are neither requested nor stored.
- **CPU share per model** in the model table, with a note when a model does not fit into VRAM.
- **Load test** with 1, 2 and 4 parallel requests and growing prompts. Only on an explicit click.
- **Long-term history**: hourly averages of all metrics for 90 days, shown for 24 hours, 7, 30 or 90 days, with CSV export.
- Diagnostic rules for memory bandwidth, power limit, temperature limit and committed memory, which were always "N".

### Fixed
- Generated tokens/s were divided by the total request time including loading and prompt processing. They now use the
  pure generation time. Speeds stored by earlier versions cannot be corrected and are dropped; durations are kept.
- Nearly every request counted as a cold start, because Ollama reports some milliseconds of load time for a loaded
  model too. A request now counts as cold from 0.5 s of load time.
- Failed requests counted as 0 tokens/s in the average speed.
- Temperature and seed of the benchmark had no effect, because Ollama does not know the option names that were sent.
- The first benchmark after a start overwrote all stored runs.
- Benchmarks were always marked "not comparable", because occupied VRAM counted as foreign load.
- The diagnostics table did not update after its first display.
- Every model that stayed loaded was reported as constantly reloading ("DG04.thrashing", confirmed), because each poll
  counted as a load. "Unused VRAM" was suspected for every loaded model without evidence and is now "N".
- Diagnostics listed the same backend twice, once always without samples, and counted its samples repeatedly.
- Diagnostics called a rule "not determinable" although it was evaluated; it now says that the condition is not met.
- The energy and cost charts for day, week and month had no height and were invisible.
- The model name in the analytics table was cut off; units were printed twice.
- Buttons with a translated tooltip kept their English caption in the German interface.

### Known limits
- The CPU core temperature needs a driver and is not available; many desktop boards report no ACPI temperature either.
- Speed and tokens per program still need a proxy.
- Not exercised on a real workstation yet: the new GPU values of a real NVIDIA card, the activity of a live Ollama
  runner and the load test against a live Ollama server.

### Changed
- Version set to 1.2.0. The README shows screenshots, taken with example data by `tools/screenshots`.

## [1.1.0] - 2026-12-23

### Added
- **Start/stop the Ollama server** from the Backends view, for an endpoint on this computer. The server is
  identified by its listening port, so a parallel instance on another port is not touched; stopping asks for
  confirmation (`src/LLM-Pilot.Core/Ollama/OllamaServerControl.cs`).
- **Idle cost**: GPU energy is split into computing, loaded but idle and no model loaded. Display only, no
  automatic unloading.
- **Energy and cost per request and model**, measured over exactly the time of each own request; the benchmark
  CSV has three additional columns.
- **Whole-PC consumption** from a metering plug via Home Assistant (optional, access token encrypted with DPAPI).
- **Overview tiles** for today, month, forecast, budget, idle cost and whole PC; optional off-peak rate.
- **Power limit measurement** at 60 to 100 % of the default limit; restores the original limit, also after a crash.

### Fixed
- Daily and session energy covered at most the last hour, because they were summed from the one-hour chart buffer.
- The energy history was only saved on a regular exit; it is now saved every five minutes and at Windows logoff.
- Monitoring did not start when the application was started minimized to the tray.
- Saving the settings did not apply every changed value to the running application.
- A price entered as "0,35" could be read as 35; both separators are accepted and implausible prices need a confirmation.
- Benchmark energy counted the same time window several times.
- ISO week keys used the calendar year ("2027-W53" on 2027-01-01); existing keys are repaired when loading.
- NVML error codes for "not supported" and "no permission" were wrong.

### Known limits
- Energy lost by the errors above cannot be reconstructed; older history values stay too low.
- Not exercised on a real workstation yet: starting/stopping a live Ollama server, NVML power limit changes and
  a live Home Assistant instance.

### Changed
- Version set to 1.1.0. Release artefacts are built and tested on a Windows runner (`.github/workflows/build.yml`).

## [1.0.0] - 2026-12-21

### Added
- **ST01 UI/UX consolidation**: shared presentation helpers in `src/LLM-Pilot.Core/Formatting/Format.cs`
  (one place for number formats, units, currency and culture), a single navigation source for the
  section titles, and the previously dead resource keys are now used; DE/EN strings completed
  (`src/LLM-Pilot/Strings.cs`).
- **ST02 resource efficiency**: `src/LLM-Pilot.Core/Metrics/PollingCadence.cs` decides the UI and
  background cadence as a pure function of the window state, so a hidden/minimized window polls less;
  persisted histories are bounded by the configured retention settings.
- **Configuration compatibility**: `AppConfig` and `BackendEndpointConfig` capture unknown JSON members
  (`JsonExtensionData`) and write them back unchanged, so saving never discards data stored by a newer
  version and a downgrade still reads the file it understands (`tests/LLM-Pilot.Tests/ConfigMigrationTests.cs`).
- **Regression tests**: `FormatTests`, `NavigationNamingTests`, `RetentionAndCadenceTests`,
  `SingleInstanceConfigGuardTests`, `InstallerScriptTests` (pins the single `[Run]` launch entry).
- **Documentation**: `docs/ST01-UIUX-CONSOLIDATION.md`, `docs/PROMPT-v1.0.0.md`, new sections in
  `docs/ANALYSIS.md`, `docs/DATA-SOURCES.md`, `docs/PERFORMANCE.md`.

### Fixed
- **Autostart option was permanently disabled on a first install**: the settings dialog gated the
  checkbox on `AutoStart.IsEnabled()`; it is now gated on `AutoStart.IsAvailable()`.

### Changed
- Version set to 1.0.0 in `src/LLM-Pilot/LLM-Pilot.csproj:15`, `src/LLM-Pilot.Core/LLM-Pilot.Core.csproj:10`,
  `installer/LLM-Pilot.iss:16`, `build.cmd` and the README version line. ROADMAP: DG04/DG05 wired into the
  UI, ST01/ST02/ST03/ST04 marked done with their evidence.

### Release
- Artefacts rebuilt from this tree and named as in v0.9.x: `artifacts/LLM-PILOT-1.0.0-portable-win-x64.zip`
  (395,794 bytes) and `artifacts/LLM-PILOT-1.0.0-setup.exe` (2,396,961 bytes, Inno Setup 6).
- Upgrade preservation proven at runtime: three real setup runs over an existing `%APPDATA%\LLM-Pilot\config.json`
  left the file byte-identical (SHA256 `BB2BA01B…89110EA2`), so backends, energy price, currency, language,
  theme and overview slots survive an upgrade (see `docs/ANALYSIS.md` section 22 point 7).
- Autostart `HKCU\…\Run\"LLM-Pilot"` verified at runtime (value, target, exactly one process, config intact,
  self-repair). A real logoff/logon cycle is not executable in this environment and stays open
  (`docs/ANALYSIS.md` section 22 point 8, `docs/DATA-SOURCES.md` section 20 point 2).
- Verification: `dotnet build LLM-Pilot.sln -c Release` without errors; `dotnet test` 261 passed, 0 failed,
  0 skipped.

## [0.9.2] - 2026-12-22

### Fixed
- **Setup started LLM-PILOT several times in a row during installation**: the `[Run]` section of
  `installer/LLM-Pilot.iss` contained two additional entries without `Flags`/`Tasks`, so Inno Setup
  launched the application once per line in every installation and the user had to close it repeatedly
  before the installer finished. There is now exactly one launch entry, gated by the "Start LLM-PILOT
  now" (`launch_now`) task and `skipifsilent`.

### Changed
- Version set to 0.9.2 in `src/LLM-Pilot/LLM-Pilot.csproj`, `src/LLM-Pilot.Core/LLM-Pilot.Core.csproj`,
  `installer/LLM-Pilot.iss`, `build.cmd` and the README version line.

## [0.9.1] - 2026-12-22

### Fixed
- **Energy and cost figures were always 0.0000 €**: `EnergyMonitor.TotalWh` divided the result of
  `IntegrateWh` (which already returns watt-hours) by 3600 a second time, so every energy figure was
  3600x too small and the derived cost rounded to 0.0000. The redundant division is removed
  (`src/LLM-Pilot.Core/Metrics/EnergyMonitor.cs`).
- **Startup crash on the Diagnostics view**: `src/LLM-Pilot/MainWindow.xaml` referenced the undefined
  resource `CardHeaderStyle` in the Diagnostics header; it now uses the defined `SectionTitleStyle`
  (commit a3bef7d).

### Changed
- Version set to 0.9.1 in `src/LLM-Pilot/LLM-Pilot.csproj`, `src/LLM-Pilot.Core/LLM-Pilot.Core.csproj`,
  `installer/LLM-Pilot.iss`, `build.cmd` and the README version line.

## [0.9.0] - 2026-12-22

### Added
- **DG01 – "Diagnostics" navigation section** with a compact aggregate summary on the Overview
  (finding count only, no duplicated detail values); the section is visible only because at least one rule
  actually produces a finding.
- **DG02 – GPU bottleneck rules** `DG02.compute`, `DG02.vram`, `DG02.thermal` (confirmed) plus
  `DG02.memory` as a documented **N** (memory-controller utilisation has no time series) and throttling
  reasons as **N** (HW04 not implemented).
- **DG03 – system resource rules** `DG03.ram` (confirmed); paging, PCIe (HW05) and process memory (HW06)
  are **N** with evidence instead of `0`.
- **DG04 – model lifecycle diagnostics** on the new `ModelLifecycleHistory` (RT01 basis): `DG04.thrashing`
  (confirmed, polling-limited) and `DG04.unused.vram` (presumed).
- **DG05 – backend health** on the new `BackendAvailabilityHistory` (RT02 basis, exposed via
  `BackendMonitor.Availability`): `DG05.backend.availability` (confirmed) and `DG05.backend.latency`
  (presumed), always evaluated per backend, never pooled across backends.
- **DG04/DG05 wired into the Diagnostics view**: `BackendDiagnosticScope` evaluates the runtime rules
  per backend (`ModelLifecycleHistory` for the polled backend, `BackendMonitor.Availability` for every
  configured backend id); findings are grouped by backend and never pooled across backends, and a backend
  whose sample count is below the documented minimum stays **N**.
- **DG06 – historical diagnostics**: `DiagnosticHistoryStore` (`%APPDATA%\LLM-Pilot\diagnostic-history.json`,
  retention 30 days / 2000 transitions, restart-safe, corrupt file preserved and started empty),
  `DiagnosticHistoryRecorder`, `DiagnosticCsvExporter`.
- Configuration: `AppConfig.Diagnostic*` thresholds, window lengths, minimum sample counts and retention
  (`AppConfig.cs:130-168`), clamped on load so a hand-edited config cannot create nonsensical rules.
- Tests: `DiagnosticsRuleEngineTests`, `RuntimeDiagnosticsTests`, `DiagnosticHistoryTests`,
  `BackendAnalyticsTests` (per-backend throughput/TTFT/outcome rates).

### Changed
- Version set to 0.9.0 in `src/LLM-Pilot/LLM-Pilot.csproj`, `src/LLM-Pilot.Core/LLM-Pilot.Core.csproj`,
  `installer/LLM-Pilot.iss` and the README version line (release v0.9.0).
- `docs/DATA-SOURCES.md` §12 (diagnostic sources, rule formulas, thresholds, limits) and
  `docs/ANALYSIS.md` §19–§20 (baseline, dependency table HW04/HW05/HW06/RT01/RT02, rule documentation).

### Known limits
- Throttling reasons (HW04), PCIe (HW05), process memory (HW06) and page-file utilisation are **N** -
  the signals are not collected, so no diagnosis is claimed for them.
- A model unload between two `/api/ps` polls is invisible (`ModelLifecycleHistory.PollingLimitation`).

## [0.8.0] - 2026-12-21

### Added
- **MB01 – Backend abstraction:** `IBackendClient` (reachability, installed models, loaded models, generate,
  stream, unload) with `BackendKinds`/`BackendFactory` and `BackendErrorKind`/`BackendErrors`. The existing
  `OllamaClient` is now the Ollama implementation behind that interface; only `"ollama"` resolves, every other
  backend kind raises `BackendNotSupportedException` instead of silently falling back to Ollama. Errors stay
  per-backend: an unreachable backend is not reported as an error of another one.
- **MB03 – Multi-backend UI:** the Ollama-only view becomes "Backends". `AppConfig.BackendEndpointConfig` holds a
  configurable endpoint list (add / change / delete, active backend per view) in the Settings window; the status
  card names backend type and endpoint as the source of every value, so the origin of each figure is unambiguous.
  Hardware telemetry (NVML/`NvmlGpuBackend`, `CpuRamTelemetry`) is still collected once globally and is never
  duplicated per backend; a backend has no influence on GPU measurement.
- **Migration:** `ConfigStore.MigrateBackends` converts the existing `OllamaEndpoint` (`http://127.0.0.1:11434`
  default) into the backend list on first start. It is idempotent, keeps all other settings (energy prices,
  retention, overview slots, theme, language) and ignores unknown fields without throwing, so an existing v0.7.0
  config file never becomes invalid. `AppConfig.OllamaEndpoint` keeps working.
- **Analytics provenance:** `InferenceTracker`, `InferenceSampleStore`, `PerformanceStats` and `BenchmarkRunner`
  attribute inference and benchmark values to their backend; samples from different backends are never merged into
  one sample set (`PerformanceStats.ByBackend`), and benchmark comparisons across backends are labelled where the
  conditions are not documented to be identical. Fields a backend does not supply (for example
  `prompt_eval_cached_count`, `context_length`) stay **N**.
- **MB02 – LM Studio [EVAL]:** documented in `docs/ANALYSIS.md` §15. No LM Studio server is installed or reachable
  on this machine, therefore the evaluation is marked **not verifiable**; no value is guessed from documentation
  and the backend stays functionally disabled (no navigation entry, no empty area).
- **MB04 – llama.cpp server [EVAL]:** documented in `docs/ANALYSIS.md` §17 and `docs/DATA-SOURCES.md` §11. A
  `llama-server.exe` is running on this machine, but only as Ollama's internal runner (`--offline`, port 51502),
  so it is not an independent data source. Verified endpoints: `/health`, `/v1/models`, `/props`, `/slots`,
  `POST /completion`; `/metrics`, `/api/tags`, `/api/version`, `/v1/chat/completions` are not available. Decision:
  **not scheduled** for this version.
- **Tests:** `BackendAbstractionTests`, `BackendAnalyticsTests`, `BackendConfigMigrationTests` cover the fake
  backend (unreachable, error, unexpected payload), migration of a v0.7.0 config without data loss, per-value
  backend labelling, avoidance of mixed samples across backends and unknown backend kinds -> **N**.

### Changed
- Version raised to 0.8.0 in `src/LLM-Pilot/LLM-Pilot.csproj`, `src/LLM-Pilot.Core/LLM-Pilot.Core.csproj` and
  `installer/LLM-Pilot.iss`; README version line and backend badge updated.
- `docs/DATA-SOURCES.md` §11 documents backend sources, the Ollama <-> LM Studio <-> llama.cpp field mapping,
  formulas and limits; unsupported fields are listed as **N** with proof.

### Fixed
- **EC05 – Strompreis war fix auf 0.35:** `SettingsWindow.Save_Click` hat den Preis nur validiert, aber nie in die
  Konfiguration zurückgeschrieben (`_working.PowerPricePerKwh` wurde nie gesetzt). Jeder Eingabewert wurde damit
  verworfen und der Standardwert `0.35` aus `AppConfig` blieb dauerhaft stehen. Der Preis wird jetzt übernommen;
  die Eingabe wird tolerant gegen das aktuelle Kulturformat (`0,35` und `0.35`) geparst.
- **EC05 – Hochrechnung/energiehistorie:** `MainWindow.RecordEnergyHistory` übergab ein bereits Differenz gebildetes
  Delta an `EnergyHistoryRecorder.Record`, das die Differenz selbst aus dem kumulierten Wert berechnet
  (`delta = v - _lastWh`). Die doppelte Subtraktion machte die persistierte Energie zu einer Differenz von
  Differenzen (meist `<= 0`), also wurde nichts aufgezeichnet und die Kostenhochrechnung blieb leer. Übergeben wird
  jetzt der kumulative `SessionWh`-Wert des Monitors.

### Known limits
- Ollama remains the only fully supported reference backend. Backend-specific semantics are not smoothed into a
  "average" value; incompatible fields stay separate or **N**.
- Third-party client traffic stays **N** (no traffic interception). GPU performance is never reported as system
  performance.
- No second real backend was available for manual acceptance on this machine; the multi-backend UI and a second
  backend's own status/model list still need operator acceptance.

### Open points (carried over)
- MB02: LM Studio field mapping stays **N** until a server is live-probed.
- MB04: llama.cpp as its own backend is not scheduled; re-evaluate only with a user-started server on a stable
  port with `--metrics`. Streaming, unload, multi-model and auth are not verified.
- MB03: aggregation across backends into one combined view stays open until a second real backend exists.
- Backend credentials beyond the existing config measure (no secret store); no cloud/remote backend hosting.

## [0.7.0] - 2026-12-21

### Added
- **"Analytics" navigation area (IA01):** the self-triggered inference view moved out of the Overview into its
  own navigation section (order: Overview -> Energy & Costs -> Analytics); the Overview keeps only compact
  KPIs, so no inference figure is shown twice. Third-party client requests remain **N**.
- **Inference outcomes (IA04):** `done_reason` is mapped in `OllamaGenerateResult` and translated by
  `InferenceOutcome` into four states - normal finish (`stop`), length limit (`length`), abort (`abort`) and
  error. Unknown or missing values are `n/a`, never "normal"; truncation rate and error rate are reported per
  model with sample size (n) and reference period.
- **Time to first token (IA06):** own test requests are issued with `stream: true`; TTFT is measured from the
  first delivered chunk and kept separate from load duration and total duration. Non-streaming calls have no
  TTFT and show `n/a`.
- **Performance statistics (IA05):** own request samples are persisted under `%APPDATA%\LLM-Pilot`
  (`InferenceSampleStore`); `PerformanceStats` computes p50/p95 for request duration and generation tokens/s,
  separates the cold from the warm phase (`load_duration`/residence) and always shows the sample size and the
  bounded retention. No mean without a spread figure, no mixing of cold and warm.
- **Context utilisation (IA03):** `ContextUsage` derives the used context length from the `context[]` array of
  own requests and the window from `context_length` of `/api/ps`; the utilisation fraction is computed only
  when both bases exist, otherwise `n/a`. The configured context window is shown in its own column and is
  never presented as actually used context.
- **Model benchmarking (IA07):** `BenchmarkRunner` runs a fixed, deterministic prompt set with fixed request
  parameters (temperature 0.0, seed 1234, num_ctx 2048, fixed request count, one discarded warmup request per
  prompt, rotating order per model). Comparison shows tokens/s, TTFT, p50/p95, tokens/s per GiB free VRAM and
  energy/cost from the existing energy history; models that did not run under the same conditions are flagged
  "nicht vergleichbar". Results are persisted and exported as UTF-8 CSV (`BenchmarkCsvExporter`). A benchmark
  run only happens on the explicit button - never at start-up, on a timer or in the background.
- Version metadata set to 0.7.0 in `src\LLM-Pilot\LLM-Pilot.csproj`,
  `src\LLM-Pilot.Core\LLM-Pilot.Core.csproj` and `installer\LLM-Pilot.iss`.

### Evaluated (no feature promised)
- **IA02 - prompt cache efficiency** (`docs/DATA-SOURCES.md` §8.2, `docs/ANALYSIS.md`): verified against the
  live server (Ollama 0.40.21). `prompt_eval_cached_count` is the per-request share of prompt tokens reused
  from the runner's KV cache (always <= `prompt_eval_count`, drops back to 0 when the cache is evicted); it is
  **not** a cumulative counter. Only the reported raw value per request is shown - an aggregated cache hit
  rate stays **N** until the provider documents the field.
- **IA03 - basis decision for context utilisation** (`docs/ANALYSIS.md`): the only source for actually used
  context is the `context[]` array of own generate responses (`/api/chat` returns none). `context_length` is
  configuration, not usage, and is kept in a separate column.

### Limits kept
- Third-party inference metrics stay **N**; no traffic interception.
- TTFT includes queueing + network + prompt evaluation, not load duration; it is not a server-side measurement.
- Benchmark energy/cost comparison is valid only over a documented, comparable time window and without foreign
  GPU load; that caveat is shown, not a claim of equal conditions.

## [0.6.0] - 2026-12-20

### Added
- **"Energy & Costs" navigation area (EC01):** the detailed energy block moved out of the Overview;
  the Overview keeps only the two compact KPIs (today Wh / today cost), so no energy figure is shown
  twice.
- **Persistent energy history (EC03):** `energy-history.json` under `%APPDATA%\LLM-Pilot`
  (`EnergyHistoryStore`/`EnergyHistoryRecorder`) survives restarts; day/week/month buckets are keyed by
  period, retention is bounded, and unobserved periods stay absent - they are never zero-filled and never
  interpolated.
- **Price-robust cost calculation (EC04):** the configured price and currency are stored with every
  recorded energy entry (`EnergyCostAggregator`), so historical cost stays correct after a price change;
  currencies are aggregated separately and never converted.
- **Efficiency figures (EC05):** `EnergyEfficiencyCalculator` computes Wh per measurable request, Wh per
  1 000 generated tokens, tokens per kWh and cost per 1 000 / 1 M tokens; every GPU-derived figure is
  labelled **GPU only** and concurrent foreign GPU load is shown as a caveat. Figures without a positive
  basis stay `n/a`, never `0`.
- **Energy analytics and CSV export (EC06):** day/week/month consumption and cost charts
  (`EnergyAnalysis.Series`, `LineChart.SetGaps` draws dashed markers for unobserved periods) and a CSV
  export of the persisted history (`EnergyCsvExporter`, UTF-8 with BOM, semicolon or comma separator,
  units in the header, gaps are not exported as rows).
- Version metadata set to 0.6.0 in `src\LLM-Pilot\LLM-Pilot.csproj`,
  `src\LLM-Pilot.Core\LLM-Pilot.Core.csproj` and `installer\LLM-Pilot.iss`.

### Evaluated (no feature promised)
- **EC02 - energy measurement accuracy** (`docs/PERFORMANCE.md` §10): the reported "0,005 Wh after a few
  minutes at ~83 W average" finding traces to the gap-skipping rule at the sampling interval; the rule was
  tightened (`MaxGapSeconds`/`MaxGapToleranceSeconds`). Left-sum integration is kept;
  `nvmlDeviceGetTotalEnergyConsumption()` is deliberately not used (driver-dependent monotonic counter with
  resets). Missing samples stay `n/a`.
- **EC07 - total system power** (`docs/PERFORMANCE.md` §11): a true total-system measurement is **not**
  available without a mandatory extra driver or monitoring framework (RAPL needs MSR access,
  LibreHardwareMonitorLib installs its own driver; WMI exposes no watt values on this host). The UI keeps
  stating "GPU only"; energy and cost figures are a lower bound.

### Changed
- `docs/DATA-SOURCES.md`: sources S8 (persistent history file) and S9 (user price/currency) added, v0.6.0
  formulas for cost and efficiency documented, §6.6 lists the binding limits (missing values = `n/a`, no
  interpolation, GPU power never called system power, no currency conversion).
- `ROADMAP.md`: EC01-EC07 marked as done for v0.6.0; open points carried over extended (total system
  power, idle-vs-load split, per-process energy attribution).
- README version line updated to v0.6.0.

### Verified
- `dotnet build LLM-Pilot.sln -c Release`: exit 0, no errors.
- `dotnet test`: 78/78 passed, 0 failed.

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

## [1.7.0] - 2027-01-01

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
