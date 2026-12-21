# LLM-PILOT – Reference Analysis

Status: analysis performed on the development host (Windows 11 x64, Intel Core i9-13900K,
64 GB RAM, NVIDIA GeForce RTX 5090 32 GB, Ollama 0.40.21).
All statements below were verified against the local machine or the live Ollama instance
unless explicitly marked **assumption**.

---

## 1. Lüfter-Pilot – licence and reuse decision

### 1.1 Licence evidence

| Item | Value |
|---|---|
| `C:\tools\src\LuefterPilot\LICENSE` | Apache License, Version 2.0 (full text, 202 lines) |
| `C:\tools\src\LuefterPilot\NOTICE` | "LüfterPilot, Copyright 2026 Robert Backhaus" + upstream URL `https://github.com/robertbackhaus-a11y/LuefterPilot` |
| Project version | `0.8.0` (`LuefterPilot.csproj`) |
| Target frameworks | `net8.0-windows` (WPF + WinForms), `net8.0` (Core) |
| Third-party dependency | `LibreHardwareMonitorLib 0.9.6` (NuGet) |

Apache-2.0 permits reuse in a closed-source product provided the conditions of §4 are met:
(a) copy of the licence, (b) prominent notice on modified files, (c) retention of copyright /
patent / trademark / attribution notices, (d) inclusion of the NOTICE attribution text.

### 1.2 Reuse decision per candidate

