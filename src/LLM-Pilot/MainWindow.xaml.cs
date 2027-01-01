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
    /// <summary>State the model table was last built from.</summary>
    private OllamaStatus _lastStatus = new();
    private HardwareSnapshot? _chartSnapshot;
    private LLM_Pilot.Core.Metrics.InferenceResult? _newestInferenceRow;
    private bool _closed;
    private readonly LLM_Pilot.Core.Metrics.MetricsHistory _history = new();
    private LLM_Pilot.Core.Metrics.EnergyMonitor? _energy;
    /// <summary>EC03: persistent energy history that survives a restart (energy-history.json).</summary>
    private LLM_Pilot.Core.Metrics.EnergyHistoryRecorder? _energyHistory;
    private readonly LLM_Pilot.Core.Metrics.InferenceTracker _inference = new();
    private readonly ObservableCollection<InferenceRow> _inferenceRows = new();
    // IA05: persisted own-request samples (JSON under %APPDATA%\LLM-Pilot). Loaded once at start-up so the
    // sample size and the p50/p95 statistics survive an application restart; never written from a timer.
    private LLM_Pilot.Core.Metrics.InferenceSampleDocument _samples = new();
    private LLM_Pilot.Core.Metrics.BenchmarkDocument _benchmarks = new();
    private int _chartWindowMinutes = 5;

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
            ? $"{BackendName} {ollama.Version ?? "?"} · {Strings.Get("{0} loaded", ollama.Loaded.Count)}"
            : BackendText("Ollama offline");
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
        Title = "LLM-PILOT";
        WindowTheme.Apply(this, config.Theme);
        RestorePlacement();
        // Lokalisierung der statischen XAML-Texte, sobald der visuelle Baum existiert.
        Loaded += (_, _) => Strings.Apply(this);

        _hardware = new HardwareMonitor(intervalMs: config.UpdateIntervalMs);
        _ollama = new OllamaMonitor(
            endpoint => NewClient(endpoint, TimeSpan.FromSeconds(5)),
            config.OllamaEndpoint,
            config.UpdateIntervalMs,
            config.BackgroundUpdateIntervalMs);
        _backendScope = CreateBackendScope();
        // The active backend is already polled here; a second monitor would only double the requests.
        _ollama.Probed += RecordAvailability;
        _net = new ConnectionMonitor(config.OllamaEndpoint, config.UpdateIntervalMs);
        SetupHostMetrics();

        // Bounded history buffers are filled on the monitor thread, never in the UI thread.
        _hardware.Sampled += snap => { try { _history.Record(snap); } catch { /* never break polling */ } };
        _inference.EnergyProbe = MeasureRequest;
        _inference.ClientFactory = NewClient;
        _energy = new LLM_Pilot.Core.Metrics.EnergyMonitor(
            _history.Buffer(LLM_Pilot.Core.Metrics.MetricSeriesId.GpuPower),
            config.PowerPricePerKwh,
            config.Currency);
        _energy.Integrated += step => _pendingSteps.Enqueue((step, CurrentActivity(), false));
        ApplyEnergySettings();
        ApplyUsageSettings();
        _chartWindowMinutes = Math.Clamp(config.ChartWindowMinutes, 1, 60);
        SetView(DashboardView.Overview); // default view: overview (KPIs, live history, connections)
        SetupCharts();
        InferenceGrid.ItemsSource = _inferenceRows;
        DiagnosticsGrid.ItemsSource = _diagnosticRows;
        // IA05: load the persisted sample file once; a missing or unreadable file simply starts with n=0.
        _samples = LLM_Pilot.Core.Metrics.InferenceSampleStore.Load();
        // Without this the first new run would overwrite all earlier ones.
        _benchmarks = LLM_Pilot.Core.Metrics.BenchmarkStore.Load();
        RenderSampleStats();

        _uiTimer.Tick += (_, _) => Render();
        // ST02: polling follows visibility - a hidden or minimized window runs on the reduced cadence.
        StateChanged += (_, _) => ApplyVisibilityPolling();
        IsVisibleChanged += (_, _) => ApplyVisibilityPolling();
        Loaded += (_, _) => StartMonitoring();
        Closed += (_, _) =>
        {
            _closed = true;
            _uiTimer.Stop();
            _hardware.Stop();
            _host.Stop();
            _net?.Stop();
            StopBackendMonitors();
            _benchmarkCts?.Cancel();
            _pull?.Cancel();
            // The process may end before a cancelled measurement gets to restore the limit itself.
            PowerLimitSweep.RestorePending(watts => _hardware.SetPowerLimit(0, watts));
            _systemPower?.Dispose();
            StopUsage();
            // Reduced polling while the dashboard is closed (requirement F01 / section 6).
            _ollama.SetReducedPolling(true);
            SaveEnergyHistory();
        };
    }

    private bool _monitoringStarted;

    /// <summary>
    /// Starts all monitors once. The application calls this also when it starts minimized: the window is not
    /// shown then, so waiting for its Loaded event would leave the whole session unmeasured.
    /// </summary>
    public void StartMonitoring()
    {
        if (_monitoringStarted) return;
        _monitoringStarted = true;
        _hardware.Start();
        RestorePowerLimitAfterCrash();
        _ollama.Start();
        _host.Start();
        _net?.Start();
        StartBackendMonitors();
        _uiTimer.Start();
        System.Threading.Interlocked.Exchange(ref _pollingActive, -1); // apply the cadence of the real state
        ApplyVisibilityPolling();
        Render();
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
            _host.Start();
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
            _host.IntervalMs = background;
            if (_energy is not null) _energy.SamplingIntervalSeconds = background / 1000.0;
            if (_net is not null) _net.IntervalMs = background;
            _ollama.SetReducedPolling(!active);
            foreach (var monitor in _backendMonitors) monitor.SetReducedPolling(!active);
        }
        catch { /* cadence is an optimization; monitoring must keep running */ }
        if (active && _monitoringStarted) Render(); // nothing was drawn while the window was hidden
    }

    /// <summary>Opens the settings window from the tray context menu (UX02).</summary>
    public void ShowSettings()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Settings_Click(this, new RoutedEventArgs());
    }

    /// <summary>Recording, diagnostics and notifications always run; only what is on screen is drawn.</summary>
    private void Render()
    {
        if (_energy is not null) RecordEnergyHistory();
        RenderDiagnostics();
        CheckForUpdate();
        if (!IsVisible || WindowState == WindowState.Minimized) return;

        RenderOllama(_ollama.Latest);
        RenderEnergy();
        if (_view is DashboardView.Overview or DashboardView.Energy) RefreshUsageSources();
        if (_view == DashboardView.Energy) RenderUsage();
        if (_view == DashboardView.Analytics) RenderInference();
        if (_view != DashboardView.Overview) return;
        RenderHardware(_hardware.Latest);
        RenderTokens();
        RenderDetails();
        RenderConnections();
        if (ReferenceEquals(_hardware.Latest, _chartSnapshot)) return; // no new samples since the last drawing
        _chartSnapshot = _hardware.Latest;
        RenderCharts();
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
        ConfigureChart(ChartBusy, LLM_Pilot.Core.Metrics.MetricSeriesId.ModelBusy, 0, 100, fixedRange: true);
        ConfigureChart(ChartMemoryController, LLM_Pilot.Core.Metrics.MetricSeriesId.MemoryController, 0, 100, fixedRange: true);
        ConfigureChart(ChartPcie, LLM_Pilot.Core.Metrics.MetricSeriesId.PcieThroughput, 0, double.NaN, fixedRange: false);
    }

    private static void ConfigureChart(Controls.LineChart chart, LLM_Pilot.Core.Metrics.MetricSeriesId id,
        double min, double max, bool fixedRange)
    {
        chart.Title = Strings.Get(LLM_Pilot.Core.Metrics.MetricsHistory.Describe(id));
        chart.Unit = LLM_Pilot.Core.Metrics.MetricsHistory.UnitOf(id);
        chart.SetRange(min, double.IsNaN(max) ? min + 1 : max);
        chart.AutoScaleY = !fixedRange;
        chart.InvalidateVisual();
    }

    private void RenderCharts()
    {
        if (_historyDays > 0) { RenderLongHistory(); return; }
        var window = LLM_Pilot.Core.Metrics.ChartWindows.ToWindow(_chartWindowMinutes);
        foreach (var (chart, id, format) in HistoryCharts())
        {
            chart.SetGaps(Array.Empty<DateTimeOffset>());
            RenderChart(chart, id, window, LLM_Pilot.Core.Metrics.MetricsHistory.UnitOf(id), format);
        }
    }

    private void RenderChart(Controls.LineChart chart, LLM_Pilot.Core.Metrics.MetricSeriesId id,
        TimeSpan window, string unit, string format)
    {
        var samples = _history.Buffer(id).Window(window);
        var points = new (DateTimeOffset Time, double Value)[samples.Count];
        for (int i = 0; i < samples.Count; i++) points[i] = (samples[i].Timestamp, samples[i].Value);
        chart.SetPoints(points);
        chart.ValueLabel = samples.Count == 0
            ? Strings.Get("no data yet")
            : $"n={samples.Count} · Ø {LLM_Pilot.Core.Formatting.Format.Number(samples.Average(s => s.Value), format)} {unit} · max {LLM_Pilot.Core.Formatting.Format.Number(samples.Max(s => s.Value), format)} {unit}";
    }

    private void RenderInference()
    {
        var completed = _inference.Completed;
        // v0.9.0: throughput is reported per backend. A single backend still reads as one line, but values of
        // two backends are never averaged into one population - each keeps its own n.
        var perBackend = _inference.SummaryByBackend();
        InferenceSummaryText.Text = perBackend.Count == 0
            ? Strings.Get("no self-triggered request yet")
            : string.Join(" · ", perBackend.Select(b =>
                $"{Strings.Get("Backend source")} {LLM_Pilot.Core.Metrics.PerformanceStats.BackendKey(b.BackendId)}: n={b.N} · gen {Fmt.Tps(b.GenerationTokensPerSecond)} · prompt {Fmt.Tps(b.PromptTokensPerSecond)}"));
        // IA06: TTFT has its own line, kept separate from load and total duration; non-streaming requests
        // contribute no sample and are never counted as 0. It is likewise per backend.
        var ttftByBackend = _inference.TtftSummaryByBackend();
        if (InferenceTtftText is not null)
            InferenceTtftText.Text = ttftByBackend.Count == 0
                ? Strings.Get("TTFT") + ": n/a (" + Strings.Get("no streaming request yet") + ")"
                : Strings.Get("TTFT") + ": " + string.Join(" · ", ttftByBackend.Select(b =>
                    $"{LLM_Pilot.Core.Metrics.PerformanceStats.BackendKey(b.BackendId)}: n={b.N} · Ø {Fmt.Ms(b.MeanMs)} · min {Fmt.Ms(b.MinMs)} · max {Fmt.Ms(b.MaxMs)}"));
        if (InferenceOutcomeText is not null)
            InferenceOutcomeText.Text = RenderOutcomeRates(completed);
        RenderSampleStats();
        if (InferenceContextText is not null)
            InferenceContextText.Text = RenderContextBasis(completed);
        // The table is capped, so the newest request tells whether it is current, not the number of rows.
        var newest = completed.Count == 0 ? null : completed[^1];
        if (ReferenceEquals(newest, _newestInferenceRow) && _inferenceRows.Count > 0 == completed.Count > 0) return;
        _newestInferenceRow = newest;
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
        foreach (var m in _ollama.Latest.Loaded)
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
        return Strings.Get("Context utilisation: measured for {0} of {1} requests, context window known for {2}. Without a measurement the value stays n/a.",
            withBasis, completed.Count, withWindow);
    }

    /// <summary>
    /// IA05: records one completed request in the persisted sample file, applies the retention limit and
    /// writes it atomically. Persistence failure never breaks the dashboard; the in-session list keeps working.
    /// </summary>
    private void RecordSample(LLM_Pilot.Core.Metrics.InferenceResult result)
    {
        if (result is null) return;
        CountOwnTokens(result);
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
            => $"{Strings.Get(name)}: {Strings.Get("total")} {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(total, "s")} · gen {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(tps, "t/s")}";
        var retention = Strings.Get("kept for at most {0} days and {1} requests",
            LLM_Pilot.Core.Metrics.InferenceSampleStore.DefaultMaxAgeDays, LLM_Pilot.Core.Metrics.InferenceSampleStore.DefaultMaxSamples);
        // v0.9.0: persisted samples are summarised per backend, so a backend that only served a few requests
        // does not dilute (or inflate) the population of another one. "n/a" stands for "n=0", never for 0.
        var perBackend = LLM_Pilot.Core.Metrics.PerformanceStats.ForPhasePerBackend(samples);
        var backendLines = perBackend.Count == 0
            ? new System.Collections.Generic.List<string>()
            : perBackend.Select(kv =>
                $"{Strings.Get("Backend source")} {kv.Key}: {Strings.Get("cold")} {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(kv.Value.TotalSeconds, "s")} · {Strings.Get("warm")} {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(kv.Value.TokensPerSecond, "t/s")}").ToList();
        InferenceSampleStatsText.Text =
            Strings.Get("Stored own requests") + $": n={samples.Count} · {retention} · " +
            (backendLines.Count == 0 ? Phase("cold", coldTotal, coldTps) + " · " + Phase("warm", warmTotal, warmTps) : string.Join(" · ", backendLines)) +
            (unknown.Count == 0 ? "" : " · " + Strings.Get("cold or warm unknown: {0}", unknown.Count));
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
        energyChart.Title = Strings.Get($"Energy per {label} (GPU only)");
        energyChart.Unit = "Wh";
        energyChart.ValueLabel = observed.Count == 0
            ? Strings.Get("no data yet")
            : $"n={observed.Count} · {LLM_Pilot.Core.Metrics.EnergyMonitor.FormatEnergy(LLM_Pilot.Core.Metrics.EnergyAnalysis.TotalWh(series))}";

        // One line can only show one currency; the total names all of them. Right after a change the new currency
        // has no course yet, so the earlier one stays visible until there are two periods.
        int Periods(string currency) => observed.Count(p => p.Costs?.ContainsKey(currency) == true);
        var shown = Periods(_config.Currency) >= 2 ? _config.Currency
            : observed.SelectMany(p => p.Costs?.Keys ?? Enumerable.Empty<string>()).Distinct().OrderByDescending(Periods).FirstOrDefault() ?? _config.Currency;
        var costPoints = new List<(DateTimeOffset Time, double Value)>();
        foreach (var p in observed)
            if (p.Costs is not null && p.Costs.TryGetValue(shown, out var cost)) costPoints.Add((p.Start, cost));
        costChart.SetPoints(costPoints);
        costChart.SetGaps(series.Where(p => p.IsGap).Select(p => p.Start).ToList());
        costChart.Title = Strings.Get($"Cost per {label}");
        costChart.Unit = shown;
        costChart.ValueLabel = observed.Count == 0
            ? Strings.Get("no data yet")
            : DescribeCosts(LLM_Pilot.Core.Metrics.EnergyAnalysis.CostByCurrency(series));
        energyChart.InvalidateVisual();
        costChart.InvalidateVisual();
    }

    private static string DescribeCosts(System.Collections.Generic.Dictionary<string, double> costs)
        => costs.Count == 0
            ? "n/a"
            : string.Join(" · ", costs.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => $"{LLM_Pilot.Core.Formatting.Format.Number(kv.Value, "0.00")} {kv.Key}"));

    /// <summary>EC06: one-line summary of the persisted history, including how many periods are missing.</summary>
    private string DescribePeriodHistory()
    {
        var doc = _energyHistory?.Document;
        if (doc is null) return Strings.Get("Energy history is switched off");
        string Part(LLM_Pilot.Core.Metrics.EnergyPeriod period, string label)
        {
            var series = LLM_Pilot.Core.Metrics.EnergyAnalysis.Series(doc, period);
            var observed = series.Count(p => !p.IsGap);
            var gaps = LLM_Pilot.Core.Metrics.EnergyAnalysis.GapCount(series);
            return $"{Strings.Get(label)}: {observed}" + (gaps == 0 ? "" : $" ({Strings.Get("{0} gaps", gaps)})");
        }
        return Strings.Get("Recorded periods") + " - " + Part(LLM_Pilot.Core.Metrics.EnergyPeriod.Day, "Days") + " · " +
               Part(LLM_Pilot.Core.Metrics.EnergyPeriod.Week, "Weeks") + " · " +
               Part(LLM_Pilot.Core.Metrics.EnergyPeriod.Month, "Months");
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
            Filter = "CSV (*.csv)|*.csv|" + Strings.Get("All files") + " (*.*)|*.*",
            FileName = $"llm-pilot-energy-history-{DateTime.Now:yyyy-MM-dd}.csv",
            DefaultExt = ".csv",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            LLM_Pilot.Core.Metrics.EnergyCsvExporter.Write(dialog.FileName, _energyHistory?.Document, period, separator);
            if (CsvStatusText is not null)
                CsvStatusText.Text = Strings.Get("{0} days exported to {1}",
                    LLM_Pilot.Core.Metrics.EnergyHistoryStore.Select(_energyHistory?.Document, period).Count, System.IO.Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            if (CsvStatusText is not null) CsvStatusText.Text = Strings.Get("CSV export failed") + ": " + ex.Message;
        }
    }

    /// <summary>Compute processes of the first GPU, empty when NVML is unavailable or fails.</summary>
    private System.Collections.Generic.IReadOnlyList<LLM_Pilot.Core.Hardware.GpuProcessInfo> SafeComputeProcesses()
    {
        try { return _hardware.ComputeProcesses(0); }
        catch { return System.Array.Empty<LLM_Pilot.Core.Hardware.GpuProcessInfo>(); }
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
        if (model.Length == 0) { ProbeButton.IsEnabled = true; FooterText.Text = Strings.Get("No model available for a probe request."); return; }
        var prompt = ProbePromptBox.Text;
        using var fast = _hardware.BoostSampling();
        var result = await _inference.RunAsync(_config.OllamaEndpoint, model, prompt, 64, TimeSpan.FromMinutes(5));
        RecordSample(result);
        ProbeButton.IsEnabled = true;
        FooterText.Text = result.Success
            ? Strings.Get("Probe with {0}: {1} tokens in {2}", model, Fmt.Count(result.EvalCount), Fmt.Seconds(result.TotalSeconds))
            : Strings.Get("Probe with {0} failed", model) + ": " + Strings.Message(result.Error);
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
        if (model.Length == 0) { ProbeStreamButton.IsEnabled = true; FooterText.Text = Strings.Get("No model available for a probe request."); return; }
        using var fast = _hardware.BoostSampling();
        var result = await _inference.RunStreamingAsync(_config.OllamaEndpoint, model, ProbePromptBox.Text, 64, TimeSpan.FromMinutes(5));
        RecordSample(result);
        ProbeStreamButton.IsEnabled = true;
        FooterText.Text = result.Success
            ? Strings.Get("Streaming probe with {0}: TTFT {1}, total {2}", model, Fmt.Ms(result.FirstTokenMs), Fmt.Seconds(result.TotalSeconds))
            : Strings.Get("Probe with {0} failed", model) + ": " + Strings.Message(result.Error);
        _ollama.RefreshAsync();
    }

    // ---- IA07: model benchmarking -------------------------------------------------
    // A benchmark only ever starts from the explicit "Run model benchmark" click. Nothing issues
    // benchmark requests at start-up, on a timer or in the background.
    private System.Threading.CancellationTokenSource? _benchmarkCts;

    private async void Benchmark_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmarkCts is not null) { FooterText.Text = Strings.Get("A measurement is already running."); return; }

        var models = BenchmarkModelsBox.Text
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(m => m.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (models.Count == 0)
        {
            var loaded = _ollama.Latest.Loaded.Select(m => m.DisplayName).ToList();
            models = loaded.Count > 0 ? new List<string> { loaded[0] } : new List<string>();
        }
        if (models.Count == 0) { FooterText.Text = Strings.Get("Enter a model for the benchmark."); return; }

        var runner = new LLM_Pilot.Core.Metrics.BenchmarkRunner
        {
            Endpoint = _config.OllamaEndpoint,
            ClientFactory = NewClient,
            Timeout = TimeSpan.FromMinutes(5),
            FreeVram = FreeVramGiB,
            RequestEnergy = MeasureRequest,
            Price = () => (Tariff.From(_config).PriceAt(DateTimeOffset.Now), _config.Currency),
            Progress = new Progress<string>(s => BenchmarkStatusText.Text = Strings.Message(s)),
        };
        runner.ForeignGpuLoadObserved = ForeignGpuLoadObserved();

        _benchmarkCts = new System.Threading.CancellationTokenSource();
        var ct = _benchmarkCts.Token;
        SetMeasurementRunning(true);
        BenchmarkStatusText.Text = Strings.Get("Benchmark running...");
        try
        {
            using var fast = _hardware.BoostSampling();
            var run = await runner.RunAsync(models, ct).ConfigureAwait(true);
            if (run.Models.Count > 0)
            {
                LLM_Pilot.Core.Metrics.BenchmarkStore.Append(_benchmarks, run);
                LLM_Pilot.Core.Metrics.BenchmarkStore.Save(_benchmarks);
            }
            RenderBenchmark(run);
            FooterText.Text = ct.IsCancellationRequested
                ? Strings.Get("Benchmark aborted after {0} measured requests.", run.Models.Sum(m => m.MeasuredCount))
                : Strings.Get("Benchmark finished: {0} models, {1} measured requests.", run.Models.Count, run.Models.Sum(m => m.MeasuredCount));
        }
        catch (Exception ex)
        {
            FooterText.Text = Strings.Get("Benchmark failed") + ": " + ex.Message;
        }
        finally
        {
            _benchmarkCts?.Dispose();
            _benchmarkCts = null;
            SetMeasurementRunning(false);
            BenchmarkStatusText.Text = "";
            _ollama.RefreshAsync();
        }
    }

    /// <summary>
    /// Measures speed and energy at several GPU power limits. Asks first, because it changes a driver setting
    /// for the duration of the measurement and keeps the GPU busy for several minutes.
    /// </summary>
    private async void PowerLimitSweep_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmarkCts is not null) { FooterText.Text = Strings.Get("A measurement is already running."); return; }
        var model = BenchmarkModelsBox.Text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()
                    ?? _ollama.Latest.Loaded.FirstOrDefault()?.Name;
        if (string.IsNullOrEmpty(model)) { FooterText.Text = Strings.Get("Enter a model for the power limit measurement."); return; }
        if (MessageBox.Show(this, Strings.Get("The GPU power limit is lowered step by step (never above the default) and restored at the end. The GPU is busy for several minutes, and other Ollama requests would distort the result. Start now?") + "\n\n" + model,
                Strings.Get("Power limit measurement"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        _benchmarkCts = new System.Threading.CancellationTokenSource();
        SetMeasurementRunning(true);
        try { await RunPowerLimitSweepAsync(model, _benchmarkCts.Token); }
        catch (Exception ex) { FooterText.Text = ex.Message; }
        finally
        {
            _benchmarkCts?.Dispose();
            _benchmarkCts = null;
            SetMeasurementRunning(false);
            BenchmarkStatusText.Text = "";
        }
    }

    private void BenchmarkAbort_Click(object sender, RoutedEventArgs e)
    {
        _benchmarkCts?.Cancel();
        BenchmarkAbortButton.IsEnabled = false;
        BenchmarkStatusText.Text = Strings.Get("Aborting...");
    }

    private void BenchmarkExport_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv|" + Strings.Get("All files") + " (*.*)|*.*",
                FileName = $"llm-pilot-benchmark-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dlg.ShowDialog(this) != true) return;
            LLM_Pilot.Core.Metrics.BenchmarkCsvExporter.Write(dlg.FileName, _benchmarks);
            FooterText.Text = dlg.FileName;
        }
        catch (Exception ex)
        {
            FooterText.Text = Strings.Get("CSV export failed") + ": " + ex.Message;
        }
    }

    /// <summary>Free GPU memory in GiB, or null when it cannot be measured (shown as "n/a", never 0).</summary>
    private double? FreeVramGiB()
    {
        var gpu = _hardware.Latest.Gpus.FirstOrDefault();
        return gpu?.VramFreeBytes is ulong free ? free / 1024.0 / 1024.0 / 1024.0 : null;
    }

    /// <summary>
    /// Foreign GPU load right before a benchmark, while LLM-PILOT issues no request of its own: the GPU computes or
    /// an Ollama runner is busy. Occupied VRAM alone is no load - the desktop always occupies some.
    /// </summary>
    private bool ForeignGpuLoadObserved()
        => CurrentActivity() == GpuActivity.Active || _host.Latest.Activity.Busy == true;

    /// <summary>
    /// Shows the benchmark result: comparable models side by side, models that did not run under the same
    /// conditions listed separately and marked "not comparable" - never merged into one number.
    /// </summary>
    private void RenderBenchmark(LLM_Pilot.Core.Metrics.BenchmarkRun run)
    {
        var lines = new List<string>();
        lines.Add($"Benchmark {run.Id} · {Strings.Get("parameters")} {run.ParameterFingerprint} · {Strings.Get("Endpoint")} {run.Endpoint}");
        foreach (var model in run.Models)
        {
            var comparable = Strings.Get(model.Comparable ? "comparable" : "NOT COMPARABLE");
            var stats = $"{model.Model}: n={model.MeasuredCount} ({Strings.Get("{0} warm-up requests not counted, {1} failed", model.WarmupCount, model.FailedCount)})" +
                $" · {Strings.Get("total")} {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(model.TotalSeconds, "s")}" +
                $" · TTFT {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(model.Ttft, "s")}" +
                $" · gen {LLM_Pilot.Core.Metrics.PerformanceStats.Describe(model.TokensPerSecond, "t/s")}" +
                $" · {Strings.Get("free VRAM")} {LLM_Pilot.Core.Formatting.Format.Number(model.MedianFreeVramGiB(), "0.0")} GiB" +
                $" · {Strings.Get("t/s per GiB")} {LLM_Pilot.Core.Formatting.Format.Number(model.TokensPerGiBFreeVram, "0.00")}" +
                $" · {Strings.Get("Energy")} {LLM_Pilot.Core.Formatting.Format.Number(model.EnergyWh, "0.000")} Wh" +
                $" · {Strings.Get("Cost")} {Fmt.Price(model.Cost, model.Currency)}" +
                $" · {LLM_Pilot.Core.Formatting.Format.Number(model.WhPer1kTokens, "0.000")} Wh/1k tokens" +
                $" · {Fmt.Price(model.CostPer1mTokens, model.Currency)}/1M tokens" +
                (model.WhPer1kTokens is null ? "" : " " + Strings.Get(model.EnergyIsNet ? "(without idle)" : "(including idle)"));
            lines.Add($"[{comparable}] {stats}");
            foreach (var caveat in model.Caveats) lines.Add($"    {Strings.Get("Note")}: {Strings.Get(caveat)}");
        }
        if (run.Models.Count > 1)
        {
            var comparableCount = run.ComparableModels.Count;
            lines.Add(comparableCount > 1
                ? Strings.Get("{0} models ran under the same conditions and can be compared, {1} cannot.", comparableCount, run.NotComparableModels.Count)
                : Strings.Get("Fewer than two comparable models, so there is no comparison."));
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
        FooterText.Text = Strings.Get("Session reset. Stored requests and the energy history are kept.");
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
            ? Strings.Get("Connection table unavailable: ") + Strings.Message(snap.Error ?? "unknown error")
            : f is null
                ? Strings.Get("No client connections.")
                : string.Format(
                    LLM_Pilot.Core.Formatting.Format.Culture,
                    Strings.Get("{0} connection(s) to port {1} · {2} shown · {3} hidden ({4} own, {5} not established) · {6} established · {7} with process name"),
                    f.Total, snap.Port, f.Visible.Count, f.HiddenTotal, f.HiddenOwn, f.HiddenNonEstablished, f.EstablishedVisible,
                    f.Visible.Count(c => c.ProcessResolved));
        ConnectionFilterNoteText.Text = f is null || f.Total == 0
            ? Strings.Get("A TCP connection is not a running inference - it only shows an open socket to the backend's port.")
            : Strings.Get("Shown are TCP connections to the backend's port, not running inferences. Inferences are counted separately below.");
    }

    private ConnectionFilterResult? _lastConnectionFilter;

    private OllamaConnectionSnapshot? _lastConnectionSnapshot;

    private void RenderHardware(HardwareSnapshot snap)
    {
        // UX01: the six key figures are rendered as KPI tiles instead of plain text lines.
        if (snap.Gpus.Count == 0)
        {
            KpiGpu.Value = _hardware.GpuAvailable ? Strings.Get("GPU: none detected") : Strings.Get("GPU telemetry unavailable");
            KpiGpu.Detail = Strings.Message(_hardware.GpuUnavailableReason);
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
            KpiGpu.Detail = $"GPU {g.Index} · {g.Name} · {Strings.Get("clock")} {Fmt.Mhz(g.GraphicsClockMhz)} / {Strings.Get("memory")} {Fmt.Mhz(g.MemoryClockMhz)}";
            KpiVram.Value = Fmt.Pct(g.VramUsedPercent);
            KpiVram.Detail = g.DescribeVram();
            KpiTemp.Value = Fmt.Temp(g.TemperatureCelsius);
            KpiTemp.Detail = "GPU";
            KpiPower.Value = Fmt.Watts(g.PowerDrawWatts);
            KpiPower.Detail = Strings.Get("Power limit") + " " + Fmt.Watts(g.PowerLimitWatts);
        }

        var cpu = snap.CpuRam;
        KpiCpu.Value = Fmt.Pct(cpu.CpuUtilizationPercent);
        KpiCpu.Detail = Strings.Get("{0} logical cores", Fmt.Count(cpu.LogicalProcessorCount));
        KpiRam.Value = Fmt.Pct(cpu.RamUsedPercent);
        KpiRam.Detail = cpu.DescribeRam();
    }

    private void RenderOllama(OllamaStatus status)
    {
        RenderServerControl(status);
        RenderProviders(status);
        if (status.State == OllamaState.Online)
        {
            // The active tile already says "online" and how many models are loaded.
            BackendSourceText.Visibility = OllamaStateText.Visibility = Visibility.Collapsed;
            var loaded = status.Loaded.Count == 0 ? Strings.Get("No model is loaded.").TrimEnd('.') : string.Join(", ", status.Loaded.Select(m => m.DisplayName));
            OllamaDetailText.Text = $"{BackendName} {status.Version ?? "?"} · {loaded} · {Strings.Get("{0} installed", status.Installed.Count)} · " +
                                     $"{Fmt.Ms(status.LatencyMs)} · {_config.OllamaEndpoint}";
            SubtitleText.Text = $"{BackendName} online – {Strings.Get("{0} loaded", status.Loaded.Count)}";
        }
        else
        {
            BackendSourceText.Visibility = OllamaStateText.Visibility = Visibility.Visible;
            BackendSourceText.Text = Strings.Get("Backend source") + ": " + BackendName + " – " + _config.OllamaEndpoint;
            OllamaStateText.Text = status.State == OllamaState.Unknown ? Strings.Get("Offline / not probed yet") : Strings.Get("OFFLINE");
            OllamaStateText.Foreground = (System.Windows.Media.Brush)FindResource("WarnBrush");
            OllamaDetailText.Text = Strings.Message(status.Error ?? "no probe yet");
            SubtitleText.Text = BackendText("Ollama offline");
        }

        if (_view == DashboardView.Backends && !ReferenceEquals(status, _lastStatus))
        {
            _lastStatus = status;
            UpdateModelRows(status);
            PullPanel.Visibility = IsBasalt ? Visibility.Collapsed : Visibility.Visible; // Basalt has no download of its own
            LoadedSummaryText.Text = status.Loaded.Count == 0
                ? Strings.Get("No model is loaded.")
                : Strings.Get("{0} loaded", status.Loaded.Count) + " · " + Strings.Get("{0} of {1} VRAM used by models", Fmt.Bytes(status.TotalVramBytes),
                    Fmt.Bytes((long?)_hardware.Latest.Gpus.FirstOrDefault()?.VramTotalBytes))
                  + (status.Loaded.Any(m => m.CpuShare >= 0.01) ? " · " + Strings.Get("A model runs partly on the CPU and is therefore much slower.") : "");
        }
    }

    /// <summary>
    /// UX01: merges the installed and the loaded model list into one row per model name,
    /// so load state, VRAM occupancy and the row actions live in the same table.
    /// </summary>
    private System.Collections.Generic.List<ModelRow> BuildModelRows(OllamaStatus status)
    {
        var rows = new System.Collections.Generic.List<ModelRow>();
        var loaded = new System.Collections.Generic.Dictionary<string, OllamaLoadedModel>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var m in status.Loaded) loaded[m.DisplayName] = m;
        var installed = new System.Collections.Generic.Dictionary<string, OllamaInstalledModel>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var m in status.Installed) installed[m.DisplayName] = m;

        var names = new System.Collections.Generic.SortedSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var m in status.Loaded) names.Add(m.DisplayName);
        foreach (var m in status.Installed) names.Add(m.DisplayName);

        foreach (var name in names)
        {
            installed.TryGetValue(name, out var inst);
            loaded.TryGetValue(name, out var load);
            rows.Add(new ModelRow(name, inst, load) { CanManageFiles = !IsBasalt });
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
        if (DetailCard is not null) DetailCard.Visibility = overview ? Visibility.Visible : Visibility.Collapsed;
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
        _chartSnapshot = null;
        _energyDetailsRenderedAt = default;
        if (_monitoringStarted) Render(); // the other views are not kept up to date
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

        // A backend that is neither active nor running is not in use. Its findings are still recorded in the history.
        var backendIds = _backendScope?.BackendIds() ?? Array.Empty<string>();
        var unused = backendIds.Where(id => _backendScope!.IsUnused(id)).ToList();
        var shown = findings.Where(f => f.Target.Kind != "backend" || !unused.Contains(f.Target.Id, StringComparer.OrdinalIgnoreCase)).ToList();
        int confirmed = shown.Count(f => f.Status == LLM_Pilot.Core.Diagnostics.DiagnosticFindingStatus.Confirmed);
        int suspected = shown.Count(f => f.Status == LLM_Pilot.Core.Diagnostics.DiagnosticFindingStatus.Suspected);

        if (KpiDiagnostics is not null)
        {
            KpiDiagnostics.Value = confirmed == 0 ? Strings.Get("diag.overview.none") : confirmed.ToString();
            KpiDiagnostics.ToolTip = Strings.Get("diag.overview.tooltip");
        }
        if (DiagnosticsSummaryText is not null)
        {
            var used = backendIds.Except(unused).Select(BackendLabel).ToList();
            var parts = new List<string> { Strings.Get("diag.overview.count", confirmed, shown.Count) };
            if (suspected > 0) parts.Add(Strings.Get("diag.overview.suspected", suspected));
            parts.Add(used.Count == 0 ? Strings.Get("diag.backend.none") : Strings.Get("diag.backend.count", string.Join(", ", used)));
            if (unused.Count > 0) parts.Add(Strings.Get("diag.backend.hidden", string.Join(", ", unused.Select(BackendLabel))));
            DiagnosticsSummaryText.Text = string.Join(" | ", parts);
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

        CheckAlerts(findings);

        // Replace only rows that changed, so that the table stays current without losing its scroll position.
        var selected = DiagnosticsGrid.SelectedIndex;
        while (_diagnosticRows.Count > shown.Count) _diagnosticRows.RemoveAt(_diagnosticRows.Count - 1);
        for (int i = 0; i < shown.Count; i++)
        {
            var row = new DiagnosticFindingRow(shown[i], shown[i].Target.Kind == "backend" ? BackendLabel(shown[i].Target.Id) : null);
            if (i == _diagnosticRows.Count) _diagnosticRows.Add(row);
            else if (_diagnosticRows[i].Text != row.Text) _diagnosticRows[i] = row;
        }
        // The values change with every poll, and a replaced row loses its selection.
        if (selected >= 0 && selected < _diagnosticRows.Count && DiagnosticsGrid.SelectedIndex != selected) DiagnosticsGrid.SelectedIndex = selected;
    }

    /// <summary>Name and address of a backend, e.g. "Basalt (127.0.0.1:8080)"; only the id when it is no longer configured.</summary>
    private string BackendLabel(string id)
        => _config.Backends.FirstOrDefault(b => string.Equals(LLM_Pilot.Core.Backends.BackendIds.FromEndpoint(b.Endpoint), id, StringComparison.OrdinalIgnoreCase)) is { } backend
            ? $"{ProviderName(backend)} ({id})" : id;

    /// <summary>
    /// DG05: start one monitor per configured backend endpoint. A backend that is not configured is simply not
    /// polled, so it contributes no sample and its findings stay "N".
    /// </summary>
    private void StartBackendMonitors()
    {
        if (_backendMonitors.Count > 0) return;
        var endpoints = _config.Backends
            .Where(b => !string.IsNullOrWhiteSpace(b.Endpoint) && !(PrimaryIsSupported && SameBackend(b.Endpoint, _config.OllamaEndpoint)))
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

    private bool PrimaryIsSupported => LLM_Pilot.Core.Backends.BackendFactory.IsSupported(_config.BackendKind);

    private static bool SameBackend(string a, string b)
        => string.Equals(a.Trim().TrimEnd('/'), b.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Availability of the active backend; called on the polling thread, the history locks itself.</summary>
    private void RecordAvailability(string endpoint, OllamaStatus status)
    {
        if (!PrimaryIsSupported) return; // nothing can be asked there; that is no outage
        _backendAvailability.Record(new LLM_Pilot.Core.Diagnostics.BackendAvailabilitySample
        {
            BackendId = LLM_Pilot.Core.Backends.BackendIds.FromEndpoint(endpoint),
            Timestamp = status.Timestamp,
            Available = status.State == OllamaState.Online,
            LatencyMs = status.LatencyMs,
            FailureCount = status.FailureCount,
            LoadedModels = status.Loaded.Select(m => m.DisplayName).ToList(),
        });
    }

    private LLM_Pilot.Core.Diagnostics.BackendDiagnosticScope CreateBackendScope()
        => new(new LLM_Pilot.Core.Diagnostics.RuntimeThresholds().FromConfig(_config), _ollama.Lifecycle, _backendAvailability, PrimaryBackendId(_config));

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
    private readonly Dictionary<string, DateTimeOffset> _collectedUntil = new(StringComparer.OrdinalIgnoreCase);

    private void CollectBackendAvailability()
    {
        var window = TimeSpan.FromMinutes(Math.Max(1, _config.DiagnosticRuntimeWindowMinutes));
        foreach (var monitor in _backendMonitors)
        {
            try
            {
                // The same id as for the model history, so that one backend is listed once.
                var backendId = LLM_Pilot.Core.Backends.BackendIds.FromEndpoint(monitor.Endpoint);
                foreach (var id in monitor.Availability.Backends(window))
                    foreach (var sample in monitor.Availability.Samples(id, window))
                    {
                        if (_collectedUntil.TryGetValue(backendId, out var until) && sample.Timestamp <= until) continue;
                        _backendAvailability.Record(sample with { BackendId = backendId });
                        _collectedUntil[backendId] = sample.Timestamp;
                    }
            }
            catch { /* history must never break the diagnostics view */ }
        }
    }

    private static void MarkActiveTab(System.Windows.Controls.Button? button, bool active)
    {
        if (button is null) return;
        button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        // The theme lives in the window's resources, not in the application's.
        button.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, active ? "AccentBrush" : "BorderBrush");
        button.BorderThickness = new Thickness(active ? 2 : 1);
    }

    private SettingsWindow? _settingsWindow;

    /// <summary>Opens the native settings window (endpoint, intervals, language, theme, tray, autostart, energy, filters).</summary>
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        // The tray menu stays usable while the dialog is open; a second one would save outdated values.
        if (_settingsWindow is not null) { _settingsWindow.Activate(); return; }
        _settingsWindow = new SettingsWindow(ConfigStore.Clone(_config)) { Owner = this };
        _settingsWindow.Applied += updated => OnSettingsApplied(updated);
        try { _settingsWindow.ShowDialog(); }
        finally { _settingsWindow = null; }
    }

    /// <summary>
    /// Adopts the configuration written by the settings window. Intervals, the chart window, the
    /// endpoint and the filters are applied immediately; language, theme, tray display, autostart and
    /// the start behaviour are persisted and documented as restart-required where the running process
    /// cannot change them (autostart registry, minimized start). Returns false, with the reason in the footer, when
    /// the settings apply but could not be written.
    /// </summary>
    private bool OnSettingsApplied(AppConfig updated)
    {
        var previousEndpoint = _config.OllamaEndpoint;
        var previousBackends = BackendKey(_config);
        var previousKind = _config.BackendKind;
        var updateCheckBefore = _config.UpdateCheckEnabled;
        // Every setting, not a hand-kept list: forgotten ones used to be overwritten with their old value here.
        ConfigStore.CopyInto(updated, _config);
        string? saveError = null;
        try { ConfigStore.Save(_config, ConfigStore.DefaultPath); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { saveError = ex.Message; }

        Strings.Parse(_config.Language);
        WindowTheme.Apply(this, _config.Theme);
        Strings.Apply(this);
        if (_config.UpdateCheckEnabled && !updateCheckBefore) _nextUpdateCheck = default; // switched on: check now
        RenderUpdate();
        _lastStatus = new OllamaStatus(); // model and request rows carry translated texts
        _inferenceRows.Clear();
        _lastConnectionSnapshot = null; // UX03: re-apply the connection filter immediately
        _chartWindowMinutes = Math.Clamp(_config.ChartWindowMinutes, 1, 60);
        if (_energy is not null)
        {
            _energy.PricePerKwh = _config.PowerPricePerKwh;
            _energy.Currency = _config.Currency; // cost labels follow the configured currency
        }
        _diagnostics.Thresholds.FromConfig(_config);
        // EC04: a price change applies to energy recorded from now on; persisted entries keep their price.
        ApplyEnergySettings();
        ApplyUsageSettings();
        var endpointChanged = previousKind != _config.BackendKind || !string.Equals(previousEndpoint, _config.OllamaEndpoint, StringComparison.Ordinal);
        if (previousBackends != BackendKey(_config) || endpointChanged)
        {
            StopBackendMonitors();
            StartBackendMonitors();
        }
        foreach (var monitor in _backendMonitors)
        {
            monitor.IntervalMs = _config.UpdateIntervalMs;
            monitor.BackgroundIntervalMs = _config.BackgroundUpdateIntervalMs;
        }
        _ollama.IntervalMs = _config.UpdateIntervalMs;
        _ollama.BackgroundIntervalMs = _config.BackgroundUpdateIntervalMs;
        System.Threading.Interlocked.Exchange(ref _pollingActive, -1);
        ApplyVisibilityPolling();
        if (_net is not null) _net.SetEndpoint(_config.OllamaEndpoint);
        _host.Endpoint = _config.OllamaEndpoint;
        _host.Kind = ActiveKind;
        SetupCharts(); // chart titles follow the language
        _longHistoryRenderedAt = default;
        if (endpointChanged)
        {
            _backendScope = CreateBackendScope(); // the model history belongs to the active backend
            _outage.Reset(DateTimeOffset.Now);
            _ollama.SetEndpoint(_config.OllamaEndpoint, force: true);
            _ollama.Lifecycle.Clear();
            _ollama.RefreshAsync();
        }
        if (_net is not null) _net.RefreshAsync();
        FooterText.Text = saveError is null ? Strings.Get("Settings saved") : Strings.Get("Settings could not be saved: {0}", Strings.Message(saveError));
        SetView(_view); // re-applies the active-tab emphasis and draws everything again
        return saveError is null;
    }

    private static string BackendKey(AppConfig config)
        => string.Join("|", config.Backends.Select(b => b.Kind + " " + b.Endpoint));

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _ollama.RefreshAsync();
        RefreshUsageSources(force: true);
        FooterText.Text = Strings.Get("Refreshing...");
    }

    // ---- server start/stop ---------------------------------------------------
    private readonly LLM_Pilot.Core.Ollama.OllamaServerControl _server = new();
    private readonly LLM_Pilot.Core.Basalt.BasaltServerControl _basaltServer = new();
    private bool _serverBusy;

    private void RenderServerControl(OllamaStatus status)
    {
        var local = PrimaryIsSupported
            && LLM_Pilot.Core.Ollama.OllamaServerControl.IsLocal(_config.OllamaEndpoint);
        ServerStartButton.IsEnabled = local && !_serverBusy && status.State == OllamaState.Offline;
        // Stop stays available while offline: a hung server still holds its port and its VRAM.
        ServerStopButton.IsEnabled = local && !_serverBusy && status.State != OllamaState.Unknown;
        ServerStartButton.Content = Strings.Get("Start server");
        ServerStopButton.Content = Strings.Get("Stop server");
        ServerStartButton.ToolTip = BackendText(local ? "Start the Ollama server on this computer" : "server.NotLocal");
        ServerStopButton.ToolTip = BackendText(local ? "Stop the Ollama server on this computer and free its memory" : "server.NotLocal");
    }

    private async void ServerStart_Click(object sender, RoutedEventArgs e)
        => await RunServerActionAsync("Starting the Ollama server...", endpoint => IsBasalt ? _basaltServer.StartAsync(endpoint, _config.BasaltFolder) : _server.StartAsync(endpoint));

    private async void ServerStop_Click(object sender, RoutedEventArgs e)
    {
        var question = string.Format(BackendText("server.confirmStop"), _config.OllamaEndpoint, _ollama.Latest.Loaded.Count);
        var answer = System.Windows.MessageBox.Show(this, question, Strings.Get("Stop server"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        await RunServerActionAsync("Stopping the Ollama server...", endpoint => IsBasalt ? _basaltServer.StopAsync(endpoint) : _server.StopAsync(endpoint));
        _outage.Reset(DateTimeOffset.Now); // stopped on purpose
    }

    private async Task RunServerActionAsync(string progress, Func<string, Task<LLM_Pilot.Core.Ollama.OllamaServerResult>> action)
    {
        if (_serverBusy) return;
        _serverBusy = true;
        RenderServerControl(_ollama.Latest);
        FooterText.Text = BackendText(progress);
        try
        {
            var endpoint = _config.OllamaEndpoint;
            var result = await Task.Run(() => action(endpoint));
            FooterText.Text = IsBasalt && result.Outcome == LLM_Pilot.Core.Ollama.OllamaServerOutcome.NotInstalled
                ? Strings.Get("server.BasaltFolder") : string.Format(BackendText("server." + result.Outcome), result.Detail);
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
        var result = await RunBackendAsync(TimeSpan.FromSeconds(60), client => client.UnloadModelAsync(tag));
        button.IsEnabled = true;
        FooterText.Text = DescribeAction(result, "Unloaded: {0}", tag) + await DescribeVramDeltaAsync(before);
        _ollama.RefreshAsync();
    }

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tag } button) return;
        var keepAlive = TimeSpan.FromSeconds(Math.Max(0, _config.DefaultKeepAliveSeconds));
        var before = VramUsed();
        button.IsEnabled = false;
        var result = await RunBackendAsync(TimeSpan.FromMinutes(10), client => client.LoadModelAsync(tag, keepAlive));
        button.IsEnabled = true;
        FooterText.Text = DescribeAction(result, "Loaded: {0}", tag) + await DescribeVramDeltaAsync(before);
        _ollama.RefreshAsync();
    }

    private async void UnloadAll_Click(object sender, RoutedEventArgs e)
    {
        UnloadAllButton.IsEnabled = false;
        var before = VramUsed();
        var unloadAll = await RunBackendAsync(TimeSpan.FromMinutes(10), client => client.UnloadAllAsync());
        UnloadAllButton.IsEnabled = true;
        var text = unloadAll.UnloadedCount + unloadAll.FailedCount > 0
            ? Strings.Get("{0} models unloaded", unloadAll.UnloadedCount)
            : Strings.Message(unloadAll.Message);
        if (unloadAll.FailedCount > 0) text += " · " + Strings.Get("{0} failed", unloadAll.FailedCount) + ": " + unloadAll.Message;
        FooterText.Text = text + await DescribeVramDeltaAsync(before);
        _ollama.RefreshAsync();
    }

    /// <summary>MB01: single place where this window obtains a backend client; an unknown backend type raises BackendNotSupportedException and the value stays N.</summary>
    private LLM_Pilot.Core.Backends.IBackendClient NewBackend(TimeSpan timeout)
        => LLM_Pilot.Core.Backends.BackendFactory.Create(_config.BackendKind, _config.OllamaEndpoint, timeout);

    /// <summary>Runs one model action in the background. The click handlers cannot catch anything themselves, so every failure becomes a result.</summary>
    private async Task<LLM_Pilot.Core.Backends.BackendActionResult> RunBackendAsync(TimeSpan timeout,
        Func<LLM_Pilot.Core.Backends.IBackendClient, Task<LLM_Pilot.Core.Backends.BackendActionResult>> action)
    {
        try
        {
            return await Task.Run(async () =>
            {
                using var client = NewBackend(timeout);
                return await action(client);
            });
        }
        catch (Exception ex)
        {
            return new LLM_Pilot.Core.Backends.BackendActionResult { BackendId = "", Success = false, Message = ex.Message };
        }
    }

    private static string DescribeAction(LLM_Pilot.Core.Backends.BackendActionResult result, string success, string model)
        => result.Success ? Strings.Get(success, model) : $"{model}: {Strings.Message(result.Message)}";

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
                    ? " · " + Strings.Get("{0} VRAM freed", Fmt.Bytes((long)delta))
                    : " · " + Strings.Get("{0} VRAM taken", Fmt.Bytes((long)delta));
            }
            await Task.Delay(250);
        }
        return " · " + Strings.Get("no VRAM change measured");
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
