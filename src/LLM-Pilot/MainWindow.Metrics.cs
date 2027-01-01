using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;
using Format = LLM_Pilot.Core.Formatting.Format;

namespace LLM_Pilot;

/// <summary>Detail metrics of the overview, the long-term history and the load test.</summary>
public partial class MainWindow
{
    private HostMetricsMonitor _host = null!;
    private MetricLog _metricLog = new();
    /// <summary>Days shown by the history charts; 0 = live.</summary>
    private int _historyDays;
    private DateTimeOffset _longHistoryRenderedAt;

    private void SetupHostMetrics()
    {
        try { _metricLog = MetricLog.Load(); }
        catch { _metricLog = new MetricLog(); /* persistence must never break monitoring */ }
        _metricLog.Attach(_history);
        try { _localTokens = LocalTokenLog.Load(); }
        catch { _localTokens = new LocalTokenLog(); }
        _host = new HostMetricsMonitor(_config.OllamaEndpoint) { Kind = ActiveKind };
        _host.Sampled += snapshot => _history.Record(snapshot);
        _host.Sampled += snapshot =>
        {
            if (snapshot.Activity.Busy is not null)
                _localTokens.Add(snapshot.Activity.NewPromptTokens, snapshot.Activity.NewGeneratedTokens, snapshot.Timestamp);
        };
        MarkHistoryRange();
    }

    private void SaveMetricLog()
    {
        if (!_config.MetricHistoryEnabled) return;
        try { _metricLog.Save(_config.MetricHistoryRetentionDays, DateTimeOffset.Now); }
        catch { /* never break monitoring or shutdown over persistence */ }
        try { _localTokens.Save(_config.MetricHistoryRetentionDays, DateTimeOffset.Now); }
        catch { /* as above */ }
    }

    private void RenderDetails()
    {
        var gpu = _hardware.Latest.Gpus.FirstOrDefault();
        var cpuRam = _hardware.Latest.CpuRam;
        var host = _host.Latest;
        var minutes = LLM_Pilot.Core.Metrics.ChartWindows.ToWindow(_chartWindowMinutes);

        TileClockLimit.Label = Strings.Get("GPU slowed down by");
        TileClockLimit.Value = DescribeClockLimits(gpu?.ClockLimits);
        TileClockLimit.Detail = string.Format(Strings.Get("last {0} min: power {1}, temperature {2} of the time"), _chartWindowMinutes,
            Fmt.Pct(_history.Buffer(MetricSeriesId.PowerLimited).Average(minutes)),
            Fmt.Pct(_history.Buffer(MetricSeriesId.ThermalLimited).Average(minutes)));

        var activity = host.Activity;
        var own = _inference.ActiveCount > 0 || _benchmarkCts is not null;
        TileActivity.Label = Strings.Get("Model activity (all programs)");
        TileActivity.Value = activity.Busy switch
        {
            null => Format.Na,
            false => Strings.Get("idle"),
            true => Strings.Get(own ? "busy (own request)" : "busy (other program)"),
        };
        TileActivity.Detail = activity.Busy is null ? Strings.Message(activity.Reason) : string.Join(" · ", new[]
        {
            activity.TokensPerSecond is null ? null : Fmt.Tps(activity.TokensPerSecond),
            activity.PromptTokens is null ? null : $"{Fmt.Count(activity.PromptTokens)} {Strings.Get("prompt tokens")}",
            string.Format(Strings.Get("at least {0} requests since start"), Fmt.Count(activity.RequestsSeen)),
        }.Where(s => s is not null));

        TileMemoryController.Label = Strings.Get("Memory controller");
        TileMemoryController.Value = Fmt.Pct(gpu?.MemoryControllerUtilizationPercent);
        TileMemoryController.Detail = Strings.Get("load of the VRAM interface");

        TilePcie.Label = "PCIe";
        TilePcie.Value = Speed(gpu?.PcieReceiveBytesPerSecond + gpu?.PcieTransmitBytesPerSecond);
        TilePcie.Detail = $"{Strings.Get("to GPU")} {Speed(gpu?.PcieReceiveBytesPerSecond)} · {Strings.Get("from GPU")} {Speed(gpu?.PcieTransmitBytesPerSecond)} · "
            + $"Gen {Fmt.Count(gpu?.PcieGeneration)} x{Fmt.Count(gpu?.PcieWidth)} (max. Gen {Fmt.Count(gpu?.PcieMaxGeneration)} x{Fmt.Count(gpu?.PcieMaxWidth)})";

        TileFan.Label = Strings.Get("GPU fan");
        TileFan.Value = Fmt.Pct(gpu?.FanSpeedPercent);
        TileFan.Detail = Strings.Get("of maximum speed");

        TileOllamaMemory.Label = BackendText("Ollama RAM");
        TileOllamaMemory.Value = Fmt.Bytes(host.OllamaWorkingSetBytes);
        TileOllamaMemory.Detail = $"{Fmt.Count(host.OllamaProcessCount)} {Strings.Get("processes")} · {Strings.Get("reserved")} {Fmt.Bytes(host.OllamaPrivateBytes)}";

        TilePageFile.Label = Strings.Get("Page file");
        TilePageFile.Value = Fmt.Bytes(host.PageFileUsedBytes);
        TilePageFile.Detail = $"{Strings.Get("of")} {Fmt.Bytes(host.PageFileTotalBytes)} · {Strings.Get("committed memory")} {Fmt.Pct(cpuRam.CommittedPercent)}";

        TileDrive.Label = Strings.Get("Model drive") + (host.ModelDrive is null ? "" : $" ({host.ModelDrive.TrimEnd('\\')})");
        TileDrive.Value = Speed(host.DriveReadBytesPerSecond);
        TileDrive.Detail = $"{Strings.Get("read speed")} · {Fmt.Bytes(host.DriveFreeBytes)} {Strings.Get("free of")} {Fmt.Bytes(host.DriveTotalBytes)}";

        TileThermalZone.Label = Strings.Get("Board temperature (ACPI)");
        TileThermalZone.Value = Fmt.Temp(host.ThermalZoneCelsius);
        TileThermalZone.Detail = Strings.Get(host.ThermalZoneCelsius is null
            ? "this PC reports none; CPU core temperature needs a driver" : "board sensor, not the CPU core temperature");
    }

