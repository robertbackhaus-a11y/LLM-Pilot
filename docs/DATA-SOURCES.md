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
| S4 | `GetSystemTimes` | Win32 P/Invoke | `kernel32.dll` | Windows built-in | F02 CPU |
| S5 | `GlobalMemoryStatusEx` | Win32 P/Invoke | `kernel32.dll` | Windows built-in | F02 RAM (low overhead alternative to WMI) |
| S6 | Lüfter-Pilot 0.8.0 (`C:\tools\src\LuefterPilot`) | source code | adapted files | **Apache-2.0**, © 2026 Robert Backhaus, upstream `https://github.com/robertbackhaus-a11y/LuefterPilot` | F01 tray, autostart, config, history buffers, build scripts |
| S7 | ollama-top (`https://github.com/glueck-it/ollama-top`) | reference implementation | read-only reference, no code reuse | **MIT**, © 2026 Frank Glück (Glück IT), `https://dozent.net` | metric semantics for F05 (tokens/s, statistics) |
| S8 | `%APPDATA%\LLM-Pilot\energy-history.json` (persistent energy history, v0.6.0) | local JSON file | `EnergyHistoryStore` / `EnergyHistoryRecorder`, write-through with retention limit | own file, no third party | EC03 history across restarts, EC04 price segments, EC05 efficiency, EC06 charts + CSV export |
| S9 | User-configured electricity price and currency (`AppConfig`) | user input | settings window, persisted in the config JSON | operator-supplied | EC04 cost, EC05 cost per token – never converted, never defaulted |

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

1. Count connections whose remote endpoint is the configured server port, IPv4 and IPv6. When the server runs on
   this PC, connections from other computers (server port on the local side) count as well; the process shown for
   them is the server.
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
| CPU utilisation % | `GetSystemTimes` (S4) | busy share between two readings; the first reading is "n/a" |
| RAM total / free | `GlobalMemoryStatusEx` (S5) | preferred: single native call, no WMI overhead |
| RAM used / used % | computed | `total - free` |
| System-wide power draw | **N** | would require RAPL/MSR access, LibreHardwareMonitorLib or an external meter; evaluated in v0.6.0 (EC07) and deliberately not implemented – see `docs/PERFORMANCE.md` §11 |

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
| Energy (Wh) | `Σ P_GPU · Δt / 3600`, left-sum over consecutive samples; Δt ≤ 0 or Δt > 90 s skipped | S1 |
| Energy cost | `Σ over price segments of (Wh_segment / 1000 × price_segment)` | S8 + S9 (EC04) |
| Wh per request | `sessionWh / completedRequests` | S8 + own inference counters (EC05) |
| Wh per 1 000 generated tokens | `sessionWh / (generatedTokens / 1000)` | S8 + S2 (EC05) |
| Tokens per kWh | `generatedTokens / (sessionWh / 1000)` | S2 + S8 (EC05) |
| Cost per 1 000 / 1 M tokens | `cost / 1000` resp. `cost / 1_000_000` | S8 + S9 (EC05) |

Only metrics marked **C** above are computed; nothing is estimated, interpolated or 
simulated.

### 6.0 EC02: how energy is integrated and why (decision)

Energy is a **left-sum (rectangle) integration** of the sampled GPU board power: every sample holds its
watts until the next sample, `Wh = Σ P · Δt / 3600`. Gaps that are not observed are skipped, never
interpolated and never counted as 0 Wh of consumption; the resulting value is a measured/bounded
quantity, not an estimate. `nvmlDeviceGetTotalEnergyConsumption()` is deliberately **not** used as the
source (driver-dependent availability, monotonic counter with resets on driver/GPU reset/sleep). The
full evaluation, the arithmetic check of the reported "0.005 Wh after a few minutes at ~83 W" finding
and the minimal fix to the gap rule (`MaxGapSeconds`/`MaxGapToleranceSeconds` in
`src/LLM-Pilot.Core/Metrics/EnergyMonitor.cs`) are documented in `docs/PERFORMANCE.md` §10 (EC02).
Limits that stay: GPU board power only (never whole-system), foreign GPU load is included, sampling is
not request-aligned (session averages only).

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

### 6.2 EC03: Persistent energy history (energy-history.json)

The integrated GPU energy (left-sum, §6.0) is persisted across restarts in
`%APPDATA%\LLM-Pilot\energy-history.json` (System.Text.Json, `WriteIndented`, atomic write via
`.tmp` + `File.Move`; a corrupted file is renamed to `.defekt` instead of being overwritten -
same conventions as `ConfigStore`).

- **Structure**: one document with aggregated entries per period key - day `yyyy-MM-dd`,
  week `yyyy-Www` (ISO-8601, Monday-based), month `yyyy-MM`, year `yyyy`. Each entry carries the
  timestamp range it covers, integrated energy in Wh, the price (per kWh) and the currency that was
  configured when the energy was recorded.
- **Accumulation**: `EnergyHistoryRecorder.Record` takes the cumulative `EnergyMonitor.SessionWh`
  and stores only the non-negative delta since the previous call; NaN/negative values are dropped,
  never recorded as 0.
- **Missing periods stay missing**: a day/week/month/year with no observation simply has no entry.
  Nothing is interpolated and no zero entry is created for unobserved time.
- **Retention**: `AppConfig.EnergyHistoryRetentionDays` (default 3650, clamped to 0..36500 by
  `ConfigStore.Sanitize`; 0 = keep everything) and `AppConfig.EnergyHistoryEnabled` (default true).
  `EnergyHistoryStore.Prune` removes only entries whose end timestamp is older than the cutoff.
- **Wiring**: `MainWindow` loads the document once at start (guarded by `EnergyHistoryEnabled`),
  feeds it from the live signal in `RenderEnergy` and persists it (with retention pruning) on close.
  Persistence failures never break monitoring or shutdown.
- **Limits that stay**: GPU board power only (never whole-system), foreign GPU load is included,
  sampling is not request-aligned. Price/currency are stored per entry so a later price change does
  not rewrite historical costs (see EC04).

### 6.3 EC04: Price robustness and cost aggregation

Cost is a *derived* value: `cost = Wh / 1000 * price per kWh`, where the price is the one that was
configured while the energy was recorded - never the current price applied over the whole history.

- **Price segments per entry**: every persisted entry keeps a list of
  `PriceSegments { PricePerKwh, Currency, Wh }`. Each observation adds its energy to the segment
  matching its price and currency, or creates a new one. `EnergyHistoryEntry.PricePerKwh`/`Currency`
  stay as the *latest* observed pair (used for display of the current price) and are migrated from the
  legacy flat pair when an entry written before EC04 is loaded.
- **Aggregation**: `EnergyCostAggregator` (pure, no UI) computes
  `cost = sum over segments of Wh/1000 * price`, groups by currency and never blends two currencies
  into one number. `FormatCost` renders one currency as `0.0105 EUR` and several as
  `0.0105 EUR + 0.0050 USD`; `DescribePrice` lists the distinct prices of the selected entries as
  `0.3500 EUR/kWh + 0.7000 EUR/kWh`. Entries without a usable price basis report `n/a`, never `0`.
- **Currency change**: a currency switch is *not* converted. Energy recorded in the old currency keeps
  its own price and currency; the two are shown side by side, and no exchange rate is invented.
- **UI**: the energy view shows the current configured price explicitly marked as *current price*
  plus the per-period prices of the persisted history (`history: N periods, prices ...`), so the price
  valid for a period is visible next to the cost of that period.
- **Limits**: cost is derived from GPU board energy only, so it is a lower bound of the real cost of
  the workload (no CPU/system power); a price change applies from the moment it is configured, not
  retroactively; no currency conversion is performed.

### 6.4 EC05: Efficiency figures (Wh/request, Wh/1k token, tokens/kWh, cost per 1k / 1M token)

All formulas live in one pure core class, `LLM_Pilot.Core.Metrics.EnergyEfficiencyCalculator`, so they are
unit-tested without a UI. Inputs are only own requests and own energy:

- `WhPerRequest = sessionWh / completedRequests` – basis: `InferenceTracker.Completed` (only requests
  LLM-PILOT issued itself) and the integrated GPU energy of the same session window.
- `WhPer1kTokens = sessionWh / (generatedTokens / 1000)` – basis: `InferenceTracker.TotalEvalCount`
  (generated tokens, prompt tokens excluded).
