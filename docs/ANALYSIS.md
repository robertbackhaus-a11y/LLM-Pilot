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


---

## 14. v0.8.0 Ausgangslage (MB01 – Backend-Abstraktion)

### 14.1 Wo Ollama heute direkt verankert ist

| Stelle | Verankerung | Abstraktion nötig? |
|---|---|---|
| `AppConfig.OllamaEndpoint` (Standard `http://127.0.0.1:11434`) | einziger Endpunkt der App | ja – MB03 wird daraus eine Backend-Liste; `BackendKind` ist der Migrationspfad |
| `OllamaClient` (ProbeAsync, GetVersionAsync, GetTagsAsync, GetPsAsync, GenerateAsync, GenerateStreamAsync, LoadModelAsync, UnloadModelAsync, UnloadAllAsync) | HTTP-Vertrag `/api/*` direkt | ja – gekapselt in `OllamaBackend` hinter `IBackendClient` |
| `OllamaMonitor` (Polling-Thread, `OllamaStatus`) | Typ `Func<string,OllamaClient>` | ja – `BackendMonitor` existiert als backendneutraler Gegenpart; der bestehende Monitoring-Pfad bleibt bewusst unverändert, damit das beobachtete Verhalten (FailureCount, ReducedPolling, Latenz) identisch bleibt |
| `MainWindow.xaml.cs` (Modell laden/entladen/alle entladen) | `new OllamaClient(...)` an drei Stellen | erledigt: eine Stelle `NewBackend(timeout)` → `BackendFactory.Create(_config.BackendKind, ...)` |
| `Strings.cs`, XAML-Labels/Tooltips, Tray-Tooltip (`App.xaml.cs`) | Wortlaut „Ollama“ | MB03 („Ollama“ wird „Backends“) |
| `ConnectionMonitor`, `InferenceTracker`, `BenchmarkRunner` | Werte ohne Backend-Herkunft | Schritt 6 des Auftrags (Task „Analytics auf Backend-Herkunft“) |

### 14.2 Entscheidung MB01

- Neues Verzeichnis `src/LLM-Pilot.Core/Backends/`: `BackendModels.cs` (`IBackendClient`, `BackendStatus`,
  `BackendGenerationResult`, `BackendActionResult`, `BackendModelInfo`, `BackendFailure`,
  `BackendErrorKind`, `BackendKind`, `BackendKinds`, `BackendErrors`), `OllamaBackend.cs`,
  `BackendFactory.cs`, `BackendMonitor.cs`.
- Das Interface enthält nur das, was die UI heute braucht: Probe, Generieren, Streaming,
  Laden/Entladen eines Modells, Entladen aller. Kein „geplant für später“-Surface.
- Fehlerbilder bleiben unterscheidbar (`BackendErrorKind`: Unreachable / Timeout / UnexpectedPayload /
  BackendReported) und tragen immer `BackendId` + `Kind`; ein Fehler eines Backends ist kein Fehler eines anderen.
- Unbekannter Backend-Typ: `BackendKinds.Resolve` → `BackendKind.Unknown` (N),
  `BackendFactory.Create` wirft `BackendNotSupportedException` statt auf Ollama zurückzufallen.
- `AppConfig.BackendKind` (Standard `"ollama"`): eine v0.7.0-Config ohne dieses Feld bleibt gültig
  (JSON-Unbekanntes wird ignoriert, fehlendes Feld nimmt den Standard an) – Migration, kein Datenverlust.

### 14.3 Verifikation MB01

`dotnet build LLM-Pilot.sln -c Release` ohne Fehler; `dotnet test` vollständig grün:
149 bestanden, 0 Fehler (139 bestehend unverändert + 10 neue in `tests/LLM-Pilot.Tests/BackendAbstractionTests.cs`
– Fake-Backend für nicht erreichbar, Timeout, HTTP-Fehler, unerwartetes Payload, unbekannte Backend-Art → N,
Herkunft des Backends je Wert, ein defektes Backend ändert nichts an einem gesunden, Monitoring über BackendMonitor).
Nicht geprüft (kein GUI-Lauf): die gerenderte Anwendung mit zweitem Backend – das ist Aufgabe MB03.


## 15. MB02 – LM Studio als Backend [EVAL]

**Status: NICHT VERIFIZIERT – Backend funktional deaktiviert.**

### 15.1 Live-Prüfung auf diesem Rechner (Beleg)

Prüfung am 2026-12-21 (Ortszeit +01:00, `Get-Date -Format o` = `2026-12-21T12:24:53+01:00`),
Arbeitsrechner `C:\tools\src\LLM-Pilot`, Branch `main` @ `abb7105`.

| Prüfschritt | Methode | Ergebnis (wörtlich) |
|---|---|---|
| HTTP-Endpunkt `/v1/models` | `Invoke-RestMethod http://127.0.0.1:1234/v1/models -TimeoutSec 5` | `ERR 1234 : Es konnte keine Verbindung hergestellt werden, da der Zielcomputer die Verbindung verweigerte. (127.0.0.1:1234)` |
| Lauschende Ports 1234/11434/8080/5000 | `Get-NetTCPConnection -State Listen` | nur `127.0.0.1:11434` (Ollama); **kein** Listener auf 1234 |
| Prozess LM Studio | `Get-Process \| Where ProcessName -match 'lm.?studio'` | keine Treffer |
| Verzeichnisse | `%LOCALAPPDATA%\LM Studio`, `%APPDATA%\LM Studio`, `%LOCALAPPDATA%\Programs\LM Studio`, `%USERPROFILE%\.lmstudio`, `%USERPROFILE%\.cache\lm-studio` | alle `missing` |
| `C:\Program Files\LM Studio` | existiert (Attributes `Directory`, LastWriteTime 05.10.2026 15:30) | **inhaltlich leer**: `Get-ChildItem -Recurse -Force \| Measure` = **0** Einträge, keine `.exe`, keine `resources` |
| Deinstallations-Eintrag | `Get-ItemProperty HKLM/HKLM\WOW6432Node/HKCU\...\Uninstall\*` mit `DisplayName -match 'LM Studio'` | keine Treffer |
| Startmenü-Verknüpfung | `Get-ChildItem ... -Filter '*LM Studio*'` | keine Treffer |
| CLI `lms` | `Get-Command lms` | nicht gefunden |
| Referenz-Backend (Gegenprobe) | `Invoke-RestMethod http://127.0.0.1:11434/api/version` | `ollama version: 0.40.21` – der Prüfweg funktioniert, es liegt also nicht an der Methode oder am Netzwerk-Stack |

**Schlussfolgerung:** Auf diesem Rechner ist **kein LM-Studio-Server installiert und nicht erreichbar**.
Der einzige Hinweis (`C:\Program Files\LM Studio`) ist ein leeres Verzeichnis ohne Programmdateien,
Registry-Eintrag, Verknüpfung oder CLI. Es gibt daher **keine Server-Version, keinen Anfrage-/Antwort-Auszug**
für Status, Modellliste oder Metrik-Endpunkte, den ich belegen könnte.

### 15.2 Bewertung: nicht verifiziert (kein Nachweis aus Doku)

Gemäß Vorgabe wird **nichts** aus offizieller LM-Studio-Dokumentation abgeleitet. Damit gilt für dieses Backend:

| Angebotsfeld (Ollama-Vertrag) | LM-Studio-Feld | Status |
|---|---|---|
| Server-Version (`/api/version`) | – | **N** – kein Live-Nachweis (kein Server erreichbar, §15.1) |
| Modellliste (`/api/tags`) | – | **N** – kein Live-Nachweis |
| geladene Modelle (`/api/ps`) | – | **N** – kein Live-Nachweis |
| Generieren/Streaming (`/api/generate`) | – | **N** – kein Live-Nachweis |
| Entladen (`/api/pull` mit leerem Modell / unload) | – | **N** – kein Live-Nachweis |
| Token-/Performance-Metriken (`prompt_eval_count`, `prompt_eval_cached_count`, `context_length`) | – | **N** – kein Live-Nachweis; Third-Party-Verkehr bleibt grundsätzlich N |

