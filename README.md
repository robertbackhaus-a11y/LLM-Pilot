# LLM-PILOT

**Native Windows monitoring and model management for local AI infrastructure.**

LLM-PILOT brings Ollama and Basalt monitoring, NVIDIA GPU telemetry, model management and energy analytics into a lightweight Windows desktop application that runs in the system tray.

Designed for local AI workstations, it provides visibility into resource usage and gives users direct control over loaded models without requiring a browser dashboard or changes to their existing AI stack.

![Platform](https://img.shields.io/badge/platform-Windows%2011-0078D4) ![Ollama](https://img.shields.io/badge/backend-Ollama-black) ![Basalt](https://img.shields.io/badge/backend-Basalt-6E40C9) ![GPU](https://img.shields.io/badge/GPU-NVIDIA-76B900) ![C%23](https://img.shields.io/badge/C%23-WPF-512BD4) ![License](https://img.shields.io/badge/license-Apache--2.0-blue) ![.NET](https://img.shields.io/badge/.NET-10%20LTS-512BD4)

**Version:** v1.6.0 - Tokens and costs by program, model and month for the local models, Anthropic and OpenAI, also in your own currency. All versions are described in the [changelog](CHANGELOG.md).

![LLM-PILOT overview](docs/images/overview.png)

## Why LLM-PILOT?

Local AI workloads compete for GPU memory. Switching between inference, image generation and other GPU-intensive applications often requires manually checking resource usage and unloading models.

LLM-PILOT brings these operations together in one native Windows interface:

- See what is running and how much GPU memory is available.
- See whether Ollama and Basalt are online and switch between them with one click.
- Load and unload models directly.
- Identify client connections to the active backend.
- Monitor hardware utilization and GPU energy consumption over time.
- Keep essential information accessible from the Windows system tray.

## Features

| Area | Capabilities |
| --- | --- |
| Windows integration | System tray, native desktop dashboard, optional autostart, German and English |
| Dashboard | Compact layout with prominent KPI tiles, dark and light theme |
| Settings window | Separate native window for Ollama and Basalt endpoints, connection test, keep-alive, update intervals, language, theme, tray, autostart, start minimized, minimize-to-tray, price/currency, chart window and connection filters |
| Hardware telemetry | GPU utilization, VRAM, temperature, power, CPU and RAM |
| Ollama and Basalt monitoring | One tile per backend with a click to switch, backend status, installed and loaded models, model metadata |
| Model management | Load, unload, unload all, observed VRAM recovery; for Ollama also download, update, delete and a VRAM estimate before loading |
| Notifications | GPU temperature, VRAM, backend outage and monthly budget, each can be switched off |
| Update hint | Asks GitHub once a day for a newer release, can be switched off; nothing is downloaded or installed |
| Server control | Start and stop the local Ollama or Basalt server from the Backends view (loopback endpoints only) |
| Client connections | TCP connections, process names, PIDs and network classification; own LLM-PILOT connections and inactive sockets hidden by default, filterable in the settings window |
| Bottlenecks | GPU clock limits (power, temperature), memory controller, PCIe, fan, CPU share per model, RAM of the model server, page file, model drive |
| Model activity | Busy/idle and generation speed of the local Ollama or Basalt server for all programs |
| History | Live charts of up to one hour, hourly averages for up to 90 days, CSV export |
| Inference analytics | Metrics from inference requests issued by LLM-PILOT itself |
| Energy monitoring | GPU board power, session and daily energy consumption, estimated electricity costs |
| Release artifacts | Windows installer, portable ZIP, `LLM-Pilot.exe` that starts by double-click without a console window |

## Ollama and Basalt compared

Both backends can be configured at the same time. The active one supplies the values of the dashboard.

| Monitoring | Ollama | Basalt |
| --- | --- | --- |
| Online state, version, installed and loaded models | Yes | Yes |
| Context window | Yes | Yes |
| VRAM per model | Yes | Lower bound, only with one loaded model |
| File size, quantization, parameters, share on the CPU, expiry | Yes | Not reported by Basalt |
| Model activity and tokens/s for all programs (local server) | Yes | Yes |
| Requests, benchmark, load test, energy per request | Yes | Yes, without the load time |
| Client connections | Yes | Yes |

| Configuration | Ollama | Basalt |
| --- | --- | --- |
| Address in the settings | Default `http://localhost:11434` | "Add Basalt", default `http://127.0.0.1:8080` |
| Folder for starting the server | Found automatically | Basalt folder in the settings |
| Which models exist | Downloaded with Ollama or LLM-PILOT | Listed in `basalt_config.json` |
| How long a model stays loaded | Keep-alive in the LLM-PILOT settings | Set in `basalt_config.json` |
| Context window | Model or Ollama settings | Set in `basalt_config.json` |
| API key | Not supported | Not supported |

| Control | Ollama | Basalt |
| --- | --- | --- |
| Start and stop the server (this computer only) | Yes | Yes |
| Load, unload, unload all | Yes | Yes |
| Download, update, delete models | Yes | No |
| VRAM estimate before loading | Yes | No |

LLM-PILOT never changes `basalt_config.json`.

## Lightweight by design

LLM-PILOT is designed to monitor local AI workloads without competing for GPU resources.

| Metric | Measured result |
| --- | ---: |
| Working set (minimum / average / peak) | 94.05 / 95.85 / 96.39 MB |
| Average private bytes | 40.99 MB |
| Average CPU utilization (one logical core) | ~0.13% |
| Dedicated VRAM consumption | None observed |
| Application responsiveness | True throughout sampling |
| Installer size | 2.5 MB |

Release-build measurements on Windows 11 with an Intel Core i9-13900K, 64 GB RAM and NVIDIA GeForce RTX 5090 (32 GB): 120 samples at five-second intervals over approximately ten minutes. CPU time increased by 0.8 seconds over approximately 600 seconds. These results describe the measured instance, not guaranteed limits on every system.

The native WPF application requires no Electron, embedded browser or additional background service. GPU telemetry uses NVML directly. Model operations and VRAM recovery sampling run asynchronously to avoid blocking the UI thread.

Further measurement details are documented in `docs/PERFORMANCE.md` in the source tree.

## Dashboard

The dashboard combines hardware telemetry, model information, client connections and analytics in a single interface. The tray integration keeps monitoring accessible while other applications are in use.

The tiles at the top show every configured backend with its state and the number of loaded models. The marked one supplies the values of the dashboard, a click on another tile switches.

Below them, GPU utilization, VRAM, GPU temperature, GPU power, CPU utilization and RAM are shown as prominent tiles. Percentage charts use a fixed 0–100 % range; temperature and power scale dynamically. The dark theme covers tables, buttons, drop-downs, input fields and scrollbars; the light theme remains available.

The screenshots were taken from v1.6.0 with example data; GPU, models, costs and history are invented.

**History over 7 days and client connections**

![History over 7 days and client connections](docs/images/history.png)

**Energy and costs**

![Energy and costs](docs/images/energy.png)

**Tokens and costs by source**

Anthropic: programs with an API key, and Claude Code from the plan

![Tokens and costs of programs with an Anthropic API key, and of Claude Code](docs/images/usage-anthropic.png)

All recorded months

![Tokens and costs of all recorded months](docs/images/usage-months.png)

OpenAI: programs with an API key, and Codex from the plan

![Tokens and costs of programs with an OpenAI API key, and of Codex](docs/images/usage-openai.png)

Local models

![Tokens of the local models](docs/images/usage-local.png)

**Models and backend with Ollama**

![Models and backend with Ollama](docs/images/backends.png)

**Models and backend with Basalt**

![Models and backend with Basalt](docs/images/basalt.png)

**Analytics of own requests**

![Analytics of own requests](docs/images/analytics.png)

**Diagnostics**

![Diagnostics](docs/images/diagnostics.png)

### Windows integration

| Interaction | Behaviour |
| --- | --- |
| Left-click tray icon | Compact status window |
| Double-click | Full dashboard |
| Right-click | Context menu |
| Close dashboard | Hide to tray when enabled |
| Exit | Terminate the application |

Optional Windows autostart, configurable tray display, theme and update intervals are supported. A single-instance guard prevents duplicate application instances. German and English are supported, with runtime language switching and persistent language selection (English fallback).

`LLM-Pilot.exe` is a normal Windows GUI program (WinExe, no console window, no PowerShell or CMD wrapper): double-clicking it starts the dashboard directly. A second start does not open a duplicate application; the window of the already running instance is activated instead.

## Settings window

All configuration lives in a separate native settings window, opened by the gear button in the dashboard or from the tray context menu. It contains the Ollama and Basalt endpoints with a connection test, the Basalt folder, default keep-alive, foreground and background update intervals, language, colour scheme, tray display, Windows autostart, start minimized, minimize-to-tray behaviour, electricity price and currency, the default chart time window and the client-connection filters. Settings are saved to the existing JSON configuration and are applied without restart wherever that is possible.

## Model management

LLM-PILOT uses the API of the active backend to manage loaded models. Individual models can be loaded or unloaded, and all loaded models can be unloaded when GPU memory is needed for another workload.

The observed change in GPU memory usage is displayed after unloading. This is a device-wide measurement, not an exact attribution of memory to an individual model. Other GPU processes can affect the result.

With Ollama, models can also be downloaded by name, updated and deleted. Ollama does the download itself, so it only transfers what is missing, and a cancelled download continues later.

### VRAM estimate

For an Ollama model that is not loaded, the table shows the expected VRAM and whether it fits, fits after unloading other models, or is too large. The estimate adds the file size, the memory for the context and 0.5 GiB of working memory, the same way Ollama predicts it. It uses the context from the model or from `OLLAMA_CONTEXT_LENGTH`, otherwise Ollama's default for the size of the GPU. It is a rough upper value: models with a sliding window need less, and a context set only in the Ollama desktop app is not known. There is no estimate for an Ollama server on another computer.

### Notifications

LLM-PILOT shows a Windows notification when the average GPU temperature or VRAM use of the last minutes reaches its limit, when the active backend does not respond for 30 seconds, and at 80 % and 100 % of the monthly budget. A condition is reported again only after it was gone for ten minutes, and each budget level once per month.

### Using Basalt

Add [Basalt](https://github.com/jesdga95/basalt) in the settings with "Add Basalt" and choose the active backend with the tiles at the top of the window. Models are set up in `basalt_config.json`, so LLM-PILOT neither downloads nor deletes them, and the keep-alive time does not apply. The VRAM of a model is the expert and KV cache memory that Basalt reports; its remaining weights are not included, so the real use is somewhat higher. A Basalt server with an API key is not supported.

To start the server from the Backends view, set the Basalt folder (with `bin\basalt.exe` and `basalt_config.json`) in the settings. Stop ends the `basalt.exe` that belongs to the configured port, including its engine.

### Starting and stopping the Ollama server

The Backends view has **Start server** and **Stop server** buttons for an endpoint on this computer (`http://localhost`, `127.0.0.1`).

- Stop ends the process that listens on the configured port, including its model runners. If the Ollama desktop app supervises that server, the app is ended too, because it would restart the server. Requests in progress are aborted, so the action asks for confirmation. Instances on other ports and non-Ollama processes (Docker, WSL) are left alone.
- Start launches the Ollama desktop app without a window when the endpoint uses Ollama's configured port, otherwise `ollama serve` with `OLLAMA_HOST` set to the endpoint. `ollama serve` does not know settings made in the desktop app, such as the model folder; use `OLLAMA_MODELS` for that.

## Architecture

```mermaid
flowchart TD
    UI[Native Windows UI and system tray] --> Core[LLM-PILOT Core]
    Core --> Ollama[Ollama REST API]
    Core --> Basalt[Basalt HTTP API]
    Core --> NVML[NVIDIA NVML]
    Core --> Windows[Windows system and TCP APIs]
    Core --> Analytics[History, inference and energy analytics]
```

The application uses C# and WPF for its native Windows interface, NVIDIA NVML for GPU telemetry, the HTTP APIs of Ollama and Basalt for model operations and Windows networking APIs for connection monitoring.

TCP connection discovery uses `GetExtendedTcpTable` with owner-PID lookup rather than repeatedly launching `netstat`. Process information is shown when available.

LLM-PILOT is designed as a standalone utility, not as an inference server, agent framework or replacement for Ollama or Basalt.

## Analytics and energy monitoring

The native WPF charts use an internal `Polyline` control rather than an external charting library. History buffers retain at most 3,600 samples per series (14,400 for GPU power, which is sampled faster during benchmarks) and a maximum age of one hour.

Inference analytics are based on requests initiated by LLM-PILOT (`POST /api/generate` for Ollama, `POST /v1/chat/completions` for Basalt). External client requests are not intercepted.

The overview shows the tokens of today for the local models, Anthropic and OpenAI. "Energy & Costs" splits them up in the tabs "Local", "Anthropic" and "OpenAI": by program, model or day, for today, 7 days, the current month, the last month or all recorded months.

- **Local models:** tokens per backend and model, for all programs, while LLM-PILOT is running. The backends do not report which program asked.
- **Claude Code and Codex:** read from the session logs these programs keep on this computer (`.claude\projects` and `.codex\sessions` in the user folder), per project folder and model. Only the counters are read and nothing is sent. This can be switched off in the settings.
- **Programs with an API key:** tokens and costs per API key and model as billed by the provider. This needs an admin key in the settings; for Anthropic it requires an organization in the Console. Give every program its own API key to see it as its own line. Days are UTC days, and the figures of Anthropic usually arrive within a few hours.

- **Other currencies:** the providers bill in US dollars. The costs are also shown in the currency of the electricity price, at the daily reference rate of the European Central Bank and without tax. The rate is requested from `www.ecb.europa.eu` only when an admin key is stored, and this can be switched off in the settings.
- **Remaining API credit:** the providers do not report it to other programs. Enter it once as shown on their billing page; LLM-PILOT then subtracts the costs reported since. Enter it again after a top-up or when credit expires.
- **ChatGPT plan:** the remaining limits and, if Codex writes them, the remaining credits at its last answer. Claude Code does not write such figures to its logs.

An admin key can do more than read the usage, so give it an expiry date. LLM-PILOT stores it encrypted for the current Windows user (DPAPI), sends only read requests and sends the key only to its provider. Programs running under the same Windows user could still read it. Claude and ChatGPT in the browser and in the apps are not included.

Energy is calculated by integrating NVML board-power samples over time:

```text
Energy (Wh) = sum(power in W × elapsed seconds) / 3600
Cost = energy (kWh) × configured price per kWh
```

Missing telemetry intervals are excluded, and unavailable measurements are shown as `n/a`. The energy history is saved every five minutes and when the application exits.

- **Idle cost:** GPU energy is split into computing, model loaded but idle, and no model loaded. This is information only, LLM-PILOT never unloads a model on its own.
- **Cost per request:** Energy is measured over exactly the time of each request sent by LLM-PILOT (probe or benchmark), with and without the idle share. Other programs using the GPU at the same time are included in that figure.
- **Whole PC (optional):** A metering plug connected to Home Assistant can supply the consumption of the whole workstation. Address, power sensor (W or kW) and access token are entered in Settings; the token is stored encrypted for the current Windows user.
- **Budget and tariff:** Monthly forecast, monthly budget and an optional second rate for off-peak hours.
- **Load test:** On request, a loaded model answers 1, 2 and 4 parallel requests and prompts of growing length. It never starts on its own.
- **Power limit measurement:** On request, the same prompts are measured at 100, 90, 80, 70 and 60 % of the default GPU power limit. The original limit is restored afterwards. Windows requires administrator rights for this.

## Compatibility

| Component | Target |
| --- | --- |
| Operating system | Windows 11 x64 |
| LLM backend | Ollama or Basalt (checked with 0.11.0) |
| GPU telemetry | NVIDIA GPUs with NVML support |
| Runtime | .NET 10 Windows Desktop Runtime (framework-dependent builds) |
| Default Ollama endpoint | `http://localhost:11434` |
| Default Basalt endpoint | `http://127.0.0.1:8080` |

LLM-PILOT can be used alongside local AI applications such as OpenWebUI, REAPER-AI and ComfyUI. Dedicated integrations with these applications are not required for basic hardware monitoring.

## Installation

Check the [GitHub Releases](https://github.com/robertbackhaus-a11y/LLM-Pilot/releases) page for published Windows installation packages and version-specific instructions.

The v1.6.0 installer is built using Inno Setup 6:

`LLM-PILOT-1.6.0-setup.exe`

The installer supports German and English, per-user installation without administrator privileges, and optional Windows autostart. The framework-dependent application requires the .NET 10 Windows Desktop Runtime; install it if missing. An upgrade over an existing installation keeps `%APPDATA%\LLM-Pilot\config.json` unchanged (verified byte-identical over three real setup runs, see `docs/ANALYSIS.md` section 22 point 7).

`build.cmd` additionally produces a portable package `LLM-PILOT-1.6.0-portable-win-x64.zip` containing the framework-dependent `publish` output plus `LICENSE`, `NOTICE` and a short runtime note. It needs the Microsoft .NET 10 Desktop Runtime (win-x64) and starts by double-clicking `publish\LLM-Pilot.exe`.

### Portable package

Unzip the portable package anywhere writeable and start `LLM-Pilot.exe` by double-click. No installation, no console window and no additional runtime dependency beyond the .NET 10 Desktop Runtime (win-x64). Configuration is written to `%APPDATA%\LLM-Pilot\config.json` as usual, so the portable package and an installed copy can coexist.

Once the installation package is published:

1. Install LLM-PILOT using the instructions accompanying the release.
2. Ensure Ollama or Basalt is installed and running, and the NVIDIA driver is available.
3. Launch LLM-PILOT and open the dashboard from the Windows system tray.
4. Configure the Ollama endpoint if it differs from the default. For Basalt, click "Add Basalt" in the settings; an upgrade keeps the existing settings and does not add it on its own.

## Configuration

Settings are stored in `%APPDATA%\LLM-Pilot\config.json` and written on exit. Invalid configuration files are preserved as `config.json.defekt` and defaults are used.

Configurable options include the Ollama and Basalt endpoints, the Basalt folder, default keep-alive, foreground and background update intervals, tray display, theme, language, autostart, minimize-to-tray behaviour, startup visibility, electricity price, currency, notifications and their limits, update hint, chart window, client-connection filters and window placement.

## Building from source

These instructions apply to the development source tree, if available. The public repository may distribute binaries separately.

The reported development environment uses .NET SDK 11.0.101 and targets `net10.0-windows`. GPU telemetry requires an NVIDIA driver providing `nvml.dll`.

```bat
build.cmd
```

Alternatively:

```bat
dotnet build LLM-Pilot.sln -c Release
dotnet publish src\LLM-Pilot\LLM-Pilot.csproj -c Release -r win-x64 --self-contained false -o publish
```

The published executable is `publish\LLM-Pilot.exe`. A self-contained publish is also possible using `-p:PublishSelfContained=true`.

### Diagnostics and tests

```bat
LLM-Pilot.exe --selftest
dotnet test tests\LLM-Pilot.Tests
```

The self-test prints dashboard telemetry. The v1.6.0 test suite records 470 passing tests on a Windows runner (`dotnet test`), covering telemetry backends, missing NVML handling, bounded history and polling cadence, energy integration and cost calculation, configuration migration/downgrade, single-instance config guard, installer script pins and the formatting/navigation consolidation.

### Source layout

```text
LLM-Pilot.sln
src/LLM-Pilot.Core/    Configuration, telemetry, Ollama, Basalt and analytics
src/LLM-Pilot/         Native WPF application and tray integration
tests/LLM-Pilot.Tests/ xUnit tests
docs/                  Technical analysis and telemetry documentation
```

Technical documentation in the source tree includes `docs/DATA-SOURCES.md`, `docs/HARDWARE-TELEMETRY.md` and `docs/PERFORMANCE.md`. Tests also cover an unreachable backend and missing NVML library; unavailable telemetry is handled without crashing.

## Monitoring limitations

LLM-PILOT distinguishes directly available telemetry from information that cannot be reliably obtained through its current interfaces.

- **Inference metrics:** Only requests issued by LLM-PILOT itself are measured completely. For other clients the overview shows whether a model is computing and how fast, but not which program asked.
- **Temperatures:** CPU core temperature needs a driver and is not shown.
- **Energy consumption:** Energy figures represent GPU consumption unless they are labelled as whole PC, which requires a metering plug in Home Assistant.
- **Client connections:** A TCP connection does not necessarily indicate an active inference. Process attribution may be unavailable, particularly for remote clients.
- **VRAM recovery:** Observed changes in device-wide VRAM usage can be influenced by other applications.

## Roadmap

Future development candidates include LM Studio support, extended inference visibility, model efficiency comparisons and telemetry export. These are prospective capabilities, not claims about the current release.

## Related projects

- [REAPER-AI](https://github.com/robertbackhaus-a11y/REAPER-AI) — Autonomous AI agent platform for local LLM-powered task execution and project automation.
- [Fan-Pilot](https://github.com/robertbackhaus-a11y/Fan-Pilot) — Native Windows utility for hardware monitoring and fan control, providing the foundation for LLM-PILOT's desktop and system-tray integration.

## Acknowledgements

- [ollama-top](https://dozent.net/produkte/ollama-top) — functional inspiration for local Ollama monitoring.

## Feedback and support

Use [GitHub Issues](https://github.com/robertbackhaus-a11y/LLM-Pilot/issues) to report bugs or suggest improvements. Include the application version, Windows version, Ollama or Basalt version and relevant hardware information when reporting a problem.

## License

LLM-PILOT is licensed under the Apache License, Version 2.0. See `LICENSE`. Components reused from Fan-Pilot are documented in `NOTICE`. Third-party components remain subject to their respective licenses.

---

**LLM-PILOT — Visibility and control for your local AI workstation.**
