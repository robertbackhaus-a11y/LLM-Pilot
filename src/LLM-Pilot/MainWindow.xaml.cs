using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Metrics;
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
    /// <summary>UX01: one row per model name, covering installed and loaded state.</summary>
    private readonly ObservableCollection<ModelRow> _models = new();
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

        ModelGrid.ItemsSource = _models;
        ConnectionGrid.ItemsSource = _connections;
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
        SetView(showOllama: false); // default view: hardware and KPIs
        SetupCharts();
        InferenceGrid.ItemsSource = _inferenceRows;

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

    /// <summary>Opens the settings window from the tray context menu (UX02).</summary>
    public void ShowSettings()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Settings_Click(this, new RoutedEventArgs());
    }

    private void ApplyTheme(AppTheme mode)
    {
        var effective = mode == AppTheme.System ? SystemTheme() : mode;
        var source = effective == AppTheme.Light ? "/Themes/Light.xaml" : "/Themes/Dark.xaml";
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
        // Percentage charts are pinned to 0..100 %; temperature and power stay dynamic.
        ConfigureChart(ChartGpu, LLM_Pilot.Core.Metrics.MetricSeriesId.GpuUtilization, 0, 100, fixedRange: true);
        ConfigureChart(ChartVram, LLM_Pilot.Core.Metrics.MetricSeriesId.VramUsed, 0, 100, fixedRange: true);
        ConfigureChart(ChartTemp, LLM_Pilot.Core.Metrics.MetricSeriesId.GpuTemperature, 0, double.NaN, fixedRange: false);
        ConfigureChart(ChartPower, LLM_Pilot.Core.Metrics.MetricSeriesId.GpuPower, 0, double.NaN, fixedRange: false);
        ConfigureChart(ChartCpu, LLM_Pilot.Core.Metrics.MetricSeriesId.CpuUtilization, 0, 100, fixedRange: true);
        ConfigureChart(ChartRam, LLM_Pilot.Core.Metrics.MetricSeriesId.RamUsed, 0, 100, fixedRange: true);
    }

    private static void ConfigureChart(Controls.LineChart chart, LLM_Pilot.Core.Metrics.MetricSeriesId id,
        double min, double max, bool fixedRange)
    {
        chart.Title = LLM_Pilot.Core.Metrics.MetricsHistory.Describe(id);
        chart.Unit = LLM_Pilot.Core.Metrics.MetricsHistory.UnitOf(id);
        chart.SetRange(min, double.IsNaN(max) ? min + 1 : max);
        chart.AutoScaleY = !fixedRange;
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
                          $"max {(max is double m ? m.ToString("0.0") : "n/a")} W · session {EnergyMonitor.FormatEnergy(session)} = {_energy.FormatCost(session)}";
        var today = _energy.TodayWh;
        EnergyDetailText.Text = $"today {EnergyMonitor.FormatEnergy(today)} = {_energy.FormatCost(today)} · " +
                          $"since start {EnergyMonitor.FormatEnergy(_energy.SinceStartWh)} · " +
                          $"price {_config.PowerPricePerKwh.ToString("0.0000")} {_config.Currency}/kWh · " +
                          $"{_energy.FormatTokensPerKwh(_inference.TotalEvalCount)} · " +
                          $"{_energy.FormatWhPerInference(_inference.CompletedCount, session)}";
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

    /// <summary>
    /// UX03: applies the configured connection filter (hide LLM-PILOT's own connections, hide TCP
    /// states that are no longer established) before binding, and reports how many rows are shown and
    /// hidden. A TCP connection is never presented as a running inference; that stays in the
    /// inference list, which only counts requests LLM-PILOT issued itself.
    /// </summary>
    private void RenderConnections()
    {
        if (_net is null) return;
        var snap = _net.Latest;
        if (!ReferenceEquals(snap, _lastConnectionSnapshot))
        {
            _lastConnectionSnapshot = snap;
            var options = ConnectionFilterOptions.FromPreset(_config.ConnectionFilter, _config.ShowOwnConnections, _config.ShowNonEstablishedConnections);
            var filtered = ConnectionMonitor.ApplyFilter(snap.Connections, options);
            _lastConnectionFilter = filtered;
            ReplaceRows(_connections, filtered.Visible.Select(c => new ConnectionRow(c)));
        }
        var f = _lastConnectionFilter;
        ConnectionSummaryText.Text = !snap.Available
            ? Strings.Get("Connection table unavailable: ") + (snap.Error ?? "unknown error")
            : f is null
                ? Strings.Get("No client connections.")
                : string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    Strings.Get("{0} connection(s) to port {1} · {2} shown · {3} hidden ({4} own, {5} not established) · {6} established · {7} with process name"),
                    f.Total, snap.Port, f.Visible.Count, f.HiddenTotal, f.HiddenOwn, f.HiddenNonEstablished, f.EstablishedVisible,
                    f.Visible.Count(c => c.ProcessResolved));
        ConnectionFilterNoteText.Text = f is null || f.Total == 0
            ? Strings.Get("A TCP connection is not a running inference - it only shows an open socket to the Ollama port.")
            : Strings.Get("Shown are TCP connections to the Ollama port, not running inferences. Inferences are counted separately below.");
    }

    private ConnectionFilterResult? _lastConnectionFilter;

    private OllamaConnectionSnapshot? _lastConnectionSnapshot;

    private void RenderHardware(HardwareSnapshot snap)
    {
        // UX01: the six key figures are rendered as KPI tiles instead of plain text lines.
        if (snap.Gpus.Count == 0)
        {
            KpiGpu.Value = _hardware.GpuAvailable ? Strings.Get("GPU: none detected") : Strings.Get("GPU telemetry unavailable");
            KpiGpu.Detail = _hardware.GpuUnavailableReason ?? "";
            KpiVram.Value = "-";
            KpiVram.Detail = "";
            KpiTemp.Value = "-";
            KpiTemp.Detail = "";
            KpiPower.Value = "-";
            KpiPower.Detail = "";
        }
        else
        {
            var g = snap.Gpus[0];
            KpiGpu.Value = Fmt.Pct(g.UtilizationPercent);
            KpiGpu.Detail = $"GPU {g.Index} · {g.Name} · clocks {Fmt.Mhz(g.GraphicsClockMhz)} / mem {Fmt.Mhz(g.MemoryClockMhz)}";
            KpiVram.Value = Fmt.Pct(g.VramUsedPercent);
            KpiVram.Detail = g.DescribeVram();
            KpiTemp.Value = Fmt.Temp(g.TemperatureCelsius);
            KpiTemp.Detail = Strings.Get("Temperature");
            KpiPower.Value = Fmt.Watts(g.PowerDrawWatts);
            KpiPower.Detail = Strings.Get("Power limit") + " " + Fmt.Watts(g.PowerLimitWatts);
        }

        var cpu = snap.CpuRam;
        KpiCpu.Value = Fmt.Pct(cpu.CpuUtilizationPercent);
        KpiCpu.Detail = $"{cpu.LogicalProcessorCount ?? 0} logical cores";
        KpiRam.Value = Fmt.Pct(cpu.RamUsedPercent);
        KpiRam.Detail = cpu.DescribeRam();
    }

    private void RenderOllama(OllamaStatus status)
    {
        if (status.State == OllamaState.Online)
        {
            OllamaStateText.Text = $"Online – Ollama {status.Version ?? "?"}";
            OllamaStateText.Foreground = (System.Windows.Media.Brush)FindResource("OkBrush");
            // The endpoint itself is configured in Settings and is not repeated on the dashboard.
            OllamaDetailText.Text = $"{status.Loaded.Count} loaded · {status.Installed.Count} installed · " +
                                     $"{(status.LatencyMs is double l ? l.ToString("0") + " ms" : "n/a")}";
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
            ReplaceRows(_models, BuildModelRows(status));
            LoadedSummaryText.Text = status.Loaded.Count == 0
                ? Strings.Get("No model is loaded.")
                : $"{status.Loaded.Count} loaded · held by Ollama models: {Fmt.Bytes(status.TotalVramBytes)} VRAM / {Fmt.Bytes(status.TotalModelBytes)} model size · GPU capacity {Fmt.Bytes((long?)_hardware.Latest.Gpus.FirstOrDefault()?.VramTotalBytes)}";
        }
    }

    /// <summary>
    /// UX01: merges the installed and the loaded model list into one row per model name,
    /// so load state, VRAM occupancy and the row actions live in the same table.
    /// </summary>
    private static System.Collections.Generic.List<ModelRow> BuildModelRows(OllamaStatus status)
    {
        var rows = new System.Collections.Generic.List<ModelRow>();
        var loaded = new System.Collections.Generic.Dictionary<string, OllamaLoadedModel>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var m in status.Loaded) loaded[m.Name] = m;
        var installed = new System.Collections.Generic.Dictionary<string, OllamaInstalledModel>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var m in status.Installed) installed[m.Name] = m;

        var names = new System.Collections.Generic.SortedSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var m in status.Loaded) names.Add(m.Name);
        foreach (var m in status.Installed) names.Add(m.Name);

        foreach (var name in names)
        {
            installed.TryGetValue(name, out var inst);
            loaded.TryGetValue(name, out var load);
            rows.Add(new ModelRow(name, inst, load));
        }
        return rows;
    }

    private static void ReplaceRows<T>(System.Collections.ObjectModel.ObservableCollection<T> target, System.Collections.Generic.IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }

    /// <summary>
    /// UX04: the dashboard is split into two views. The hardware view shows the KPI tiles, the
    /// live-history charts, the client connections and the energy card; the Ollama view shows only
    /// the connection status, the model table and the inference list. Exactly one of the two is
    /// visible at a time, switched by the single header button, which is labelled "Ollama" in the
    /// hardware view and "Hardware" in the Ollama view and therefore always returns to the other one.
    /// </summary>
    private bool _ollamaView;

    /// <summary>Toggles between the hardware view and the Ollama view.</summary>
    private void OllamaView_Click(object sender, RoutedEventArgs e) => SetView(showOllama: !_ollamaView);

    private void SetView(bool showOllama)
    {
        _ollamaView = showOllama;
        var hardware = !showOllama;
        if (KpiCard is not null) KpiCard.Visibility = hardware ? Visibility.Visible : Visibility.Collapsed;
        if (HistoryCard is not null) HistoryCard.Visibility = hardware ? Visibility.Visible : Visibility.Collapsed;
        if (ConnectionsCard is not null) ConnectionsCard.Visibility = hardware ? Visibility.Visible : Visibility.Collapsed;
        if (EnergyCard is not null) EnergyCard.Visibility = hardware ? Visibility.Visible : Visibility.Collapsed;
        if (ModelsCard is not null) ModelsCard.Visibility = showOllama ? Visibility.Visible : Visibility.Collapsed;
        if (InferenceCard is not null) InferenceCard.Visibility = showOllama ? Visibility.Visible : Visibility.Collapsed;
        // "Ollama" is spelled identically in both languages; the return label is localized.
        if (OllamaButton is not null)
        {
            OllamaButton.Content = showOllama ? Strings.Get("Hardware") : Strings.Get("Ollama");
            OllamaButton.ToolTip = showOllama
                ? Strings.Get("Back to the hardware and KPI view")
                : Strings.Get("Show the Ollama models and inference view");
        }
        if (RootScroll is not null) RootScroll.ScrollToHome();
    }

    /// <summary>Opens the native settings window (endpoint, intervals, language, theme, tray, autostart, energy, filters).</summary>
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(ConfigStore.Clone(_config)) { Owner = this };
        window.Applied += OnSettingsApplied;
        window.ShowDialog();
    }

    /// <summary>
    /// Adopts the configuration written by the settings window. Intervals, the chart window, the
    /// endpoint and the filters are applied immediately; language, theme, tray display, autostart and
    /// the start behaviour are persisted and documented as restart-required where the running process
    /// cannot change them (autostart registry, minimized start).
    /// </summary>
    private void OnSettingsApplied(AppConfig updated)
    {
        var previousEndpoint = _config.OllamaEndpoint;
        _config.OllamaEndpoint = updated.OllamaEndpoint;
        _config.DefaultKeepAliveSeconds = updated.DefaultKeepAliveSeconds;
        _config.UpdateIntervalMs = updated.UpdateIntervalMs;
        _config.BackgroundUpdateIntervalMs = updated.BackgroundUpdateIntervalMs;
        _config.ChartWindowMinutes = updated.ChartWindowMinutes;
        _config.PowerPricePerKwh = updated.PowerPricePerKwh;
        _config.Currency = updated.Currency;
        _config.ShowOwnConnections = updated.ShowOwnConnections;
        _config.ShowNonEstablishedConnections = updated.ShowNonEstablishedConnections;
        _config.ConnectionFilter = updated.ConnectionFilter;
        _config.Language = updated.Language;
        _config.Theme = updated.Theme;
        _config.TrayDisplay = updated.TrayDisplay;
        _config.AutoStartEnabled = updated.AutoStartEnabled;
        _config.StartMinimized = updated.StartMinimized;
        _config.MinimizeToTray = updated.MinimizeToTray;
        ConfigStore.Save(_config, ConfigStore.DefaultPath);

        Strings.Parse(_config.Language);
        ApplyTheme(_config.Theme);
        Strings.Apply(this);
        SetView(_ollamaView); // keep the view consistent and re-localize the toggle button
        _lastConnectionSnapshot = null; // UX03: re-apply the connection filter immediately
        _chartWindowMinutes = Math.Clamp(_config.ChartWindowMinutes, 1, 60);
        if (_energy is not null)
        {
            _energy.PricePerKwh = _config.PowerPricePerKwh;
            _energy.Currency = _config.Currency; // cost labels follow the configured currency
        }
        _ollama.IntervalMs = _config.UpdateIntervalMs;
        _ollama.BackgroundIntervalMs = _config.BackgroundUpdateIntervalMs;
        if (_net is not null) _net.SetEndpoint(_config.OllamaEndpoint);
        if (!string.Equals(previousEndpoint, _config.OllamaEndpoint, StringComparison.Ordinal))
        {
            _ollama.SetEndpoint(_config.OllamaEndpoint);
            _ollama.RefreshAsync();
        }
        if (_net is not null) _net.RefreshAsync();
        FooterText.Text = Strings.Get("Settings saved");
        Render();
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
        var keepAlive = TimeSpan.FromSeconds(Math.Max(0, _config.DefaultKeepAliveSeconds));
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

    private void Exit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