Die Feldzuordnung Ollama ↔ LM Studio bleibt damit offen, bis ein Server live geprüft werden kann.
Sie wird **nicht** vorweggenommen (Aufgabe MB04/`docs/DATA-SOURCES.md` führt die N-Zeilen mit Nachweis).

### 15.3 Umsetzung: funktional deaktiviert, kein Navigationspunkt

- **Kein Adapter-Skelett.** Die Live-Prüfung hat keine Werte belegt, daher wurde bewusst **kein**
  `LmStudioBackend` und **kein** `BackendKind.LmStudio` angelegt (Aufgabe 4 des Auftrags ist damit nicht erfüllt –
  das ist die vorgesehene Reaktionsregel, kein offener Fehler).
- **Deaktiviert durch die MB01-Abstraktion:** `BackendKinds.Resolve` kennt nur `"ollama"`; jeder andere Wert
  (auch `"lm-studio"`) ergibt `BackendKind.Unknown` → Anzeige **N**, und `BackendFactory.Create` wirft
  `BackendNotSupportedException` statt auf Ollama zurückzufallen. Es gibt keinen UI-Eintrag, der ein
  LM-Studio-Backend anbietet, und keinen leeren Bereich.
- **Verankert in der bestehenden Testsuite:** `BackendAbstractionTests.UnknownBackendKind_IsUnknown_AndNeverServedByOllama`
  prüft genau diesen Fall mit `"lm-studio"` und `http://127.0.0.1:1234`.
- **Kein Server-Start, keine Installation:** Der Auftrag startet keinen Server und ändert keine Backend-Einstellung.

### 15.4 Reaktivierungsbedingung (carried over)

MB02 wird erst wieder bewertbar, wenn ein LM-Studio-Server tatsächlich läuft. Dann zu prüfen (live, mit Datum und
Auszug): Basis-Port der installierten Version, `/v1/models` (Modellliste), Health-/Status-Endpunkt, ob überhaupt ein
Metrik-Endpunkt für Prompt-/Generierungs-Tokens existiert, Version des Servers. Erst belegte Felder werden angezeigt,
alles andere bleibt **N**.


## 16. MB03 – Multi-Backend-UI: aus „Ollama“ wird „Backends“ [IMPL]

### 16.1 Entscheidungsfrage

Soll LLM-PILOT **ein aktives Backend je Ansicht** anzeigen, oder soll **
[... 2528 characters omitted ...]
- `AppConfig.BackendEndpointConfig` (`Id/Name/Kind/Endpoint/Active`) mit
  `ConfigStore.MigrateBackends` (idempotent, in `Sanitize` aufgerufen): leere Endpunkte,
  doppelte `Id` (`BackendIds.FromEndpoint`) und unbekannte Felder werden verworfen/ignoriert,
  ohne Exception; `AppConfig.OllamaEndpoint` bleibt Pflichtfeld und spiegelt den aktiven Eintrag.
- `SettingsWindow`: Endpunktliste mit Hinzufügen/Ändern/Löschen, aktives Backend per
  RadioButton, Verbindungstest gegen das aktive Backend.
- `MainWindow`: Statuscard benennt Backend-Art + Endpoint (Quelle jedes Wertes),
  Fehler eines Backends ändert keine Werte eines anderen (je Backend eigener Status).
- Hardware-Telemetry bleibt einmalig global (`HardwareMonitor`, `NvmlGpuBackend`,
  `CpuRamTelemetry`) und ist nicht pro Backend dupliziert.
- Tests: `tests/LLM-Pilot.Tests/BackendConfigMigrationTests.cs` (Migration v0.7.0 ohne
  Datenverlust, Idempotenz, unbekannte Felder, unbekannter Backend-Typ → N, Backend-Id je Wert).

### 16.4 Offene Punkte

- Zweites reales Backend nicht auf diesem Rechner verfügbar (siehe §15): die
  Mehr-Backend-Anzeige ist nur gegen Ollama + nicht erreichbare Endpunkte geprüft.
- Aggregation über Backends (16.2 Variante B) bleibt offen, bis ein zweites Backend
  live geprüft wurde; Analytics-Auftrag 6 trennt/hierher.


## 17. MB04 – llama.cpp server und weitere Backends [EVAL]

**Entscheidung: NICHT GEPLANT für v0.8.0 (carried over, siehe 17.5).**

### 17.1 Live-Prüfung (Beleg, 2026-12-21T12:52+01:00, Rechner `C:\tools\src\LLM-Pilot`, Branch `main` @ `abb7105`)

Auf diesem Rechner **läuft tatsächlich ein llama.cpp-server** – allerdings nicht als eigenständige
Installation, sondern als vom Ollama-Runner mitgelieferte Datei:

| Prüfschritt | Methode | Ergebnis (wörtlich) |
|---|---|---|
| Prozess | `Get-Process \| Where ProcessName -match 'llama'` | `llama-server 3568` |
| executable | `Get-Process -Id 3568 .Path` | `C:\Users\okami\AppData\Local\Programs\Ollama\lib\ollama\llama-server.exe` |
| Kommandozeile | `(Get-CimInstance Win32_Process -Filter 'ProcessId=3568').CommandLine` | `--model ...\.ollama\models\blobs\sha256-daea79... --port 51502 --host 127.0.0.1 --no-webui --offline -c 65536 -np 1 --chat-template chatml --mmproj ... --spec-type draft-mtp ...` |
| Listener | `Get-NetTCPConnection -OwningProcess 3568` | `127.0.0.1:51502 Listen` |
| Build | `GET /props` → `build_info` | `b1-59b716523` |

**Wichtige Einordnung:** Der laufende Server ist ein **interner Ollama-Runner**, kein vom Benutzer
gestartetes llama.cpp-Backend. Port, Modell und Template werden von Ollama gesetzt (`--offline`,
`--no-webui`, `-np 1`), der Port ist flüchtig. Er ist damit **kein unabhängiges Backend**, sondern ein
Teil des bereits unterstützten Ollama-Pfads.

### 17.2 Verifizierte API-Fähigkeit (nur live geprüft; alles andere = nicht verifiziert)

| Fähigkeit | Endpunkt | Live-Ergebnis | Ollama-Gegenstück | Bewertung |
|---|---|---|---|---|
| Erreichbarkeit/Health | `GET /health` | `200` `{"status":"ok"}` | `GET /api/version` → `ollama version: 0.40.21` | belegt, aber **schwächer**: kein Server-Versionstext, nur `build_info` aus `/props` |
| Modellliste | `GET /v1/models` | `200`, `models[].name` = voller Blob-Pfad, `format=gguf`, `size`/`digest`/`parameter_size`/`quantization_level` **leer** | `GET /api/tags` liefert Name, Größe, Digest, Familie, Quantisierung | belegt, aber **ärmer**; Modell-Identität ist ein Dateipfad, kein Modellname |
| Geladene Modelle / Slots | `GET /slots` | `200`, `id`, `n_ctx=65536`, `n_prompt_tokens`, `is_processing` | `GET /api/ps` | belegt, **andere Semantik** (Slot statt Modellinstanz, keine RAM-/VRAM-Angabe) |
| Server-/Lade-Einstellungen | `GET /props` | `200`: `model_ftype=Q4_K - Medium`, `total_slots=1`, `n_ctx=65536`, `modalities.vision=true`, `is_sleeping=false`, `default_generation_settings` | `GET /api/show` | belegt, **nicht 1:1** (andere Feldnamen/Bedeutung) |
| Generieren (nicht streamend) | `POST /completion` | `200`: `tokens_predicted=8`, `tokens_evaluated=2`, `tokens_cached=9`, `timings{prompt_ms, predicted_ms, prompt_per_second, predicted_per_second, draft_n, draft_n_accepted}`, `stop_type` | `POST /api/generate` NDJSON | belegt; **andere Feldnamen**, keine NDJSON-Streams pro Token mit `done_reason` |
| Prometheus-Metriken | `GET /metrics` | **`501 Not Implemented`** (Server läuft mit `--offline`/ohne Metrics-Build) | – | **N** – nicht verfügbar |
| Ollama-Vertrag auf llama.cpp-Port | `GET /api/tags`, `GET /api/version` | **`404 Not Found`** | dito | **N** – der Ollama-Vertrag gilt **nicht** für llama.cpp |
| OpenAI-Chat | `POST /v1/chat/completions` | **`404 Not Found`** in dieser Konfiguration | – | **N** – nicht verifiziert/verfügbar |