    // ---- tokens of today --------------------------------------------------------------

    private static readonly TimeSpan CloudTokenInterval = TimeSpan.FromSeconds(30);
    private LocalTokenLog _localTokens = new();
    private CloudTokenReader? _cloudReader;
    private CloudTokens? _cloudTokens;
    private DateTimeOffset _cloudTokensAt;
    private bool _cloudTokensReading;

    /// <summary>Counts an own request only where the runner activity cannot be observed; otherwise it is in there already.</summary>
    private void CountOwnTokens(InferenceResult result)
    {
        if (result.Success && _host.Latest.Activity.Busy is null)
            _localTokens.Add(result.PromptEvalCount, result.EvalCount, DateTimeOffset.Now);
    }

    private void RenderTokens()
    {
        var now = DateTimeOffset.Now;
        RenderTokenTile(KpiTokensLocal, "local models", _localTokens.Day(now), "the model activity cannot be observed", "tokens.local.tooltip");
        KpiTokensClaude.Visibility = KpiTokensCodex.Visibility = _config.CloudTokensEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (!_config.CloudTokensEnabled) return;
        var missing = _cloudTokens is null ? "reading the logs..." : "no logs on this computer";
        RenderTokenTile(KpiTokensClaude, "Claude Code", _cloudTokens?.ClaudeCode, missing, "tokens.claude.tooltip");
        RenderTokenTile(KpiTokensCodex, "Codex", _cloudTokens?.Codex, missing, "tokens.codex.tooltip");
        if (now - _cloudTokensAt >= CloudTokenInterval || now.Date != _cloudTokensAt.Date) ReadCloudTokens();
    }

    private static void RenderTokenTile(Controls.KpiTile tile, string source, TokenUsage? usage, string missing, string tooltip)
    {
        tile.Label = $"{Strings.Get("Tokens today")} · {Strings.Get(source)}";
        tile.Value = Fmt.Count(usage?.Total);
        tile.Detail = usage is not { } u ? Strings.Get(missing)
            : $"{Strings.Get("input")} {Fmt.Count(u.Input)} · {Strings.Get("output")} {Fmt.Count(u.Output)}"
              + (u.CacheRead > 0 ? $" · {Strings.Get("plus from cache")} {Fmt.Count(u.CacheRead)}" : "");
        tile.ToolTip = Strings.Get(tooltip);
    }