| Candidate (path under `C:\tools\src\LuefterPilot\`) | Licence | Decision | Reason |
|---|---|---|---|
| `src\LuefterPilot\TrayIcon.cs` (WinForms `NotifyIcon`) | Apache-2.0 | **Adapt & reuse** | Tray behaviour (left click = compact window, double click = dashboard, right click = context menu, exit) is exactly the required F01 concept; WinForms `NotifyIcon` works fine from a WPF app (`UseWindowsForms=true`). |
| `src\LuefterPilot\AutoStart.cs` | Apache-2.0 | **Adapt & reuse** | Already implements both a `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` entry and Startup-folder shortcuts, plus de-duplication of double autostart paths (F01). |
| `src\LuefterPilot.Core\Config\ConfigStore.cs` | Apache-2.0 | **Adapt & reuse (pattern)** | `System.Text.Json` round-trip with JSON persistence is the required F09 mechanism; fields differ, so only the load/save/atomic-write pattern is reused. |
| `src\LuefterPilot.Core\History\SensorHistory.cs` | Apache-2.0 | **Adapt & reuse (pattern)** | Ring-buffer style sample history with `null` = "no value" is the right model for bounded chart buffers (F08) and satisfies "no unbounded growth". |
| `src\LuefterPilot.Core\Engine\EngineHost.cs` | Apache-2.0 | **Not reused** | Fan-control engine (curves, safety limits, process launching). Domain-specific, not applicable to monitoring; would add an unnecessary abstraction layer. |
| `src\LuefterPilot\Overview\OverviewSlots.cs` | Apache-2.0 | **Pattern reference only** | Slot concept for configurable tray/dashboard tiles is a good idea for F01 ("tray content selectable"), re-implemented for LLM metrics. |
| `src\LuefterPilot\src\LuefterPilot\app.manifest` | Apache-2.0 | **Adapt & reuse** | Manifest with `requestedExecutionLevel` / DPI awareness; rename `assemblyIdentity` to `LLM-Pilot.app`. |
| `build.cmd`, `install.ps1`, `release.cmd`, `scripts\release.ps1` | Apache-2.0 | **Adapt & reuse (scripts)** | Working `dotnet publish` / Inno Setup / zip release pipeline; paths and product name must be adapted. |
| `src\LuefterPilot.Core\Hardware\IHardwareBackend.cs` | Apache-2.0 | **Pattern reference** | Clean backend abstraction; LLM-PILOT needs a much smaller interface (GPU + CPU/RAM only). |
| `src\LuefterPilot.Core\Hardware\LhmBackend.cs` | Apache-2.0 (uses GPL/MPL-adjacent LibreHardwareMonitorLib) | **Not reused in v0.1** – see §5 | Adds an external native dependency and licence review effort; `System.Management` covers CPU/RAM without it. |
| `Controls\HistoryChart.cs`, `Controls\CurveEditor.cs` | Apache-2.0 | **Not reused** | Custom chart control is bound to fan curves; a lean charting library (ScottPlot) is preferred for F08. |

**Obligations for every reused file:** keep the Apache-2.0 header/attribution, add a "changed by
LLM-PILOT" notice in modified files, ship `LICENSE` + `NOTICE` in the LLM-PILOT repository and
list the attribution in `NOTICE`.

---

## 2. ollama-top – licence and data sources

| Item | Value |
|---|---|
| Repository | `https://github.com/glueck-it/ollama-top` (verified via GitHub API) |
| Description | "The htop & nvtop for Ollama, Local LLMs, GPUs, Databases and Batch Pipelines (Zero Dependencies)" |
| Primary language | PowerShell (`ollama-top.ps1`), plus `ollama-top.sh` (Bash) |
| Licence | **MIT** – `Copyright (c) 2026 Frank Glück (Glück IT) — https://dozent.net` |
| Author / homepage | Frank Glück (Glück IT), `https://dozent.net` |
| Files | `ollama-top.ps1`, `ollama-top.sh`, `install.ps1`, `install.sh`, `LICENSE`, `README.md`, `CHANGELOG.md` |

**Decision:** ollama-top is used **only as a functional reference for metric derivation**, not as
code. MIT would legally allow copying, but the implementation is Bash/PowerShell and terminal
rendering – nothing can be reused in a native WPF application. If any snippet is later taken
verbatim, the MIT copyright line must be reproduced in `NOTICE`.

Observed metric-derivation approach in `ollama-top.ps1`:

- Polls `http://127.0.0.1:<port>/api/ps` (`Invoke-RestMethod`, 1 s timeout) for loaded models.
- Locates `nvidia-smi.exe` by searching well-known paths
  (`C:\Windows\System32\nvidia-smi.exe`, `C:\Program Files\NVIDIA Corporation\NVSMI\`,
  `C:\Windows\System32\DriverStore\FileRepository\...`) and spawns it per refresh –
  **exactly the pattern LLM-PILOT must avoid** (requirement: no permanent external processes).
- Computes prompt/generation speed as "Tok/s" from its own measurement windows
  (`PromptSpeed`, `GenSpeed` with min/max/avg/median statistics) – i.e. derived from timings of
  requests it observes/issues itself, not from an Ollama "active requests" API.
- Classifies peers by port number into service names and by IP range into
  "Localhost IPC (loopback) / Local LAN / Remote WAN".

---

## 3. Ollama API – verified against the live instance

Endpoint `http://127.0.0.1:11434`, server version **0.40.21** (from `/api/version`).
All requests below were actually executed on this machine.

| Endpoint | Method | Result | Response fields observed |
|---|---|---|---|
| `/api/version` | GET | **200** | `version` = `"0.40.21"` |
| `/api/tags` | GET | **200** | `models[]`: `name`, `model`, `modified_at`, `size`, `digest`, `details{parent_model, format, family, families[], parameter_size, quantization_level, context_length, embedding_length, runner}`, `capabilities[]` (`completion`, `vision`, `tools`, `thinking`) |
| `/api/ps` | GET | **200** | `models[]`: `name`, `model`, `size`, `digest`, `details{parent_model, format, family, families[], parameter_size, quantization_level}`, `expires_at`, `size_vram`, `context_length`, `runner` |
| `/api/show` | POST `{"model":...}` | **200** | top level: `thinking{values[],default}`, `license`, `parameters`, `template`, `renderer`, `parser`, `template_source`, `details{...}`, `model_info{...}`, `projector_info{...}`, `capabilities[]`, `modified_at`, `requires` |
| `/api/generate` | POST (stream) | **200** | NDJSON lines: `model`, `created_at`, `response`, `thinking`, `done`; final line additionally `done_reason`, `context[]`, `total_duration`, `load_duration`, `prompt_eval_count`, `prompt_eval_cached_count`, `prompt_eval_duration`, `eval_count`, `eval_duration` |
| `/api/chat` | POST (stream) | **200** | NDJSON lines: `model`, `created_at`, `message{role,content,thinking}`, `done`; final line `done_reason`, `total_duration`, `load_duration`, `prompt_eval_count`, `prompt_eval_cached_count`, `prompt_eval_duration`, `eval_count`, `eval_duration` (no `context` array) |
| `/api/embed` | POST | **501 Not Implemented** | not available for this model/server configuration – do not rely on it |
| `/api/emojis` | GET | 404 | does not exist |
| `/api/unknown` | GET | 404 | does not exist |
| `/api/blobs/<hash>` | GET | 405 Method Not Allowed | route exists, method not allowed |

Verified live example values (evidence that the fields are real, not assumed):

- `/api/tags` returned 3986 bytes, e.g. `nemotron-3.5-bolt:latest` (size 24 750 264 767,
  `quantization_level` `IQ2_XXS`, `parameter_size` `74.0B`, `context_length` 262144),
  `muse-glimmer:30b-q4_K_M` (18 157 010 252 bytes, `Q4_K_M`, 131072), `qwen4:35b-a3b-q4_K_M`.
- `/api/ps` returned one loaded model `qwen4:35b-a3b-q4_K_M`, `size` = `size_vram` =
  22 271 922 010 bytes, `context_length` 65536, `expires_at` set, `runner` `llamacpp`.
- `/api/generate` with `num_predict=8` returned `load_duration` 15 990 691 400 ns, `eval_count` 8,
  `eval_duration` 99 673 000 ns, `prompt_eval_count` 24, `prompt_eval_cached_count` 0.
- `/api/chat` with the same prompt returned `prompt_eval_cached_count` 20 – prompt caching is
  observable, which is useful for inference analytics.

### 3.1 Consequences for the requirements

- **Model unload (F04):** Ollama exposes no dedicated "unload" REST route. The documented
  mechanism is `POST /api/generate` (or `/api/chat`) with `"keep_alive": 0`, which unloads the
  model immediately after the request. `keep_alive` on a request is also how a model is loaded on
  demand. **No Ollama process may be killed** – requirement honoured.
- **Active inferences (F05):** there is **no** endpoint listing in-flight requests. Active
  inference count can only be derived (own requests + TCP connection observation, §6).
- **GPU/CPU offload split (F03):** `/api/ps` gives `size_vram` and total `size`; the CPU-resident
  part is `size - size_vram` (computed). There is no explicit per-layer offload field in 0.40.21.

---

## 4. NVIDIA telemetry – NVML vs. nvidia-smi

Verified: `C:\Windows\System32\nvml.dll` exists, file version `8.17.16.2147`,
product "NVIDIA Management Library 621.47" (driver 621.47 branch).

**Decision: P/Invoke directly against `nvml.dll`.**

| Criterion | P/Invoke nvml.dll | Spawning `nvidia-smi` |
|---|---|---|
| CPU cost per refresh | one in-process call | full process start (~50–150 ms) + PowerShell/CLI parse |
| Requirement "no permanent external processes" | satisfied | violated |
| Multi-GPU | `nvmlDeviceGetCount_v2` + per-index handles | CSV parsing of all rows |
| Failure mode | `NVML_ERROR_*` return codes → "not available" | missing exe / driver errors |

Functions planned: `nvmlInit_v2`, `nvmlShutdown`, `nvmlDeviceGetCount_v2`,
`nvmlDeviceGetHandleByIndex_v2`, `nvmlDeviceGetName`, `nvmlDeviceGetUtilizationRates`,
`nvmlDeviceGetMemoryInfo`, `nvmlDeviceGetTemperature`, `nvmlDeviceGetPowerUsage`,
`nvmlDeviceGetEnforcedPowerLimit`, `nvmlDeviceGetClockInfo`,
`nvmlDeviceGetComputeRunningProcesses_v3`. Library is loaded lazily with
`NativeLibrary.TryLoad("nvml.dll")`; on failure the GPU section reports "unavailable"
instead of fabricating values.

---

## 5. CPU / RAM source

**Decision for v0.1: `System.Management` (WMI) + `System.Runtime.InteropServices` counters.**

- CPU utilisation: `Win32_Processor.LoadPercentage` via WMI, or a `PerformanceCounter`
  (`\Processor(_Total)\% Processor Time`) sampled on a timer. Both are in-box on Windows 11,
  no extra licence, no native dependency.
- RAM: `Win32_OperatingSystem` (`FreePhysicalMemory`, `TotalVisibleMemorySize`) or
  `Microsoft.VisualBasic.Information`-free GC/`GlobalMemoryStatusEx` P/Invoke.
- LibreHardwareMonitorLib (used by Lüfter-Pilot 0.9.6) is **not** taken for v0.1: it is a
  third-party native/hardware library whose licence and driver-level access need a separate
  review, it increases memory footprint (requirement: < 100 MB working set) and it is not needed
  for CPU/RAM. It remains a possible later addition if per-core / package power data are wanted.

---

## 6. Client / connection detection (F06)

Verified on this machine: `Get-NetTCPConnection -RemotePort 11434` returned 11 entries, all
`127.0.0.1 -> 127.0.0.1:11434`, state `TimeWait`, `OwningProcess` = 0 (already closed sockets).

Findings:

- Established loopback connections to Ollama **can** be enumerated
  (`IPGlobalProperties.GetActiveTcpConnections()` / `Get-NetTCPConnection`).
- For loopback sockets Windows frequently reports `OwningProcess = 0` for sockets that are not
  held by the current session/user or already in `TimeWait`, so **process attribution to a
  specific application (REAPER-AI, OpenWebUI, VIPER-AI) is not reliably possible**.
- **Decision:** report connection count, state and local/remote classification only; show process
  name/PID **only when `OwningProcess` is a real PID that can be resolved**. No speculative
  mapping to product names. This limitation is documented in the UI.

---

## 7. Metric inventory F02–F07

Legend: **D** = directly available from a source, **C** = computed by LLM-PILOT, **N** = not available.

### F02 Hardware

| Metric | Status | Source |
|---|---|---|
| GPU name | D | `nvmlDeviceGetName` |
| GPU utilisation % | D | `nvmlDeviceGetUtilizationRates` |
| VRAM total / used / free | D (used/total), C (free = total-used) | `nvmlDeviceGetMemoryInfo` |
| GPU temperature | D | `nvmlDeviceGetTemperature` |
| GPU power draw | D | `nvmlDeviceGetPowerUsage` (µW → W) |
| GPU power limit | D | `nvmlDeviceGetEnforcedPowerLimit` |
| GPU core clock | D | `nvmlDeviceGetClockInfo(NVML_CLOCK_GRAPHICS)` |
| GPU memory clock | D | `nvmlDeviceGetClockInfo(NVML_CLOCK_MEM)` |
| CPU utilisation | D | WMI `Win32_Processor.LoadPercentage` / PerformanceCounter |
| RAM used / total / free | D (total/free), C (used, %) | `GlobalMemoryStatusEx` / WMI |
| GPU processes + memory | D (PID + used GPU memory), C/N (process name only if PID resolvable) | `nvmlDeviceGetComputeRunningProcesses_v3` + process table |

### F03 Ollama monitoring

| Metric | Status | Source |
|---|---|---|
| Reachability / up-down | C | HTTP probe of configured endpoint |
| Ollama version | D | `/api/version` |
| Installed models | D | `/api/tags` |
| Loaded models | D | `/api/ps` |
| Model size | D | `/api/tags.size`, `/api/ps.size` |
| Architecture / family | D | `/api/tags.details.family`, `/api/show.model_info["<arch>.block_count"]` |
| Quantisation | D | `details.quantization_level` |
| Context length | D | `/api/ps.context_length`, `/api/tags.details.context_length`, `/api/show` |
| GPU vs. CPU offload | C | `size_vram` vs. `size` from `/api/ps` |
| VRAM per model | D | `/api/ps.size_vram` |
| Keep-alive / expiry | D | `/api/ps.expires_at` |
| Active inference requests | **N** (no API) → C approximation only | see F05 |

### F04 Model management

| Action | Status | Mechanism |
|---|---|---|
| List installed / loaded | D | `/api/tags`, `/api/ps` |
| Load a model on demand | D | `POST /api/generate` with `keep_alive` (verified route) |
| Unload one model | D | `POST /api/generate` with `"keep_alive": 0` and empty prompt – supported interface, no process kill |
| Unload all | D | repeated unload per loaded model |
| Freed VRAM | C | difference of `sum(/api/ps.size_vram)` before/after, cross-checked with NVML |

### F05 Inference monitoring

| Metric | Status | Source |
|---|---|---|
| Generation tokens/s | C | `eval_count / eval_duration` of **self-issued** requests |
| Prompt evaluation tokens/s | C | `prompt_eval_count / prompt_eval_duration` |
| Time to first token | C | measured locally around a streaming request |
| Model load time | C | `load_duration` |
| Inference duration | C | `total_duration` |
| Prompt / completion tokens | D | `prompt_eval_count`, `eval_count` |
| Active / completed requests | **N** for third-party clients; D for own requests | no Ollama endpoint exists |
| Context utilisation | C | `len(context)` from the final generate line vs. `context_length` |
| Prompt cache hits | D | `prompt_eval_cached_count` |

**Limitation (must be shown in the UI):** Ollama 0.40.21 exposes no endpoint for in-flight or
historical requests of other clients. LLM-PILOT can only report inference metrics for requests it
issued itself plus connection-level counts. No synthetic values will be presented as measurements.

### F06 Client / connections

| Metric | Status | Source |
|---|---|---|
| Active connections to Ollama | D | `IPGlobalProperties.GetActiveTcpConnections()` / `Get-NetTCPConnection` |
| Connection count | C | count of the above |
| Local vs. remote | D | loopback / RFC1918 classification |
| Process name + PID | **partially** – shown only when `OwningProcess` resolves to a live process | Windows TCP table |
| Mapping to REAPER-AI / OpenWebUI / VIPER-AI | **N** | not reliably derivable; explicitly not implemented |

### F07 Energy

| Metric | Status | Source |
|---|---|---|
| Instantaneous GPU power | D | NVML |
| Average / max GPU power | C | running statistics |
| Cumulative Wh / kWh (GPU) | C | ∫ power dt |
| Energy since start / per day | C | session statistics |
| Electricity price, cost | C (user input) | configuration |
| Tokens per kWh | C | own inference counters / energy |
| Energy per inference / per model | C | correlation of own requests with power samples |
| Whole-system power draw | **N** | no NVML/CPU package-power source in v0.1 (would need LibreHardwareMonitorLib / RAPL); GPU value is labelled as GPU-only |

---

## 8. Toolchain

Verified: `dotnet --list-sdks` → **11.0.101**; installed WindowsDesktop runtimes:
6.0.35, 8.0.34, **10.0.16**, 11.0.1. The requested **.NET 10 LTS** runtime is present, so
`net10.0-windows` is the target framework for LLM-PILOT (Lüfter-Pilot still targets net8.0).

## 9. Open risks

- NVML struct layouts must match the installed driver (621.47); verify against `nvidia-smi` output.
- `/api/embed` returned 501 here – do not depend on it.
- Loopback TCP ownership is often PID 0 – client attribution stays limited.

---

## 10. Energie- und Kostendaten v0.6.0 - Ausgangslage

Stand vor Umsetzung von EC01-EC07 (v0.6.0). Diese Sektion dokumentiert, welche Energiefelder und
Formatierungen heute existieren, wo sie in der Oberflaeche erscheinen und welche Grenzen gelten.
Es ist eine Bestandsaufnahme, keine Funktionsaenderung am Produktivcode.

### 10.1 Datenkette

`NVML PowerDrawWatts` -> `HardwareSnapshot.Gpus[0].PowerDrawWatts` ->
`MetricsHistory.Record()` -> `HistoryBuffer(MetricSeriesId.GpuPower, Unit "W", capacity 3600, maxAge 1 h)`
-> `EnergyMonitor` (Integration, Formatierung) -> `MainWindow.RenderEnergy()` ->
`EnergyText` / `EnergyDetailText` / `EnergyNoteText`.

Der einzige Puffer, aus dem Energie abgeleitet wird, ist `GpuPower`. Es gibt keinen zweiten
Energiezaehler, keine Persistenz und keine Rekonstruktion nach Neustart: alle Wh-Felder sind
rechenbar aus dem in-memory-Puffer und fallen mit dem Prozess weg.

### 10.2 Felder und Formatierungen (src/LLM-Pilot.Core/Metrics/EnergyMonitor.cs)

| Feld / Methode | Typ | Bedeutung / Formel | Leerverhalten |
|---|---|---|---|
| `CurrentWatts` | `double?` | letzter Sample im 120-s-Fenster des GpuPower-Puffers | `null` -> UI "n/a" |
| `EnergyWh(TimeSpan since)` | `double?` | `IntegrateWh(samples) / 3600` | `null` ohne Samples |
| `IntegrateWh(samples)` (static) | `double` | Links-Summe `sum(W * dt) / 3600`; `dt <= 0` und `dt > 60 s` werden uebersprungen; weniger als 2 Samples = 0 | keine Interpolation ueber Luecken |
| `SessionWh` | `double?` | Energie seit `_sessionStart` (`ResetSession()`) | `null` |
| `SinceStartWh` | `double?` | Energie seit Prozessstart (`_startedAt`) | `null` |
| `TodayWh` | `double?` | Energie seit lokaler Mitternacht (`StartOfToday`) | `null` |
| `AverageWatts(window)` | `double?` | Mittel der Samples im Chartfenster | `null` ohne Samples |
| `MaxWatts(window)` | `double?` | Maximum der Samples im Chartfenster | `null` ohne Samples |
| `PricePerKwh` | `double` | Setter clamped auf `>= 0`; live aus `AppConfig.PowerPricePerKwh` | - |
| `Currency` | `string` | Setter ignoriert leer/Whitespace; live aus `AppConfig.Currency` | - |
| `FormatTokensPerKwh(long?)` | `string` | `tokens / (SessionWh/1000)` als "0.0 tokens/kWh" | `"n/a"` wenn keine Tokens oder `SessionWh <= 0` |
| `FormatWhPerInference(long?, double?)` | `string` | `wh / requests` als "0.000 Wh/request" | `"n/a"` wenn `requests <= 0` oder `wh` null |
| `FormatEnergy(double?)` (static) | `string` | `< 1000` -> "0.000 Wh", sonst "0.0000 kWh" | `"n/a"` |
| `FormatCost(double?)` | `string` | `wh / 1000 * PricePerKwh` als "0.0000 <Currency>" | `"n/a"` |

Zusaetzliche Zaehler, die in die Kennzahlen einfließen: `InferenceTracker.TotalEvalCount`,
`TotalPromptEvalCount`, `CompletedCount`, `Completed` (max. 200 Eintraege,aelteste fallen heraus),
`ActiveCount`, `Summary()`. Gezaehlt werden ausschliesslich eigene `/api/generate`-Anfragen.

### 10.3 Anzeigeorte in der Oberflaeche

| Anzeigeort | Datei | Inhalt heute |
|---|---|---|
| `EnergyCard` (Grid.Row 7, Titel "Energy (GPU telemetry only)") | `src/LLM-Pilot/MainWindow.xaml` Zeilen 245-253 | Container; Sichtbarkeit ueber `SetView(bool)` (`MainWindow.xaml.cs` 435) |
| `EnergyText` | `MainWindow.xaml.cs` RenderEnergy 248-262 | "GPU power now X W · avg Y W · max Z W · session <FormatEnergy> = <FormatCost>" |
| `EnergyDetailText` | `MainWindow.xaml.cs` RenderEnergy 248-262 | "today … · since start … · price <PowerPricePerKwh> <Currency>/kWh · <FormatTokensPerKwh> · <FormatWhPerInference>" |
| `EnergyNoteText` | `MainWindow.xaml` 253 / `MainWindow.xaml.cs` RenderEnergy 248-262 | statischer Hinweis: nur GPU-Leistung, nicht Systemleistung, CPU/Anzeige ausgeschlossen |
| `KpiPower` (KpiTile "Power draw") | `src/LLM-Pilot/MainWindow.xaml` Zeile 88 | augenblickliche GPU-Leistung, kein Energiegehalt |
| `PriceBox` / `CurrencyBox` | `src/LLM-Pilot/SettingsWindow.xaml` Zeilen 123-125; `SettingsWindow.xaml.cs` 46, 67-68, 149, 180 | Preis pro kWh ("0.####"), Waehrung (EUR/USD/CHF/GBP/SEK, frei editierbar, Pflichtfeld) |
| Apply-Pfad Preis/Waehrung | `src/LLM-Pilot/MainWindow.xaml.cs` 478-500 | `_energy.PricePerKwh` / `_energy.Currency` werden live gesetzt |
| Reset | `MainWindow.xaml.cs` 284-289 (`ResetEnergy_Click`) | `EnergyMonitor.ResetSession()` + `InferenceTracker.Reset()` |
| Selftest | `src/LLM-Pilot/App.xaml.cs` 242 | schreibt Preis/Waehrung in `%TEMP%/llm-pilot-selftest.txt` |

Ueber `Strings.cs` (Schluessel "Energy (GPU telemetry only)", Zeile 31) wird der Kartentitel pro
UI-Sprache uebersetzt; die Textinhalte von `EnergyText` / `EnergyDetailText` sind Formatstrings im
Code (`MainWindow.xaml.cs` 255-262) und nicht uebersetzt.

### 10.4 Grenzen (verbindlich fuer EC01-EC07)

- **Nur GPU-Leistung.** Alle Wh-/Kostenwerte sind GPU board power; CPU, RAM, Display, Netzwerk und
  andere Geraete sind nicht enthalten. Nie als Systemleistung bezeichnen.
- **Links-Summenintegration.** `sum(W * dt)` ueberspringt `dt <= 0` und Luecken `> 60 s`; die
  uebersprungene Zeit zaehlt als 0 Wh, wird aber nicht als Messwert 0 gespeichert.
- **Keine Interpolation.** Nicht beobachtete Zeitraeume fehlen; es wird nie ein Wert erfunden.
- **Keine Persistenz.** Puffer ist in-memory (maxAge 1 h, capacity 3600, NaN wird verworfen);
  Neustart = Verlust von Session/Today/SinceStart.
- **`n/a` statt 0.** Fehlende Basis fuehrt zu "n/a", nicht zu "0".
- **Kosten haengen am aktuellen Preis.** `FormatCost` rechnet immer mit dem jeweils aktuellen
  `PricePerKwh`; eine Preisaenderung wirkt rueckwirkend auf die angezeigte Historie.
- **Nur eigene Anfragen.** Token-Kennzahlen basieren auf `InferenceTracker` (eigene Anfragen);
  fremde Clients sind ohne Proxy nicht messbar.

---

## 11. EC01 - Navigationsbereich "Energy & Costs" (umgesetzt)

Stand: Umsetzung EC01 in dieser Aufgabe. Geandert wurden src/LLM-Pilot/MainWindow.xaml,
src/LLM-Pilot/MainWindow.xaml.cs und src/LLM-Pilot/Strings.cs. Kein neues UI-Framework, keine
externe Plot-Bibliothek, kein leerer Navigationsbereich.

### 11.1 Vorgeben und Umsetzung

- Der bisherige Energieblock (EnergyCard, Grid.Row 7) ist weiterhin die einzige Quelle fuer die
  Energie-Details (aktuelle/avg/max Watt, Sitzung, seit Start, heute, Preis, tokens/kWh,
  Wh/Anfrage) - er wird jetzt NUR im neuen Navigationsbereich sichtbar.
- In der Uebersicht (KpiCard) bleiben genau zwei kompakte KPI-Tiles: KpiEnergyToday ("Energy today",
  Wert = EnergyMonitor.FormatEnergy(TodayWh), Detail = "GPU telemetry only") und KpiCostToday
  ("Cost today", Wert = EnergyMonitor.FormatCost(TodayWh), Detail = Preis je kWh + Waehrung).
- Navigation nach dem bestehenden Muster: Header-Button EnergyButton (Click EnergyView_Click).
  Der bisherige Zwei-Zustands-Schalter _ollamaView wurde zu enum DashboardView
  { Hardware, Ollama, Energy } (MainWindow.xaml.cs, SetView(DashboardView)).
- EnergyCard enthaelt zusaetzlich einen "Back"-Button (gleicher Handler), damit der Bereich
  wieder zur Uebersicht zurueckwechselt. Doppelte Energieangaben wurden nicht vervierfacht:
  die Uebersicht zeigt nur die zwei neuen KPIs, alle weiteren Werte stehen einmal im Energiebereich.
- Neue UI-Texte in src/LLM-Pilot/Strings.cs beidsprachig: "Energy & Costs", "Energy today",
  "Cost today", "GPU telemetry only", "Show the energy and cost view",
  "Back to the hardware and KPI view".

### 11.2 Verifikation EC01

- dotnet build LLM-Pilot.sln -c Release -> EXIT 0, keine Fehler, keine neuen CS-Warnungen.
- dotnet test -> EXIT 0, Bestanden: 33/33, 0 Fehler (keine Regression).
- Manueller Start der Release-App (bin/Release/net10.0-windows/LLM-Pilot.exe): Prozess lief
  stabil (WorkingSet ~250 MB) und wurde danach sauber beendet - kein Start-/XAML-Fehler.
  Nicht automatisiert geprueft: Klickpfad Button -> Energiebereich (GUI-Klick wird nicht
  protokolliert); die Sichtbarkeitssteuerung folgt dem bereits bewaehrten SetView-Muster.

### 11.3 Grenzen (unveraendert aus 10.4)

Alle Werte bleiben GPU-only (NVML-GPU-Leistung), nicht Systemleistung; Links-Summenintegration,
Luecken > 60 s werden uebersprungen, keine Interpolation, keine Persistenz (EC03 folgt), n/a
statt 0. Die Kennzeichnung "GPU telemetry only" am KPI "Energy today" haelt diese Grenze sichtbar.

## 12. EC06 – Energieanalyse und CSV-Export

### 12.1 Umsetzung

- **Aggregation Tag/Woche/Monat**: `src/LLM-Pilot.Core/Metrics/EnergyAnalysis.cs` (neu). `Series(doc,
  period, window, now)` liest den EC03-Store und gruppiert nach Period; `EnergyPeriodPoint.IsGap` markiert
  nicht beobachtete Zeiträume, die **nicht interpoliert und nicht mit 0 gefüllt** werden. Kosten stammen aus
  den EC04-Preissegmenten, ein Preiswechsel repriced die Historie nicht rückwirkend.
- **Diagramme**: `src/LLM-Pilot/MainWindow.xaml(.cs)` – sechs `LineChart`-Steuerelemente
  (ChartEnergyDay/Week/Month, ChartCostDay/Week/Month) ohne externe Plot-Bibliothek; Achsenlogik aus
  `ChartAxis`. `LineChart` erhielt `SetGaps`/`DrawGaps` (gestrichelte Lückenmarker), damit fehlende Zeiträume
  sichtbar bleiben.
- **CSV-Export**: `src/LLM-Pilot.Core/Metrics/EnergyCsvExporter.cs` (neu). UTF-8 mit BOM, Trennzeichen
  konfigurierbar (Semikolon/Komma, zwei Buttons), Kopfzeile mit Einheiten. Nur erfasste Zeiträume werden
  geschrieben – Lücken erzeugen keine Zeilen.

### 12.2 Verifikation EC06

- `dotnet build LLM-Pilot.sln -c Release` -> EXIT 0, keine Fehler.
- `dotnet test` -> EXIT 0, Bestanden: 78/78, 0 Fehler (60 vor EC06 + 18 neue in
  `tests/LLM-Pilot.Tests/EnergyAnalysisTests.cs`: Tag/Woche/Monat-Aggregation, Lücken-Marker ohne
  Interpolation, ISO-Wochen-Gap, Monats-Gap, n/a-Kosten, CSV-Kopfzeile/Trennzeichen).
- **Manueller CSV-Prüfauftrag** (via temporärem Dump-Test, Datei nach `%TEMP%`): exportierte CSV ist lesbar
  (UTF-8, Semikolon), vollständig (Kopf- + Datenzeile je erfasstem Zeitraum) und stimmt mit der UI-Aggregation
  überein. Beispiel `2025-05-26; ... ;12.500000;0.004375;EUR;0.350000;0` – Kosten = 12,5 Wh · 0,35 €/kWh / 1000
  = 0,004375 € (rechnerisch korrekt). Der temporäre Dump-Test wurde danach entfernt.

### 12.3 Idle-vs-Last-Vergleich: bewusst weggelassen

Der Task erlaubt den Vergleich nur bei belastbarer Trennung. Diese ist nicht möglich: der Store persistiert
Energie je Kalenderperiode, nicht je Arbeitszustand; es gibt kein pro Sample persistiertes Idle/Load-Flag, und
GPU-Energie ist eine gemeinsame Untergrenze ohne kontrolliertes Zustandsignal. Ein spekulativer Split würde
„fehlende Werte = n/a, nie erfunden“ verletzen. Begründung auch in `docs/DATA-SOURCES.md` §6.5.

---

## 13. v0.7.0 Ausgangslage - erfasste vs. noch nicht gemappte Inferenzfelder

Stand: Arbeitsbaum nach v0.6.0 (Ollama-Server 0.40.21, siehe §3). Legende der Spalte "Status":
**gemessen** = Wert direkt aus der Ollama-Antwort übernommen; **berechnet** = aus gemeldeten Werten
abgeleitet (Formel dokumentiert); **abgeleitet** = Klassifizierung/Zuordnung über einem gemeldeten Wert;
**nicht implementiert** = Feld wird weder gelesen noch angezeigt.

### 13.1 (a) Inferenzfelder, die heute erfasst und angezeigt werden

| Feld / Kennzahl | Quelle (Ollama-Feld bzw. Formel) | Status | Wo erfasst | Wo angezeigt |
|---|---|---|---|---|
| Modell der eigenen Anfrage | eigenes Feld `model` (lokal gesetzt) | gemessen | `OllamaClient.GenerateAsync` -> `OllamaGenerateResult.Model` -> `InferenceResult.Model` | Spalte "Model" im `InferenceGrid` (MainWindow.xaml:243) |
| Ergebnis je Anfrage (ok / Fehler) | HTTP-Status bzw. Exceptiontext (`OllamaClient.Describe`) | abgeleitet | `OllamaGenerateResult.Success` / `.Error` | Spalte "Result" (`InferenceRow.StatusText`) |
| Prompt-Tokens | `prompt_eval_count` | gemessen | `OllamaGenerateResult.PromptEvalCount` -> `InferenceResult.PromptEvalCount` | `InferenceRow.PromptTokensText` (Wrapper vorhanden, nicht als Grid-Spalte verdrahtet) |
| Completion-Tokens | `eval_count` | gemessen | `OllamaGenerateResult.EvalCount` | `InferenceRow.CompletionTokensText` (Wrapper vorhanden, nicht als Grid-Spalte verdrahtet); Summe `InferenceTracker.TotalEvalCount` -> Effizienz/KPI |
| Generierungs-Durchsatz (t/s) | berechnet: `eval_count / eval_duration` | berechnet | `OllamaGenerateResult.GenerationTokensPerSecond`, `InferenceResult.GenerationTokensPerSecond` | Spalte "Gen t/s"; Mittelwert in `InferenceSummaryText` |
| Prompt-Eval-Durchsatz (t/s) | berechnet: `prompt_eval_count / prompt_eval_duration` | berechnet | `OllamaGenerateResult.PromptTokensPerSecond` | Spalte "Prompt t/s"; Mittelwert in `InferenceSummaryText` |
| Ladedauer | `load_duration` (ns -> s) | gemessen | `OllamaGenerateResult.LoadDurationNs` / `.LoadSeconds` | Spalte "Load" |
| Gesamtdauer der Anfrage | `total_duration` (ns -> s) | gemessen | `OllamaGenerateResult.TotalDurationNs` / `.TotalSeconds` | Spalte "Total" |
| Antworttext | `response` | gemessen | `OllamaGenerateResult.ResponseText` | nicht in der UI (nur intern) |
| `done` (Flag) | `done` | gemessen | `OllamaGenerateResult.Done` | nicht in der UI |
| Anzahl abgeschlossener eigener Anfragen | Zähler | berechnet | `InferenceTracker.CompletedCount` | `InferenceSummaryText`, Effizienz-Basis (EC05) |
| Kontextfenster des geladenen Modells | `context_length` aus `/api/ps` bzw. `/api/tags` `details` | gemessen | `OllamaLoadedModel.ContextLength`, `OllamaModelDetails.ContextLength` | Modell-/Ollama-Ansicht (`ContextText`), **nicht** als genutzter Kontext gewertet |

Hinweis: `InferenceTracker` hält maximal 200 abgeschlossene eigene Anfragen im Speicher
(`MaxKept`), nur flüchtig - keine Persistenz, keine Zeitreihenanalyse, keine Perzentile.

### 13.2 (b) Felder des Ollama-Vertrags, die noch nicht gemappt sind

| Feld | Endpunkt / Response | Status heute | Folge für v0.7.0 |
|---|---|---|---|
| `done_reason` | `/api/generate`, `/api/chat` (letzte NDJSON-Zeile) | **implementiert, v0.7.0 (IA04)** – `OllamaGenerateResult.DoneReason`, vier Zustände via `InferenceOutcome.Classify` (stop/length/abort/Fehler); fehlend oder unbekannt = n/a, nie „normal“ | Truncationsrate + Fehlerquote pro Modell mit n und Bezugszeitraum im Analytics-Bereich |
| `prompt_eval_cached_count` | `/api/generate`, `/api/chat` | **nicht implementiert** | IA02 [EVAL]: Semantik gegen Live-Server verifizieren, sonst als N dokumentieren |
| `context[]` (Token-IDs der Anfrage) | `/api/generate` (letzte Zeile); `/api/chat` liefert es **nicht** | **nicht implementiert** | IA03: einzige Quelle für tatsächlich genutzten Kontext einer eigenen Anfrage |
| `context_length` der **Generate-Antwort** | `/api/generate` (letzte Zeile) | **nicht implementiert** (nur aus `/api/ps`/`/api/tags` bekannt) | IA03: Konfigfenster nie als genutzter Kontext darstellen |
| Time to First Token | kein Ollama-Feld | **implementiert, v0.7.0 (IA06)** – `OllamaClient.GenerateStreamAsync` (`stream:true`, NDJSON zeilenweise), eigene Messung mit einem Stopwatch bis zum ersten nicht-leeren Inhalts-Chunk; Felder `FirstTokenMs`/`TtftMs`/`Streamed`/`ChunkCount` | IA06: TTFT enthält Wartezeit + Netzwerk + Prompt-Eval, nicht die Generierung; Nicht-Streaming = n/a, nie 0 (docs/DATA-SOURCES.md §6.8) |
| Request-Dauer / Generierungs-tokens-s (p50/p95) | `total_duration`, `eval_count` der eigenen Anfrage | **implementiert, v0.7.0 (IA05)** – `PerformanceStats` (p50/p95 per linearer Interpolation h=(n-1)*q, keine Extrapolation), `InferenceSampleStore` persistiert Stichproben unter `%APPDATA%`; cold/warm nur aus `load_duration` getrennt | IA05: Mittelwerte nur mit Streuung, n immer sichtbar, cold und warm nie vermischt, Retention (Anzahl+Alter) begrenzt (docs/DATA-SOURCES.md §6.9) |
| `num_ctx` / Options-echo, `thinking` (Inhalt), `created_at` | `/api/generate`, `/api/chat` | **nicht implementiert** | nicht Teil der IA01-IA07-Pflichtfelder; bleibt offen |

Bereits dokumentiert und live verifiziert (§3, `docs/DATA-SOURCES.md` §2.5/§2.6): `prompt_eval_cached_count`
war 0 bei neuem Prompt bzw. 20 bei wiederholtem identischem Prompt - das ist ein **Beobachtungs-Hinweis**,
noch keine verifizierte Semantik (IA02 bleibt offen).

**Bindende Ableitung für die Umsetzung:** Alle obigen Felder sind Ollama-Meldungen, keine eigene Messung
von LLM-PILOT. Fehlende Werte bleiben `n/a` (nie `0`); Third-Party-Verkehr bleibt **N**.

## v0.7.0 Evaluierungen (IA02, IA03)

### IA02 - prompt_eval_cached_count gegen Live-Server (Ollama 0.40.21)

Beobachtung (siehe `docs/DATA-SOURCES.md` §8.2): der Wert ist 0 beim ersten Durchlauf eines Prompts,
28/219/223 beim sofortigen Wiederholen desselben Prompts und faellt wieder auf 0, sobald ein
anderer Prompt dazwischen den KV-Cache verdraengt. Er zaehlt **pro Anfrage** die aus dem Runner-Cache
wiederverwendeten Prompt-Tokens (immer <= `prompt_eval_count`) und ist **kein kumulierter Zaehler**.
Entscheidung: keine eigene „Cache-Hit-Rate"-KPI; nur der gemeldete Rohwert pro Anfrage in der
Analytics-Tabelle. Eine Aggregation bleibt **N**, bis der Anbieter die Semantik vertraglich beschreibt.

### IA03 - Basisentscheidung Kontextauslastung

Die einzige Quelle fuer **tatsaechlich genutzten** Kontext einer eigenen Anfrage ist das `context[]`
Array der Generate-Antwort (Token-IDs; Laenge = genutzte Tokens). `context_length` aus `/api/ps` ist
das **konfigurierte Fenster** und wird ausschliesslich in der eigenen Spalte „Ctx window" gezeigt.
Auslastung = used/window, nur wenn beide Basen vorhanden sind, sonst `n/a` (nie `0`).
`/api/chat` liefert kein `context[]` -> dort keine Auslastung.

Verifikation: `dotnet build LLM-Pilot.sln -c Release` exit 0; `dotnet test` exit 0 (inkl. 7 neue
`ContextUsageTests`: fehlende Basis = n/a, Fenster nie als Nutzung, Auslastung nur mit beiden Basen).

---

## IA07 - Modell-Benchmarking (v0.7.0)

**Entscheidung:** Der Benchmark laeuft ausschliesslich nach ausdruecklicher Ausloesung ueber den
Button „Benchmark starten" im Analytics-Bereich; es gibt keinen Start-Trigger, keinen Timer und
keinen Hintergrundlauf. Abbruch ist moeglich; ein abgebrochener Lauf verwirft keine bereits
gesammelten Samples, alle Samples tragen ihre Kennzeichnung (Warmup, Outcome, Vergleichbarkeit).

**Vergleichbarkeit** ist eine Regel, kein Messwert: nur Modelle mit gleichem Parameter-Fingerprint,
mindestens einer gemessenen Anfrage und ohne beobachtete fremde GPU-Last werden direkt
gegenuebergestellt; alle anderen sind als „nicht vergleichbar" gekennzeichnet und werden separat
 gefuehrt. Energie/Kosten stammen aus der bestehenden Energiehistorie und sind nur unter dem
dokumentierten Zeitfenster-Caveat vergleichbar - die Gleichheit der Bedingungen wird nicht
behauptet, sondern als Caveat ausgewiesen.

**Verifikation:** `dotnet test` gruen (139 Tests), darunter neue BenchmarkTests: Prompt-Satz
deterministisch, Rotation deckt jeden Prompt genau einmal ab, nicht vergleichbare Bedingungen
werden gekennzeichnet, fehlendes VRAM bleibt n/a, CSV-Inhalt entspricht dem Store.