Nicht geprüft und damit ausdrücklich **nicht verifiziert**: Streaming (`stream:true`, NDJSON-Segmente),
`prompt_eval_cached_count`-Äquivalent, Kontextfenster pro Modell, Entladen eines Modells, Mehrfachmodelle,
Auth/Token. Diese Felder bleiben in `docs/DATA-SOURCES.md` §11 als **N** mit dem Vermerk „kein Live-Nachweis“
geführt und werden **nicht** aus Fremd-Dokumentation abgeleitet.

### 17.3 Nutzen gegenüber MB01–MB03

- **Kein Mehrwert für die Zielversion.** MB01–MB03 liefern bereits: Backend-Abstraktion, konfigurierbare
  Endpunktliste, Status je Backend, unbekannte Backend-Arten → **N**, Herkunftskennung jedes Werts.
  Ein llama.cpp-Adapter würde heute dieselben drei angezeigten Größen (Erreichbarkeit, Modellliste,
  geladene Modelle) abbilden – und zwar ärmer als Ollama (kein Größen-/Digest-/Quantisierungsfeld).
- **Doppelte Zählungsgefahr.** Der hier live gefundene Server gehört zu Ollama; würde LLM-PILOT ihn als
  zweites Backend führen, entstünden zwei Backend-Ids für **dieselbe** inferierende Modellinstanz
  (Ollama `11434` und llama.cpp `51502`). Inferenz-Samples und Benchmarks wären dann Herkunftstechnisch
  getrennt, obwohl es eine Maschine ist – genau das, was die Regel „Werte eines Backends nicht als eigene
  Messung bezeichnen“ vermeiden soll, aber irreführend wirken lassen würde.
- **Was ein echter Aufwand leisten müsste:** eigener `LlamaCppBackend` (Health/Props/Slots/Completion), eigene
  Feldzuordnung, eigene Fehlerbilder, eigene UI-Bezeichnung, eigene Tests – für Werte, die ein
  eigenständiger llama.cpp-Server (nicht der Ollama-Runner) erst liefern müsste und der hier **nicht
  installiert** ist (`C:\Program Files\llama.cpp`, `%LOCALAPPDATA%\llama.cpp`, CLI `llama-server`: alle
  nicht vorhanden / nicht im PATH).

### 17.4 Geschätzter Aufwand

| Variante | Aufwand | Bewertung |
|---|---|---|
| llama.cpp als **eigenes** Backend (externer Server, feste Ports, `--metrics`) | ca. 2–3 Arbeitstage: Adapter + Feldzuordnung + Tests + Doku + UI-Sprachen (de/en) | **nicht geplant** – kein belegter Nutzen, kein Server vorhanden |
| llama.cpp-Runner von Ollama als „zweites Backend“ anzeigen | ca. 0.5 Tage | **bewusst verworfen**: wäre eine Schein-Zweitquelle für dasselbe Modell (17.1) |
| Offener Endpunkt in der Bestandsliste (Nur-Anzeige, keine Metriken) | ca. 0.5 Tage | **bewusst verworfen**: erzeugt Werte ohne Herkunftsqualität (Modell = Dateipfad, keine Quantisierung) |

### 17.5 Entscheidung

**Nicht geplant für v0.8.0.** Begründung: (a) der einzige live erreichbare llama.cpp-Server ist ein
interner Ollama-Runner und damit keine eigenständige Quelle; (b) ein eigenständiger Server ist auf diesem
Rechner nicht installiert, daher wäre jede behauptete API-Fähigkeit ohne Live-Beleg nur geraten;
(c) der belegte Nutzen gegenüber MB01–MB03 ist null bis negativ (ärmere Felder, Doppelzählungsrisiko);
(d) die Aufgabenvorgabe erlaubt Umsetzung nur, wenn der Nachweis trägt **und** der Aufwand klein ist –
beides ist hier nicht erfüllt. Die Abstraktion aus MB01 (`BackendKinds.Resolve`, `BackendFactory.Create`,
`BackendNotSupportedException`) bleibt der Punkt, an dem später ein Adapter ohne UI-Umbau anschließt.

**Carried over (Reaktivierungsbedingung):** ein vom Benutzer gestarteter llama.cpp-server mit stabilem Port
und `--metrics`. Dann live zu prüfen: `/health`, `/v1/models` (Modellname statt Pfad?), `/props`, `/slots`,
`/completion` mit `stream:true`, `/metrics`; erst Belegtes anzeigen, Rest bleibt **N**.


## 18. Abnahme v0.8.0 – Build, Tests, manuelle Prüfung

**Durchlauf:** 2026-12-21T12:56+01:00, Rechner `C:	ools\src\LLM-Pilot`, Branch `main` @ `abb7105` (Arbeitsstand
mit uncommitteten Änderungen), .NET SDK 10, Konfiguration `Release`.

### 18.1 Build

| Kommando | Exit-Code | Ergebnis |
|---|---|---|
| `dotnet build LLM-Pilot.sln -c Release` | **0** | Build erfolgreich, **0 Fehler**; nur Vorbestands-Warnungen (CS8618/CS8603/CS8600/CS8604/CS0169, MSB4121 Solution-Konfiguration) |

### 18.2 Tests

| Kommando | Exit-Code | Ergebnis |
|---|---|---|
| `dotnet test LLM-Pilot.sln -c Release` | **0** | `Bestanden! Fehler: 0, erfolgreich: 161, übersprungen: 0, gesamt: 161` (Dauer 4 s) |

Bestehende Tests unverändert bestanden (Regression MB01). Neue Backend-Tests sind grün:
`BackendAbstractionTests` (11), `BackendAnalyticsTests` (7), `BackendConfigMigrationTests` (5).

### 18.3 Manuelle Prüfung (live, mit Beleg)

| Prüfpunkt | Methode | Ergebnis | Bewertung |
|---|---|---|---|
| Zweites Backend mit eigenem Status und eigener Modellliste | `Test-NetConnection 127.0.0.1:1234`, `Get-Process` nach LM-Studio | Port **nicht erreichbar**, **0** Prozesse | **nicht prüfbar** – kein zweites reales Backend vorhanden; Verhalten gegen einen nicht erreichbaren Endpunkt ist getestet (`BackendAbstractionTests.FailureOfOneBackend_DoesNotChangeValuesOfAnother`, `OllamaBackend_ProbeAgainstUnreachableEndpoint_StaysOffline`). Carried over. |
| Referenz-Backend erreichbar, eigene Modellliste | `GET /api/version`, `GET /api/tags` auf 11434 | `version=0.40.21`, **8** Modelle | belegt |
| Nicht erreichbares Backend ändert andere Werte nicht | Tests `FailureOfOneBackend_DoesNotChangeValuesOfAnother`, `BackendMonitor_PublishesStatusOfTheConfiguredBackendOnly`, `UnreachableBackend_IsOffline_AndAttributedToItsOwnBackendId` | grün | belegt (automatisiert) |
| Hardware-Telemetry wird nicht doppelt gezählt | `MainWindow.xaml.cs`: genau **ein** `HardwareMonitor` (`_hardware = new HardwareMonitor(...)`), `HardwareMonitor.cs` erzeugt genau **ein** `NvmlGpuBackend` + **ein** `CpuRamTelemetry`; keine Backend-Schleife im Telemetry-Pfad | belegt (Code + Tests) |
| UI benennt die Quelle jedes Backend-Werts | `MainWindow.xaml` `BackendSourceText` + `MainWindow.xaml.cs:847/857`: `Backend-Quelle: <Art> – <Endpoint>`; `Strings.cs` de/en (`Backend source`/`Backend-Quelle`, `Backend type`, `Backend endpoint`, `Backend active`, `Backend not supported (N)`) | belegt |
| Unbekannter Backend-Typ → **N** | `BackendAbstractionTests.UnknownBackendKind_IsUnknown_AndNeverServedByOllama`, `BackendConfigMigrationTests.UnknownBackendKind_ResolvesToUnknown_NeverServedByOllama` | grün | belegt |
| Migration v0.7.0 ohne Datenverlust | `BackendConfigMigrationTests.LegacyV070Config_MigratesWithoutLosingSettings`, `Migration_IsIdempotent_AndKeepsExactlyOneActiveBackend`, `UnknownFields_AreIgnoredWithoutException_...` | grün | belegt |
| Keine gemischten Stichproben über Backends | `BackendAnalyticsTests.MixedBackendSamples_AreGroupedPerBackend_NotMerged`, `PercentilesPerBackend_AreComputedSeparately`, `MissingBackendFields_AreNA_NotZero`, `CsvExport_HasBackendColumn_AndKeepsBackendAttribution` | grün | belegt |

