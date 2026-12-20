# LLM-PILOT – Data Sources

Every metric shown by the application originates from exactly one of the sources below.
Status codes: **D** = directly available, **C** = computed by LLM-PILOT, **N** = not available.

---

## 1. Source inventory

| # | Source | Type | Access | Licence / attribution | Used for |
|---|---|---|---|---|---|
| S1 | `C:\Windows\System32\nvml.dll` (NVIDIA Management Library) | native DLL | P/Invoke (`NativeLibrary.TryLoad`) | NVIDIA driver component, redistributed by the driver installer; no code copied | F02 GPU metrics, F07 GPU energy |
| S2 | Ollama HTTP API `http://127.0.0.1:11434` (v0.40.21) | REST / NDJSON | `HttpClient`, configurable base URL | Ollama, MIT (server) – no code copied | F03, F04, F05 |
| S3 | Windows TCP connection table | OS API | `IPGlobalProperties.GetActiveTcpConnections()` (fallback `Get-NetTCPConnection`) | Windows 11 built-in | F06 |
| S4 | WMI / Performance counters | OS API | `System.Management` (`Win32_Processor`, `Win32_OperatingSystem`) | Windows built-in | F02 CPU + RAM |
| S5 | `GlobalMemoryStatusEx` | Win32 P/Invoke | `kernel32.dll` | Windows built-in | F02 RAM (low overhead alternative to WMI) |
| S6 | Lüfter-Pilot 0.8.0 (`C:\tools\src\LuefterPilot`) | source code | adapted files | **Apache-2.0**, © 2026 Robert Backhaus, upstream `https://github.com/robertbackhaus-a11y/LuefterPilot` | F01 tray, autostart, config, history buffers, build scripts |
| S7 | ollama-top (`https://github.com/glueck-it/ollama-top`) | reference implementation | read-only reference, no code reuse | **MIT**, © 2026 Frank Glück (Glück IT), `https://dozent.net` | metric semantics for F05 (tokens/s, statistics) |

Not used: LibreHardwareMonitorLib 0.9.6 (see ANALYSIS §5), `nvidia-smi.exe` process spawning,
any database, any web server.

---

## 2. Ollama endpoints – verified request/response contract

Base URL configurable (F09). All rows were executed against the live server on this host.

### 2.1 `GET /api/version` → 200
```json
{"version":"0.40.21"}
```
Used for: reachability probe + version display.

### 2.2 `GET /api/tags` → 200
```json
{"models":[{"name":"…","model":"…","modified_at":"2026-12-12T17:33:42.42+01:00",
  "size":24750264767,"digest":"d6d3deeca27134af015d1ab4d57…",
  "details":{"parent_model":"","format":"gguf","family":"qwen4exp","families":["qwen4exp"],
             "parameter_size":"56.4B","quantization_level":"Q4_K_M","context_length":262144,
             "embedding_length":…, "runner":"llamacpp"},
  "capabilities":["completion","vision","tools","thinking"]}]}
```
Used for: installed models list, size, architecture, quantisation, capabilities.

### 2.3 `GET /api/ps` → 200
```json
{"models":[{"name":"qwen4:35b-a3b-q4_K_M","model":"…","size":22271922010,
  "digest":"…","details":{"parent_model":"","format":"gguf","family":"qwen4exp",
                          "families":["qwen4exp"],"parameter_size":"56.4B",
                          "quantization_level":"Q4_K_M"},
  "expires_at":"2026-12-19T22:56:13.05+01:00","size_vram":22271922010,
  "context_length":65536,"runner":"llamacpp"}]}
```
Used for: loaded models, keep-alive expiry, per-model VRAM, context length.
Computed: CPU-resident size = `size - size_vram`.