- `TokensPerKwh = generatedTokens / (sessionWh / 1000)` – the reciprocal view of the two above.
- `CostPer1kTokens` / `CostPer1MTokens = cost / 1000` resp. `cost / 1_000_000`, where `cost` comes from
  the EC04 aggregator (`EnergyCostAggregator.TotalCost`), i.e. from the price segments that were valid
  while the energy was recorded – never from the current price over the whole history.

**n/a rules (never 0)**: a figure stays `null` → rendered as `n/a` when its basis is missing or
non-positive: 0 requests, 0 generated tokens, no energy sample in the window (`EnergyWh` returns `null`)
or a non-positive energy value. A measured energy of exactly 0 Wh with requests is a real 0 for
`WhPerRequest`, while `TokensPerKwh` stays `n/a` because the division guard rejects a zero denominator.

**Attribution**: every figure is GPU board energy only – it is labelled *GPU only* in the UI and is a
lower bound of the real cost of the workload (CPU, system board, disks are not measured). It is never
presented as system power or system cost.

**Foreign GPU load caveat**: when the NVML backend reports compute processes on the monitored GPU that
are not attributable to LLM-PILOT, the energy view shows a caveat line naming the processes. This is a
hint only – the energy of a shared GPU cannot be split per process, so the figures remain *GPU only*.

### 6.5 EC06 – Energy analysis charts and CSV export

**Aggregation (day / week / month).** `EnergyAnalysis.Series(document, period, window, now)` reads the
persisted EC03 store and groups it by period. The store persists one entry per period key
(`KeyFor`: `yyyy-MM-dd` day, `yyyy-'W'ww` ISO week, `yyyy-MM` month), so the analysis never re-derives a
period from raw samples – it aggregates the entries that were actually recorded. Cost per bucket comes from
the EC04 price segments (`EnergyCostAggregator`), so a price change does not reprice history.

**Missing periods are gaps, never 0.** A period with no recorded entry is emitted as an `EnergyPeriodPoint`
with `IsGap = true`; it is **not** interpolated and **not** filled with zero. The UI passes those gap starts to
`LineChart.SetGaps`, which draws a dashed vertical marker so the unobserved period stays visibly absent. This
matches the binding rule “nicht beobachtete Zeiträume werden nicht als Historie angezeigt”.

**CSV export.** `EnergyCsvExporter.Write(path, document, period, separator)` writes UTF-8 (with BOM, so Excel
reads umlauts correctly). The separator is configurable (semicolon or comma); the UI offers both via two buttons.
The header carries the units: period key, period start/end, energy in Wh, price per kWh with currency, and cost.
Only recorded periods are written – gaps are not emitted as rows, so the export is complete but never
fabricates a value for an unobserved period. Cost columns reflect the price segments in force while the energy
was recorded (EC04), not the current price.

**Idle-vs-load comparison: omitted.** The task allows an idle-vs-load comparison only if the separation is
reliable. It is not, for two reasons: (1) the persisted store records energy per calendar period, not per
workload state, and there is no idle/load flag persisted per sample; (2) GPU energy is a shared lower bound that
cannot be split between an idle baseline and inference load without a controlled, timestamped state signal that
does not exist today. Adding a speculative split would violate the “fehlende Werte = n/a, nie erfunden” rule, so
the comparison is deliberately not shipped. If a reliable idle/load state signal is ever persisted, the
day/week/month buckets could then be split without changing the aggregation core.

---

### 6.6 v0.6.0 – binding limits of the energy/cost chain (EC01–EC07)

| Rule | Where enforced |
|---|---|
| Missing measurements are `n/a`, never `0` | `EnergyEfficiencyCalculator`, `EnergyCostAggregator`, `EnergyMonitor` (null → `FormatValue` renders `n/a`) |
| No interpolation of unobserved periods | `EnergyAnalysis.Series` emits `IsGap = true`; `LineChart.SetGaps` draws a dashed marker; no row is written for a gap in `EnergyCsvExporter` |
| Unobserved periods are absent from history, not zero-filled | `EnergyHistoryStore` persists only recorded period keys; loading never creates entries for missing days |
| GPU power is never called system power | UI label "GPU only" (`Strings.cs`), docs `docs/PERFORMANCE.md` §11, cost/efficiency figures are a lower bound |
| Price is stored with the recorded energy | EC04 price segments; a price change applies from the moment it is configured and never reprices history |
| No currency conversion | currencies are aggregated separately and shown side by side |
| Third-party inference metrics stay **N** | no proxy, no per-process energy counter on this driver |

EC07 (total system power) is evaluated in `docs/PERFORMANCE.md` §11: no true total-system measurement is
available without a mandatory extra driver or monitoring framework, so the UI keeps stating "GPU only".

---

### 6.7 v0.7.0 – IA04 inference outcomes (`done_reason`)

**Source.** Ollama `POST /api/generate` reports `done_reason` in the final NDJSON line
(`stop` | `length` | `abort`). It is a **server-reported** value, not an LLM-PILOT measurement;
it is mapped verbatim into `OllamaGenerateResult.DoneReason` (null when the field is absent).

**Four states** (`src/LLM-Pilot.Core/Metrics/InferenceOutcome.cs`, `InferenceOutcome.Classify`):

| State | Condition | Display |
|---|---|---|
| normal end | request succeeded **and** `done_reason` = `stop` | `normal` / `normal` |
| length limit | request succeeded **and** `done_reason` = `length` | `length limit` / `Längenlimit` |
| abort | request succeeded **and** `done_reason` = `abort` | `aborted` / `Abbruch` |
| error | request failed, or an error text is present (no usable `done_reason`) | `error` / `Fehler` |

Matching is case-insensitive and trims surrounding whitespace. A **missing or unrecognised**
`done_reason` on a successful request is `n/a` (`InferenceOutcomeKind.Unknown`) and is never counted
as a normal end. `length` and `abort` are *not* successes even though the HTTP call returned 200,
so they are reported as their own states rather than folded into “ok”.

**Rates.** `InferenceOutcomeAggregator.ByModel` groups completed own requests per model and reports,
for each model, the counts of the four states plus the unknown ones, `N` (sample size of the observed
period) and the observed period (`First`–`Last`). Truncation rate = `length / N`, error rate =
`errors / N`; both are `null` (rendered `n/a`) when `N` is 0 – an empty sample is never shown as 0 %.
The sample is the in-memory `InferenceTracker` buffer of this process run, so the period is the observed
span of the current session and no history is claimed.

**Binding limits (IA04).**

| Rule | Where enforced |
|---|---|
| Missing/unrecognised `done_reason` = `n/a`, never “normal” | `InferenceOutcome.Classify` → `Unknown`; `InferenceRow.OutcomeText` renders `n/a` |
| Rates always shown with `n` | `InferenceOutcomeStats.SampleText` (`n=…`) and the per-model line in the Analytics view |
| Empty sample → `n/a`, not 0 % | `TruncationRate`/`ErrorRate` are nullable and null when `N` = 0 |
| Server value is not our measurement | the Analytics note states the outcome comes from Ollama's `done_reason` |
| Own requests only; third-party stays **N** | the tracker records only requests LLM-PILOT itself issued |

### 6.8 v0.7.0 – IA06 time to first token (TTFT)

**Source.** `POST /api/generate` with `stream: true` (`OllamaClient.GenerateStreamAsync`). The response is
NDJSON: one JSON object per line. LLM-PILOT reads the lines as they arrive and measures TTFT itself with a
**single** `Stopwatch` that starts when the request is sent and is read when the first **non-empty**
`response` string arrives. TTFT is therefore an **own measurement** (`F`), not an Ollama field.

**What TTFT contains.**

| Component | Included? | Note |
|---|---|---|
| Queueing / wait time until the server starts the request | yes | part of the wall-clock span until the first chunk |
| Network transfer (loopback or LAN) | yes | cannot be separated from server work |
| Prompt evaluation (prefill) | yes | the server cannot deliver a chunk before it has evaluated the prompt |
| Model load time | only if it delays the first chunk | a cold request shows load time *inside* TTFT |
| Token generation after the first chunk | **no** | that is `total_duration` / `eval_duration`, shown separately |

TTFT is kept as its own value next to `load_duration` and `total_duration`; it is never derived from them and
never added to them. The Analytics view shows three separate columns/values (TTFT, load, total).

**Binding limits (IA06).**