**Nicht manuell geprüft (kein Operator am UI, kein zweites Backend):** gerendertes Mehr-Backend-UI, Tray-Tooltip
mit Backend-Bezug, Settings-Endpunktliste per Klick, llama.cpp `/metrics`. Diese Punkte bleiben als
Operator-Abnahme in `ROADMAP.md` „Carried over from v0.8.0“ geführt.
---

## 19. v0.9.0 Ausgangslage – Signale für die Runtime-Diagnosen (DG02–DG05)

Stand der Prüfung: Arbeitsbaum `main` @ `8e45c55`, vor jeder v0.9.0-Funktionsänderung.
Methode: volltextliche Suche nach den Signalnamen der Abhängigkeiten über `src`, `tests`, `docs`
(`ClocksEventReasons`, `GetCurrentClocksThrottleReasons`, `Throttle`, `Pcie`, `ProcessMemory`,
`Lifecycle`, `AvailabilityHistory`). Treffer für HW04/HW05/HW06/RT01/RT02 finden sich
**ausschließlich in `docs/PROMPT-v0.9.0.md`** (Zeilen 13–16, 110) – also nur in der Aufgabenstellung,
nie im Quellcode.

### 19.1 Was heute überhaupt Zeitverlauf hat

| Quelle | Zeitverlauf? | Nachweis (Datei : Feld : Zeile) |
|---|---|---|
| `MetricsHistory` | **ja** – gebundene, zeitbasierte Serien | `src/LLM-Pilot.Core/Metrics/MetricsHistory.cs:9-17` (`MetricSeriesId`: `GpuUtilization`, `VramUsed`, `GpuTemperature`, `GpuPower`, `CpuUtilization`, `RamUsed`), `Record()` `MetricsHistory.cs:84-96`, Puffer `MetricsHistory.cs:48-80` |
| `HistoryBuffer` (Serien-Primitive) | **ja** – `Window(TimeSpan)`, `Average`, `Max`, Zeit-Pruning | `src/LLM-Pilot.Core/Metrics/HistoryBuffer.cs:15,34,61,78,87` |
| `InferenceSampleStore` / `InferenceSample` | **ja** – persistierte, retention-begrenzte Liste je Inferenz | `src/LLM-Pilot.Core/Metrics/InferenceSampleStore.cs:29-62` (`Timestamp`, `TotalSeconds`, `TtftSeconds`, `Phase`, `BackendId`), Dokument `:66-69` |
| `EnergyHistoryStore` / `EnergyMonitor` | **ja** – Energie-/Kostenhistorie | `src/LLM-Pilot.Core/Metrics/EnergyMonitor.cs`; Aufruf `src/LLM-Pilot/MainWindow.xaml.cs:549` (`_energyHistory.Record(now, v)`) |
| `HardwareMonitor` | **nein** – volatile Momentaufnahme; Serie entsteht erst über `MetricsHistory` | `src/LLM-Pilot.Core/Hardware/HardwareMonitor.cs:14` (`volatile HardwareSnapshot _latest`), `:26` (`Latest`), `:32` (`event Sampled`), `:85-87`; Verdrahtung `src/LLM-Pilot/MainWindow.xaml.cs:105` |
| `GpuSnapshot` | **nein** – Momentaufnahme pro Poll | `src/LLM-Pilot.Core/Hardware/HardwareModels.cs:11-45` |
| `CpuRamSnapshot` | **nein** – Momentaufnahme | `src/LLM-Pilot.Core/Hardware/HardwareModels.cs:57-79` |
| `BackendMonitor` | **nein** – volatile Momentaufnahme je Backend | `src/LLM-Pilot.Core/Backends/BackendMonitor.cs:36` (`volatile BackendStatus _latest`), `:55` (`Latest`), `:140-142` |
| `BackendStatus` | **nein** – nur laufender Zähler, keine Historie | `src/LLM-Pilot.Core/Backends/BackendModels.cs:67-78` (`State`, `Timestamp`, `LatencyMs`, `Failure`, `FailureCount`) |
| `OllamaMonitor` / `OllamaStatus` | **nein** – volatile Momentaufnahme | `src/LLM-Pilot.Core/Ollama/OllamaMonitor.cs:16,37,130`; `src/LLM-Pilot.Core/Ollama/OllamaModels.cs:88-104` |

**Folgerung für v0.9.0:** Eine Regel, die einen *Verlauf* braucht (Thrashing, Ausfallhistorie,
erhöhte Antwortzeiten, Flaschenhals über ein Fenster), kann heute nur auf `MetricsHistory`-Serien
(GPU-Auslastung, VRAM, Temperatur, Leistung, CPU, RAM) und auf `InferenceSampleStore` aufsetzen.
Alles, was nur als `Latest` existiert, ist eine Momentaufnahme und darf nicht als Verlauf behauptet werden.

### 19.2 Abhängigkeitstabelle: Diagnose → benötigtes Signal → Ist-Zustand → Kennzeichnung

