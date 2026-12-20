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