| Rule | Where enforced |
|---|---|
| Non-streaming requests have **no** TTFT → `n/a`, never `0` | `OllamaGenerateResult.FirstTokenMs` is nullable; `InferenceRow.TtftText` renders `n/a` |
| TTFT measured with one stopwatch, same clock base as load/total | `GenerateStreamAsync` |
| Only real content starts the clock (empty first line, progress-only and final `done` line do not) | `firstTokenMs is null && response is a non-empty string` |
| Streaming probe runs only on an explicit click, never at start or in the background | `ProbeStream_Click` / `InferenceTracker.RunStreamingAsync` |
| Third-party traffic stays **N** | the tracker records only requests LLM-PILOT issued |
| Own measurement is labelled as such, Ollama values are not | Analytics note and this section |

A single TTFT value is one sample; the UI shows the sample size (`n`) with mean/min/max and never a mean
without it. TTFT is not a stable performance figure on its own: it depends on prompt length, on whether the
model had to be loaded, and on server queueing.

### 6.9 v0.7.0 – IA05 performance statistics (p50/p95, cold vs. warm)

Own request samples are persisted as JSON at `%APPDATA%\LLM-Pilot\inference-samples.json`
(`InferenceSampleStore`), using the same write/load pattern as `EnergyHistoryStore`:
indented JSON, atomic write (write to `*.tmp` then `File.Move` replace), and a corrupt file is
renamed to `*.defekt` and replaced by an empty document rather than being destroyed.

**Two distributions are kept apart and never mixed.**

| Value | Basis | Type |
|---|---|---|
| Request duration | `total_duration` from the Ollama response (measured by the server) | Ollama value |
| Generation tokens/s | `eval_count / eval_duration` | derived |
| Phase (cold/warm) | `load_duration >= 0.5 s` → cold, less → warm (Ollama reports some milliseconds for a resident model), missing → unknown | derived |

**p50/p95 method.** Percentiles use **linear interpolation** between order statistics: for an
ascending sample of size *n* and quantile *q*, the rank is `h = (n-1)*q`, the result is
`x[floor(h)] + (h - floor(h)) * (x[floor(h)+1] - x[floor(h)])`. This is the numpy default /
R type-7 method. There is **no extrapolation**: `n=1` returns that single value, an empty sample
is `n/a` (never `0`). `StdDev` is a sample standard deviation and is `null` for `n < 2`.

**Retention / ageing.** Each sample carries a timestamp. On append the store enforces a maximum
sample count (default 500, oldest dropped first) and prunes samples older than a maximum age
(default 30 days). Both limits are shown in the UI next to the sample size.

**Binding limits (IA05).**

| Rule | Where enforced |
|---|---|
| Cold and warm phases are never mixed; unknown phase stays separate | `PerformanceStats.SplitByPhase` |
| No mean without a spread figure; `n` always shown | `RenderSampleStats` / `PerformanceStats.Describe` |
| Missing values render as `n/a`, never `0` | nullable `TotalSeconds`/`TokensPerSecond`; `Describe` for empty |
| Percentiles never extrapolate beyond the sample | `Percentile` (`h` clamped to the sample) |
| Samples persisted locally only, no third-party traffic | `InferenceSampleStore` under `%APPDATA%` |

A p95 from a handful of samples is not a stable figure; the UI always shows `n` so the reader can
judge how much to trust it.

---

## 7. Attribution obligations

- Lüfter-Pilot files reused under **Apache-2.0** keep their copyright header, carry a
  “modified for LLM-PILOT” notice, and are listed in `NOTICE`.
- ollama-top is referenced as **MIT** © 2026 Frank Glück (Glück IT); if any code is ever copied,
  the MIT licence text and copyright line are added to `NOTICE`.
- NVML, WMI, Win32 and the Ollama REST contract are used as system/API interfaces; no source code
  from them is redistributed.

---

## 8. Inference analytics (v0.7.0: IA02, IA03)

### 8.1 Kontextauslastung / context utilisation (IA03)

| Anzeige | Formel | Basis | Typ |
|---|---|---|---|
| Ctx used | Laenge des `context[]`-Arrays der eigenen Anfrage | Ollama-Wert (gemeldet) | gemessen |
| Ctx window | `context_length` aus `/api/ps` | Ollama-Konfiguration | Konfiguration, **kein** usage |
| Ctx util | used / window | berechnet | nur wenn beide Basen vorhanden |

**Live-Nachweis (Ollama 0.40.21):** die Generate-Antwort enthaelt `context` = **Array von Token-IDs**
(40 Eintraege fuer einen kurzen Prompt), **kein** `context_length`-Feld. `context_length` existiert nur
bei `/api/ps` und `/api/tags` `details` und beschreibt das **konfigurierte Fenster** des geladenen
Modells, nicht die Nutzung.

**Bindende Grenzen**

| Regel | Durchsetzung |
|---|---|
| Das konfigurierte Kontextfenster wird nie als tatsächlich genutzter Kontext dargestellt | eigene Spalten (`ContextWindowText` vs. `ContextUsedText`) |
| Fehlt eine Basis -> `n/a`, nie `0` | `ContextUsage.Fraction` ist nullable, `Fmt.Count`/`Fmt.Rate` liefern `n/a` |
| `/api/chat` liefert kein `context[]` -> keine Auslastung aus Chat-Antworten | Basis bleibt `n/a` |

Die Auslastung ist damit eine **Ollama-Meldung**, keine eigene Messung; sie gilt nur fuer Anfragen,
die LLM-PILOT selbst gestellt hat. Third-Party-Verkehr bleibt **N**.

### 8.2 Prompt-Cache-Effizienz (IA02) - Evaluierung gegen Live-Server

Server: Ollama **0.40.21**, Modell `qwen4:35b-a3b-q4_K_M`, `/api/generate`, `stream=false`.
Beobachtetes `prompt_eval_cached_count` (pec = `prompt_eval_count`):

| Anfrage | pec | cached_count | Deutung |
|---|---|---|---|
| A1 Prompt neu | 32 | 0 | KV-Cache leer |
| A2 identischer Prompt | 32 | 28 | 28 Prompt-Tokens aus dem Cache wiederverwendet |
| B1 anderer Prompt dazwischen | - | 0 | Cache verdraengt |
| A3 Prompt A erneut | - | 0 | Cache neu aufgebaut |
| C1/C2/C3 langer Prompt | - | 0 / 219 / 219 | Treffer erst ab dem zweiten Durchlauf desselben Prompts |

**Semantik (beobachtet, nicht vom Anbieter dokumentiert):** `prompt_eval_cached_count` ist der
**pro Anfrage gemeldete** Anteil der Prompt-Tokens, der aus dem KV-Cache des Runners wiederverwendet
wurde; er ist immer <= `prompt_eval_count` und faellt auf 0 zurueck, sobald der Cache verdraengt wird.
Er ist **kein kumulierter Zaehler** und keine Trefferquote.

**Anzeige-Regel:** Eine Cache-Hit-Rate (cached / prompt_eval_count) wird deshalb **nicht** als eigene
KPI-Kennzahl ausgegeben; angezeigt wird nur der gemeldete Rohwert pro Anfrage (`Cached`-Spalte).
Eine uebergreifende „Cache-Hit-Rate" waere eine abgeleitete Aggregation ueber nicht vergleichbare
Anfragen und bleibt damit **N**, bis ein dokumentierter Anbieter-Vertrag vorliegt.

**Grenzen:** Cache-Verhalten haengt von Runner-Residenz, `keep_alive`, Parallelitaet und
Modellwechsel ab; ein Treffer ist nicht reproduzierbar garantierte.

---

## 9. Modell-Benchmarking (v0.7.0: IA07)

### 9.1 Reproduzierbarer Prompt-Satz

Der Satz ist fest im Code definiert (`src/LLM-Pilot.Core/Metrics/BenchmarkRunner.cs`,
`BenchmarkPromptSet`): fixe Prompts mit fester Id, festem Text und festem `num_predict`.
Feste Anfrage-Parameter (`BenchmarkParameters`): `temperature=0.0`, `seed=1234`,
`num_ctx=2048`, `requests_per_prompt=3`, `warmup_per_prompt=1`. Jeder Prompt wird zuerst
einmal als Warmup-Anfrage ausgefuehrt; Warmup-Samples sind mit `warmup=true` markiert und
gehen **nicht** in p50/p95, tokens/s und Vergleiche ein. Die Reihenfolge der Prompts wird pro
Modell rotiert (`Rotated(rotation)`), damit ein systematischer Reihenfolge-Effekt nicht
immer dem gleichen Modell zufaellt. Der Fingerprint (`BenchmarkPromptSet.Fingerprint` plus
`BenchmarkParameters.Fingerprint`) wird in jedem Lauf gespeichert und ist die Grundlage der
Vergleichbarkeit.