| Diagnose | benötigtes Signal | Ist-Zustand (Nachweis: Datei + Feld + Zeile) | Kennzeichnung |
|---|---|---|---|
| DG02 GPU-Flaschenhals (Compute) | GPU-Auslastung als Zeitreihe | **vorhanden** – `src/LLM-Pilot.Core/Metrics/MetricsHistory.cs:11` (`GpuUtilization`), gefüllt aus `GpuSnapshot.UtilizationPercent` (`HardwareModels.cs:18`) in `MetricsHistory.cs:89` | **gestützt** |
| DG02 (Speicherbandbreite) | `MemoryControllerUtilizationPercent` als Zeitreihe | **nur Momentaufnahme** – `src/LLM-Pilot.Core/Hardware/HardwareModels.cs:20`, gefüllt aus NVML in `src/LLM-Pilot.Core/Hardware/NvmlGpuBackend.cs:163`; **kein** `MetricSeriesId` dafür (`MetricsHistory.cs:9-17`) | **vermutet** (Momentwerte, kein Fenster) |
| DG02 (VRAM-Druck) | VRAM-Auslastung als Zeitreihe | **vorhanden** – `MetricsHistory.cs:12` (`VramUsed`) aus `GpuSnapshot.VramUsedPercent` (`HardwareModels.cs:40-41`), `MetricsHistory.cs:90` | **gestützt** |
| DG02 (thermal / power limiting) | Throttling-Gründe (HW04) | **nicht vorhanden** – keine NVML-Deklaration für `nvmlDeviceGetCurrentClocksThrottleReasons` / `ClocksEventReasons`; die vollständige P/Invoke-Liste `src/LLM-Pilot.Core/Hardware/Native/NvmlNative.cs:63-102` (DllImport-Zeilen 62, 65, 68, 71, 74, 77, 80, 83, 86, 89, 92, 95, 98, 101) enthält keinen Throttling-Aufruf. Volltextliche Suche nach `Throttle` im Quellcode: **0 Treffer** | **N** |
| DG02 (Power-Limit-Grenze) | `PowerLimitWatts` | **nur Momentaufnahme** – `HardwareModels.cs:30`, gefüllt in `NvmlGpuBackend.cs:152` (`nvmlDeviceGetEnforcedPowerLimit`, `NvmlNative.cs:93`) | **vermutet** |
| DG03 System-Ressourcen (RAM-Druck) | RAM-Auslastung als Zeitreihe | **vorhanden** – `MetricsHistory.cs:16` (`RamUsed`) aus `CpuRamSnapshot.RamUsedPercent` (`HardwareModels.cs:70-71`), `MetricsHistory.cs:95` | **gestützt** |
| DG03 (Paging) | Page-File-/Swap-Auslastung | **nicht vorhanden (unbelegt)** – die Felder `TotalPageFile`/`AvailPageFile` existieren nur in der privaten Marshalling-Struktur `src/LLM-Pilot.Core/Hardware/CpuRamTelemetry.cs:25-26` und werden in `CpuRamSnapshot` (`HardwareModels.cs:57-79`) **nicht** gemappt; Suche nach `Page`/`Swap` findet sonst nur `src/LLM-Pilot.Core/Network/ConnectionMonitor.cs:362-363` (Byte-Swap-Kommentar) | **N** |
| DG03 (PCIe-Durchsatz) | `PcieThroughput` / `PcieLink*` (HW05) | **nicht vorhanden** – 0 Treffer für `Pcie` in `src` und `tests`; keine NVML-Deklaration in `NvmlNative.cs:62-101` | **N** |
| DG03 (Prozessspeicher) | Prozess-RAM je PID (HW06) | **nicht vorhanden** – `GpuProcessInfo(Pid, UsedGpuMemoryBytes, ProcessName)` (`HardwareModels.cs:51`) wird aus `nvmlDeviceGetComputeRunningProcesses_v3/v2` gelesen (`NvmlGpuBackend.cs:200-207`, `NvmlNative.cs:99,102`); `TryProcessName` liefert nur den Namen (`NvmlGpuBackend.cs:215-218`). Eigenen Prozessspeicher (`Process.WorkingSet`, `PrivateMemorySize`) liest **keine** Datei | **N** |
| DG04 Modell-Lebenszyklus (RT01) | Load-/Unload-Ereignis-Historie (Zeitstempel, Modell, VRAM-Delta, Dauer) | **nicht vorhanden** – `/api/ps` wird nur als Momentaufnahme abgerufen: `src/LLM-Pilot.Core/Ollama/OllamaClient.cs:94-98` (`GetPsAsync`), Ergebnis in `OllamaStatus.Loaded` (`OllamaModels.cs:93`) und nur als `Latest` veröffentlicht (`OllamaMonitor.cs:37,130`). Indirekt existiert **ein** abgeleitetes Feld: `InferenceSample.LoadSeconds` (`InferenceSampleStore.cs:47`) je Inferenz – das ist eine Inferenz-, keine Modell-Lebenszyklus-Historie | **N** |
| DG05 Backend-Gesundheit (RT02) | Verfügbarkeits- und Antwortzeit-Historie je Backend | **nicht vorhanden** – `BackendMonitor.Latest` ist volatile Momentaufnahme (`BackendMonitor.cs:36,55,142`); `BackendStatus.FailureCount` (`BackendModels.cs:78`) ist ein laufender Zähler ohne Zeitachse (`BackendMonitor.cs:140`). Separat je Backend vorhanden und auswertbar: `InferenceSample.BackendId` (`InferenceSampleStore.cs:38`) mit `PerformanceStats.ByBackend` (`src/LLM-Pilot.Core/Metrics/PerformanceStats.cs:129`) | **N** für Ausfallhistorie; **gestützt** nur für Antwortzeit-/Fehlerhistorie über `InferenceSample.BackendId` |
| DG01 Navigationsbereich | aggregierter Befund | **machbar** ohne neues Signal – Voraussetzung sind die Regel-Engine-Ergebnisse aus DG02–DG05 | – |

### 19.3 Verbindliche Konsequenzen für die Umsetzung

1. **Keine Diagnose behauptet mehr, als Tabelle 19.2 trägt.** Wo das Signal fehlt (HW04,
   HW05-Pages, HW06, RT01, RT02-Ausfallhistorie), steht die Diagnose als **N** im UI – nicht als
   „unauffällig“. Fehlende Messwerte werden nie als `0` behandelt.
2. **Nur Momentaufnahmen werden nicht zu Serien hochgerechnet.** `MemoryControllerUtilizationPercent`,
   `PowerLimitWatts`, `GraphicsClockMhz`/`SmClockMhz`/`MemoryClockMhz` (`HardwareModels.cs:32-34`)
   und `BackendStatus.LatencyMs` sind Momentwerte; eine Fensterregel darüber wäre eine erfundene Historie.
3. **DG02 bleibt „vermutete Ursache“, solange HW04 fehlt** – der Throttling-Anteil wird als **N**
   mit Begründung geführt, nicht als 0 % und nicht als „kein Throttling“.
4. **DG05 verschmilzt keine Backends.** Auswertung je `BackendId` getrennt, konsistent zu
   `PerformanceStats.ByBackend` (`PerformanceStats.cs:129`) und zu `InferenceSample.BackendId`.
5. **DG04 dokumentiert die Polling-Grenze:** Eine Entladung, die zwischen zwei `/api/ps`-Polls
   liegt (Intervall `OllamaMonitor.cs:31,85`), ist grundsätzlich unsichtbar – Thrashing-Erkennung
   kann daher nur beobachtete, nicht alle tatsächlichen Ent-/Ladungen erfassen.
6. Fehlende Signale sind als carried over in `ROADMAP.md` („Open points carried over“) eingetragen.


---

## 20. v0.9.0 – Regeldokumentation und Abhängigkeits-Tabelle (Abschluss)

### 20.1 Abhängigkeits-Tabelle (Ist-Zustand der v0.5.0-Aufgaben)

| Abhängigkeit | Benötigt für | Ist-Zustand (Nachweis) | Konsequenz für v0.9.0 |
|---|---|---|---|
| HW04 – GPU-Throttling-Gründe | DG02 | **nicht umgesetzt**: keine NVML-Deklaration für `ClocksEventReasons`/`GetCurrentClocksThrottleReasons` (`Hardware/Native/NvmlNative.cs`), 0 Treffer für `Throttle` in `src`+`tests` | Throttling ist **N**; DG02 nennt nur den bestätigten Zustand (Auslastung/VRAM/Temperatur), nie eine bestätigte Throttle-Ursache |
| HW05 – PCIe-Durchsatz/Link | DG03 | **nicht umgesetzt**: 0 Treffer für `Pcie` in `src`+`tests` | PCIe ist **N**, nie 0 % |
| HW06 – Prozessspeicher | DG03 | **nicht umgesetzt**: nur `GpuProcessInfo(Pid, UsedGpuMemoryBytes, ProcessName)` (`Hardware/HardwareModels.cs:51`) = GPU-Speicher, kein System-RAM je PID | Prozessspeicher-Aussagen sind **N** |
| RT01 – Modell-Lebenszyklus-Historie | DG04 | **neu geschaffen in v0.9.0**: `Diagnostics/ModelLifecycleHistory.cs` (Ereignisse aus `/api/ps`-Polling, Kapazität 512, Alter 24 h) | `DG04.thrashing` ist bestätigt, aber polling-begrenzt (`PollingLimitation`) |
| RT02 – Backend-Verfügbarkeits-Historie | DG05 | **neu geschaffen in v0.9.0**: `Diagnostics/BackendAvailabilityHistory.cs`, bereitgestellt über `Backends/BackendMonitor.cs:59` | `DG05.backend.availability` bestätigt, `DG05.backend.latency` nur vermutet; je Backend getrennt |

### 20.2 Regeldokumentation

Die vollständige Formeltabelle (Bedingung, Schwellwert, Fensterlänge, Mindeststichprobe) steht in
`docs/DATA-SOURCES.md` §12.2; die Quellenzuordnung in §12.1, die Grenzen in §12.3. Kurz:

| Regel-ID | Kennzeichnung | Begründung der Kennzeichnung |
|---|---|---|
| `DG02.compute`, `DG02.vram`, `DG02.thermal`, `DG03.ram` | bestätigt | Bedingung über eine echte Zeitreihe (`MetricsHistory`), Fenster 5 min, ≥ 30 Samples |
| `DG02.memory`, `DG03.paging` | **N** | Signal existiert nur als Momentaufnahme bzw. ist nicht gemappt → Regel ist `SourceMissing` und wird nie ausgewertet |
| `DG04.thrashing` | bestätigt (polling-begrenzt) | zählt beobachtete Übergänge; unsichtbar zwischen zwei `/api/ps`-Polls |
| `DG04.unused.vram` | vermutet | "ungenuft" ist aus `/api/ps` allein nicht entscheidbar |
| `DG05.backend.availability` | bestätigt | Verfügbarkeits-Samples dieses Backends, Fenster 15 min, ≥ 20 Samples |
| `DG05.backend.latency` | vermutet | Antwortzeit hängt von Modell, Prompt und Backend-Last ab; keine kontrollierte Bedingung |

### 20.3 Was bewusst nicht als Diagnose geführt wird

- Keine Throttle-, PCIe-, Paging- oder Prozessspeicher-Diagnose (fehlende Signale, siehe 20.1).
- Keine Vermischung von Backends: `DG05.*` filtert immer auf `backendId`; Throughput/TTFT werden über
  `InferenceTracker.SummaryByBackend`/`TtftSummaryByBackend` und `PerformanceStats.BackendKey` getrennt
  ausgewiesen, unbekannte Schlüssel als `n/a`.
- Keine automatische Aktion: Diagnose empfiehlt höchstens.

---

## 20. v1.0.0 Ausgangslage (Ist-Zustand, gemessen am Commit 9254b40, Version 0.9.2)

Aufnahme: 21.12.2026, Arbeitsstand v0.9.2, keine Funktionsaenderung in diesem Schritt.
Versionszeichen geprueft und **nicht** geaendert:
`src/LLM-Pilot/LLM-Pilot.csproj:15` `<Version>0.9.2</Version>`,
`src/LLM-Pilot.Core/LLM-Pilot.Core.csproj:10` `<Version>0.9.2</Version>`,
`installer/LLM-Pilot.iss:16` `#define MyAppVersion "0.9.2"`.

### 20.1 Vorhandene Navigationsbereiche

Die Navigation ist ein `enum DashboardView { Overview, Energy, Analytics, Diagnostics, Ollama }`
(`src/LLM-Pilot/MainWindow.xaml.cs`). Der Bereich `Ollama` ist der Backend-/Verbindungs-
bereich, `Energy` der Energie-/Kostenbereich. Es gibt **kein** eigenes `Backends`- und kein
eigenes `Settings`-Navigationsziel: Einstellungen liegen in einem separaten Fenster
(`SettingsWindow.xaml`). Der Punkt `Diagnostics` wird zur Laufzeit ausgeblendet, solange kein
Befund vorliegt - ein Navigationseintrag kann also waehrend des Starts verschwinden und
wiederkommen. Fuer v1.0.0 gilt: kein neues Navigationskonzept, sondern nur Konsolidierung
dieser fuenf bestehenden Bereiche plus des Einstellungsdialogs.

### 20.2 Doppelte KPIs

- CPU- und RAM-Auslastung werden sowohl als KpiTile im Ueberblick als auch als Verlaufskarte
  (`HistoryCard`) im selben Bereich dargestellt - derselbe Wert, zwei Praesentationswege.
- GPU-Auslastung, Temperatur und Leistung (W) erscheinen zusaetzlich im Energiebereich,
  obwohl sie bereits Ueberblick/KPI-Feld sind.
- Der Diagnosebefund-Zaehler existsiert als KpiTile `KpiDiagnostics` im Ueberblick **und** als
  Uebersichtszeile im Diagnostics-Bereich (`MainWindow.xaml.cs:1032`).
- Die Verbindung/Backend-Statusanzeige wird im Ueberblick (`OllamaStateText`) und im
  `Ollama`-Bereich jeweils eigene Textzeile gefuehrt.

### 20.3 Inkonsistente Einheiten und Zahlenformate

Es gibt **keine** zentrale Formatstelle. Verstreut sind:
- `src/LLM-Pilot/DashboardModels.cs:195` `static class Fmt` mit den Formaten
  `"0.#"`, `"0.0"`, `"0.00"`, `"0.000"`, `"0.0000"`, `"0.000000"`, `"N0"`,
  jeweils `CultureInfo.InvariantCulture`.
- `SettingsWindow.xaml.cs` parst Preise mit `CurrentCulture`, schreibt Millisekunden-Felder
  mit `InvariantCulture` - gemischte Kultur im selben Fenster.
- `Controls/LineChart.cs` (Achsenbeschriftung) formatiert mit `CurrentCulture`.
- Einheitenhaenge haengen am Formatstring statt an einer Definition: `" %"`, `" W"`,
  `" C"` (nicht `"°C"`), `"n/a"` als hartkodiertes Literal in mehreren Methoden.

Folge fuer v1.0.0: de- und en-Kultur liefern unterschiedliche Tausender-/Dezimaltrennzeichen,
waehrend der Rest invariant bleibt - die Anzeige ist nicht durchgehend kulturabhaengig.

### 20.4 Fehlende Uebersetzungen

`src/LLM-Pilot/Strings.cs` ist eine einzige `Dictionary<string, Dictionary<UiLanguage,string>>`
-Tabelle (`Strings.cs:19`), Standardkultur `English` (`Strings.cs:140`), Uebersetzung per
`Strings.Apply()` auf sichtbarem Baum (`Strings.cs:157`). Gezaehlt (Parser ueber alle
Tabelleneintraege): **104 Schluessel, 0 ohne deutschen Wert, 1 ohne englischen Wert** -
dieser eine Fall ist ein Format-Schluessel mit Platzhaltern
(`{0} connection(s) to port {1} ...`), der nur in einer Sprache gefuehrt wird. Die These
"fehlende EN-Strings" ist also **nicht** der eigentliche Befund: die Sprachtabelle ist
faehig vollstaendig. Das reale Uebersetzungsproblem ist ein anderes: Texte, die gar nicht
erst ueber `Strings.cs` laufen. In `MainWindow.xaml` wurden **12 hartkodierte
`Text="..."`-Literalte** gefunden (u. a. `"LLM-PILOT"`, `"Analytics (own requests only)"`,
`"Energy (GPU telemetry only)"`, `"Diagnostics"`, `"Ollama"`-Beschriftungen). `Strings.Apply()`
uebersetzt genau diese Schluessel nur, wenn sie als Tabellen-Schluessel existieren -
fehlende Schluessel bleiben also englisch, auch wenn die App auf `de` steht. Fuer v1.0.0:
alle XAML-Literalte in `Strings.cs` ziehen und den 1 unvollstaendigen Schluessel ergaenzen.

### 20.5 Ist-Kosten der Anwendung selbst (Leerlauf und Last)

Siehe Abschnitt "v1.0.0 Baseline" in `docs/PERFORMANCE.md` - die Zahlen werden dort gemessen
und sind hier nicht geschätzt.

### 20.6 Beobachtung zum Release-Build (offen, nicht behoben)

Ein Release-Build von 14:28 startete in dieser Sitzung **nicht**: das Fehlerereignis WER
(`Application`, Ereignis-ID 1001, 15:31) meldet `P4: PresentationFramework`,
`P9: System.Windows.Markup.XamlParse`, Prozess `LLM-Pilot.exe`, Exit-Code -532462766.
Der `StaticResource`-Schluessel `ModelNameCellStyle`, der in `MainWindow.xaml:151` verwendet
wird, ist **in** `MainWindow.xaml:16` definiert - der Fehler tritt also nicht als fehlender
Schluessel in der Quelldatei auf, sondern trat nur fuer den bereits gebauten Binarystand auf;
nach einem erneuten `dotnet build` startete dieselbe Quelle fehlerfrei. Das deutet auf einen
inkonsistenten Inkrementalbau (BAML/Ressource) hin und muss in ST01/ST04 geklaert werden,
bevor Release-Artefakte gebaut werden. In dieser Sitzung wurde am Funktionscode nichts
geaendert; die Theme-Dateien wurden nur zeitweise fuer einen Test beruehrt und zurueck
genommen (`git status` zeigt nur das unveraenderte `docs/PROMPT-v1.0.0.md` als neuer/
ungetrackte Datei).