### 2.4 `POST /api/show` body `{"model":"<name>"}` → 200
Top-level keys observed: `thinking`, `license`, `parameters`, `template`, `renderer`, `parser`,
`template_source`, `details`, `model_info`, `projector_info`, `capabilities`, `modified_at`, `requires`.
`model_info` is a flat map of `<arch>.*` keys (e.g. `qwen4exp.block_count`,
`qwen4exp.context_length`, `tokenizer.ggml.eos_token_id`).
Used for: model detail view (architecture, parameter count, context, template).

### 2.5 `POST /api/generate` (stream) → 200, NDJSON
Per chunk: `model`, `created_at`, `response`, `thinking`, `done`.
Final line adds: `done_reason`, `context[]`, `total_duration`, `load_duration`,
`prompt_eval_count`, `prompt_eval_cached_count`, `prompt_eval_duration`, `eval_count`,
`eval_duration` (all durations in nanoseconds).
Used for: load/unload control (`keep_alive`), self-issued inference metrics.

### 2.6 `POST /api/chat` (stream) → 200, NDJSON
Per chunk: `model`, `created_at`, `message{role,content,thinking}`, `done`.
Final line adds: `done_reason`, `total_duration`, `load_duration`, `prompt_eval_count`,
`prompt_eval_cached_count`, `prompt_eval_duration`, `eval_count`, `eval_duration`
(no `context` array).

### 2.7 Not available / not usable

| Route | Observed | Consequence |
|---|---|---|
| `POST /api/embed` | **501 Not Implemented** | embedding metrics not offered |
| `GET /api/emojis` | 404 | not used |
| `GET /api/unknown` | 404 | not used |
| `GET /api/blobs/<digest>` | 405 Method Not Allowed | not used |
| “list active requests” | no such route | active inference count is not obtainable (see §4) |
| “unload model” route | no such route | unload is done via `/api/generate` with `keep_alive: 0` |

---

## 3. NVIDIA NVML (S1)

Library: `C:\Windows\System32\nvml.dll` – present, part of the installed NVIDIA driver.
Loaded lazily; all calls are checked for `NVML return code` and mapped to “unavailable” on failure.

| NVML function | Metric | Unit conversion |
|---|---|---|
| `nvmlInit_v2` / `nvmlShutdown` | backend lifecycle | – |
| `nvmlDeviceGetCount_v2`, `nvmlDeviceGetHandleByIndex_v2` | multi-GPU enumeration | – |
| `nvmlDeviceGetName` | GPU name | UTF-8 string |
| `nvmlDeviceGetUtilizationRates` | GPU utilisation | `%` |
| `nvmlDeviceGetMemoryInfo` | VRAM total/used | bytes → GiB |
| `nvmlDeviceGetTemperature` | GPU temperature | °C |
| `nvmlDeviceGetPowerUsage` | GPU power | µW → W |
| `nvmlDeviceGetEnforcedPowerLimit` | power limit | µW → W |
| `nvmlDeviceGetClockInfo` | core / memory clock | MHz |
| `nvmlDeviceGetComputeRunningProcesses_v3` | per-process GPU memory | bytes (+ PID → name via OS) |

NVML reports **GPU power only** – it is not the system power draw (see §5).

---

## 4. Client detection (S3) and its hard limits

Observed on this host: 11 TCP entries to remote port 11434, all loopback, state `TimeWait`,
`OwningProcess = 0`.

Rules implemented:

1. Count connections whose remote endpoint is the configured Ollama port.
2. Classify local (loopback / RFC 1918) vs. remote.
3. Show PID and process name **only** when `OwningProcess != 0` and the PID resolves to a live
   process; otherwise display “unknown (not attributable)”.
4. Never infer the owning product (REAPER-AI, OpenWebUI, VIPER-AI) – **N**.

Reason: Windows does not guarantee TCP-table ownership information for loopback sockets owned by
other sessions or already closed; fabricating an attribution would violate the “no invented
measurements” requirement.

### 4.1 Connection filters (v0.4.0)

The filter is a presentation rule over S3, not a new data source. By default connections owned by the
LLM-PILOT process itself and connections not in an established/listening state are hidden; both
rules can be switched in the settings window (UX03) and are persisted with `AppConfig` under
`%APPDATA%\LLM-Pilot\config.json`. Filtering never changes the counted total, and a hidden TCP
connection is not evidence of an active inference.

