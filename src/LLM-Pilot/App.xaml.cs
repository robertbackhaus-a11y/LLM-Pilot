using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Models;
using LLM_Pilot.Core.Overview;

namespace LLM_Pilot;

/// <summary>
/// Application shell: single-instance guard (named mutex), configuration load/save, tray icon and
/// full shutdown. Structure follows LuefterPilot.App but without the fan-control engine.
/// </summary>
public partial class App : Application
{
    private Mutex? _mutex;
    private bool _mutexOwned;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private AppConfig _config = new();
    private DispatcherTimer? _saveTimer;
    private DispatcherTimer? _trayTimer;
    private volatile bool _exiting;
    // True only when this process owns the single-instance mutex and loaded the configuration.
    // A refused second start must never write the config file: it holds only defaults, and
    // saving them would silently reset the running instance's settings (theme, language,
    // energy price, overview slots) on every duplicate start.
    private volatile bool _configOwned;
    // Cross-instance activation channel: a second start connects to this pipe and asks the
    // running instance to show its dashboard instead of being refused silently.
    private const string ActivatePipeName = "LLM-Pilot-Activate";
    private CancellationTokenSource? _ipcCts;
    private System.Windows.Threading.Dispatcher? _mainDispatcher;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mainDispatcher = Dispatcher;

        if (!TryAcquireSingleInstance(out var createdNew, out var existing))
        {
            // A second start is not an error: ask the running instance to bring its dashboard
            // to the front. Only if that fails fall back to the tray notification.
            if (!RequestActivateExistingInstance())
            {
                Strings.Parse(ConfigStore.Load(ConfigStore.DefaultPath)?.Language);
                NotifyAlreadyRunning();
            }
            Shutdown();
            return;
        }

        StartActivationListener();

        _config = ConfigStore.Load(ConfigStore.DefaultPath) ?? new AppConfig();
        ConfigStore.Sanitize(_config);
        OverviewSlots.Fill(_config);
        _configOwned = true;
        SaveNow();