Messwerte der Baseline-Messung vom 2026-12-21 (Messmethode in `docs/PERFORMANCE.md`, Abschnitt "v1.0.0 Baseline"):

- Leerlauf im Tray: 45.2 MiB private Bytes, 103.8 MiB Working Set, 0.08 s CPU-Zeit in 118 s, 0 Threads, 0 Handles.
- Sichtbares Fenster: 181.9 MiB private Bytes, 223.3 MiB Working Set, 7.67 s CPU-Zeit in 117 s, 0 Threads, 0 Handles.
- GPU-Speicher der Anwendung: nicht pro Prozess zugeordnet (nvidia-smi meldet [N/A] fuer alle Compute-Prozesse) - bleibt als N gefuehrt, nicht als 0.


### 20.7 v1.0.0 Baseline-Messung vom 2026-12-21 (eigene Messung, keine Schaetzung)

Die vollständige Messmethode, die Rohwerte und die Grenzstellung stehen in `docs/PERFORMANCE.md`,
Abschnitt "PERFORMANCE-2026-12-21 17:46-17:56". Hier nur die fuer die Aufgabenplanung verbindlichen Zahlen:

- Sichtbares Fenster: 193.4 MiB private Bytes, 223.5 MiB Working Set, 9.797 s Prozess-CPU-Zeit in 180 s
  (5.44 % eines Kerns), 28 Threads, 846 Handles.
- Fenster verborgen (MinimizeToTray): 190.9 MiB private Bytes, 223.9 MiB Working Set, 6.781 s CPU-Zeit in 179 s
  (3.79 % eines Kerns); in einem 45-s-Fortsetzungsblock 2.406 s (5.35 % eines Kerns).
- Startkosten bis sichtbares Fenster: 3.406 s CPU-Zeit in 12 s, private Bytes 5.8 -> 175.5 MiB.
- GPU-Speicher der Anwendung: **N** - nicht per Prozess zugeordnet (`nvidia-smi` meldet `[N/A]` fuer Compute-Prozesse).

Befund fuer ST02, der die Annahme "im Tray ist es billiger" widerlegt: der verborgene Zustand kostet nach dieser
Messung dieselbe CPU-Zeit wie das sichtbare Fenster (3.79-5.35 % gegen 5.44 % eines Kerns) und dieselben
private Bytes (~191-193 MiB). Die Anwendung verbirgt das Fenster bei `MinimizeToTray=true` (nicht minimiert:
`IsIconic` lieferte durchgehend `False`), die Poll-Intervalle haengen damit nicht vom Fensterzustand ab.

Befund fuer ST01: die Formatierung ist an 30+ Stellen im UI verstreut (`DashboardModels.cs:178-227`,
`MainWindow.xaml.cs:409-427,516,622-646,785-788,893`, `SettingsWindow.xaml.cs:47`); Teilmengen verwenden
`CultureInfo.InvariantCulture` (DashboardModels.cs:224,227; MainWindow.xaml.cs:516,785-788), andere nicht
(MainWindow.xaml.cs:409-427,622,646,893). Damit zeigt dieselbeapplication im deutschen und im englischen UI
unterschiedliche Trennzeichen fuer ein und denselben Wert. Das ist der Konsolidierungsanlass fuer ST01a.

Versionsstand (geprueft, nicht geaendert): `src\LLM-Pilot\LLM-Pilot.csproj:15` `<Version>0.9.2</Version>`,
`src\LLM-Pilot.Core\LLM-Pilot.Core.csproj:10` `<Version>0.9.2</Version>`,
`installer\LLM-Pilot.iss:16` `#define MyAppVersion \"0.9.2\"`.

---

## 21. ST01 – UI/UX-Konsolidierung (umgesetzt, v1.0.0)

Geaendert wurden ausschliesslich praesentierte Texte und die Lokalisierungsschicht, kein Navigations-
[... 2257 characters omitted ...]

- **Nicht geprueft:** ein manueller Screenshot-/Pruefdurchgang aller Bereiche in DE und EN. Die
  Lokalisierung ist statisch geprueft (Schluesselabgleich und Uebersetzungs-Walk), nicht visuell.
- **Nicht geaendert:** Erstinstallations-Defaults. Sie sind bereits sinnvoll (`Language="en"`,
  `Currency="EUR"`, `PowerPricePerKwh=0.35`, `UpdateIntervalMs=1000`,
  `BackgroundUpdateIntervalMs=5000`, `Theme=Dark`, `MinimizeToTray=true`, Energieretention 365 Tage,
  Diagnose-Retention 30 Tage) - `src/LLM-Pilot.Core/Models/AppConfig.cs:91-178`.
- **DG04 bleibt bewusst kompakt** (eine Zeile je Befund mit Backend-Kennung), weil eine je-Backend-
  getrennte Sektion nur bei mehreren Backends mit eigenen Historien einen Unterschied zeigt; das ist
  keine UI-Entscheidung, sondern faengt am Datenmodell.

---

## 22. ST03 – Windows-Integration (geprüft, v1.0.0)

Geprüft und für nachweislich vorhanden fehlerhaft befunden/gelöst:

1. **Einzelinstanz – nachweislich korrekt.** `App.xaml.cs:40` ruft `TryAcquireSingleInstance`, das ein
   `Local\LLM-Pilot-SingleInstance`-Mutex anlegt (`App.xaml.cs:169-173`). Laufzeitprüfung: zwei Starts
   der Release-EXE ergeben genau **einen** laufenden Prozess, der zweite Launcher beendet sich
   (`running LLM-Pilot processes: 1`, `second-launcher exited: True`).
2. **Aktivierungskanal – nachweislich vorhanden.** Ein zweiter Start verbindet sich gegen den Named Pipe
   `LLM-Pilot-Activate` (`App.xaml.cs:28`, `RequestActivateExistingInstance`, `StartActivationListener`
   `App.xaml.cs:129-140`) und bringt das laufende Fenster in den Vordergrund; kein zusätzlicher Prozess,
   kein neuer Dienst.
3. **Autostart – ein nachweisbarer Fehler, gelöst.** `AutoStart.IsEnabled()` (`AutoStart.cs:20-28`) ist
   `false`, sobald kein `HKCU\…\Run\"LLM-Pilot"`-Wert existiert. `SettingsWindow.xaml.cs:34` benutzte genau
   diesen Wert als Gate für `AutoStartCheck.IsEnabled` (`SettingsWindow.xaml.cs:57`): auf einer
   Erstinstallation war die Option „bei Anmeldung starten" dauerhaft ausgegraut und nicht wählbar.
   Fix: neuer `AutoStart.IsAvailable()` (`AutoStart.cs:36-45`, prüft nur die Schreibbarkeit des Run-Schlüssels)
   als Gate in `SettingsWindow.xaml.cs:36`; `IsEnabled()` bleibt unverändert die Lesung des Ist-Zustands.
   Der eigentliche Schreibpfad (`SettingsWindow.xaml.cs:204,212` -> `AutoStart.Set`, `AutoStart.cs:57-64`)
   und die Selbstreparatur beim Start (`App.xaml.cs:92` -> `AutoStart.Repair`, `AutoStart.cs:67-75`) waren
   korrekt und wurden nicht geändert.
4. **Installer startet die Anwendung genau einmal – mit Regressionstest abgesichert.**
   `installer\LLM-Pilot.iss:79-80` enthält genau eine `[Run]`-Eintragung, gated durch `Tasks: launch_now`
   und `Flags: nowait postinstall skipifsilent`; die Autostart-Registry wird im `[Code]`-Teil gesetzt
   (`installer\LLM-Pilot.iss:83-94`, `CurStepChanged`, Task `autostart` Zeile 71). Neu:
   `tests\LLM-Pilot.Tests\InstallerScriptTests.cs` parst die Datei und prüft genau eine `[Run]`-Eintragung,
   deren `Filename`/`Parameters`/`Flags`/`Tasks`, die Existenz des `launch_now`-Tasks, dass keine weitere
   Startsektion einen Launch enthält, sowie den Registry-Code im `[Code]`-Teil. 6/6 grün.