### 9.2 Kennzahlen und ihre Basis

| Kennzahl | Formel | Basis | Typ |
|---|---|---|---|
| tokens/s | `eval_count / (total_duration / 1e9)` | Ollama-Werte der eigenen Anfrage | gemeldet |
| TTFT | `first_token_ms / 1000` (nur `stream:true`) | Ollama-Wert | gemeldet |
| p50 / p95 Request-Dauer | Perzentil der gemessenen `total_duration`-Werte, Warmup ausgeschlossen | eigene Anfrage | berechnet |
| p50 / p95 tokens/s | Perzentil der tokens/s-Werte, Warmup ausgeschlossen | eigene Anfrage | berechnet |
| tokens/s pro GiB freiem VRAM | `median(tokens_per_second) / median(free_vram_gib)` | eigene Anfrage + NVML | abgeleitet |
| Energie / Kosten | Summe der Energiehistorie-Eintraege im Zeitfenster des Laufs | EnergyHistoryStore | abgeleitet |

Fehlende Werte sind `n/a`, nie `0`. Ohne gemessene Anfrage, ohne freies VRAM oder ohne
Energiehistorie im Fenster bleibt die Kennzahl leer bzw. `n/a`.

### 9.3 Vergleichbarkeitsregel

Modelle werden **nur** direkt miteinander verglichen, wenn in einem Lauf gilt:

1. gleicher Parameter-Fingerprint (temperature, seed, num_ctx, Anfrageanzahl, Prompt-Satz),
2. mindestens eine gemessene (nicht Warmup-) Anfrage,
3. keine beobachtete fremde GPU-Last.

Modelle, die diese Bedingung nicht erfuellen, bleiben im Ergebnis sichtbar, sind als
„nicht vergleichbar" gekennzeichnet und werden in der Ergebnisliste separat gefuehrt; es wird
keine uebergreifende Aggregation ueber nicht vergleichbare Modelle berechnet.
Energie/Kosten sind nur unter der Annahme vergleichbar, dass der Zeitraum des Laufs von der
Energiehistorie abgedeckt wird und keine fremde GPU-Last aufzeichnete - beides ist ein
dokumentierter Caveat, keine gemessene Gleichheit.

### 9.4 Grenzen

- Ein Benchmark laeuft **nur** nach ausdruecklicher Ausloesung (Button im Analytics-Bereich),
  niemals beim Start und nie im Hintergrund.
- TTFT enthaelt Wartezeit, Netzwerk und Prompt-Evaluation; sie enthaelt keine Modell-Ladedauer,
  die separat ueber `load_duration` ausgewiesen wird.
- tokens/s ist Generierungs-Durchsatz, keine Systemleistung; der Wert stammt von Ollama und wird
  nicht als eigene Messung bezeichnet.
- Freies VRAM ist Momentaufnahme waehrend des Laufs und damit wetterabhaengig; der Median
  ueber die Samples mindert, beseitigt die Streuung aber nicht.
- Ein Wiederholungslauf mit gleichen Parametern ist reproduzierbar in den **Bedingungen**
  (Prompt-Satz, Fingerprint), nicht in den absoluten Zahlen: Hardware-Temperatur, Cache-Residenz
  und fremde Last bleiben Einflüsse.

### 9.5 Persistenz und Export

Ergebnisse liegen als JSON unter `%APPDATA%\LLM-Pilot\benchmarks.json` (`BenchmarkStore`,
Version 1, max. 50 Laeufe, atomarer Schreibvorgang, defekte Datei wird als `.defekt` gesichert).
CSV-Export ueber `BenchmarkCsvExporter`: UTF-8 mit BOM, Trennzeichen wie bei
`EnergyCsvExporter` (`CharFor` wiederverwendet), eine Zeile pro Anfrage-Sample inklusive
Warmup-Markierung, fehlende Werte als `n/a`.


## 10. v0.8.0 – Backend-Zuordnung in Inferenz-, Performance- und Benchmark-Werten

### 10.1 Herkunftskennung (Backend-Id)

Jeder Inferenz-Sample und jedes Benchmark-Ergebnis trägt eine Backend-Kennung:
`LLM_Pilot.Core.Backends.BackendIds.FromEndpoint(endpoint)` = `scheme://host:port[/pfad]`,
Normalisierung: leer/whitespace → leere Id (wird in Aggregationen als `n/a` geführt, nie einem echten
Backend zugewiesen). Einzige Quelle ist `InferenceResult.BackendIdOf(endpoint)`; die UI/Tracker geben die
Id nicht selbst her, sondern übernehmen sie vom Ergebnis. Persistenz: `backend_id` als Feld in
`%APPDATA%\LLM-Pilot\inference-samples.json` (Schema +1, unbekannte/fehlende Felder werden toleriert),
konsistent zu `energy-history.json`.

### 10.2 Aggregation/Perzentile werden nicht über Backends hinweg vereinigt

`PerformanceStats.ByBackend(samples)` gruppiert vor der Perzentil-/Mittelwertbildung nach Backend-Id;
`PerformanceStats.ForPhasePerBackend(samples)` liefert je Backend getrennt cold/warm/unknown. Ein
`PerformanceSummary` gilt damit immer für genau ein Backend (oder für `n/a`). Es gibt keine
Mischaggregation über Backends; ein Vergleich zweier Backends ist eine bewusste, dokumentierte
Gegenüberstellung zweier getrennter Stichproben, nicht eine gemeinsame Stichprobe.

Kontextauslastung (`ContextUsage.Fraction = UsedTokens / WindowTokens`) wird pro Sample aus den Feldern
dieses Samples und dieses Backends berechnet; `WindowTokens` fehlt → `null` → Anzeige **N** (nie 0).

### 10.3 Benchmark-Vergleichbarkeit

`BenchmarkRun.BackendId` + `BenchmarkModelResult.BackendId` machen die Herkunft jedes Ergebnisreihes
explizit. Die bestehende Vergleichbarkeitsregel (Abschnitt 9.3) gilt weiterhin: verglichen wird nur bei
gleichem Prompt-Fingerprint, gleichem `max_tokens`, gleichem Backend-Typ/-Id und gleicher Phase;
Abweichungen werden als `comparable=false` + Grund gekennzeichnet und im CSV ausgegeben. Ein
Backend-Wechsel ist damit immer ein Vergleichbarkeitsbruch und wird sichtbar, nie stillschweigend
ausgeglichen.

### 10.4 Feldzuordnung und Grenzen je Backend

| Feld (intern) | Ollama (Referenz, belegt) | LM Studio | llama.cpp server | LLM-PILOT-Verhalten wenn nicht geliefert |
|---|---|---|---|---|
| Backend-Id | aus Endpoint abgeleitet | dito | dito | `n/a` |
| `eval_count` / `prompt_eval_count` | `/api/generate` NDJSON (belegt, §2.5) | nicht live verifiziert (MB02) | nicht live verifiziert (MB04) | **N**, nie 0 |
| `prompt_eval_cached_count` | bei Ollama vorhanden, aber nicht garantiert | nicht verifiziert | nicht verifiziert | Cache-Effizienz → **N** |
| `context_length` / Fenstergröße | nicht Teil jedes Antwortpfads | nicht verifiziert | nicht verifiziert | `ContextUsage.Fraction` → **N** |
| TTFT | aus Stream-Zeitstempeln berechnet (gemessen) | dito, sofern Streaming belegt | dito | **N** ohne Stream |

Grenze: LLM-PILOT behauptet keine Backend-Fähigkeit, die es nicht live geprüft hat. Nicht verifizierte
Felder sind **N** mit Nachweis in §15 (MB02) bzw. der MB04-Notiz in `docs/ANALYSIS.md`, nicht 0 und nicht
aus Fremd-Doku abgeleitet.


## 11. v0.8.0 – Backend-Quellen, Feldzuordnung Ollama ↔ LM Studio ↔ llama.cpp

Verbindliche Datenqualitätsregeln für diesen Abschnitt (unverändert aus §6.6/§10):
fehlende Messwerte sind **n/a**, nie `0`; gemessen / berechnet / abgeleitet wird getrennt;
Werte eines Backends werden nicht als eigene Messung bezeichnet; Third-Party-Verkehr bleibt **N**
(kein Traffic-Mitschnitt); GPU-Leistung ist nie Systemleistung.

