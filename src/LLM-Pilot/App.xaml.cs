using System;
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

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (!TryAcquireSingleInstance(out var createdNew, out var existing))
        {
            // Refuse the second start without blocking on a modal dialog: notify via the tray
            // and leave as soon as the notification has been handed over.
            NotifyAlreadyRunning();
            Shutdown();
            return;
        }

        _config = ConfigStore.Load(ConfigStore.DefaultPath) ?? new AppConfig();
        ConfigStore.Sanitize(_config);
        OverviewSlots.Fill(_config);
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
            if (_exiting) return;
            if (_config.MinimizeToTray)
            {
                a.Cancel = true;
                _window.Hide();
            }
            else ExitApp();
        };

        _tray = new TrayIcon(ShowWindow, ShowCompact, ExitApp);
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

        if (!(_config.StartMinimized || e.Args.Contains("--minimized")))
            _window.Show();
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
                Text = "LLM-PILOT is already running",
                Visible = true,
            };
            icon.ShowBalloonTip(3000, "LLM-PILOT", "LLM-PILOT is already running.", WinForms.ToolTipIcon.Info);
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
            ep => new LLM_Pilot.Core.Ollama.OllamaClient(ep, TimeSpan.FromSeconds(10)), _config.OllamaEndpoint,
            _config.UpdateIntervalMs, _config.BackgroundUpdateIntervalMs);
        hw.Start();
        oll.Start();
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline && oll.Latest.State == LLM_Pilot.Core.Ollama.OllamaState.Unknown)
            Thread.Sleep(100);
        Thread.Sleep(600);

        var snap = hw.Latest;
        outp.AppendLine($"endpoint={_config.OllamaEndpoint}");
        outp.AppendLine($"ollama_state={oll.Latest.State} version={oll.Latest.Version ?? "n/a"} failures={oll.Latest.FailureCount} error={oll.Latest.Error ?? "-"}");
        outp.AppendLine($"installed={oll.Latest.Installed.Count} loaded={oll.Latest.Loaded.Count} totalVram={oll.Latest.TotalVramBytes}");
        foreach (var m in oll.Latest.Loaded)
            outp.AppendLine($"  loaded: {m.DisplayName} size={m.Size} sizeVram={m.SizeVram} ctx={m.ContextLength} expires={m.ExpiresAt:O}");
        foreach (var g in snap.Gpus)
            outp.AppendLine($"  gpu: {g.Name} avail={g.Availability} util={g.UtilizationPercent} vramUsed={g.VramUsedBytes}B vramTotal={g.VramTotalBytes}B temp={g.TemperatureCelsius}C power={g.PowerDrawWatts}W limit={g.PowerLimitWatts}W");
        outp.AppendLine($"  cpu={snap.CpuRam.CpuUtilizationPercent}% ram={snap.CpuRam.RamUsedBytes}/{snap.CpuRam.RamTotalBytes}B");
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

    private void SaveNow()
    {
        try { ConfigStore.Save(_config, ConfigStore.DefaultPath); }
        catch { /* surfaced in the UI once a status channel exists */ }
    }

    private void ExitApp()
    {
        _exiting = true;
        SaveNow();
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
        _tray?.Dispose();
        if (_mutexOwned) try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        base.OnExit(e);
    }
}




