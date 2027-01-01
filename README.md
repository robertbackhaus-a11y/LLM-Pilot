# LLM-PILOT

**The control panel for AI on your Windows PC: local models with Ollama and Basalt, tokens and costs of Anthropic and OpenAI.**

![Platform](https://img.shields.io/badge/platform-Windows%2011-0078D4) ![Ollama](https://img.shields.io/badge/backend-Ollama-black) ![Basalt](https://img.shields.io/badge/backend-Basalt-6E40C9) ![Anthropic](https://img.shields.io/badge/usage-Anthropic-D97757) ![OpenAI](https://img.shields.io/badge/usage-OpenAI-412991) ![GPU](https://img.shields.io/badge/GPU-NVIDIA-76B900) ![.NET](https://img.shields.io/badge/.NET-10%20LTS-512BD4) ![License](https://img.shields.io/badge/license-Apache--2.0-blue)

[Download](https://github.com/robertbackhaus-a11y/LLM-Pilot/releases/latest) · [Changelog](CHANGELOG.md) · [Report a problem](https://github.com/robertbackhaus-a11y/LLM-Pilot/issues)

![LLM-PILOT overview](docs/images/overview.png)

## What is LLM-PILOT?

LLM-PILOT is a Windows desktop application for people who run language models on their own NVIDIA graphics card and also use Claude or OpenAI. It brings both together in one window:

| | Supported | What LLM-PILOT does |
| --- | --- | --- |
| **Local models** | [Ollama](https://ollama.com) and [Basalt](https://github.com/jesdga95/basalt) | Monitors and controls the server and its models, measures speed, tokens and electricity |
| **Anthropic** | Claude Code and programs with an Anthropic API key | Shows tokens, and the costs billed for API keys |
| **OpenAI** | Codex and programs with an OpenAI API key | Shows tokens, and the costs billed for API keys |

It does three things:

- **It shows what is going on.** Which models are loaded, how much GPU memory is left, how fast the models answer, and what slows them down.
- **It gives you control.** Load and unload models, start and stop the server, and download, update or delete Ollama models, without the command line.
- **It shows what AI costs you.** Electricity used by the GPU and tokens of the local models, next to the tokens and costs of Claude Code, Codex and your own programs that use the Anthropic or OpenAI API.

It runs in the system tray, in German or English, and warns you when the GPU gets too hot, its memory fills up, the server stops responding or the monthly budget is nearly used up.

### Questions it answers

| Question | Where to look |
| --- | --- |
| Is there enough GPU memory for another model or for image generation? | Overview, Backends |
| Why is the model so slow? | Overview (bottlenecks), Diagnostics |
| Is a model computing right now, and which programs are connected to the server? | Overview |
| Which of my models is the fastest on this PC? | Analytics (benchmark) |
| What does the GPU cost me per day and month, and how much of that is idle time? | Energy & Costs |
| How many tokens do my local models, Claude and OpenAI use, and what does the API cost? | Energy & Costs |

### What it is not

LLM-PILOT does not run models itself, and it is not a chat program, an agent or a proxy. It needs Ollama or Basalt, and it works alongside programs such as Open WebUI, REAPER-AI or ComfyUI without any change to them. It does not read the requests of other programs, so it can show that a model is busy and how fast it is, but not who asked or what was asked.

## Getting started

You need:

- Windows 11 (x64)
- the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)
- Ollama, or Basalt (checked with 0.11.0)
- an NVIDIA graphics card with its driver, for all GPU and energy values

Then:

1. Download the installer (`LLM-PILOT-<version>-setup.exe`) from the [latest release](https://github.com/robertbackhaus-a11y/LLM-Pilot/releases/latest) and run it. It needs no administrator rights.
2. Start LLM-PILOT. Ollama at its default address `http://127.0.0.1:11434` is already set up. For another address, or to use Basalt, open **Settings**.
3. Enter your electricity price in the settings, so that the costs are right.

To run it without installing, unzip the portable package (`LLM-PILOT-<version>-portable-win-x64.zip`) and start `publish\LLM-Pilot.exe`. Both variants use the same settings, and only one of them can run at a time.

Closing the window keeps LLM-PILOT running in the tray, which can be changed in the settings. A left click on the tray icon opens it again.

## The views

The screenshots show v1.6.0 with invented example data.

### Overview

The tiles at the top show each configured server with its state and number of loaded models. The active one supplies the values of the dashboard, a click on another tile switches.

- **Hardware:** GPU load, GPU memory, temperature, power, CPU and RAM
- **Today:** energy, electricity costs, and tokens of the local models, Anthropic and OpenAI
- **Bottlenecks:** GPU slowed down by power limit or temperature, memory controller, PCIe, fan, RAM of the model server, page file and model drive
- **Model activity:** busy or idle and tokens per second, for all programs that use the local server
- **History:** live charts of up to one hour and hourly averages for up to 90 days, with CSV export
- **Client connections:** connected programs with process name and PID where Windows reports them

![History over 7 days and client connections](docs/images/history.png)

### Backends

Load and unload single models, or unload all of them when another program needs the GPU. With Ollama you can also download, update and delete models. For each Ollama model that is not loaded, the table estimates whether it fits into the GPU memory.

**Start server** and **Stop server** work for a server on this computer. Stopping aborts requests in progress, so LLM-PILOT asks first.

![Models and backend with Ollama](docs/images/backends.png)

### Energy & Costs

**Energy** shows consumption and costs per day, week and month, a forecast and a monthly budget. It separates computing from a model that is loaded but idle and from no model at all. A second rate for off-peak hours is supported. The values cover the graphics card only, unless you connect a metering plug for the whole PC through Home Assistant.

![Energy and costs](docs/images/energy.png)

**Local, Anthropic and OpenAI** split the tokens by program, model or day, for today up to all recorded months:

| Source | What you see | What it needs |
| --- | --- | --- |
| Local models | Tokens per server and model, for all programs that use the local server, while LLM-PILOT is running | Nothing |
| Claude Code and Codex | Tokens per project folder and model, from the logs these programs keep on this computer. For Codex also the limits of the ChatGPT plan | Nothing, can be switched off |
| Programs with an API key | Tokens and costs per API key and model, as billed by the provider | An admin key of Anthropic or OpenAI |

Claude and ChatGPT in the browser and in their apps are not included.

![Tokens and costs of programs with an Anthropic API key, and of Claude Code](docs/images/usage-anthropic.png)

<details>
<summary>More screenshots: OpenAI, local models, all recorded months</summary>

![Tokens and costs of programs with an OpenAI API key, and of Codex](docs/images/usage-openai.png)

![Tokens of the local models](docs/images/usage-local.png)

![Tokens and costs of all recorded months](docs/images/usage-months.png)

</details>

### Diagnostics

Checks the measured values against fixed limits and says in plain words what is wrong: GPU, memory and temperature limits, power throttling, RAM and page file, models that are loaded and unloaded too often, and servers that are slow or unavailable. It only reports and never changes anything.

![Diagnostics](docs/images/diagnostics.png)

### Analytics

Measures your models with requests that LLM-PILOT sends itself: speed, time to the first token, duration, errors and energy per request. All of this runs only when you start it.

- **Benchmark:** compares models with the same prompts
- **Load test:** parallel requests and prompts of growing length
- **Economical power limit:** measures speed and consumption at 100 to 60 % of the default GPU power limit and then restores the original limit. This needs administrator rights.

![Analytics of own requests](docs/images/analytics.png)

## Ollama and Basalt compared

Both can be set up at the same time.

| | Ollama | Basalt |
| --- | --- | --- |
| Status, models, context window, client connections | Yes | Yes |
| Model activity and tokens per second (local server) | Yes | Yes |
| Start and stop the server (local server) | Yes | Yes, needs the Basalt folder in the settings |
| Load, unload, unload all | Yes | Yes |
| Probe, benchmark, load test | Yes | Yes, without the load time |
| GPU memory per model | Yes | Lower bound, only with one loaded model |
| File size, quantization, parameters, share on the CPU | Yes | Not reported by Basalt |
| Download, update, delete, memory estimate | Yes | No, models are listed in `basalt_config.json` |
| How long a model stays loaded | Keep-alive in the LLM-PILOT settings | Set in `basalt_config.json` |
| Server with an API key | Not supported | Not supported |

To use Basalt, click **Add Basalt** in the settings. The default address is `http://127.0.0.1:8080`. LLM-PILOT never changes `basalt_config.json`.

<details>
<summary>Screenshot: models and backend with Basalt</summary>

![Models and backend with Basalt](docs/images/basalt.png)

</details>

## Your data

Settings and histories are stored on your computer in `%APPDATA%\LLM-Pilot`. There is no account and no telemetry. Apart from your model servers, LLM-PILOT contacts only:

| Address | Purpose | When |
| --- | --- | --- |
| `api.github.com` | Check for a new version, nothing is downloaded or installed | Once a day, can be switched off |
| `api.anthropic.com`, `api.openai.com` | Read usage and costs | Only with an admin key |
| `www.ecb.europa.eu` | Exchange rate for API costs | Only with an admin key, can be switched off |
| Your Home Assistant | Power of the whole PC | Only when set up |

From the logs of Claude Code and Codex only the counters, models and project folders are used, and nothing of it is sent.

Admin keys and the Home Assistant token are stored encrypted for your Windows user. Programs running under the same user could still read them, and an admin key can do more than read the usage, so give it an expiry date.

## Good to know

- **Several graphics cards:** the dashboard, history and energy values use the first one.
- **Idle and GPU memory values** apply to the whole graphics card. Other programs that use it are included.
- **Energy** is only recorded while LLM-PILOT is running. Gaps are left out, not estimated.
- **Memory estimate:** a rough upper value for Ollama on this computer. It does not know a context length that is set only in the Ollama desktop app.
- **Stopping Ollama** also ends the Ollama desktop app if it supervises the server, because it would start the server again. Servers on other ports, in Docker or in WSL are left alone.
- **Starting Ollama** on a port other than its own uses `ollama serve`, which does not know settings made in the desktop app, such as the model folder. Use `OLLAMA_MODELS` for that.
- **API costs:** providers only know API keys, so give each program its own key to see it as its own line. The remaining credit is estimated from the amount you enter.
- **Own resource use:** about 100 MB of RAM when started in the tray, about 220 MB and 5 % of one CPU core with the window open. Measured with v0.3.0 and v0.9.2, see [PERFORMANCE.md](docs/PERFORMANCE.md).

## Building from source

You need Windows, the .NET 10 SDK and, for the installer, Inno Setup 6.

```bat
dotnet test LLM-Pilot.sln
build.cmd
```

`build.cmd` writes the application to `publish\` and the portable package to `artifacts\`. Afterwards, `installer\LLM-Pilot.iss` builds the installer. `LLM-Pilot.exe --selftest` writes the current measurements to `%TEMP%\llm-pilot-selftest.txt`.

```text
src/LLM-Pilot.Core/     Measurements, Ollama and Basalt, usage, analytics and settings
src/LLM-Pilot/          WPF application and tray icon
tests/LLM-Pilot.Tests/  xUnit tests
docs/                   Technical documentation, partly in German
```

LLM-PILOT is written in C# with WPF. It reads the GPU through NVIDIA NVML and everything else through the HTTP APIs of the model servers and Windows itself. Where each value comes from is described in [DATA-SOURCES.md](docs/DATA-SOURCES.md) and [HARDWARE-TELEMETRY.md](docs/HARDWARE-TELEMETRY.md), plans for later versions in the [roadmap](ROADMAP.md).

## Feedback

Please report problems and suggestions as [GitHub issues](https://github.com/robertbackhaus-a11y/LLM-Pilot/issues), with the versions of LLM-PILOT, Windows and Ollama or Basalt, and your graphics card.

## Related projects

- [REAPER-AI](https://github.com/robertbackhaus-a11y/REAPER-AI): autonomous AI agent platform for local models
- [Fan-Pilot](https://github.com/robertbackhaus-a11y/Fan-Pilot): hardware monitoring and fan control for Windows, the basis of LLM-PILOT's tray integration
- [ollama-top](https://dozent.net/produkte/ollama-top): inspiration for the Ollama monitoring

## License

Apache License 2.0, see [LICENSE](LICENSE). Reused components are listed in [NOTICE](NOTICE).