### 11.1 Quelleninventar (Backend-Seite)

| Quelle | Status auf diesem Rechner (2026-12-21) | Beleg |
|---|---|---|
| Ollama `http://127.0.0.1:11434` | **erreichbar, Referenz-Backend** – `ollama version: 0.40.21` | `GET /api/version` → 200 |
| LM Studio (Port 1234) | **nicht installiert / nicht erreichbar** | Verbindung verweigert, kein Prozess, kein Registry-Eintrag (`docs/ANALYSIS.md` §15.1) |
| llama.cpp server | **läuft nur als interner Ollama-Runner** (`...\Ollama\lib\ollama\llama-server.exe`, Port 51502, `--offline`) – kein eigenständiges Backend | `docs/ANALYSIS.md` §17.1 |
| NVML (`NvmlGpuBackend`) | einmalig global, nicht pro Backend | §3 |
| `CpuRamTelemetry` | einmalig global, nicht pro Backend | §5 |

### 11.2 Feldzuordnung (nur live geprüft = belegt; sonst **N**)

| intern | Ollama (belegt) | LM Studio | llama.cpp server (belegt) | Verhalten in LLM-PILOT wenn nicht geliefert |
|---|---|---|---|---|
| Backend-Id | abgeleitet aus Endpoint (`BackendIds.FromEndpoint`) | dito | dito | `n/a` (nie einem Backend zugewiesen) |
| Server-Version | `GET /api/version` → Text | **N** – kein Live-Nachweis | `GET /props` → `build_info` = `b1-59b716523` (keine semantische Versionsangabe) | **N**, nie geraten |
| Erreichbarkeit | `GET /api/version` 200 | **N** | `GET /health` → `{"status":"ok"}` | Fehler eines Backends ändert keine Werte eines anderen |
| installierte Modelle | `GET /api/tags`: name, size, digest, family, quantization_level | **N** | `GET /v1/models`: `name` = Blob-Dateipfad, `format=gguf`, `size`/`digest`/`parameter_size`/`quantization_level` **leer** | fehlende Felder = **N** (leere Strings werden nicht als 0/„0 Bytes“ gelesen) |
| geladene Modelle | `GET /api/ps` | **N** | `GET /slots`: `id`, `n_ctx`, `n_prompt_tokens`, `is_processing` | andere Semantik (Slot ≠ Modellinstanz), wird nicht verschmolzen |
| Prompt-Tokens | `prompt_eval_count` (gemessen) | **N** | `timings.prompt_n` (gemessen) | **N** ohne Feld |
| Generierungs-Tokens | `eval_count` (gemessen) | **N** | `tokens_predicted` (gemessen) | **N** |
| Prompt-Cache | `prompt_eval_cached_count` (vorhanden, nicht garantiert) | **N** | `timings.cache_n` bzw. `tokens_cached` (nur dieser Server-Konfiguration) | Cache-Effizienz → **N**, wenn Feld fehlt |
| Kontextfenster | nicht in jedem Antwortpfad | **N** | `/props` → `default_generation_settings.n_ctx` = 65536, `/slots` → `n_ctx` | `ContextUsage.Fraction` → **N** (nie 0) |
| TTFT | aus Stream-Zeitstempeln (berechnet) | **N** | **nicht verifiziert** (Streaming nicht live geprüft) | **N** ohne Stream |
| Entladen eines Modells | unterstützt | **N** | **nicht verifiziert** | keine Aktion ohne Freigabe |
| Prometheus-Metriken | – | **N** | `GET /metrics` → **501 Not Implemented** | **N** |
| Ollama-Vertrag auf fremdem Port | – | – | `/api/tags`, `/api/version` → **404** | Backend-Art wird aus Konfiguration bestimmt, nicht aus Probieren |

### 11.3 Formeln (backendneutral, aber nie über Backends hinweg)

- `ContextUsage.Fraction = UsedTokens / WindowTokens`; `WindowTokens` fehlt → `null` → Anzeige **N**.
- `tokens/s = Tokens / (gemessene ms / 1000)` – gemessen je Backend, nicht gemittelt über Backends.
- Energie/Kosten (Wh/Request, Kosten je 1k Token) bleiben backendneutral berechnet, aber jedes Ergebnis trägt
  die Backend-Id; Perzentile und Mittelwerte werden über `PerformanceStats.ByBackend` / `ForPhasePerBackend`
  **pro Backend** gebildet (§10.2).
- GPU-Auslastung/VRAM stammt ausschließlich aus NVML und wird **nicht** einem Backend zugerechnet.

### 11.4 Grenzen

1. LM Studio: alle Zeilen sind **N**, weil kein Server live geprüft werden konnte (Nachweis §15.1 ANALYSIS).
2. llama.cpp: nur die in §11.2 belegten Felder gelten; Streaming, Entladen, Multi-Model und Auth sind
   **nicht verifiziert** und werden nicht beworben.
3. Der auf diesem Rechner laufende llama.cpp-Server ist Ollama-intern: zwei Backend-Ids für dieselbe
   Modellinstanz wären herkunftstechnisch irreführend, daher wird er nicht als eigenes Backend geführt.
4. Backend-spezifische Semantik wird nicht geglättet (Slot ≠ Modellinstanz, Blob-Pfad ≠ Modellname).
5. Third-Party-Verkehr (was ein Backend an andere Clients sendet) bleibt **N** – kein Mitschnitt.

---

## 12. Diagnose-Quellen, Regelformeln, Schwellwerte und Grenzen (v0.9.0)

Stand v0.9.0. Alle Regeln sind deterministisch, ohne KI-Basis und ohne versteckte Gewichtung.
Jede Regel liefert genau einen Befund mit einer Kennzeichnung: `bestatigt` (Confirmed),
`vermutet` (Suspected) oder **N** (NotDetermineable). Eine Regel, deren Signal keine Zeitreihe hat,
wird ueberhaupt nicht ausgewertet (`DiagnosticRules.SourceMissing`, Evaluate wirft) und meldet **N**
mit Begruendung - nie "unauffaellig", nie `0`.

### 12.1 Diagnose-Quellen (welches Signal traegt welche Regel)

| Diagnose-Regel-ID | Quelle (Signal) | Herkunft (Nachweis) | Zeitreihe? | Kennzeichnung |
|---|---|---|---|---|
| `DG02.compute` | `MetricSeriesId.GpuUtilization` | `GpuSnapshot.UtilizationPercent` (`Hardware/HardwareModels.cs:18`) -> `Metrics/MetricsHistory.cs:89` | ja | bestaetigt |
| `DG02.memory` (Speicherbandbreite) | `MetricSeriesId.MemoryController` | `nvmlDeviceGetUtilizationRates` (Speicheranteil) | ja | bestaetigt |
| `DG02.vram` | `MetricSeriesId.VramUsed` | `Hardware/HardwareModels.cs:40` -> `Metrics/MetricsHistory.cs:90` | ja | bestaetigt |
| `DG02.thermal` | `MetricSeriesId.GpuTemperature` | `Metrics/MetricsHistory.cs:60,71` | ja | bestaetigt |
| `DG02.throttle.power`, `DG02.throttle.thermal` (HW04) | `MetricSeriesId.PowerLimited`, `ThermalLimited` | `nvmlDeviceGetCurrentClocksEventReasons`, vor R535 `...ThrottleReasons` | ja | bestaetigt |
| `DG03.ram` | `MetricSeriesId.RamUsed` | `Hardware/HardwareModels.cs:70` -> `Metrics/MetricsHistory.cs:95` | ja | bestaetigt |
| `DG03.paging` | `MetricSeriesId.CommittedMemory` (zugesicherter Speicher in % von RAM + Auslagerungsdatei) | `GlobalMemoryStatusEx` | ja | bestaetigt |
| DG03 PCIe (HW05) | `MetricSeriesId.PcieThroughput` | siehe §14 | ja | keine Regel, nur Anzeige |
| DG03 Prozessspeicher (HW06) | `MetricSeriesId.OllamaMemory` | siehe §14 | ja | keine Regel, nur Anzeige |
| `DG04.thrashing` | `ModelLifecycleHistory.Transitions(window)` | abgeleitet aus `/api/ps`-Polling (`Diagnostics/ModelLifecycleHistory.cs`) | ja (Ereignisse) | bestaetigt, polling-begrenzt |
| `DG04.unused.vram` | geladene Modelle im Fenster | `ModelLifecycleHistory.Models(window)`; Nutzung pro Modell existiert nicht | Momentwert je Poll | **N** |
| `DG05.backend.availability` | `BackendAvailabilityHistory.Samples(backendId, window)` | `MainWindow.RecordAvailability` | ja, **je Backend getrennt** | bestaetigt |
| `DG05.backend.latency` | wie oben, nur `LatencyMs`-Samples | wie oben | ja, je Backend | **vermutet** |