        if (e.Args.Contains("--selftest"))
        {
            SelfTest();
            Shutdown();
            return;
        }

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };

        _window = new MainWindow(_config);
        _window.Closing += (_, a) =>
        {
            _window.RememberPlacement();
            SaveNow();
            if (_exiting) return;
            if (_config.MinimizeToTray)
            {
                a.Cancel = true;
                _window.Hide();
            }
            else
            {
                // ExitApp closes the window itself, which WPF does not allow from inside Closing.
                a.Cancel = true;
                Dispatcher.BeginInvoke(new Action(ExitApp));
            }
        };

        _tray = new TrayIcon(ShowWindow, ShowCompact, ExitApp, "LLM-PILOT", OpenSettings);
        _window.AlertRaised += text => _tray?.ShowWarning(text);
        _window.UpdateFound += text => _tray?.ShowInfo(text);
        _tray.SetText(StatusText());

        // Tray tooltip carries the configured live metric (GPU / VRAM / temperature / power / Ollama).
        _trayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _trayTimer.Tick += (_, _) =>
        {
            try { _tray?.SetText(_window?.TrayStatusText() ?? StatusText()); }
            catch { /* tray text is cosmetic */ }
        };
        _trayTimer.Start();

        try
        {
            var repaired = AutoStart.Repair();
            if (repaired is not null) _tray.ShowInfo(repaired);
        }
        catch { /* autostart is optional */ }

        if (JsonFile.Protected.Count > 0)
            _tray.ShowWarning(Strings.Get("Not readable at the start, so nothing is saved there until LLM-PILOT is restarted: {0}", string.Join(", ", JsonFile.Protected)));

        if (!(_config.StartMinimized || e.Args.Contains("--minimized")))
            _window.Show();
        else
            _window.StartMonitoring(); // hidden start: Loaded only fires once the window is shown
    }

    /// <summary>
    /// Client side of the activation channel: tells an already running instance to show its window.
    /// </summary>
    private static bool RequestActivateExistingInstance()
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", ActivatePipeName, PipeDirection.Out);
                client.Connect(1200);
                using var writer = new StreamWriter(client) { AutoFlush = true };
                writer.WriteLine("activate");
                writer.Flush();
                return true;
            }
            catch
            {
                // Pipe not reachable yet (instance still starting) or already gone.
            }
        }
        return false;
    }

    /// <summary>
    /// Server side of the activation channel: one background thread serves activation requests
    /// from later starts and forwards them to the UI thread. No extra process is created.
    /// </summary>
    private void StartActivationListener()
    {
        _ipcCts = new CancellationTokenSource();
        var token = _ipcCts.Token;
        var thread = new Thread(() => ActivationLoop(token))
        {
            IsBackground = true,
            Name = "LLM-Pilot-Activation",
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    private void ActivationLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(ActivatePipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                server.WaitForConnection();
                using var reader = new StreamReader(server);
                reader.ReadLine();
                var dispatcher = _mainDispatcher;
                if (dispatcher is null) continue;
                dispatcher.BeginInvoke(new Action(ShowWindow));
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (token.IsCancellationRequested) break;
                try { Thread.Sleep(200); } catch { break; }
            }
        }
    }

    private bool TryAcquireSingleInstance(out bool createdNew, out bool existing)
    {
        createdNew = false;
        existing = false;
        var name = "Local\\LLM-Pilot-SingleInstance";
        try
        {
            _mutex = new Mutex(true, name, out createdNew);
            _mutexOwned = createdNew;
            return createdNew;
        }
        catch (AbandonedMutexException)
        {
            // Previous instance died while holding the mutex: take it over.
            _mutexOwned = true;
            return true;
        }
        catch
        {
            existing = true;
            return false;
        }
    }

    private static void NotifyAlreadyRunning()
    {
        try
        {
            using var icon = new WinForms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Warning,
                Text = Strings.Get("LLM-PILOT is already running."),
                Visible = true,
            };
            icon.ShowBalloonTip(3000, "LLM-PILOT", Strings.Get("LLM-PILOT is already running."), WinForms.ToolTipIcon.Info);
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline) Thread.Sleep(100);
        }
        catch
        {
            // The notification is a courtesy; the refusal itself already happened.
        }
    }

    /// <summary>
    /// Headless diagnostic (`LLM-Pilot.exe --selftest`): prints the values the dashboard would show,
    /// used to verify the telemetry and Ollama pipeline without reading the UI.
    /// </summary>
    private void SelfTest()
    {
        var outp = new System.Text.StringBuilder();
        using var hw = new LLM_Pilot.Core.Hardware.HardwareMonitor(intervalMs: 500);
        using var oll = new LLM_Pilot.Core.Ollama.OllamaMonitor(
            ep => LLM_Pilot.Core.Backends.BackendFactory.CreateClient(_config.BackendKind, ep, TimeSpan.FromSeconds(10)), _config.OllamaEndpoint,
            _config.UpdateIntervalMs, _config.BackgroundUpdateIntervalMs);
        hw.Start();
        oll.Start();
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline && oll.Latest.State == LLM_Pilot.Core.Ollama.OllamaState.Unknown)
            Thread.Sleep(100);
        Thread.Sleep(600);

        LLM_Pilot.Core.Hardware.HostSnapshot? host = null;
        using (var hostMonitor = new LLM_Pilot.Core.Hardware.HostMetricsMonitor(_config.OllamaEndpoint) { Kind = LLM_Pilot.Core.Backends.BackendKinds.Resolve(_config.BackendKind) })
        {
            hostMonitor.Sampled += s => host = s;
            hostMonitor.Start();
            for (int i = 0; i < 50 && host?.DriveReadBytesPerSecond is null; i++) Thread.Sleep(100); // read speed needs two samples
        }

        var snap = hw.Latest;
        outp.AppendLine($"endpoint={_config.OllamaEndpoint}");
        outp.AppendLine($"ollama_state={oll.Latest.State} version={oll.Latest.Version ?? "n/a"} failures={oll.Latest.FailureCount} error={oll.Latest.Error ?? "-"}");
        outp.AppendLine($"installed={oll.Latest.Installed.Count} loaded={oll.Latest.Loaded.Count} totalVram={oll.Latest.TotalVramBytes}");
        foreach (var m in oll.Latest.Loaded)
            outp.AppendLine($"  loaded: {m.DisplayName} size={m.Size} sizeVram={m.SizeVram} ctx={m.ContextLength} expires={m.ExpiresAt:O}");
        foreach (var g in snap.Gpus)
            outp.AppendLine($"  gpu: {g.Name} avail={g.Availability} util={g.UtilizationPercent} vramUsed={g.VramUsedBytes}B vramTotal={g.VramTotalBytes}B temp={g.TemperatureCelsius}C power={g.PowerDrawWatts}W limit={g.PowerLimitWatts}W clockLimits={g.ClockLimits} fan={g.FanSpeedPercent}% pcieRx={g.PcieReceiveBytesPerSecond}B/s pcieTx={g.PcieTransmitBytesPerSecond}B/s pcie=Gen{g.PcieGeneration}x{g.PcieWidth}");
        outp.AppendLine($"  cpu={snap.CpuRam.CpuUtilizationPercent}% ram={snap.CpuRam.RamUsedBytes}/{snap.CpuRam.RamTotalBytes}B");
        outp.AppendLine($"  host: {host}");
        outp.AppendLine($"config: language={_config.Language} theme={_config.Theme} trayDisplay={_config.TrayDisplay} autostart={_config.AutoStartEnabled} minimizeToTray={_config.MinimizeToTray} startMinimized={_config.StartMinimized}");
        outp.AppendLine($"config: updateMs={_config.UpdateIntervalMs} backgroundMs={_config.BackgroundUpdateIntervalMs} chartWindowMinutes={_config.ChartWindowMinutes} keepAliveSeconds={_config.DefaultKeepAliveSeconds}");
        outp.AppendLine($"config: price={_config.PowerPricePerKwh} {_config.Currency} connectionsFilter={_config.ConnectionFilter} showOwn={_config.ShowOwnConnections} showNonEstablished={_config.ShowNonEstablishedConnections}");
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "llm-pilot-selftest.txt");
        try { System.IO.File.WriteAllText(path, outp.ToString()); } catch { }
        Console.WriteLine(outp.ToString());
    }

    private string StatusText() => $"LLM-PILOT \u2013 {_config.OllamaEndpoint}";

    private void ShowWindow()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void ShowCompact()
    {
        if (_window is null) return;
        _window.ShowCompact();
    }

    /// <summary>Opens the settings window on top of the (possibly hidden) dashboard.</summary>
    private void OpenSettings()
    {
        if (_window is null) return;
        _window.ShowSettings();
    }

    private void SaveNow()
    {
        if (!_configOwned) return;
        try { ConfigStore.Save(_config, ConfigStore.DefaultPath); }
        catch { /* surfaced in the UI once a status channel exists */ }
    }

    /// <summary>Windows shuts down or the user signs out: the window is not closed in an orderly way then.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _exiting = true;
        try { _window?.RememberPlacement(); SaveNow(); _window?.SaveEnergyHistory(); } catch { /* never block the shutdown */ }
        base.OnSessionEnding(e);
    }

    private void ExitApp()
    {
        _exiting = true;
        SaveNow();
        _window?.SaveEnergyHistory();
        try { _ipcCts?.Cancel(); } catch { }
        _saveTimer?.Stop();
        _trayTimer?.Stop();
        _tray?.Dispose();
        _tray = null;
        _window?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SaveNow();
        try { _ipcCts?.Cancel(); } catch { }
        _tray?.Dispose();
        if (_mutexOwned) try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        base.OnExit(e);
    }
}