    /// <summary>Only runs while the overview is visible; the logs keep everything in between.</summary>
    private async void ReadCloudTokens()
    {
        if (_cloudTokensReading) return;
        _cloudTokensReading = true;
        try
        {
            var reader = _cloudReader ??= CloudTokenReader.ForCurrentUser();
            _cloudTokens = await System.Threading.Tasks.Task.Run(() => reader.Scan(DateTimeOffset.Now));
        }
        catch { /* logs of other programs must never break the dashboard; the last values stay */ }
        finally
        {
            _cloudTokensAt = DateTimeOffset.Now;
            _cloudTokensReading = false;
        }
    }

    private static string Speed(double? bytesPerSecond) => bytesPerSecond is null ? Format.Na : Format.Number(bytesPerSecond / 1e6, "#,0.#") + " MB/s";

    private static string DescribeClockLimits(GpuClockLimits? limits)
    {
        if (limits is not { } active) return Format.Na;
        var names = new List<string>();
        if ((active & GpuClockLimits.AnyPower) != 0) names.Add(Strings.Get("power limit"));
        if ((active & GpuClockLimits.AnyThermal) != 0) names.Add(Strings.Get("temperature"));
        // The driver sets the general hardware bit together with a specific one; alone it has no known cause.
        if (names.Count == 0 && active.HasFlag(GpuClockLimits.HardwareSlowdown)) names.Add(Strings.Get("hardware protection"));
        if ((active & (GpuClockLimits.ApplicationClocks | GpuClockLimits.DisplayClocks)) != 0) names.Add(Strings.Get("clock setting"));
        return names.Count == 0 ? Strings.Get("nothing") : string.Join(" + ", names);
    }

    // ---- history charts: live or hourly averages ------------------------------------

    private void HistoryRange_Click(object sender, RoutedEventArgs e)
    {
        _historyDays = int.Parse((string)((FrameworkElement)sender).Tag);
        _longHistoryRenderedAt = default;
        MarkHistoryRange();
        RenderCharts();
    }

    private void MarkHistoryRange()
    {
        foreach (var button in new[] { HistoryLiveButton, HistoryDayButton, HistoryWeekButton, HistoryMonthButton, HistoryQuarterButton })
            MarkActiveTab(button, (string)button.Tag == _historyDays.ToString());
    }

    /// <summary>Hourly averages change slowly, so they are read again only every 30 seconds.</summary>
    private void RenderLongHistory()
    {
        if (DateTimeOffset.Now - _longHistoryRenderedAt < TimeSpan.FromSeconds(30)) return;
        _longHistoryRenderedAt = DateTimeOffset.Now;
        foreach (var (chart, id, format) in HistoryCharts())
        {
            var series = _metricLog.Series(id, DateTimeOffset.Now.AddDays(-_historyDays));
            var unit = MetricsHistory.UnitOf(id);
            var seconds = series.Sum(p => p.Value.Seconds);
            chart.SetPoints(series.Select(p => (p.Start, p.Value.Average)).ToArray());
            chart.SetGaps(MetricLog.Gaps(series));
            chart.ValueLabel = series.Count == 0 ? Strings.Get("no data yet")
                : $"{Fmt.Duration(seconds)} · Ø {Format.Number(series.Sum(p => p.Value.Average * p.Value.Seconds) / seconds, format)} {unit}"
                  + (IsShareOfTime(id) ? "" : $" · max {Format.Number(series.Max(p => p.Value.Max), format)} {unit}");
        }
    }

    /// <summary>Series that only know 0 and 100: their average is a share of time and their maximum says nothing.</summary>
    private static bool IsShareOfTime(MetricSeriesId id) => id is MetricSeriesId.ModelBusy or MetricSeriesId.PowerLimited or MetricSeriesId.ThermalLimited;

    private (Controls.LineChart Chart, MetricSeriesId Id, string Format)[] HistoryCharts() => new[]
    {
        (ChartGpu, MetricSeriesId.GpuUtilization, "0"),
        (ChartVram, MetricSeriesId.VramUsed, "0"),
        (ChartTemp, MetricSeriesId.GpuTemperature, "0"),
        (ChartPower, MetricSeriesId.GpuPower, "0.0"),
        (ChartCpu, MetricSeriesId.CpuUtilization, "0"),
        (ChartRam, MetricSeriesId.RamUsed, "0"),
        (ChartBusy, MetricSeriesId.ModelBusy, "0"),
        (ChartMemoryController, MetricSeriesId.MemoryController, "0"),
        (ChartPcie, MetricSeriesId.PcieThroughput, "0"),
    };