---

## 5. CPU / RAM (S4, S5)

| Metric | Source | Notes |
|---|---|---|
| CPU utilisation % | `Win32_Processor.LoadPercentage` (WMI) or `\Processor(_Total)\% Processor Time` | WMI is polled at the refresh interval; the counter option is available for lower latency |
| RAM total / free | `GlobalMemoryStatusEx` (S5) | preferred: single native call, no WMI overhead |
| RAM used / used % | computed | `total - free` |
| System-wide power draw | **N** | would require RAPL/LibreHardwareMonitorLib; not part of v0.1 |

---

## 6. Derived metrics and their formulas

| Displayed metric | Formula | Inputs |
|---|---|---|
| Generation tokens/s | `eval_count / (eval_duration / 1e9)` | S2 final generate/chat line |
| Prompt eval tokens/s | `prompt_eval_count / (prompt_eval_duration / 1e9)` | S2 |
| Time to first token | local stopwatch between request start and first streamed chunk | S2 + clock |
| Context utilisation | `context.length / context_length` | S2, S2 `/api/ps` |
| CPU-resident model size | `size - size_vram` | S2 `/api/ps` |
| Freed VRAM after unload | `Σ size_vram(before) - Σ size_vram(after)` | S2, cross-checked with S1 |
| Energy (Wh) | `∫ P_GPU dt` over samples | S1 |
| Energy cost | `Wh / 1000 × price` | user-configured price |
| Tokens per kWh | own inference token counters / energy | S2 + S1 |

Only metrics marked **C** above are computed; nothing is estimated, interpolated or 
simulated.

### 6.1 Feasibility of the additional F07 metrics (checked in code)

| Metric | Feasible? | How / why |
|---|---|---|
| Tokens per kWh (i.e. tokens per Wh) | **Yes, for self-triggered requests only** | `EnergyMonitor.FormatTokensPerKwh(InferenceTracker.TotalEvalCount + TotalPromptEvalCount)` over the session energy. The numerator can only count requests LLM-PILOT itself issued, because third-party clients talk directly to Ollama and are not observable without a proxy. Shown as `n/a` whenever either side is missing - never defaulted to 0. |
| Energy per inference | **Yes, as an average over the session** | `EnergyMonitor.FormatWhPerInference(count, sessionWh)` = session Wh / number of completed self-triggered requests. It is an *average*, not a per-request attribution: GPU power is sampled independently of requests, so a single request cannot be isolated without a power trace. |
| Energy per model / model comparison | **Partly - not in this version** | Would need (a) a request-to-model mapping (available only for self-triggered requests) and (b) an energy attribution per request, which the average above does not provide. NVML exposes no per-process energy counter on this driver/GPU (`nvmlDeviceGetProcessUtilization` gives utilisation, not energy; `nvmlDeviceGetPowerUsage` is board level). Model comparison therefore stays on the roadmap; no numbers are produced for it. |
| Total PC energy (CPU + GPU + display) | **No** | NVML reports board power of the GPU only. Whole-system draw would need RAPL or a vendor library; not implemented, and the UI labels the energy panel "GPU only". |

Consequence for the UI: the energy panel separates *GPU power now / average / maximum*,
*session Wh*, *energy since start*, *energy today* and *cost*, and states explicitly that
whole-system power is not measured.

---

## 7. Attribution obligations

- Lüfter-Pilot files reused under **Apache-2.0** keep their copyright header, carry a
  “modified for LLM-PILOT” notice, and are listed in `NOTICE`.
- ollama-top is referenced as **MIT** © 2026 Frank Glück (Glück IT); if any code is ever copied,
  the MIT licence text and copyright line are added to `NOTICE`.
- NVML, WMI, Win32 and the Ollama REST contract are used as system/API interfaces; no source code
  from them is redistributed.