### 12.2 Regelformeln (Bedingung, Schwellwert, Fensterlaenge, Mindeststichprobe)

Formelschreibweise: `mean(Serie) ueber <Fenster> min >= Schwellwert, nur wenn >= Mindeststichprobe
beobachtete Samples vorliegen`. Samples mit Wert `NaN`/`null` zaehlen **nicht** als Messung und werden
nie als `0` gewertet. Luecken in einer Zeitreihe werden **nicht interpoliert**, sondern gezaehlt
(`gap.count`); die Mindeststichprobe wird durch Luecken nicht erfuellt.

| Regel-ID | Bedingung | Schwellwert (Default) | Fensterlaenge | Mindeststichprobe |
|---|---|---|---|---|
| `DG02.compute` | `mean(GpuUtilization) >= Schwellwert` | 90 % (`AppConfig.DiagnosticGpuUtilizationHighPercent`) | 5 min (`DiagnosticWindowMinutes`) | 30 (`DiagnosticMinSamples`) |
| `DG02.memory` | `mean(MemoryController) >= Schwellwert` | 85 % (`DiagnosticMemoryControllerHighPercent`) | 5 min | 30 |
| `DG02.throttle.power` / `.thermal` | Zeitanteil der Begrenzung `>= Schwellwert` | 50 % (`DiagnosticRules.ThrottledSharePercent`) | 5 min | 30 |
| `DG02.vram` | `mean(VramUsed) >= Schwellwert` | 90 % (`DiagnosticVramHighPercent`) | 5 min | 30 |
| `DG02.thermal` | `mean(GpuTemperature) >= Schwellwert` | 83 C (`DiagnosticTemperatureHighCelsius`) | 5 min | 30 |
| `DG03.ram` | `mean(RamUsed) >= Schwellwert` | 90 % (`DiagnosticRamHighPercent`) | 5 min | 30 |
| `DG03.paging` | `mean(CommittedMemory) >= Schwellwert` | 90 % (`DiagnosticRamHighPercent`) | 5 min | 30 |
| `DG04.thrashing` | `polls >= MinSamples` **und** transitions(haeufigstes Modell) `>= ThrashingTransitions` | 6 transitions (`DiagnosticThrashingTransitions`) | 15 min (`DiagnosticRuntimeWindowMinutes`) | 20 polls (`DiagnosticRuntimeMinSamples`) |
| `DG04.unused.vram` | nicht auswertbar, immer `N`: Nutzung je Modell wird nicht gemeldet | 90 % VRAM-Anteil (`DiagnosticUnusedModelVramSharePercent`) | 15 min | 0 (Momentauswertung) |
| `DG05.backend.availability` | `available*100/samples < Schwellwert`, nur Samples **dieses** Backends | 50 % (`DiagnosticBackendAvailabilityLowPercent`) | 15 min | 20 |
| `DG05.backend.latency` | `mean(LatencyMs) >= Schwellwert`, nur dieses Backend | 2000 ms (`DiagnosticBackendLatencyHighMs`) | 15 min | 20 |

Schwellwerte liegen in `src/LLM-Pilot.Core/Models/AppConfig.cs:130-168` und werden beim Laden begrenzt
(`Sanitize` / `RuntimeThresholds.FromConfig`: Prozent 0..100, Fenster 1..240 min, Mindeststichprobe >= 2),
sodass eine handbearbeitete Config keine unsinnigen Regeln erzeugt. Die Kennzeichnung ist Teil der
Regel, nicht des Befunds: eine Bedingung, die nicht erfuellt ist, heisst **nicht** "unauffaellig",
sondern bleibt **N** mit Grund (`NotDetermineableReason`).

### 12.3 Grenzen der Diagnosen (verbindlich)

1. **Momentaufnahmen werden nicht zu Historie hochgerechnet.** `PowerLimitWatts`, `GraphicsClockMhz`/`SmClockMhz`/`MemoryClockMhz` und `BackendStatus.LatencyMs`
   sind Momentwerte; eine Fensterregel darueber wäre eine erfundene Historie.
2. Throttling, PCIe, Prozessspeicher und Speicherzusage haben seit §14 eine Quelle. Meldet der Treiber einen Wert
   nicht, bleibt er **N**; `0 %` ist nie ein Ersatz fuer "nicht erhoben".
3. **Polling-Grenze der Modell-Lebenszyklus-Historie:** `ModelLifecycleHistory.PollingLimitation` -
   "Transitions are observed only between two consecutive /api/ps polls; a load+unload inside one
   polling interval is invisible and is not counted as a transition." DG04 kann daher nur beobachtete,
   nicht alle tatsaechlichen Ent-/Ladungen erfassen.
4. **Keine Vermischung ueber Backends.** `DG05.*` wertet nur `BackendAvailabilityHistory.Samples(backendId,
   window)` aus; Werte mehrerer Backends werden zu keiner Stichprobe vereinigt (konsistent zu
   `PerformanceStats.ByBackend`). GPU-Telemetrie wird keinem Backend zugerechnet.
5. **Keine automatischen Korrekturmaessnahmen.** Diagnosen aendern weder Modell, Backend, Power-Limit noch
   Clocks; ausgefuehrt wird nichts.
6. **Persistenz (DG06):** `%APPDATA%\LLM-Pilot\diagnostic-history.json` (`DiagnosticHistoryStore.cs:94`),
   retention-begrenzt 30 Tage / 2000 Uebergaenge (`DefaultMaxAgeDays`, `DefaultMaxTransitions`);
   ein offener Zustand wird nie geschlossen und nie doppelt gebucht, eine korrupte Datei wird erhalten
   und als leer gestartet. CSV-Export ueber `DiagnosticCsvExporter` (Header mit Einheiten, BOM,
   Semikolon-/Komma-Trennung).
7. **Unbeobachtete Zeiträume sind keine Messhistorie.** Ein fehlendes Sample bleibt `n/a`, es wird nicht
   fortgeschrieben und nicht als 0 % Auslastung gefuehrt.
8. **UI-Umfang v0.9.0:** der Navigationsbereich "Diagnostics" zeigt die Host-Regeln aus
   `DiagnosticRules.Default` (DG02/DG03, `MainWindow.xaml.cs:88`). Die Runtime-Regeln DG04/DG05 sind in
   `LLM-Pilot.Core` implementiert und getestet (`tests/LLM-Pilot.Tests/RuntimeDiagnosticsTests.cs`), aber
   noch nicht in der UI verdrahtet - als offener Punkt in `ROADMAP.md` gepflegt, nicht als sichtbare Funktion
   beworben.

## 13. v1.0.0 – Config-Migration, Unbekannte Felder und Downgrade-Garantie (verbindlich)

