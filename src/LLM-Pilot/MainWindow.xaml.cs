using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Models;
using LLM_Pilot.Core.Ollama;
using LLM_Pilot.Core.Network;
using AppTheme = LLM_Pilot.Core.Models.ThemeMode;

namespace LLM_Pilot;

/// <summary>
/// Live dashboard: hardware overview (NVML GPU, WMI CPU, Win32 RAM), Ollama status/version,
/// loaded and installed models. All sampling happens on background threads (HardwareMonitor,
/// OllamaMonitor); this window only reads the volatile snapshots from a 500 ms UI dispatcher timer,
/// so no HTTP or WMI call ever blocks the UI thread.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppConfig _config;
    private readonly HardwareMonitor _hardware;
    private readonly OllamaMonitor _ollama;
    private readonly DispatcherTimer _uiTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly ObservableCollection<LoadedModelRow> _loaded = new();
    private readonly ObservableCollection<InstalledModelRow> _installed = new();
    private readonly ObservableCollection<ConnectionRow> _connections = new();
    private ConnectionMonitor? _net;
    private OllamaStatus _lastStatus = new();
    private ulong? _lastVramUsed;
    private bool _closed;
    private readonly LLM_Pilot.Core.Metrics.MetricsHistory _history = new();
    private LLM_Pilot.Core.Metrics.EnergyMonitor? _energy;
    private readonly LLM_Pilot.Core.Metrics.InferenceTracker _inference = new();
    private readonly ObservableCollection<InferenceRow> _inferenceRows = new();
    private int _chartWindowMinutes = 5;
    private ulong? _lastVramFreed;

    /// <summary>Bounded metric history, shared with the tray/compact view.</summary>
    public LLM_Pilot.Core.Metrics.MetricsHistory History => _history;

    /// <summary>Inference metrics for requests LLM-PILOT issued itself.</summary>
    public LLM_Pilot.Core.Metrics.InferenceTracker Inference => _inference;

    /// <summary>Hardware monitor, read by the tray status text in App.</summary>
    public HardwareMonitor Hardware => _hardware;

    /// <summary>Ollama monitor, read by the tray status text in App.</summary>
    public OllamaMonitor Ollama => _ollama;

    /// <summary>Tray tooltip text for the configured display mode (section F01).</summary>
    public string TrayStatusText()
    {
        var gpu = _hardware.Latest.Gpus.FirstOrDefault();
        var ollama = _ollama.Latest;
        var ollamaText = ollama.State == LLM_Pilot.Core.Ollama.OllamaState.Online
            ? $"Ollama {ollama.Version ?? "?"} · {ollama.Loaded.Count} loaded"
            : "Ollama offline";
        return _config.TrayDisplay switch
        {
            TrayDisplayMode.GpuUtilization => gpu is null ? ollamaText : $"GPU {(gpu.UtilizationPercent ?? 0)} %",
            TrayDisplayMode.Vram => gpu is null ? ollamaText : $"VRAM {gpu.DescribeVram()}",
            TrayDisplayMode.GpuTemperature => gpu is null ? ollamaText : $"GPU {Fmt.Temp(gpu.TemperatureCelsius)}",
            TrayDisplayMode.GpuPower => gpu is null ? ollamaText : $"GPU {Fmt.Watts(gpu.PowerDrawWatts)}",
            TrayDisplayMode.OllamaStatus => ollamaText,
            _ => ollamaText,
        };
    }

    public MainWindow(AppConfig config)
    {
        _config = config;
        InitializeComponent();

        LoadedGrid.ItemsSource = _loaded;
        InstalledGrid.ItemsSource = _installed;
        ConnectionGrid.ItemsSource = _connections;
        KeepAliveBox.Text = "5m";
        ConfigPathText.Text = "Configuration: " + ConfigStore.DefaultPath;
        EndpointBox.Text = config.OllamaEndpoint;
        Strings.Parse(config.Language);
        Title = "LLM-PILOT";
        ApplyTheme(config.Theme);
        // Lokalisierung der statischen XAML-Texte, sobald der visuelle Baum existiert.
        Loaded += (_, _) => Strings.Apply(this);

        _hardware = new HardwareMonitor(intervalMs: config.UpdateIntervalMs);
        _ollama = new OllamaMonitor(
            endpoint => new OllamaClient(endpoint, TimeSpan.FromSeconds(5)),
            config.OllamaEndpoint,
            config.UpdateIntervalMs,
            config.BackgroundUpdateIntervalMs);
        _net = new ConnectionMonitor(config.OllamaEndpoint, config.UpdateIntervalMs);

        // Bounded history buffers are filled on the monitor thread, never in the UI thread.
        _hardware.Sampled += snap => { try { _history.Record(snap); } catch { /* never break polling */ } };
        _energy = new LLM_Pilot.Core.Metrics.EnergyMonitor(
            _history.Buffer(LLM_Pilot.Core.Metrics.MetricSeriesId.GpuPower),
            config.PowerPricePerKwh,
            config.Currency);
        _chartWindowMinutes = Math.Clamp(config.ChartWindowMinutes, 1, 60);
        SetupCharts();
        InferenceGrid.ItemsSource = _inferenceRows;
        PriceBox.Text = config.PowerPricePerKwh.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

        _uiTimer.Tick += (_, _) => Render();
        Loaded += (_, _) =>
        {
            _hardware.Start();
            _ollama.Start();
            _net?.Start();
            _uiTimer.Start();
            Render();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _uiTimer.Stop();
            _hardware.Stop();
            _net?.Stop();
            // Reduced polling while the dashboard is closed (requirement F01 / section 6).
            _ollama.SetReducedPolling(true);
        };
    }

    /// <summary>Called when the window is re-shown from the tray: restore full polling.</summary>
    public void ShowCompact()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (_closed)
        {
            _closed = false;
            _uiTimer.Start();
            _hardware.Start();
            _net?.Start();
            _ollama.SetReducedPolling(false);
        }
    }

    private void ApplyTheme(AppTheme mode)
    {
        var effective = mode == AppTheme.System ? SystemTheme() : mode;
        var source = effective == AppTheme.Light ? "/Themes/Light.xaml" : "/Themes/Dark.xaml";
        ThemeButton.Content = effective == AppTheme.Light ? "Dark mode" : "Light mode";
        try
        {
            var dicts = Resources.MergedDictionaries;
            while (dicts.Count > 0) dicts.RemoveAt(dicts.Count - 1);
            dicts.Add(new ResourceDictionary { Source = new Uri(source, UriKind.Relative) });
        }
        catch
        {
            // A missing theme resource must not take the window down; keep the default.
        }
    }

    private static AppTheme SystemTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var v = key?.GetValue("AppsUseLightTheme");
            return v is int i && i == 1 ? AppTheme.Light : AppTheme.Dark;
        }
        catch { return AppTheme.Dark; }
    }

    private void Render()
    {
        RenderHardware(_hardware.Latest);
        RenderOllama(_ollama.Latest);
        RenderConnections();
        RenderCharts();
        RenderInference();
        RenderEnergy();
    }

    private void SetupCharts()
    {
        WindowBox.ItemsSource = LLM_Pilot.Core.Metrics.ChartWindows.Minutes;
        WindowBox.SelectedItem = _chartWindowMinutes;
        ConfigureChart(ChartGpu, LLM_Pilot.Core.Metrics.MetricSeriesId.GpuUtilization, 0, 100);
        ConfigureChart(ChartVram, LLM_Pilot.Core.Metrics.MetricSeriesId.VramUsed, 0, 100);
        ConfigureChart(ChartTemp, LLM_Pilot.Core.Metrics.MetricSeriesId.GpuTemperature, 0, 100);
        ConfigureChart(ChartPower, LLM_Pilot.Core.Metrics.MetricSeriesId.GpuPower, 0, double.NaN);
        ConfigureChart(ChartCpu, LLM_Pilot.Core.Metrics.MetricSeriesId.CpuUtilization, 0, 100);
        ConfigureChart(ChartRam, LLM_Pilot.Core.Metrics.MetricSeriesId.RamUsed, 0, 100);
    }

    private static void ConfigureChart(Controls.LineChart chart, LLM_Pilot.Core.Metrics.MetricSeriesId id, double min, double max)
    {
        chart.Title = LLM_Pilot.Core.Metrics.MetricsHistory.Describe(id);
        chart.SetRange(min, max);
        chart.InvalidateVisual();
    }

    private void RenderCharts()
    {
        var window = LLM_Pilot.Core.Metrics.ChartWindows.ToWindow(_chartWindowMinutes);
        RenderChart(ChartGpu, LLM_Pilot.Core.Metrics.MetricSeriesId.GpuUtilization, window, "%", "0");
        RenderChart(ChartVram, LLM_Pilot.Core.Metrics.MetricSeriesId.VramUsed, window, "%", "0");
        RenderChart(ChartTemp, LLM_Pilot.Core.Metrics.MetricSeriesId.GpuTemperature, window, "°C", "0");
        RenderChart(ChartPower, LLM_Pilot.Core.Metrics.MetricSeriesId.GpuPower, window, "W", "0.0");
        RenderChart(ChartCpu, LLM_Pilot.Core.Metrics.MetricSeriesId.CpuUtilization, window, "%", "0");
        RenderChart(ChartRam, LLM_Pilot.Core.Metrics.MetricSeriesId.RamUsed, window, "%", "0");
    }

    private void RenderChart(Controls.LineChart chart, LLM_Pilot.Core.Metrics.MetricSeriesId id,
        TimeSpan window, string unit, string format)
    {
        var samples = _history.Buffer(id).Window(window);
        var points = new (DateTimeOffset Time, double Value)[samples.Count];
        for (int i = 0; i < samples.Count; i++) points[i] = (samples[i].Timestamp, samples[i].Value);
        chart.SetPoints(points);
        var avg = _history.Buffer(id).Average(window);
        var max = _history.Buffer(id).Max(window);
        chart.ValueLabel = samples.Count == 0
            ? "no data yet"
            : $"n={samples.Count} · avg {(avg is double a ? a.ToString(format) : "n/a")} {unit} · max {(max is double m ? m.ToString(format) : "n/a")} {unit}";
        chart.InvalidateVisual();
    }

    private void RenderInference()
    {
        var completed = _inference.Completed;
        var (gen, prompt, count) = _inference.Summary();
        InferenceSummaryText.Text = count == 0
            ? "no self-triggered request yet"
            : $"{count} request(s) · gen {(gen is double g ? g.ToString("0.0") : "n/a")} t/s · prompt {(prompt is double p ? p.ToString("0.0") : "n/a")} t/s";
        if (completed.Count == _inferenceRows.Count) return;
        _inferenceRows.Clear();
        for (int i = completed.Count - 1; i >= 0 && _inferenceRows.Count < 50; i--)
            _inferenceRows.Add(new InferenceRow(completed[i]));
    }

    private void RenderEnergy()
    {
        if (_energy is null) return;
        var session = _energy.SessionWh;
        var cur = _energy.CurrentWatts;
        var avg = _energy.AverageWatts(LLM_Pilot.Core.Metrics.ChartWindows.ToWindow(_chartWindowMinutes));
        var max = _energy.MaxWatts(LLM_Pilot.Core.Metrics.ChartWindows.ToWindow(_chartWindowMinutes));
        EnergyText.Text = $"GPU power now {(cur is double w ? w.ToString("0.0") : "n/a")} W · avg {(avg is double a ? a.ToString("0.0") : "n/a")} W · " +
                          $"max {(max is double m ? m.ToString("0.0") : "n/a")} W · session {LLM_Pilot.Core.Metrics.EnergyMonitor.FormatEnergy(session)} " +
                          $"({_energy.FormatCost(session)})";
        var today = _energy.TodayWh;
        EnergyDetailText.Text = $"today {LLM_Pilot.Core.Metrics.EnergyMonitor.FormatEnergy(today)} ({_energy.FormatCost(today)}) · " +
                          $"since start {LLM_Pilot.Core.Metrics.EnergyMonitor.FormatEnergy(_energy.SinceStartWh)} · " +
                          $"{_energy.FormatTokensPerKwh(_inference.TotalEvalCount)} · " +
                          $"{_energy.FormatWhPerInference(_inference.CompletedCount, session)}";
    }

    private void WindowBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (WindowBox.SelectedItem is int minutes)
        {
            _chartWindowMinutes = Math.Clamp(minutes, 1, 60);
            _config.ChartWindowMinutes = _chartWindowMinutes;
            FooterText.Text = $"Chart window: {LLM_Pilot.Core.Metrics.ChartWindows.Label(_chartWindowMinutes)}";
        }
    }

    private async void Probe_Click(object sender, RoutedEventArgs e)
    {
        ProbeButton.IsEnabled = false;
        var model = ProbeModelBox.Text.Trim();
        if (model.Length == 0)
        {
            var loaded = _ollama.Latest.Loaded.FirstOrDefault();
            model = loaded?.Name ?? "";
        }
        if (model.Length == 0) { ProbeButton.IsEnabled = true; FooterText.Text = "No model available for a probe request."; return; }
        var prompt = ProbePromptBox.Text;
        var result = await _inference.RunAsync(_config.OllamaEndpoint, model, prompt, 64, TimeSpan.FromMinutes(5));
        ProbeButton.IsEnabled = true;
        FooterText.Text = result.Success
            ? $"Probe on {model}: {result.EvalCount} tokens in {(result.TotalSeconds ?? 0).ToString("0.00")} s"
            : $"Probe on {model} failed: {result.Error}";
        _ollama.RefreshAsync();
    }

    private void ResetEnergy_Click(object sender, RoutedEventArgs e)
    {
        _energy?.ResetSession();
        _inference.Reset();
        _inferenceRows.Clear();
        FooterText.Text = "Session statistics reset (energy integration and inference list).";
    }

    private void PriceBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (double.TryParse(PriceBox.Text, System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var price) && price >= 0)
        {
            _config.PowerPricePerKwh = price;
            if (_energy is not null) _energy.PricePerKwh = price;
            FooterText.Text = $"Price per kWh set to {price.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)} {_config.Currency}";
        }
    }

    private void RenderConnections()
    {
        if (_net is null) return;
        var snap = _net.Latest;
        if (!ReferenceEquals(snap, _lastConnectionSnapshot))
        {
            _lastConnectionSnapshot = snap;
            ReplaceRows(_connections, snap.Connections.Select(c => new ConnectionRow(c)));
        }
        ConnectionSummaryText.Text = !snap.Available
            ? "Connection table unavailable: " + (snap.Error ?? "unknown error")
            : $"{snap.Total} connection(s) to port {snap.Port} · {snap.Established} established · " +
              $"{snap.LocalCount} local · {snap.RemoteCount} remote · {snap.WithProcess} with process name";
    }

    private OllamaConnectionSnapshot? _lastConnectionSnapshot;

    private void RenderHardware(HardwareSnapshot snap)
    {
        if (snap.Gpus.Count == 0)
        {
            GpuText.Text = _hardware.GpuAvailable ? Strings.Get("GPU: none detected") : Strings.Get("GPU telemetry unavailable");
            GpuMemoryText.Text = _hardware.GpuUnavailableReason ?? "";
            GpuExtraText.Text = "";
            GpuProcessText.Text = "";
        }
        else
        {
            var g = snap.Gpus[0];
            GpuText.Text = $"GPU {g.Index}: {g.Name} – {Fmt.Pct(g.UtilizationPercent)} utilisation";
            GpuMemoryText.Text = $"VRAM {g.DescribeVram()} ({Fmt.Pct(g.VramUsedPercent)})";
            GpuExtraText.Text = $"temp {Fmt.Temp(g.TemperatureCelsius)} · power {Fmt.Watts(g.PowerDrawWatts)} / limit {Fmt.Watts(g.PowerLimitWatts)} · " +
                                $"clocks {Fmt.Mhz(g.GraphicsClockMhz)} / mem {Fmt.Mhz(g.MemoryClockMhz)}";
            var procs = snap.Gpus.SelectMany(x => x.GetType() == null ? Array.Empty<GpuProcessInfo>() : Array.Empty<GpuProcessInfo>());
            GpuProcessText.Text = "";
        }

        var cpu = snap.CpuRam;
        CpuText.Text = $"CPU {Fmt.Pct(cpu.CpuUtilizationPercent)} of {cpu.LogicalProcessorCount ?? 0} logical cores";
        RamText.Text = $"RAM {cpu.DescribeRam()} ({Fmt.Pct(cpu.RamUsedPercent)})";
    }

    private void RenderOllama(OllamaStatus status)
    {
        if (status.State == OllamaState.Online)
        {
            OllamaStateText.Text = $"Online – Ollama {status.Version ?? "?"}";
            OllamaStateText.Foreground = (System.Windows.Media.Brush)FindResource("OkBrush");
            OllamaDetailText.Text = $"{status.Loaded.Count} loaded · {status.Installed.Count} installed · " +
                                     $"{(status.LatencyMs is double l ? l.ToString("0") + " ms" : "n/a")} · {_ollama.Endpoint}";
            SubtitleText.Text = $"Ollama online – {status.Loaded.Count} loaded model(s)";
        }
        else
        {
            OllamaStateText.Text = status.State == OllamaState.Unknown ? Strings.Get("Offline / not probed yet") : Strings.Get("OFFLINE");
            OllamaStateText.Foreground = (System.Windows.Media.Brush)FindResource("WarnBrush");
            OllamaDetailText.Text = status.Error is string e ? e : "no probe yet";
            SubtitleText.Text = Strings.Get("Ollama offline");
        }

        if (!ReferenceEquals(status, _lastStatus))
        {
            _lastStatus = status;
            ReplaceRows(_loaded, status.Loaded.Select(m => new LoadedModelRow(m)));
            ReplaceRows(_installed, status.Installed.Select(m => new InstalledModelRow(m)));
            LoadedSummaryText.Text = status.Loaded.Count == 0
                ? Strings.Get("No model is loaded.")
                : $"{status.Loaded.Count} loaded · VRAM in use {Fmt.Bytes(status.TotalVramBytes)} of {Fmt.Bytes(status.TotalModelBytes)} total";
        }
    }

    private static void ReplaceRows<T>(System.Collections.ObjectModel.ObservableCollection<T> target, System.Collections.Generic.IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        _config.Theme = _config.Theme == AppTheme.Light ? AppTheme.Dark : AppTheme.Light;
        ApplyTheme(_config.Theme);
    }

    private void CycleTrayDisplay_Click(object sender, RoutedEventArgs e)
    {
        var modes = Enum.GetValues<TrayDisplayMode>();
        var idx = Array.IndexOf(modes, _config.TrayDisplay);
        _config.TrayDisplay = modes[(idx + 1) % modes.Length];
        FooterText.Text = Strings.Get("Tray display") + ": " + _config.TrayDisplay;
    }

    private void ApplyEndpoint_Click(object sender, RoutedEventArgs e)
    {
        var value = EndpointBox.Text.Trim();
        if (value.Length == 0) return;
        _config.OllamaEndpoint = value;
        _ollama.SetEndpoint(value);
        _net?.SetEndpoint(value);
        _net?.RefreshAsync();
        _ollama.RefreshAsync();
        FooterText.Text = "Endpoint set to " + value;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _ollama.RefreshAsync();
        FooterText.Text = "Refreshing Ollama...";
    }

    private async void Unload_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tag } button) return;
        var before = VramUsed();
        button.IsEnabled = false;
        var result = await Task.Run(() =>
        {
            using var client = new OllamaClient(_config.OllamaEndpoint, TimeSpan.FromSeconds(60));
            return client.UnloadModelAsync(tag).GetAwaiter().GetResult();
        });
        button.IsEnabled = true;
        FooterText.Text = result.Message + await DescribeVramDeltaAsync(before);
        _ollama.RefreshAsync();
    }

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tag } button) return;
        var keepAlive = ParseKeepAlive(KeepAliveBox.Text);
        var before = VramUsed();
        button.IsEnabled = false;
        var result = await Task.Run(() =>
        {
            using var client = new OllamaClient(_config.OllamaEndpoint, TimeSpan.FromMinutes(10));
            return client.LoadModelAsync(tag, keepAlive).GetAwaiter().GetResult();
        });
        button.IsEnabled = true;
        FooterText.Text = result.Message + await DescribeVramDeltaAsync(before);
        _ollama.RefreshAsync();
    }

    private async void UnloadAll_Click(object sender, RoutedEventArgs e)
    {
        UnloadAllButton.IsEnabled = false;
        var before = VramUsed();
        var (unloaded, failed, message) = await Task.Run(() =>
        {
            using var client = new OllamaClient(_config.OllamaEndpoint, TimeSpan.FromMinutes(10));
            return client.UnloadAllAsync().GetAwaiter().GetResult();
        });
        UnloadAllButton.IsEnabled = true;
        FooterText.Text = $"Unloaded {unloaded}, failed {failed}: {message}" + await DescribeVramDeltaAsync(before);
        _ollama.RefreshAsync();
    }

    private ulong? VramUsed()
    {
        try
        {
            var gpus = _hardware.Latest.Gpus;
            ulong? total = null;
            foreach (var g in gpus) total = (total ?? 0) + (g.VramUsedBytes ?? 0);
            return gpus.Count > 0 ? total : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// Reports the VRAM difference measured by NVML around a load/unload action. The waiting between
    /// samples uses <see cref="Task.Delay"/>, never <c>Thread.Sleep</c>, so the UI thread stays free
    /// (requirement: no blocking API calls on the GUI thread).
    /// </summary>
    private async Task<string> DescribeVramDeltaAsync(ulong? before)
    {
        if (before is null) return "";
        // Give NVML a moment to observe the unload; the value is a measurement, not an estimate.
        for (int i = 0; i < 6; i++)
        {
            var after = VramUsed();
            if (after is ulong a && a != before)
            {
                var delta = a >= before ? a - before : before - a;
                return a < before
                    ? $" · VRAM freed by unload: {Fmt.Bytes((long)delta)}"
                    : $" · VRAM used by load: {Fmt.Bytes((long)delta)}";
            }
            await Task.Delay(250);
        }
        return " · VRAM change not observed (NVML telemetry unavailable or unchanged)";
    }

    /// <summary>Switches the UI language (Deutsch/Englisch) and persists it.</summary>
    private void Language_Click(object sender, RoutedEventArgs e)
    {
        var next = Strings.Current == UiLanguage.German ? UiLanguage.English : UiLanguage.German;
        Strings.Set(next);
        _config.Language = Strings.Parse(next == UiLanguage.German ? "de" : "en");
        ConfigStore.Save(_config, ConfigStore.DefaultPath);
        Strings.Apply(this);
        FooterText.Text = "Sprache / language: " + Strings.LangName();
    }

    /// <summary>Toggles the Windows autostart (HKCU Run entry) and persists the choice.</summary>
    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        var enabled = !AutoStart.IsEnabled();
        try
        {
            AutoStart.Set(enabled);
            _config.AutoStartEnabled = enabled;
            ConfigStore.Save(_config, ConfigStore.DefaultPath);
            FooterText.Text = enabled
                ? Strings.Get("Autostart") + ": " + Strings.Get("on")
                : Strings.Get("Autostart") + ": " + Strings.Get("off");
        }
        catch (Exception ex)
        {
            FooterText.Text = Strings.Get("Autostart") + ": " + ex.Message;
        }
    }

    private static TimeSpan ParseKeepAlive(string text)
    {
        var value = (text ?? "").Trim().ToLowerInvariant();
        if (value.Length == 0) return TimeSpan.FromMinutes(5);
        try
        {
            if (value.EndsWith("h")) return TimeSpan.FromHours(double.Parse(value.TrimEnd('h')));
            if (value.EndsWith("m")) return TimeSpan.FromMinutes(double.Parse(value.TrimEnd('m')));
            if (value.EndsWith("s")) return TimeSpan.FromSeconds(double.Parse(value.TrimEnd('s')));
            if (double.TryParse(value, out var n)) return n <= 0 ? TimeSpan.Zero : TimeSpan.FromMinutes(n);
        }
        catch { /* fall through to the default */ }
        return TimeSpan.FromMinutes(5);
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
