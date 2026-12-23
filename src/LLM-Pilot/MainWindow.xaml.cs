using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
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
    /// <summary>
    /// ST02: the UI refresh interval while the window is visible, and the reduced one used while it is
    /// hidden or minimized. A hidden window still renders the same figures the tray shows, so the
    /// 500 ms repaint is redundant work rather than information.
    /// </summary>
    private const int UiIntervalMs = 500;
    private const int UiIntervalMsHidden = 4000;
    private int _pollingActive = 1;
    /// <summary>UX01: one row per model name, covering installed and loaded state.</summary>
    private readonly ObservableCollection<ModelRow> _models = new();
    private readonly ObservableCollection<ConnectionRow> _connections = new();
    private ConnectionMonitor? _net;
    /// <summary>
    /// DG04/DG05: one monitor per configured backend. Each monitor owns its own availability history; the
    /// samples are copied into one id-keyed history that the runtime rules read per backend. Two backends are
    /// never merged into one series.
    /// </summary>
    private readonly List<LLM_Pilot.Core.Backends.BackendMonitor> _backendMonitors = new();
    private readonly LLM_Pilot.Core.Diagnostics.BackendAvailabilityHistory _backendAvailability = new();
    private LLM_Pilot.Core.Diagnostics.BackendDiagnosticScope? _backendScope;
    private OllamaStatus _lastStatus = new();
    private ulong? _lastVramUsed;
    private bool _closed;
    private readonly LLM_Pilot.Core.Metrics.MetricsHistory _history = new();
    private LLM_Pilot.Core.Metrics.EnergyMonitor? _energy;
    /// <summary>EC03: persistent energy history that survives a restart (energy-history.json).</summary>
    private LLM_Pilot.Core.Metrics.EnergyHistoryRecorder? _energyHistory;
    private double _lastEnergyWh = double.NaN;
    private readonly LLM_Pilot.Core.Metrics.InferenceTracker _inference = new();
    private readonly ObservableCollection<InferenceRow> _inferenceRows = new();
    // IA05: persisted own-request samples (JSON under %APPDATA%\LLM-Pilot). Loaded once at start-up so the
    // sample size and the p50/p95 statistics survive an application restart; never written from a timer.
    private LLM_Pilot.Core.Metrics.InferenceSampleDocument _samples = new();
    private LLM_Pilot.Core.Metrics.BenchmarkDocument _benchmarks = new();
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
            TrayDisplayMode.GpuUtilization => gpu is null ? ollamaText : $"GPU {Fmt.Pct(gpu.UtilizationPercent)}",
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
        var diagThresholds = new LLM_Pilot.Core.Diagnostics.DiagnosticThresholds();
        diagThresholds.FromConfig(config);
        _diagnostics = new LLM_Pilot.Core.Diagnostics.DiagnosticEngine(_history, diagThresholds, LLM_Pilot.Core.Diagnostics.DiagnosticRules.Default(diagThresholds, LLM_Pilot.Core.Diagnostics.DiagnosticTarget.Host));
        // DG06: load the persisted diagnostic state once; a missing or corrupt file simply starts empty and is
        // never treated as "no findings" - the rules stay the only source of a finding.
        try
        {
            _diagnosticHistory = LLM_Pilot.Core.Diagnostics.DiagnosticHistoryStore.Load();
            _diagnosticRecorder.Restore(_diagnosticHistory);
        }
        catch { _diagnosticHistory = new LLM_Pilot.Core.Diagnostics.DiagnosticHistoryDocument(); }
        InitializeComponent();

        ModelGrid.ItemsSource = _models;
        ConnectionGrid.ItemsSource = _connections;
        Strings.Parse(config.Language);
        LLM_Pilot.Core.Formatting.Format.SetLanguage(config.Language);
        Title = "LLM-PILOT";
        ApplyTheme(config.Theme);
        // Lokalisierung der statischen XAML-Texte, sobald der visuelle Baum existiert.
        Loaded += (_, _) => Strings.Apply(this);

        _hardware = new HardwareMonitor(intervalMs: config.UpdateIntervalMs);
        _ollama = new OllamaMonitor(
            endpoint => new LLM_Pilot.Core.Ollama.OllamaClient(endpoint, TimeSpan.FromSeconds(5)), // MB01: monitoring keeps the proven Ollama path; write operations go through IBackendClient.
            config.OllamaEndpoint,
            config.UpdateIntervalMs,
            config.BackgroundUpdateIntervalMs);
        _backendScope = new LLM_Pilot.Core.Diagnostics.BackendDiagnosticScope(
            new LLM_Pilot.Core.Diagnostics.RuntimeThresholds().FromConfig(config),
            _ollama.Lifecycle, _backendAvailability, PrimaryBackendId(config));
        _net = new ConnectionMonitor(config.OllamaEndpoint, config.UpdateIntervalMs);

        // Bounded history buffers are filled on the monitor thread, never in the UI thread.
        _hardware.Sampled += snap => { try { _history.Record(snap); } catch { /* never break polling */ } };
        _energy = new LLM_Pilot.Core.Metrics.EnergyMonitor(
            _history.Buffer(LLM_Pilot.Core.Metrics.MetricSeriesId.GpuPower),
            config.PowerPricePerKwh,
            config.Currency);
        // EC03: load the persisted history once at start; it is fed from the live signal while running.
        if (config.EnergyHistoryEnabled)
        {
            try
            {
                _energyHistory = new LLM_Pilot.Core.Metrics.EnergyHistoryRecorder(
                    LLM_Pilot.Core.Metrics.EnergyHistoryStore.Load(), config.PowerPricePerKwh, config.Currency);
            }
            catch { _energyHistory = null; /* persistence must never break monitoring */ }
        }
        _chartWindowMinutes = Math.Clamp(config.ChartWindowMinutes, 1, 60);
        SetView(DashboardView.Overview); // default view: overview (KPIs, live history, connections)
        SetupCharts();
        InferenceGrid.ItemsSource = _inferenceRows;
        DiagnosticsGrid.ItemsSource = _diagnosticRows;
        // IA05: load the persisted sample file once; a missing or unreadable file simply starts with n=0.
        try { _samples = LLM_Pilot.Core.Metrics.InferenceSampleStore.Load(); }
        catch { _samples = new LLM_Pilot.Core.Metrics.InferenceSampleDocument(); }
        RenderSampleStats();

        _uiTimer.Tick += (_, _) => Render();
        // ST02: polling follows visibility - a hidden or minimized window runs on the reduced cadence.
        StateChanged += (_, _) => ApplyVisibilityPolling();
        IsVisibleChanged += (_, _) => ApplyVisibilityPolling();
        Loaded += (_, _) =>
        {
            _hardware.Start();
            _ollama.Start();
            _net?.Start();
            StartBackendMonitors();
            _uiTimer.Start();
            Render();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _uiTimer.Stop();
            _hardware.Stop();
            _net?.Stop();
            StopBackendMonitors();
            // Reduced polling while the dashboard is closed (requirement F01 / section 6).
            _ollama.SetReducedPolling(true);
            SaveEnergyHistory();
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
            StartBackendMonitors();
            _ollama.SetReducedPolling(false);
        }
    }

    /// <summary>
    /// ST02: one place that decides how fast the background work runs. Visible window: the configured
    /// cadence. Hidden or minimized window: the reduced cadence for the UI timer and the configured
    /// background interval for hardware, connections and every backend probe, so a tray-only session
    /// issues fewer queries per minute instead of the same ones.
    /// </summary>
    private void ApplyVisibilityPolling()
    {
        bool active = IsVisible && WindowState != WindowState.Minimized;
        if (System.Threading.Interlocked.Exchange(ref _pollingActive, active ? 1 : 0) == (active ? 1 : 0)) return;
        try
        {
            bool visible = IsVisible && WindowState != WindowState.Minimized;
            bool minimized = WindowState == WindowState.Minimized;
            _uiTimer.Interval = TimeSpan.FromMilliseconds(PollingCadence.UiIntervalMs(visible, minimized, UiIntervalMs, UiIntervalMsHidden));
            int background = PollingCadence.BackgroundIntervalMs(visible, minimized, _config.UpdateIntervalMs, _config.BackgroundUpdateIntervalMs);
            _hardware.IntervalMs = background;
            if (_net is not null) _net.IntervalMs = background;
            _ollama.SetReducedPolling(!active);
            foreach (var monitor in _backendMonitors) monitor.SetReducedPolling(!active);
        }
        catch { /* cadence is an optimization; monitoring must keep running */ }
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
        RenderDiagnostics();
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
            : $"n={samples.Count} · avg {LLM_Pilot.Core.Formatting.Format.Number(avg, format)} {unit} · max {LLM_Pilot.Core.Formatting.Format.Number(max, format)} {unit}";
        chart.InvalidateVisual();
    }

    private void RenderInference()
    {
        var completed = _inference.Completed;
        // v0.9.0: throughput is reported per backend. A single backend still reads as one line, but values of
        // two backends are never averaged into one population - each keeps its own n.
        var perBackend = _inference.SummaryByBackend();
        InferenceSummaryText.Text = perBackend.Count == 0
            ? "no self-triggered request yet"
            : string.Join(" · ", perBackend.Select(b =>
                $"{Strings.Get("Backend source")} {LLM_Pilot.Core.Metrics.PerformanceStats.BackendKey(b.BackendId)}: n={b.N} · gen {Fmt.Tps(b.GenerationTokensPerSecond)} t/s · prompt {Fmt.Tps(b.PromptTokensPerSecond)} t/s"));
        // IA06: TTFT has its own line, kept separate from load and total duration; non-streaming requests
        // contribute no sample and are never counted as 0. It is likewise per backend.
        var ttftByBackend = _inference.TtftSummaryByBackend();
        if (InferenceTtftText is not null)
            InferenceTtftText.Text = ttftByBackend.Count == 0
                ? Strings.Get("TTFT") + ": n/a (no streaming request yet - non-streaming calls never deliver a first chunk)"
                : Strings.Get("TTFT") + ": " + string.Join(" · ", ttftByBackend.Select(b =>
                    $"{LLM_Pilot.Core.Metrics.PerformanceStats.BackendKey(b.BackendId)}: n={b.N} · avg {Fmt.Ms(b.MeanMs)} ms · min {Fmt.Ms(b.MinMs)} ms · max {Fmt.Ms(b.MaxMs)} ms"));
        if (InferenceOutcomeText is not null)
            InferenceOutcomeText.Text = RenderOutcomeRates(completed);
        RenderSampleStats();
        if (InferenceContextText is not null)
            InferenceContextText.Text = RenderContextBasis(completed);
        if (completed.Count == _inferenceRows.Count) return;
        _inferenceRows.Clear();
        for (int i = completed.Count - 1; i >= 0 && _inferenceRows.Count < 50; i--)
            _inferenceRows.Add(new InferenceRow(completed[i], ContextWindowFor(completed[i].Model)));
    }

    /// <summary>
    /// IA03: configured context window of a model as Ollama reports it in <c>/api/ps</c> (a configuration value).
    /// It is never used as the used-context figure; null keeps the column "n/a".
    /// </summary>
    private long? ContextWindowFor(string model)
    {
        foreach (var m in _lastStatus.Loaded)
            if (string.Equals(m.Name, model, System.StringComparison.OrdinalIgnoreCase)) return m.ContextLength;
        return null;
    }

    /// <summary>
    /// IA03: states which figures are measured (length of the <c>context[]</c> array of the own request) and which
    /// are configuration (the model's context window). Missing basis stays "n/a" with a hint, never 0.
    /// </summary>
    private string RenderContextBasis(System.Collections.Generic.IReadOnlyList<LLM_Pilot.Core.Metrics.InferenceResult> completed)
    {
        int withBasis = 0, withWindow = 0;
        foreach (var r in completed)
        {
            if (r.ContextTokenCount is long t && t > 0) withBasis++;
            if (ContextWindowFor(r.Model) is long w && w > 0) withWindow++;
        }
        return $"Context utilisation: measured context[] tokens in {withBasis}/{completed.Count} request(s); a configured window is known for {withWindow}. " +
               "Used context is only ever the token count of the request's own context[] array; the model's context window is a configuration value and is never shown as usage. Missing basis stays n/a.";
    }

    /// <summary>
    /// IA05: records one completed request in the persisted sample file, applies the retention limit and
    /// writes it atomically. Persistence failure never breaks the dashboard; the in-session list keeps working.
    /// </summary>
    private void RecordSample(LLM_Pilot.Core.Metrics.InferenceResult result)
    {
        if (result is null) return;
        try
        {
            LLM_Pilot.Core.Metrics.InferenceSampleStore.Append(_samples, LLM_Pilot.Core.Metrics.InferenceSampleStore.ToSample(result));
            LLM_Pilot.Core.Metrics.InferenceSampleStore.Prune(_samples, DateTimeOffset.Now,
                LLM_Pilot.Core.Metrics.InferenceSampleStore.DefaultMaxAgeDays, LLM_Pilot.Core.Metrics.InferenceSampleStore.DefaultMaxSamples);
            LLM_Pilot.Core.Metrics.InferenceSampleStore.Save(_samples);
        }
        catch { /* persistence must never break the dashboard */ }
    }

    /// <summary>
    /// IA05: shows the persisted sample size, the retention limit and p50/p95 for request duration and
    /// generation tokens/s - cold and warm as separate lines, each with its own n and spread. No mean is
    /// shown without its spread, and a phase without samples reads "n/a" instead of 0.
    /// </summary>
    private void RenderSampleStats()
    {
        if (InferenceSampleStatsText is null) return;
        var samples = _samples?.Samples ?? new System.Collections.Generic.List<LLM_Pilot.Core.Metrics.InferenceSample>();
        var (cold, warm, unknown) = LLM_Pilot.Core.Metrics.PerformanceStats.SplitByPhase(samples);
        var (coldTotal, coldTps) = LLM_Pilot.Core.Metrics.PerformanceStats.ForPhase(cold);
        var (warmTotal, warmTps) = LLM_Pilot.Core.Metrics.PerformanceStats.ForPhase(warm);
        string Phase(string name, LLM_Pilot.Core.Metrics.PerformanceSummary total, LLM_Pilot.Core.Metrics.PerformanceSummary tps)
            => $"{name}: total {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(total, "s")} · gen {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(tps, "t/s")}";
        var retention = $"retention <= {LLM_Pilot.Core.Metrics.InferenceSampleStore.DefaultMaxAgeDays} d and <= {LLM_Pilot.Core.Metrics.InferenceSampleStore.DefaultMaxSamples} samples";
        // v0.9.0: persisted samples are summarised per backend, so a backend that only served a few requests
        // does not dilute (or inflate) the population of another one. "n/a" stands for "n=0", never for 0.
        var perBackend = LLM_Pilot.Core.Metrics.PerformanceStats.ForPhasePerBackend(samples);
        var backendLines = perBackend.Count == 0
            ? new System.Collections.Generic.List<string>()
            : perBackend.Select(kv =>
                $"{Strings.Get("Backend source")} {kv.Key}: cold {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(kv.Value.TotalSeconds, "s")} · warm {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(kv.Value.TokensPerSecond, "t/s")}").ToList();
        InferenceSampleStatsText.Text =
            $"Samples (persisted, own requests): n={samples.Count} · {retention} · " +
            (backendLines.Count == 0 ? Phase("cold", coldTotal, coldTps) + " · " + Phase("warm", warmTotal, warmTps) : string.Join(" · ", backendLines)) +
            (unknown.Count == 0 ? "" : $" · phase unknown (load_duration missing): n={unknown.Count}, not counted as warm");
    }

    /// <summary>
    /// IA04: truncation rate and error rate per model, each with its sample size (n) and the reference
    /// period. Models without samples are not listed; a rate is never shown as 0 for "no data".
    /// </summary>
    private static string RenderOutcomeRates(System.Collections.Generic.IReadOnlyList<LLM_Pilot.Core.Metrics.InferenceResult> completed)
    {
        // v0.9.0: grouped by model *and* backend - rates of one backend are never merged into another's.
        var stats = LLM_Pilot.Core.Metrics.InferenceOutcomeAggregator.ByModelAndBackend(completed);
        if (stats.Count == 0) return "";
        var parts = stats.Select(s =>
            $"{s.Model} [{LLM_Pilot.Core.Metrics.PerformanceStats.BackendKey(s.BackendId)}]: {Strings.Get("Truncation rate")} {Fmt.Rate(s.TruncationRate)} · {Strings.Get("Error rate")} {Fmt.Rate(s.ErrorRate)} · {s.SampleText} · {s.PeriodText}");
        return Strings.Get("Inference outcome per model") + ": " + string.Join(" | ", parts);
    }

    private void RenderEnergy()
    {
        if (_energy is null) return;
        RecordEnergyHistory();
        var session = _energy.SessionWh;
        var cur = _energy.CurrentWatts;
        var avg = _energy.AverageWatts(LLM_Pilot.Core.Metrics.ChartWindows.ToWindow(_chartWindowMinutes));
        var max = _energy.MaxWatts(LLM_Pilot.Core.Metrics.ChartWindows.ToWindow(_chartWindowMinutes));
        EnergyText.Text = $"GPU power now {Fmt.Watts(cur)} · avg {Fmt.Watts(avg)} · " +
                          $"max {Fmt.Watts(max)} · session {EnergyMonitor.FormatEnergy(session)} = {_energy.FormatCost(session)}";
        // EC01: the overview keeps exactly two compact energy KPIs (today Wh, today cost).
        var todayWh = _energy.TodayWh;
        if (KpiEnergyToday is not null)
        {
            KpiEnergyToday.Label = Strings.Get("Energy today");
            KpiEnergyToday.Value = EnergyMonitor.FormatEnergy(todayWh);
            KpiEnergyToday.Detail = Strings.Get("GPU telemetry only");
        }
        if (KpiCostToday is not null)
        {
            KpiCostToday.Label = Strings.Get("Cost today");
            KpiCostToday.Value = _energy.FormatCost(todayWh);
            KpiCostToday.Detail = $"current price {Fmt.Price(_config.PowerPricePerKwh, _config.Currency)}/kWh";
        }
        EnergyDetailText.Text = $"today {EnergyMonitor.FormatEnergy(todayWh)} = {_energy.FormatCost(todayWh)} · " +
                          $"since start {EnergyMonitor.FormatEnergy(_energy.SinceStartWh)} · " +
                          $"price {Fmt.Price(_config.PowerPricePerKwh, _config.Currency)}/kWh · " +
                          $"persisted history {EnergyMonitor.FormatEnergy(EnergyCostAggregator.TotalWh(EnergyHistoryStore.Select(_energyHistory?.Document, LLM_Pilot.Core.Metrics.EnergyPeriod.Day)))} = {EnergyCostAggregator.FormatCost(EnergyHistoryStore.Select(_energyHistory?.Document, LLM_Pilot.Core.Metrics.EnergyPeriod.Day))} ({EnergyCostAggregator.DescribePrice(EnergyHistoryStore.Select(_energyHistory?.Document, LLM_Pilot.Core.Metrics.EnergyPeriod.Day))}) · " +
                          $"{_energy.FormatTokensPerKwh(_inference.TotalEvalCount)} · " +
                          $"{_energy.FormatWhPerInference(_inference.CompletedCount, session)}";
        RenderEfficiency();
        RenderEnergyPeriodCharts();
    }

    /// <summary>
    /// EC05: efficiency figures over the requests LLM-PILOT triggered itself and the energy the GPU
    /// telemetry integrated. Everything GPU-derived is labelled "GPU only"; figures without basis stay
    /// "n/a" (never 0). A foreign GPU load is reported as a caveat, never used to correct a figure.
    /// </summary>
    private void RenderEfficiency()
    {
        if (_energy is null) return;
        var eff = LLM_Pilot.Core.Metrics.EnergyEfficiencyCalculator.Compute(new LLM_Pilot.Core.Metrics.EnergyEfficiencyBasis
        {
            RequestCount = _inference.CompletedCount,
            GeneratedTokens = _inference.TotalEvalCount,
            EnergyWh = _energy.SessionWh,
            PricePerKwh = _config.PowerPricePerKwh,
            Currency = _config.Currency,
        });
        if (EfficiencyText is not null)
        {
            EfficiencyText.Text = Strings.Get("efficiency (GPU only)") + ": " +
                $"{eff.FormatWhPerRequest()} · {eff.FormatWhPer1kTokens()} · {eff.FormatTokensPerKwh()} · " +
                $"{eff.FormatCostPer1kTokens()} · {eff.FormatCostPer1mTokens()}";
        }
        if (EfficiencyCaveatText is not null)
        {
            var caveat = LLM_Pilot.Core.Metrics.EnergyEfficiencyCalculator.ForeignLoadCaveat(
                SafeComputeProcesses(), ownPid: Environment.ProcessId);
            EfficiencyCaveatText.Text = caveat is null ? "" : Strings.Get("caveat: other processes hold GPU memory") + ": " + caveat;
            EfficiencyCaveatText.Visibility = caveat is null
                ? System.Windows.Visibility.Collapsed
                : System.Windows.Visibility.Visible;
        }
    }

    /// <summary>
    /// EC06: day / week / month charts over the persisted history. Only periods that really exist are plotted;
    /// unobserved periods are passed to the chart as gap markers (dashed vertical line) and are never
    /// interpolated or shown as zero.
    /// </summary>
    private void RenderEnergyPeriodCharts()
    {
        RenderPeriodChart(ChartEnergyDay, ChartCostDay, LLM_Pilot.Core.Metrics.EnergyPeriod.Day, "day");
        RenderPeriodChart(ChartEnergyWeek, ChartCostWeek, LLM_Pilot.Core.Metrics.EnergyPeriod.Week, "week");
        RenderPeriodChart(ChartEnergyMonth, ChartCostMonth, LLM_Pilot.Core.Metrics.EnergyPeriod.Month, "month");
        if (EnergyPeriodText is not null) EnergyPeriodText.Text = DescribePeriodHistory();
    }

    private void RenderPeriodChart(Controls.LineChart energyChart, Controls.LineChart costChart,
        LLM_Pilot.Core.Metrics.EnergyPeriod period, string label)
    {
        if (energyChart is null || costChart is null) return;
        var series = LLM_Pilot.Core.Metrics.EnergyAnalysis.Series(_energyHistory?.Document, period);
        var observed = series.Where(p => !p.IsGap).ToList();
        var points = new (DateTimeOffset Time, double Value)[observed.Count];
        for (int i = 0; i < observed.Count; i++)
            points[i] = (observed[i].Start, observed[i].EnergyWh);
        energyChart.SetPoints(points);
        energyChart.SetGaps(series.Where(p => p.IsGap).Select(p => p.Start).ToList());
        energyChart.Title = $"energy per {label} (GPU only)";
        energyChart.Unit = "Wh";
        energyChart.ValueLabel = observed.Count == 0
            ? "no persisted period yet"
            : $"n={observed.Count} · {LLM_Pilot.Core.Metrics.EnergyMonitor.FormatEnergy(LLM_Pilot.Core.Metrics.EnergyAnalysis.TotalWh(series))} Wh";

        var costPoints = new (DateTimeOffset Time, double Value)[observed.Count];
        for (int i = 0; i < observed.Count; i++)
            costPoints[i] = (observed[i].Start, double.IsNaN(observed[i].Cost) ? 0 : observed[i].Cost);
        costChart.SetPoints(costPoints);
        costChart.SetGaps(series.Where(p => p.IsGap).Select(p => p.Start).ToList());
        costChart.Title = $"cost per {label}";
        costChart.Unit = "";
        costChart.ValueLabel = observed.Count == 0
            ? "no persisted period yet"
            : DescribeCosts(LLM_Pilot.Core.Metrics.EnergyAnalysis.CostByCurrency(series));
        energyChart.InvalidateVisual();
        costChart.InvalidateVisual();
    }

    private static string DescribeCosts(System.Collections.Generic.Dictionary<string, double> costs)
        => costs.Count == 0
            ? "n/a"
            : string.Join(" · ", costs.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => $"{LLM_Pilot.Core.Formatting.Format.Number(kv.Value, "0.000000")} {kv.Key}"));

    /// <summary>EC06: one-line summary of the persisted history, including how many periods are missing.</summary>
    private string DescribePeriodHistory()
    {
        var doc = _energyHistory?.Document;
        if (doc is null) return "persisted history: disabled";
        string Part(LLM_Pilot.Core.Metrics.EnergyPeriod period, string label)
        {
            var series = LLM_Pilot.Core.Metrics.EnergyAnalysis.Series(doc, period);
            var observed = series.Count(p => !p.IsGap);
            var gaps = LLM_Pilot.Core.Metrics.EnergyAnalysis.GapCount(series);
            return $"{label}: {observed} period(s), {gaps} missing (not interpolated)";
        }
        return Part(LLM_Pilot.Core.Metrics.EnergyPeriod.Day, "day") + " · " +
               Part(LLM_Pilot.Core.Metrics.EnergyPeriod.Week, "week") + " · " +
               Part(LLM_Pilot.Core.Metrics.EnergyPeriod.Month, "month");
    }

    /// <summary>EC06: exports the persisted history as UTF-8 CSV; the separator is the only difference.</summary>
    private void ExportCsv_Click(object sender, RoutedEventArgs e)
        => ExportCsv(LLM_Pilot.Core.Metrics.CsvSeparator.Semicolon);

    private void ExportCsvComma_Click(object sender, RoutedEventArgs e)
        => ExportCsv(LLM_Pilot.Core.Metrics.CsvSeparator.Comma);

    private void ExportCsv(LLM_Pilot.Core.Metrics.CsvSeparator separator)
    {
        var period = LLM_Pilot.Core.Metrics.EnergyPeriod.Day;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv|All files (*.*)|*.*",
            FileName = $"llm-pilot-energy-history-{DateTime.Now:yyyy-MM-dd}.csv",
            DefaultExt = ".csv",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            LLM_Pilot.Core.Metrics.EnergyCsvExporter.Write(dialog.FileName, _energyHistory?.Document, period, separator);
            if (CsvStatusText is not null)
                CsvStatusText.Text = $"exported {LLM_Pilot.Core.Metrics.EnergyHistoryStore.Select(_energyHistory?.Document, period).Count} day row(s) to {System.IO.Path.GetFileName(dialog.FileName)} ({(separator == LLM_Pilot.Core.Metrics.CsvSeparator.Comma ? "comma" : "semicolon")} separated, UTF-8)";
        }
        catch (Exception ex)
        {
            if (CsvStatusText is not null) CsvStatusText.Text = "CSV export failed: " + ex.Message;
        }
    }

    /// <summary>Compute processes of the first GPU, empty when NVML is unavailable or fails.</summary>
    private System.Collections.Generic.IReadOnlyList<LLM_Pilot.Core.Hardware.GpuProcessInfo> SafeComputeProcesses()
    {
        try { return _hardware.ComputeProcesses(0); }
        catch { return System.Array.Empty<LLM_Pilot.Core.Hardware.GpuProcessInfo>(); }
    }

    /// <summary>
    /// EC03: feeds the persisted history from the live energy signal. Only the energy observed since the
    /// previous call is recorded, so unobserved periods stay absent instead of becoming zero.
    /// </summary>
    private void RecordEnergyHistory()
    {
        if (_energyHistory is null || _energy is null) return;
        try
        {
            var now = DateTimeOffset.Now;
            var sessionWh = _energy.SessionWh;
            if (sessionWh is double v)
            {
                // EC05: EnergyHistoryRecorder.Record expects the CUMULATIVE integrated Wh and derives the
                // increase itself. Passing an already-subtracted delta made it subtract twice, so the
                // persisted energy became a difference of differences (often <= 0) and nothing was recorded.
                _lastEnergyWh = v;
                _energyHistory.Record(now, v);
            }
        }
        catch { /* persistence must never break the dashboard */ }
    }

    /// <summary>EC03: applies the configured retention and writes energy-history.json.</summary>
    public void SaveEnergyHistory()
    {
        if (_energyHistory is null) return;
        try
        {
            var days = _config.EnergyHistoryRetentionDays;
            if (days > 0) EnergyHistoryStore.Prune(_energyHistory.Document, DateTimeOffset.Now.AddDays(-days));
            EnergyHistoryStore.Save(_energyHistory.Document);
        }
        catch { /* never break shutdown over persistence */ }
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
        RecordSample(result);
        ProbeButton.IsEnabled = true;
        FooterText.Text = result.Success
            ? $"Probe on {model}: {Fmt.Count(result.EvalCount)} tokens in {Fmt.Seconds(result.TotalSeconds)}"
            : $"Probe on {model} failed: {result.Error}";
        _ollama.RefreshAsync();
    }

    /// <summary>
    /// IA06: runs one *streaming* probe request. Only reachable by an explicit click on this button -
    /// nothing issues a request at start-up or in the background. The resulting TTFT is shown in its own
    /// column, separate from the load and total durations.
    /// </summary>
    private async void ProbeStream_Click(object sender, RoutedEventArgs e)
    {
        ProbeStreamButton.IsEnabled = false;
        var model = ProbeModelBox.Text.Trim();
        if (model.Length == 0)
        {
            var loaded = _ollama.Latest.Loaded.FirstOrDefault();
            model = loaded?.Name ?? "";
        }
        if (model.Length == 0) { ProbeStreamButton.IsEnabled = true; FooterText.Text = "No model available for a streaming probe request."; return; }
        var result = await _inference.RunStreamingAsync(_config.OllamaEndpoint, model, ProbePromptBox.Text, 64, TimeSpan.FromMinutes(5));
        RecordSample(result);
        ProbeStreamButton.IsEnabled = true;
        FooterText.Text = result.Success
            ? $"Streaming probe on {model}: TTFT {Fmt.Ms(result.FirstTokenMs)} · total {Fmt.Seconds(result.TotalSeconds)}"
            : $"Streaming probe on {model} failed: {result.Error}";
        _ollama.RefreshAsync();
    }

    // ---- IA07: model benchmarking -------------------------------------------------
    // A benchmark only ever starts from the explicit "Run model benchmark" click. Nothing issues
    // benchmark requests at start-up, on a timer or in the background.
    private System.Threading.CancellationTokenSource? _benchmarkCts;

    private async void Benchmark_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmarkCts is not null) { FooterText.Text = "A benchmark is already running."; return; }

        var models = BenchmarkModelsBox.Text
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(m => m.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (models.Count == 0)
        {
            var loaded = _ollama.Latest.Loaded.Select(m => m.Name).ToList();
            models = loaded.Count > 0 ? new List<string> { loaded[0] } : new List<string>();
        }
        if (models.Count == 0) { FooterText.Text = "No model named for a benchmark run."; return; }

        var runner = new LLM_Pilot.Core.Metrics.BenchmarkRunner
        {
            Endpoint = _config.OllamaEndpoint,
            Timeout = TimeSpan.FromMinutes(5),
            FreeVram = FreeVramGiB,
            EnergyWindow = EnergyWindowEntries,
            Progress = new Progress<string>(s => BenchmarkStatusText.Text = s),
        };
        runner.ForeignGpuLoadObserved = ForeignGpuLoadObserved();

        _benchmarkCts = new System.Threading.CancellationTokenSource();
        var ct = _benchmarkCts.Token;
        BenchmarkButton.IsEnabled = false;
        BenchmarkAbortButton.IsEnabled = true;
        BenchmarkStatusText.Text = "Benchmark running...";
        try
        {
            var run = await runner.RunAsync(models, ct).ConfigureAwait(true);
            LLM_Pilot.Core.Metrics.BenchmarkStore.Append(_benchmarks, run);
            LLM_Pilot.Core.Metrics.BenchmarkStore.Save(_benchmarks);
            RenderBenchmark(run);
            FooterText.Text = ct.IsCancellationRequested
                ? $"Benchmark aborted after {run.Models.Sum(m => m.MeasuredCount)} measured samples."
                : $"Benchmark finished: {run.Models.Count} model(s), {run.Models.Sum(m => m.MeasuredCount)} measured samples.";
        }
        catch (Exception ex)
        {
            FooterText.Text = $"Benchmark failed: {ex.Message}";
        }
        finally
        {
            _benchmarkCts?.Dispose();
            _benchmarkCts = null;
            BenchmarkButton.IsEnabled = true;
            BenchmarkAbortButton.IsEnabled = false;
            BenchmarkStatusText.Text = "";
            _ollama.RefreshAsync();
        }
    }

    private void BenchmarkAbort_Click(object sender, RoutedEventArgs e)
    {
        _benchmarkCts?.Cancel();
        BenchmarkAbortButton.IsEnabled = false;
        BenchmarkStatusText.Text = "Aborting benchmark...";
    }

    private void BenchmarkExport_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = $"llm-pilot-benchmark-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dlg.ShowDialog(this) != true) return;
            LLM_Pilot.Core.Metrics.BenchmarkCsvExporter.Write(dlg.FileName, _benchmarks);
            FooterText.Text = $"Benchmark CSV written: {dlg.FileName}";
        }
        catch (Exception ex)
        {
            FooterText.Text = $"Benchmark CSV export failed: {ex.Message}";
        }
    }

    /// <summary>Free GPU memory in GiB, or null when it cannot be measured (shown as "n/a", never 0).</summary>
    private double? FreeVramGiB()
    {
        var gpu = _hardware.Latest.Gpus.FirstOrDefault();
        return gpu?.VramFreeBytes is ulong free ? free / 1024.0 / 1024.0 / 1024.0 : null;
    }

    /// <summary>
    /// Foreign GPU load caveat: memory occupied on the GPU while this application issues no request of its own.
    /// The application cannot attribute a process to a model, so any occupied VRAM outside its own run is a
    /// documented caveat rather than a guess.
    /// </summary>
    private bool ForeignGpuLoadObserved()
    {
        var gpu = _hardware.Latest.Gpus.FirstOrDefault();
        return gpu?.VramUsedBytes is ulong used && used > 0;
    }

    private System.Collections.Generic.IReadOnlyList<LLM_Pilot.Core.Metrics.EnergyHistoryEntry> EnergyWindowEntries(DateTimeOffset start, DateTimeOffset end)
    {
        try
        {
            var document = LLM_Pilot.Core.Metrics.EnergyHistoryStore.Load();
            if (document?.Entries is null) return Array.Empty<LLM_Pilot.Core.Metrics.EnergyHistoryEntry>();
            var from = start.ToLocalTime();
            var to = end.ToLocalTime();
            return document.Entries.Where(en => en.End >= from.AddSeconds(-1) && en.Start <= to.AddSeconds(1)).ToList();
        }
        catch { return Array.Empty<LLM_Pilot.Core.Metrics.EnergyHistoryEntry>(); }
    }

    /// <summary>
    /// Shows the benchmark result: comparable models side by side, models that did not run under the same
    /// conditions listed separately and marked "not comparable" - never merged into one number.
    /// </summary>
    private void RenderBenchmark(LLM_Pilot.Core.Metrics.BenchmarkRun run)
    {
        var lines = new List<string>();
        lines.Add($"Benchmark {run.Id} · parameters {run.ParameterFingerprint} · endpoint {run.Endpoint}");
        foreach (var model in run.Models)
        {
            var comparable = model.Comparable ? "comparable" : "NOT COMPARABLE";
            var stats = $"{model.Model}: n={model.MeasuredCount} (+{model.WarmupCount} warmup discarded, {model.FailedCount} failed)" +
                $" · total {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(model.TotalSeconds, "s")}" +
                $" · TTFT {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(model.Ttft, "s")}" +
                $" · gen {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(model.TokensPerSecond, "t/s")}" +
                $" · free VRAM {LLM_Pilot.Core.Formatting.Format.Number(model.MedianFreeVramGiB(), "0.0")} GiB" +
                $" · t/s per GiB {LLM_Pilot.Core.Formatting.Format.Number(model.TokensPerGiBFreeVram, "0.00")}" +
                $" · energy {LLM_Pilot.Core.Formatting.Format.Number(model.EnergyWh, "0.000")} Wh" +
                $" · cost {Fmt.Price(model.Cost, model.Currency)}";
            lines.Add($"[{comparable}] {stats}");
            foreach (var caveat in model.Caveats) lines.Add($"    caveat: {caveat}");
        }
        if (run.Models.Count > 1)
        {
            var comparableCount = run.ComparableModels.Count;
            lines.Add(comparableCount > 1
                ? $"{comparableCount} models ran under the same conditions and can be compared; {run.NotComparableModels.Count} marked not comparable are excluded from a direct comparison."
                : "Fewer than two comparable models - no direct model comparison is made.");
        }
        BenchmarkSummaryText.Text = string.Join(Environment.NewLine, lines);
    }

    private void ResetEnergy_Click(object sender, RoutedEventArgs e)
    {
        _energy?.ResetSession();
        _inference.Reset();
        _inferenceRows.Clear();
        // IA05: a session reset only clears the in-session list; the persisted sample file keeps its own
        // retention (age/count limit) and is not emptied here.
        RenderSampleStats();
        FooterText.Text = "Session statistics reset (energy integration and inference list; persisted samples keep their retention).";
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
        KpiCpu.Detail = $"{Fmt.Count(cpu.LogicalProcessorCount)} logical cores";
        KpiRam.Value = Fmt.Pct(cpu.RamUsedPercent);
        KpiRam.Detail = cpu.DescribeRam();
    }

    private void RenderOllama(OllamaStatus status)
    {
        RenderServerControl(status);
        if (status.State == OllamaState.Online)
        {
            BackendSourceText.Text = Strings.Get("Backend source") + ": " + LLM_Pilot.Core.Backends.BackendKinds.Describe(LLM_Pilot.Core.Backends.BackendKinds.Resolve(_config.BackendKind)) + " – " + _config.OllamaEndpoint;
            OllamaStateText.Text = $"Online – Ollama {status.Version ?? "?"}";
            OllamaStateText.Foreground = (System.Windows.Media.Brush)FindResource("OkBrush");
            // The endpoint itself is configured in Settings and is not repeated on the dashboard.
            OllamaDetailText.Text = $"{status.Loaded.Count} loaded · {status.Installed.Count} installed · " +
                                     $"{Fmt.Ms(status.LatencyMs)}";
            SubtitleText.Text = $"Ollama online – {status.Loaded.Count} loaded model(s)";
        }
        else
        {
            BackendSourceText.Text = Strings.Get("Backend source") + ": " + LLM_Pilot.Core.Backends.BackendKinds.Describe(LLM_Pilot.Core.Backends.BackendKinds.Resolve(_config.BackendKind)) + " – " + _config.OllamaEndpoint;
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
    /// UX04/EC01/UX05/IA01: the dashboard is split into four navigation views. The overview view shows
    /// the KPI tiles (including the two compact energy KPIs), the live-history charts and the client
    /// connections - and nothing else, so no value is shown twice; the energy view (EC01) shows the energy
    /// and cost card; the analytics view (IA01) shows the self-triggered inference list and the probe
    /// controls; the Backends view shows the model table. Exactly one view is visible at a time, but all
    /// navigation buttons stay on screen: the header always shows the tabs in the fixed order
    /// "Overview -&gt; Energy &amp; Costs -&gt; Diagnostics -&gt; Analytics -&gt; Backends -&gt; Settings" and marks the
    /// active one. ST01/N1: the area is named "Backends" in XAML, handler and enum alike.
    /// </summary>
    private enum DashboardView { Overview, Energy, Analytics, Diagnostics, Backends }

    private DashboardView _view = DashboardView.Overview;
    private LLM_Pilot.Core.Diagnostics.DiagnosticEngine _diagnostics = null!;
    private LLM_Pilot.Core.Diagnostics.DiagnosticHistoryDocument _diagnosticHistory = new();
    private readonly LLM_Pilot.Core.Diagnostics.DiagnosticHistoryRecorder _diagnosticRecorder = new();
    private readonly ObservableCollection<DiagnosticFindingRow> _diagnosticRows = new();

    /// <summary>UX05: selects the overview view (hardware KPIs, live history, client connections).</summary>
    private void OverviewView_Click(object sender, RoutedEventArgs e)
        => SetView(DashboardView.Overview);

    /// <summary>ST01/N1: selects the "Backends" view (connection status, models, inference).</summary>
    private void BackendsView_Click(object sender, RoutedEventArgs e)
        => SetView(DashboardView.Backends);

    /// <summary>EC01: selects the "Energy &amp; Costs" view.</summary>
    private void EnergyView_Click(object sender, RoutedEventArgs e)
        => SetView(DashboardView.Energy);

    /// <summary>IA01: selects the "Analytics" view (own inference requests, sample size, n/a rules).</summary>
    private void AnalyticsView_Click(object sender, RoutedEventArgs e)
        => SetView(DashboardView.Analytics);

    /// <summary>DG01: "Diagnostics" view - deterministic rule findings (confirmed / suspected / N).</summary>
    private void DiagnosticsView_Click(object sender, RoutedEventArgs e)
        => SetView(DashboardView.Diagnostics);

    private void SetView(DashboardView view)
    {
        _view = view;
        var overview = view == DashboardView.Overview;
        if (KpiCard is not null) KpiCard.Visibility = overview ? Visibility.Visible : Visibility.Collapsed;
        if (HistoryCard is not null) HistoryCard.Visibility = overview ? Visibility.Visible : Visibility.Collapsed;
        if (ConnectionsCard is not null) ConnectionsCard.Visibility = overview ? Visibility.Visible : Visibility.Collapsed;
        // EC01: the energy card is no longer part of the overview - it is the energy view's content.
        if (EnergyCard is not null) EnergyCard.Visibility = view == DashboardView.Energy ? Visibility.Visible : Visibility.Collapsed;
        if (ModelsCard is not null) ModelsCard.Visibility = view == DashboardView.Backends ? Visibility.Visible : Visibility.Collapsed;
        // IA01: the inference/self-test card is the content of the "Analytics" view, not of the Ollama view.
        if (InferenceCard is not null) InferenceCard.Visibility = view == DashboardView.Analytics ? Visibility.Visible : Visibility.Collapsed;
        // UX05: the labels never change any more; only the active tab is emphasised.
        MarkActiveTab(OverviewButton, overview);
        MarkActiveTab(EnergyButton, view == DashboardView.Energy);
        MarkActiveTab(AnalyticsButton, view == DashboardView.Analytics);
        MarkActiveTab(DiagnosticsButton, view == DashboardView.Diagnostics);
        if (DiagnosticsCard is not null) DiagnosticsCard.Visibility = view == DashboardView.Diagnostics ? Visibility.Visible : Visibility.Collapsed;
        MarkActiveTab(BackendsButton, view == DashboardView.Backends);
        if (ServerControlPanel is not null) ServerControlPanel.Visibility = view == DashboardView.Backends ? Visibility.Visible : Visibility.Collapsed;
        if (RootScroll is not null) RootScroll.ScrollToHome();
    }

    /// <summary>
    /// UX05: marks the navigation button of the current view (accent border, semibold text) and resets
    /// the others, so the active area is recognisable without hiding the other buttons.
    /// </summary>
    /// <summary>
    /// DG01: runs the deterministic rules against the live history. The nav point stays hidden while no rule reports
    /// anything; findings are never merged across targets and a missing source stays N.
    /// </summary>
    private void RenderDiagnostics()
    {
        System.Collections.Generic.IReadOnlyList<LLM_Pilot.Core.Diagnostics.DiagnosticFinding> findings;
        try { findings = _diagnostics.Evaluate(); } catch { return; }

        // DG04/DG05: runtime findings evaluated separately for every configured backend.
        if (_backendScope is not null)
        {
            CollectBackendAvailability();
            try { findings = findings.Concat(_backendScope.Evaluate()).ToList(); }
            catch { /* a broken history must never break the diagnostics view */ }
        }

        int confirmed = 0;
        foreach (var f in findings)
            if (f.Status == LLM_Pilot.Core.Diagnostics.DiagnosticFindingStatus.Confirmed) confirmed++;

        if (KpiDiagnostics is not null)
        {
            KpiDiagnostics.Value = confirmed == 0 ? Strings.Get("diag.overview.none") : confirmed.ToString();
            KpiDiagnostics.ToolTip = Strings.Get("diag.overview.tooltip");
        }
        if (DiagnosticsSummaryText is not null)
        {
            var backendIds = _backendScope?.BackendIds() ?? new System.Collections.Generic.List<string>();
            DiagnosticsSummaryText.Text = Strings.Get("diag.overview.count") + ": " + confirmed + " / " + findings.Count
                + (backendIds.Count == 0 ? " | " + Strings.Get("diag.backend.none")
                    : " | " + Strings.Get("diag.backend.count") + ": " + backendIds.Count + " (" + string.Join(", ", backendIds) + ")");
        }
        if (_config.DiagnosticHistoryEnabled)
        {
            try
            {
                var appended = _diagnosticRecorder.Record(_diagnosticHistory, findings, DateTimeOffset.Now);
                if (appended.Count > 0)
                {
                    LLM_Pilot.Core.Diagnostics.DiagnosticHistoryStore.Prune(_diagnosticHistory, DateTimeOffset.Now,
                        _config.DiagnosticHistoryRetentionDays, _config.DiagnosticHistoryMaxTransitions);
                    LLM_Pilot.Core.Diagnostics.DiagnosticHistoryStore.Save(_diagnosticHistory);
                }
            }
            catch { /* persistence must never break the UI */ }
        }

        if (findings.Count == _diagnosticRows.Count) return;
        _diagnosticRows.Clear();
        foreach (var f in findings) _diagnosticRows.Add(new DiagnosticFindingRow(f));
    }

    /// <summary>
    /// DG05: start one monitor per configured backend endpoint. A backend that is not configured is simply not
    /// polled, so it contributes no sample and its findings stay "N".
    /// </summary>
    private void StartBackendMonitors()
    {
        if (_backendMonitors.Count > 0) return;
        var endpoints = _config.Backends
            .Where(b => !string.IsNullOrWhiteSpace(b.Endpoint))
            .GroupBy(b => b.Endpoint.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        foreach (var backend in endpoints)
        {
            try
            {
                var monitor = new LLM_Pilot.Core.Backends.BackendMonitor(
                    kind => LLM_Pilot.Core.Backends.BackendFactory.Create(backend.Kind, backend.Endpoint, TimeSpan.FromSeconds(5)),
                    backend.Endpoint,
                    _config.UpdateIntervalMs,
                    _config.BackgroundUpdateIntervalMs);
                monitor.Start();
                _backendMonitors.Add(monitor);
            }
            catch { /* a broken backend must never break monitoring */ }
        }
    }

    private void StopBackendMonitors()
    {
        foreach (var monitor in _backendMonitors)
        {
            try { monitor.Stop(); } catch { /* never break closing */ }
        }
        _backendMonitors.Clear();
    }

    /// <summary>Backend id of the endpoint the Ollama monitor polls; "" when none is configured.</summary>
    private static string PrimaryBackendId(AppConfig config)
    {
        var endpoint = (config.OllamaEndpoint ?? "").Trim();
        return endpoint.Length == 0 ? "" : LLM_Pilot.Core.Backends.BackendIds.FromEndpoint(endpoint);
    }

    /// <summary>
    /// Copy the samples of every backend monitor into the shared id-keyed history. Each sample keeps its own
    /// backend id, so a failing backend cannot change the values of another one.
    /// </summary>
    private void CollectBackendAvailability()
    {
        var window = TimeSpan.FromMinutes(Math.Max(1, _config.DiagnosticRuntimeWindowMinutes));
        foreach (var monitor in _backendMonitors)
        {
            try
            {
                foreach (var id in monitor.Availability.Backends(window))
                    foreach (var sample in monitor.Availability.Samples(id, window))
                        _backendAvailability.Record(sample);
            }
            catch { /* history must never break the diagnostics view */ }
        }
    }

    private static void MarkActiveTab(System.Windows.Controls.Button? button, bool active)
    {
        if (button is null) return;
        button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        button.BorderBrush = active
            ? (System.Windows.Media.Brush)Application.Current.Resources["AccentBrush"]
            : (System.Windows.Media.Brush)Application.Current.Resources["BorderBrush"];
        button.BorderThickness = new Thickness(active ? 2 : 1);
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
        SetView(_view); // keep the view consistent and re-apply the active-tab emphasis
        _lastConnectionSnapshot = null; // UX03: re-apply the connection filter immediately
        _chartWindowMinutes = Math.Clamp(_config.ChartWindowMinutes, 1, 60);
        if (_energy is not null)
        {
            _energy.PricePerKwh = _config.PowerPricePerKwh;
            _energy.Currency = _config.Currency; // cost labels follow the configured currency
        }
        // EC04: the price change applies to energy recorded from now on only. Persisted entries keep the
        // price that was in force when their energy was observed, so historical cost is never rewritten.
        if (_energyHistory is not null)
        {
            _energyHistory.UpdatePrice(_config.PowerPricePerKwh, _config.Currency);
            _lastEnergyWh = _energy?.SessionWh is double v ? v : _lastEnergyWh;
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

    // ---- Ollama server start/stop ---------------------------------------------------
    private readonly LLM_Pilot.Core.Ollama.OllamaServerControl _server = new();
    private bool _serverBusy;

    private void RenderServerControl(OllamaStatus status)
    {
        var local = LLM_Pilot.Core.Backends.BackendKinds.Resolve(_config.BackendKind) == LLM_Pilot.Core.Backends.BackendKind.Ollama
            && LLM_Pilot.Core.Ollama.OllamaServerControl.IsLocal(_config.OllamaEndpoint);
        ServerStartButton.IsEnabled = local && !_serverBusy && status.State == OllamaState.Offline;
        // Stop stays available while offline: a hung server still holds its port and its VRAM.
        ServerStopButton.IsEnabled = local && !_serverBusy && status.State != OllamaState.Unknown;
        ServerStartButton.Content = Strings.Get("Start server");
        ServerStopButton.Content = Strings.Get("Stop server");
        ServerStartButton.ToolTip = Strings.Get(local ? "Start the Ollama server on this computer" : "server.NotLocal");
        ServerStopButton.ToolTip = Strings.Get(local ? "Stop the Ollama server on this computer and free its memory" : "server.NotLocal");
    }

    private async void ServerStart_Click(object sender, RoutedEventArgs e)
        => await RunServerActionAsync("Starting the Ollama server...", endpoint => _server.StartAsync(endpoint));

    private async void ServerStop_Click(object sender, RoutedEventArgs e)
    {
        var question = string.Format(Strings.Get("server.confirmStop"), _config.OllamaEndpoint, _ollama.Latest.Loaded.Count);
        var answer = System.Windows.MessageBox.Show(this, question, Strings.Get("Stop server"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        await RunServerActionAsync("Stopping the Ollama server...", endpoint => _server.StopAsync(endpoint));
    }

    private async Task RunServerActionAsync(string progress, Func<string, Task<LLM_Pilot.Core.Ollama.OllamaServerResult>> action)
    {
        if (_serverBusy) return;
        _serverBusy = true;
        RenderServerControl(_ollama.Latest);
        FooterText.Text = Strings.Get(progress);
        try
        {
            var endpoint = _config.OllamaEndpoint;
            var result = await Task.Run(() => action(endpoint));
            FooterText.Text = string.Format(Strings.Get("server." + result.Outcome), result.Detail);
        }
        finally
        {
            _serverBusy = false;
            _ollama.RefreshAsync();
        }
    }

    private async void Unload_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tag } button) return;
        var before = VramUsed();
        button.IsEnabled = false;
        var result = await Task.Run(() =>
        {
            using var client = NewBackend(TimeSpan.FromSeconds(60));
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
            using var client = NewBackend(TimeSpan.FromMinutes(10));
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
        var unloadAll = await Task.Run(() =>
        {
            using var client = NewBackend(TimeSpan.FromMinutes(10));
            return client.UnloadAllAsync().GetAwaiter().GetResult();
        });
        UnloadAllButton.IsEnabled = true;
        var unloaded = Fmt.Count(unloadAll.UnloadedCount);
        var failed = Fmt.Count(unloadAll.FailedCount);
        FooterText.Text = $"Unloaded {unloaded}, failed {failed}: {unloadAll.Message}" + await DescribeVramDeltaAsync(before);
        _ollama.RefreshAsync();
    }

    /// <summary>MB01: single place where this window obtains a backend client; an unknown backend type raises BackendNotSupportedException and the value stays N.</summary>
    private LLM_Pilot.Core.Backends.IBackendClient NewBackend(TimeSpan timeout)
        => LLM_Pilot.Core.Backends.BackendFactory.Create(_config.BackendKind, _config.OllamaEndpoint, timeout);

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