Die Konfiguration liegt als eine JSON-Datei unter `%APPDATA%\LLM-Pilot\config.json`
(`ConfigStore.DefaultPath`, `src/LLM-Pilot.Core/Config/ConfigStore.cs:26-27`). Die folgenden Regeln sind
bindend und durch Tests belegt (`tests/LLM-Pilot.Tests/ConfigMigrationTests.cs`, 5 Tests; zusätzlich
`ConfigStoreTests.cs`, `BackendConfigMigrationTests.cs).

### 13.1 Lesbare History (v0.8.0 -> v0.9.x -> v1.0.0)

| Feldgruppe | eingefuehrt in | Verhalten beim Laden einer aelteren Datei |
|---|---|---|
| `OllamaEndpoint`, `BackendKind`, `UpdateIntervalMs`, `PowerPricePerKwh`, `Currency`, `Language`, `Theme`, `TrayDisplay`, `OverviewSlots_` | v0.8.0 | unveraendert uebernommen; `Sanitize` begrenzt nur nachweislich unsinnige Werte (`ConfigStore.cs:47`) |
| `Backends[]` (Id/Name/Kind/Endpoint/Active) | v0.9.0 | fehlt der Member (v0.8.0-Datei), wird er aus `OllamaEndpoint` erzeugt und als aktives Backend gefuehrt (`MigrateBackends`, `ConfigStore.cs:76`) - idempotent: ein zweiter Aufruf aendert nichts |
| `Diagnostic*`-Schwellwerte | v0.9.0 | fehlen sie, gelten die Defaulte der Klasse; vorhandene Werte werden **nie** ueberschrieben |

Eine v0.9.x-Datei (inkl. v0.8.0-Herkunft) wird damit ohne Exception gelesen; keine Instanz-Einstellung
(Endpunkt, Intervalle, Preise, Währung, Sprache, Theme, Overview-Slots) wird beim Upgrade verworfen.

### 13.2 Unbekannte Felder: erhalten, nicht abgebrochen

1. **Unbekannte JSON-Member der Anwendung** landen in `AppConfig.ExtensionData` (`AppConfig.cs:186`, `[JsonExtensionData]`)
   und in `BackendEndpointConfig.ExtensionData` (`AppConfig.cs:60`) und werden von `ConfigStore.Save`
   (`ConfigStore.cs:158`) unveraendert zurueck geschrieben. Ein Feld, das eine neuere Version geschrieben hat,
   ueberlebt also einen Lauf mit dieser Version - und ein Downgrade auf v0.9.2 findet weiterhin jeden Member,
   den diese Version kennt (System.Text.Json ignoriert unbekannte Member beim Lesen).
2. **Unbekannte Enum-Werte** (z. B. ein kuenftiges `TrayDisplay`- oder `Theme`-Token) fuehren nicht mehr zum
   Abbruch des Ladens: `LenientEnumConverterFactory` (`ConfigStore.cs:173-207`) mappt einen nicht auffindbaren
   Wert auf den Default des Typs, statt eine `JsonException` zu werfen. Der unbekannte Wert selbst bleibt als
   Member der `ExtensionData`-Sammlung erhalten und geht beim Speichern nicht verloren.
3. **Zahlen als String** (`"UpdateIntervalMs": "2000"`, von einer handbearbeiteten Datei) werden gelesen:
   `JsonNumberHandling.AllowReadingFromString` (`ConfigStore.cs:22`), Membernamen case-insensitive
   (`ConfigStore.cs:21`).
4. **Eine syntaktisch defekte oder fremde Datei** fuehrt zu `null` (`ConfigStore.cs:29-45`); `App.xaml.cs:51`
   ersetzt sie durch Defaults. Die Datei wird vorher als `config.json.defekt` gesichert
   (`ConfigStore.cs:41`) - Benutzerdaten werden nie stillschweigend ueberschrieben.

### 13.3 Grenzen dieser Zusage (was hier NICHT garantiert wird)

1. **Halb halbe Feldinhalte werden gegeraet, nicht rekonstruiert.** Wird ein bekannter Member mit einem fuer
   seinen Typ unpassenden Wert gelesen (z. B. `"PowerPricePerKwh": "abc"`), faellt `Load` auf `null` zurueck
   und die Anwendung startet mit Defaults; die Originaldatei liegt als `.defekt` vor. Eine Teillektuere
   (Feld fuer Feld mit Einzel-Rueckfall) ist bewusst nicht implementiert.
2. **Ein Downgrade auf v0.9.2 verwirft keine *bekannten* Daten, aber unbekannte Member dieser aelteren Version
   bleiben fuer sie unsichtbar.** v0.9.2 liest die Datei, kennt die neuen Member nicht und schreibt sie beim
   Speichern nicht zurueck - der Verlust entsteht in der aelteren Version, nicht in v1.0.0. Die Garantie dieser
   Version lautet: sie erfindet, ignoriert oder ueberschreibt keine Werte, die sie versteht.
3. **Keine Schema-Versionierung, keine Migration ueber Dateiformate hinweg.** Es gibt keinen `schemaVersion`
   Member und keine Konvertierung von `config.json` in andere Formate; Migration bedeutet hier ausschliesslich
   das Nachfuellen fehlender Member (`MigrateBackends`, `Sanitize`).
4. **Nur `config.json` ist abgedeckt.** `energy-history.json`, `metrics-history.json`,
   `inference-samples.json`, `benchmarks.json` und `diagnostic-history.json` haben eigene Stores mit eigener
   Retention (Abschnitte 6.2, 6.3, 9.5, 12.3); die Regeln aus 13.2 gelten fuer sie nicht.
5. **Nicht live gegen eine v0.8.0-Datei geprueft.** Die Migrationsaussage ist durch die Tests
   `ConfigMigrationTests.V080HeritageConfig_Loads_And_Migrates_To_Backend_List_Without_Losing_Settings` und
   `V09xConfig_Loads_WithoutLoss_And_UnknownMembers_Survive_A_ReSave` belegt (Feldinhalte aus dem jeweiligen
   Release-Stand), nicht durch einen Lauf gegen eine auf einer v0.8.0-Installation erzeugte Datei.


## 14. Detailmetriken und Langzeitverlauf

| Wert | Quelle | Grenze |
|---|---|---|
| Drosselungsgrund | NVML clocks event reasons (Bitmaske) | Der allgemeine Hardware-Grund allein nennt keine Ursache und wird als "Hardware-Schutz" gezeigt |
| PCIe-Durchsatz | `nvmlDeviceGetPcieThroughput` (RX/TX), alle 2 s | Messfenster 20 ms, also Stichproben |
| PCIe-Link | `nvmlDeviceGetCurrPcieLinkGeneration/Width` | Der Link schaltet im Leerlauf herunter, das ist kein Fehler |
| Luefter | `nvmlDeviceGetFanSpeed` | Sollwert in Prozent, keine Drehzahl |
| Modellaktivitaet | `GET /slots` des lokalen `llama-server`, den der Ollama-Prozess des Endpunkts gestartet hat | Nur `is_processing`, `id_task`, `n_prompt_tokens`, `n_decoded` werden ausgewertet. Anfragen zwischen zwei Abfragen (2 s) koennen fehlen. Andere Runner und entfernte Rechner: **N**. Die Abfrage verlaengert kein Keep-Alive |
| Tokens heute, lokale Modelle | dieselbe Abfrage: Zuwachs von `n_prompt_tokens` und `n_decoded` (Basalt: `prompt_tokens`, `generated`) je Anfrage | Mindestwert, nur solange LLM-PILOT laeuft. Der Prompt zaehlt ganz, auch der Teil aus dem Cache. Ist die Aktivitaet nicht beobachtbar, zaehlen nur die Anfragen aus "Analytics". Gespeichert in `token-history.json` |
| Tokens heute, Claude Code | `%USERPROFILE%\.claude\projects\**\*.jsonl` (oder `CLAUDE_CONFIG_DIR`), `message.usage`; Eingabe = `input_tokens + cache_creation_input_tokens` | Jede Antwort zaehlt einmal (`message.id` + `requestId`), auch in fortgesetzten Sitzungen. Modelle ohne "claude" im Namen zaehlen nicht. Nur dieser PC, nur der heutige Tag; das Format ist nicht dokumentiert und kann sich aendern |
| Tokens heute, Codex | `%USERPROFILE%\.codex\sessions\**\*.jsonl` und `archived_sessions` (oder `CODEX_HOME`), `token_count`-Ereignisse; Eingabe = `input_tokens - cached_input_tokens` | Wiederholte Staende und der kopierte Anfang abgezweigter Sitzungen zaehlen nicht, lokale Anbieter (Ollama, LM Studio) auch nicht. Sonst wie bei Claude Code |
| CPU-Anteil je Modell | `(size - size_vram) / size` aus `/api/ps` | - |
| RAM der Ollama-Prozesse | Working Set und Private Bytes von Server und Runnern | Ist ein Prozess nicht lesbar, bleibt die Summe leer |
| Auslagerungsdatei | `EnumPageFilesW` | - |
| Lesetempo Modelllaufwerk | `IOCTL_DISK_PERFORMANCE`, Differenz zweier Abfragen | Enthaelt Zugriffe aller Programme; Netzlaufwerke: **N** |
| VRAM-Schaetzung vor dem Laden | Dateigroesse aus `/api/tags`, Schichten, Koepfe und Kontext aus `POST /api/show`, freier VRAM aus NVML; Formel wie `PredictServerVRAM` in Ollama 0.40.26 plus 0,5 GiB pauschal | Grobe Obergrenze. Kontext aus der Ollama-Desktop-App ist nicht lesbar, dann gilt Ollamas Standardwert. Entfernte Server: **N** |
| Neue Version | `GET https://api.github.com/repos/robertbackhaus-a11y/LLM-Pilot/releases/latest`, 10 s nach dem Start und dann alle 24 h | Einzige Abfrage ins Internet, die LLM-PILOT selbst stellt; uebertragen wird nur der Programmname. Abschaltbar (`UpdateCheckEnabled`) |
| Board-Temperatur | `Win32_PerfRawData_Counters_ThermalZoneInformation` | ACPI-Zone, nicht die CPU-Kerntemperatur; viele Desktop-Boards melden keine |

Der Langzeitverlauf (`%APPDATA%\LLM-Pilot\metric-history.json`) speichert je Stunde und Wert den zeitgewichteten
Mittelwert, das Maximum und die beobachteten Sekunden, standardmaessig 90 Tage (`MetricHistoryRetentionDays`).
Pausen ueber 90 s zaehlen nicht als beobachtet. Stunden ohne Messung fehlen und werden nicht aufgefuellt.

Der Lasttest (`LoadTest`) behaelt das Kontextfenster bei, mit dem ein Modell geladen ist, damit Ollama es nicht neu
laedt. Jeder Prompt beginnt mit einer anderen Zahl, damit der Prompt-Cache die Messung nicht verfaelscht.

### Basalt

Am 28.12.2026 gegen einen laufenden Server 0.11.0 unter Windows geprueft (Feldnamen und Prozessbaum).

| Wert | Quelle | Grenze |
|---|---|---|
| Erreichbarkeit | `GET /health`, `service` = `"basalt"` | Gilt auch bei 503 waehrend des Starts als erreichbar |
| Version, Modelle | `engine` aus `GET /v1/status`, `GET /v1/models` | Geladen ist `status.value` = `loaded` ohne `asleep`. Dateigroesse und Quantisierung: **N** |
| VRAM je Modell | `hardware.gpus[].vram_parts.experts + kv` aus `GET /metrics`, alle 10 s | Untergrenze ohne die uebrigen Gewichte; bei mehreren geladenen Modellen **N** |
| Tokens/s, Prompt | `timings` aus `POST /v1/chat/completions` (`predicted_n/_ms`, `prompt_n/_ms`, `cache_n`) | `prompt_n` ohne Token aus dem Cache. Ladezeit: **N** |
| TTFT | erster Text im Stream, auch `reasoning_content` | Denkende Modelle beginnen mit dem Denken |
| Modellaktivitaet | `GET /slots` (`is_processing`, `started`, `prompt_tokens`, `generated`) | wie bei Ollama |

Hintergrundabfragen senden keine Chat-Anfrage, denn die wuerde ein entladenes Modell wieder laden. Das Kontextfenster
steht in `basalt_config.json`; `num_ctx` des Benchmarks wird nicht gesendet.

## 15. Tokens und Kosten nach Quelle

| Quelle | Abruf | Aufteilung | Tage |
|---|---|---|---|
| Lokale Modelle | `GET /slots` der Runner; Modellname über das Manifest zum Blob des Runners, sonst das einzige geladene Modell | Backend, Modell | lokal |
| Claude Code, Codex | Sitzungsprotokolle auf diesem PC (`*.jsonl`), nur Zähler | Projektordner (Worktrees unter `.claude\worktrees` zählen zum Projekt), Modell | lokal |
| Anthropic | `GET /v1/organizations/analytics/usage` und `/cost` (Beta `analytics-usage-cost-2026-08-24`), Namen aus `/v1/organizations/api_keys` | API-Schlüssel, Modell | UTC |
| OpenAI | `GET /v1/organization/usage/completions` und `/costs`, Namen aus `/v1/organization/projects/{id}/api_keys` | API-Schlüssel, Modell | UTC |

- Eingabe enthält nie die aus dem Cache gelesenen Tokens. OpenAI meldet sie als Teil der Eingabe, sie werden abgezogen.
- Anthropic meldet Kosten in Cent, OpenAI in Dollar.
- Abgefragt wird höchstens alle 15 Minuten, auf Klick auf „Aktualisieren“ höchstens jede Minute, und nur, solange die
  Übersicht oder „Energie & Kosten“ sichtbar ist. Der letzte Stand liegt ohne Schlüssel in
  `%APPDATA%\LLM-Pilot\usage-anthropic.json` und `usage-openai.json`.
- „Gesamt“: Ältere Monate werden einmal in Abschnitten von höchstens 31 Tagen gelesen, bis zu 365 Tage zurück (Anthropic
  nicht vor dem 01.01.2026), und bleiben danach in diesen Dateien. Der letzte Monat wird einmal am Tag neu gelesen, weil sich
  Werte nachträglich ändern können. Schlägt ein Abschnitt fehl, folgt er mit der nächsten Abfrage; die Ansicht nennt den
  ersten lückenlosen Tag.
- Claude Code löscht alte Protokolle. Die Tagessummen aus den Protokollen bleiben deshalb in `log-token-history.json`
  (Projektordner, Modell, Zähler, kein Text). Je Tag gilt die Seite mit der größeren Summe.
- OpenAI lehnt `group_by=api_key_id` bei `/costs` für manche Organisationen mit HTTP 400 ab. Dann werden die Kosten je Projekt
  gelesen und einem Schlüssel nur zugeordnet, wenn an dem Tag im Projekt nur er das Modell genutzt hat.
- Wechselkurs: `https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml`, höchstens alle 12 Stunden und nur mit
  hinterlegtem Admin-Schlüssel. Alle Zeiträume werden zum letzten Kurs umgerechnet, nicht zum Kurs des jeweiligen Tages.
- Restguthaben der API: Eingabe minus gemeldete Kosten seit der Eingabe. Kosten, die der Anbieter verspätet für die Zeit
  davor meldet, werden mit abgezogen; verfallene Guthaben sind nicht erkennbar.
- ChatGPT-Abo: `rate_limits` des neuesten `token_count`-Ereignisses von Codex (`limit_id` leer oder `codex`).
- OpenAI: Nur die Tokens der Textmodelle (`completions`) sind enthalten. Kosten anderer Dienste erscheinen ohne Tokens.

## 20. ST03 – Windows-Integration: Grenzen der belegten Aussagen

Die folgenden Aussagen sind **nicht** durch einen Lauf in dieser Umgebung belegt und bleiben als offen gefuehrt:

1. **Realer Setup-/Upgrade-Lauf – in ST04 belegt (offener Punkt (a) der ST03-Umgebung damit geschlossen).** Ein Upgrade ueber die 1.0.0-Setup-Datei haelt die vorhandene `%APPDATA%\LLM-Pilot\config.json` **byte-identisch** (SHA256 vor/nach gleich: `BB2BA01B…89110EA2`, in drei Setup-Laeufen reproduziert, der letzte am 2026-12-21 ueber `artifacts\LLM-PILOT-1.0.0-setup.exe` aus dem finalen Arbeitsbaum). Damit sind Backends, Energiepreise (`PowerPricePerKwh=0.777`, `Currency=EUR`), Overview-Slots (`OverviewSlots_`, 7 Felder), Theme (`Dark`) und Sprache (`de`) nachweislich unveraendert behaelt; zusaetzlich durch `ConfigMigrationTests` (JSON-Ebene) abgedeckt.
2. **Kein echter Abmelde-/Anmelde-Durchgang (offener Punkt (b), bleibt offen).** Der Autostart-Weg `HKCU\…\Run\"LLM-Pilot"` (`AutoStart.cs:17-18,57-64`) ist zur Laufzeit vollstaendig belegt: der Wert ist `REG_SZ` mit `"C:\Users\okami\AppData\Local\Programs\LLM-PILOT\LLM-Pilot.exe" --minimized`, das Ziel existiert, ein Aufruf ueber genau diese Kommandozeile ergibt **einen** laufenden Prozess, die Config bleibt byte-identisch und der Wert ueberlebt Setup-Laeufe und App-Starts (inkl. Selbstreparatur aus `AutoStart.Repair`). **Nicht** belegt ist die letzte Kette: dass Windows beim Anmelden die Kommandozeile aus dem Run-Schluessel selbst ausfuehrt. Ein Logoff waere in dieser Umgebung nicht durchfuehrbar, weil er die Agentensitzung beendet; der Punkt bleibt deshalb offen und wird nicht als verifiziert gefuehrt.
3. **Tray-Text ist kosmetisch.** Der Tray-Tooltip wird alle 1500 ms aus `TrayStatusText()` gesetzt (`App.xaml.cs:76-83`); ein Fehler dort wird verschluckt und erzeugt keinen Befund.