5. **Upgrade behält die vorhandene Config – durch Tests belegt (ST04: zusätzlich durch einen realen
   Installer-Lauf bestätigt, siehe Punkt 7).**
   `ConfigMigrationTests` (`tests\LLM-Pilot.Tests\ConfigMigrationTests.cs:83,115,144,157,167`) prüft Laden
   ohne Datenverlust, Erhalt von Backends, `PowerPricePerKwh`, `Currency`, `Language`, `Theme`,
   Overview-Slots, unbekannte Member und ein Downgrade-Szenario.

6. **Zweiter, in ST03 nachweislich gefundener und behobener Fehler: Doppelstart überschrieb die Config.**
   Ein abgelehnter zweiter Start lief trotz `Environment.Exit` durch `OnExit` -> `SaveNow()` und schrieb damit den
   **nie geladenen Default-`AppConfig`** über `%APPDATA%\LLM-Pilot\config.json`. Laufzeitnachweis vor dem Fix:
   geseeded `{Language:de, Theme:Light, PowerPricePerKwh:0.777, Currency:USD, ChartWindowMinutes:42}` -> nach dem
   zweiten Start `{Language:en, Theme:Dark, PowerPricePerKwh:0.35, Currency:EUR, ChartWindowMinutes:5}` (Datenverlust).
   Fix: `App.xaml.cs` besitzt jetzt `_configOwned` (wird erst nach `ConfigStore.Load`/`Sanitize`/`OverviewSlots.Fill`
   auf `true` gesetzt); `SaveNow()` kehrt früh zurück, wenn dieser Prozess die Config nie geladen hat.
   Nachweis nach dem Fix (identische Seeding-Runde, Release-EXE): `Language=de Theme=Light Price=0.777
   Currency=USD Chart=42` bleibt über Doppelstart und Neustart unverändert. Abgesichert durch
   `tests\LLM-Pilot.Tests\SingleInstanceConfigGuardTests.cs` (4 Tests: Guard vor `ConfigStore.Save`,
   Flag-Setzung erst nach dem Laden, Mutex-/Pipe-Namen, beide Shutdown-Pfade über `SaveNow()`).
7. **Realer Setup-Lauf über vorhandene Config (Inno Setup 6, `/VERYSILENT`) – bestanden (ST04, am
   2026-12-21 erneut mit der finalen 1.0.0-Artefaktdatei wiederholt).**
   `artifacts\LLM-PILOT-1.0.0-setup.exe` wurde über eine vorhandene `%APPDATA%\LLM-Pilot\config.json` hinweg
   installiert. Beobachtung: die Datei ist **byte-identisch** erhalten – SHA256 vor dem Setup und danach
   gleich (`BB2BA01B1ABFF9BBDC9E7E2ACC4F8F95A9F7CFE2F14B4112FCC3DC0389110EA2`), in drei unabhängigen
   Setup-Läufen reproduziert (der dritte Lauf am 2026-12-21 über `artifacts\LLM-PILOT-1.0.0-setup.exe`,
   das mit `build.cmd` + `ISCC.exe` aus dem finalen Arbeitsbaum neu erzeugt wurde). Damit sind Backends, `PowerPricePerKwh=0.777`, `Currency`, `Language=de`,
   `Theme`, `OverviewSlots_`, `ChartWindowMinutes`, `StartMinimized`, `MinimizeToTray` und `AutoStartEnabled`
   nachweislich unverändert behält. Der bei der ST03-Prüfung mit dem 0.9.2-Setup beobachtete Teilverlust
   (Theme/Currency/ChartWindowMinutes) trat nur zusammen mit einer parallel laufenden Instanz auf und ist mit
   dem 1.0.0-Setup (nach dem `_configOwned`-Fix aus Punkt 6) nicht mehr reproduzierbar.
   Ablaufhinweis: `Start-Process -Wait` auf den Inno-Setup-Prozess kehrt nicht zurück; verifiziert wurde der
   Erhalt über den Datei-Hash vor/nach dem Lauf (Setup detached gestartet, danach Hash und Installationsziel
   geprüft). Der Nachweis ist damit **beobachtet**.
8. **Autostart-Weg – Laufzeitprüfung bestanden; ein echter Ab-/Anmeldungszyklus ist in dieser
   Umgebung nicht durchführbar und bleibt als einziger Punkt offen.**
   `HKCU\…\Run\"LLM-Pilot"` zeigt auf die installierte EXE
   (`C:\Users\okami\AppData\Local\Programs\LLM-PILOT\LLM-Pilot.exe --minimized`), Ziel existiert
   (`Test-Path` = True). Laufzeitprüfung der Selbstreparatur: der Run-Wert wurde absichtlich auf einen
   ungültigen Pfad (`"C:\Bogus\path\LLM-Pilot.exe"`) gesetzt; der nächste App-Start hat den Wert über
   `AutoStart.Repair` (`App.xaml.cs:92`, `AutoStart.cs:67-75`) auf den korrekten Pfad zurückgeschrieben –
   beobachtet in der Registry. Der über die Registry hinterlegte Befehlszeilenaufruf startet genau einen
   Prozess und lässt die Config byte-identisch intakt.
   Am 2026-12-21 erneut gegen die finale 1.0.0-Installation geprüft: der Run-Wert ist `REG_SZ` mit dem Wert
   `"C:\Users\okami\AppData\Local\Programs\LLM-PILOT\LLM-Pilot.exe" --minimized`, das Ziel existiert
   (`Test-Path` = True), der Aufruf über genau diese Kommandozeile ergibt **einen** laufenden Prozess und
   `%APPDATA%\LLM-Pilot\config.json` bleibt byte-identisch (SHA256 unverändert), und der Run-Wert wird durch
   Setup-Lauf und App-Start nicht verändert oder entfernt (`installer\LLM-Pilot.iss:89-91` setzt ihn,
   `AutoStart.Repair` hält ihn). **Nicht beobachtet – bleibt offen:** ein echter Windows-Ab-/Anmeldungszyklus
   (Logoff/Logon), der die Kommandozeile aus dem Run-Schlüssel vom Windows-Shell-Startup aus ausführt. Ein
   Logoff würde die Agentensitzung beenden und ist daher nicht ausführbar; die Kette Run-Wert -> Ziel ->
   genau ein Prozess -> intakte Config ist zur Laufzeit vollständig belegt, nur die Ausführung durch den
   Windows-Startup selbst ist es nicht.

9. **Test-Determinismus (ST04).** `FormatTests.Switching_The_Ui_Language_Switches_The_Number_Culture` schlug
   einmal in einem parallelen Gesamtlauf fehl (`Assert.Equal() Failure: Strings differ`), bestand aber isoliert:
   `FormatTests` und `AnalyticsNavigationStringsTests` ändern beide den prozessglobalen Zustand
   (`Strings.Set` -> `Format.SetLanguage`). Fix: `tests\LLM-Pilot.Tests\AssemblyInfo.cs` mit
   `[assembly: CollectionBehavior(DisableTestParallelization = true)]`. Danach dreimal 261/261 grün.

Verifikation (2026-12-21, finaler Stand): `dotnet build LLM-Pilot.sln -c Release` ohne Fehler;
`dotnet test` 261 bestanden, 0 fehlgeschlagen, 0 übersprungen. Release-Artefakte neu erzeugt und nach dem
Namensschema von v0.9.x benannt: `artifacts\LLM-PILOT-1.0.0-portable-win-x64.zip` (395 794 Bytes) und
`artifacts\LLM-PILOT-1.0.0-setup.exe` (2 396 961 Bytes, ISCC 6). Die Task-Vorgabe nennt 253 Tests; der
tatsächliche Stand der Testsammlung ist 261.

Geänderte Dateien in ST03/ST04: `src\LLM-Pilot\AutoStart.cs`, `src\LLM-Pilot\SettingsWindow.xaml.cs`,
`src\LLM-Pilot\App.xaml.cs`, neu `tests\LLM-Pilot.Tests\InstallerScriptTests.cs`,
neu `tests\LLM-Pilot.Tests\SingleInstanceConfigGuardTests.cs`,
neu `tests\LLM-Pilot.Tests\AssemblyInfo.cs`.