    private void ExportHistory_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv|" + Strings.Get("All files") + " (*.*)|*.*",
            FileName = $"llm-pilot-metric-history-{DateTime.Now:yyyy-MM-dd}.csv",
            DefaultExt = ".csv",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _metricLog.WriteCsv(dialog.FileName);
            FooterText.Text = dialog.FileName;
        }
        catch (Exception ex) { FooterText.Text = ex.Message; }
    }

    // ---- load test ------------------------------------------------------------------

    /// <summary>Asks first, because the test keeps the GPU busy and delays requests of other programs.</summary>
    private async void LoadTest_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmarkCts is not null) { FooterText.Text = Strings.Get("A measurement is already running."); return; }
        var model = BenchmarkModelsBox.Text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()
                    ?? _ollama.Latest.Loaded.FirstOrDefault()?.Name;
        if (string.IsNullOrEmpty(model)) { FooterText.Text = Strings.Get("Enter a model for the load test."); return; }
        if (MessageBox.Show(this, Strings.Get("The load test sends up to 4 requests at once and prompts of growing length. The GPU is busy for several minutes, and requests of other programs have to wait. Start now?") + "\n\n" + model,
                Strings.Get("Load test"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        // A different context window would make Ollama reload a model that other programs are using.
        var window = ContextWindowFor(model) ?? LoadTest.DefaultContextWindow;
        var parameters = new BenchmarkParameters { NumCtx = (int)Math.Min(window, int.MaxValue) };
        _benchmarkCts = new System.Threading.CancellationTokenSource();
        SetMeasurementRunning(true);
        try
        {
            using var client = NewClient(_config.OllamaEndpoint, TimeSpan.FromMinutes(10));
            using var fast = _hardware.BoostSampling();
            var test = new LoadTest
            {
                ContextWindow = window,
                Request = (prompt, tokens, ct) => client.GenerateStreamAsync(model, prompt, tokens, ct, parameters),
                Progress = new Progress<string>(s => BenchmarkStatusText.Text = Strings.Message(s)),
            };
            RenderLoadTest(model, window, await test.RunAsync(_benchmarkCts.Token));
        }
        catch (Exception ex) { FooterText.Text = ex.Message; }
        finally
        {
            _benchmarkCts?.Dispose();
            _benchmarkCts = null;
            SetMeasurementRunning(false);
            BenchmarkStatusText.Text = "";
            _ollama.RefreshAsync();
        }
    }

    private void SetMeasurementRunning(bool running)
    {
        BenchmarkButton.IsEnabled = PowerLimitButton.IsEnabled = LoadTestButton.IsEnabled = !running;
        BenchmarkAbortButton.IsEnabled = running;
    }

    private void RenderLoadTest(string model, long window, LoadTestResult result)
    {
        var lines = new List<string> { $"{Strings.Get("Load test")} {model} · {Strings.Get("Context")} {Fmt.Count(window)}" };
        foreach (var p in result.Parallel)
            lines.Add($"{p.Parallel}x: {Strings.Get("together")} {Fmt.Tps(p.TotalTokensPerSecond)} · {Strings.Get("per request")} {Fmt.Tps(p.RequestTokensPerSecond)} · "
                + $"TTFT {Fmt.Ms(p.MedianTtftMs)}, max. {Fmt.Ms(p.MaxTtftMs)}");
        if (result.Queued is bool queued)
            lines.Add(Strings.Get(queued
                ? IsBasalt ? "Parallel requests bring hardly any extra speed: Basalt probably works through them one after another (max-running)."
                : "Parallel requests bring hardly any extra speed: Ollama probably works through them one after another (OLLAMA_NUM_PARALLEL)."
                : "Parallel requests raise the total speed."));
        foreach (var c in result.Context)
            lines.Add($"{Fmt.Count(c.PromptTokens)} {Strings.Get("prompt tokens")}: Prompt {Fmt.Tps(c.PromptTokensPerSecond)} · Gen. {Fmt.Tps(c.TokensPerSecond)} · TTFT {Fmt.Ms(c.TtftMs)}");
        if (result.Error is not null) lines.Add($"{Strings.Get("Ended early")}: {Strings.Message(result.Error)}");
        BenchmarkSummaryText.Text = string.Join(Environment.NewLine, lines);
    }
}
