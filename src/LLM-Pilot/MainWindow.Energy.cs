using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;
using Format = LLM_Pilot.Core.Formatting.Format;

namespace LLM_Pilot;

/// <summary>
/// Energy and cost part of the dashboard. Energy steps arrive on sampling threads and are only queued there; the
/// history document is read, changed and saved exclusively on the UI thread.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan HistorySaveInterval = TimeSpan.FromMinutes(5);

    private readonly ConcurrentQueue<(EnergyStep Step, GpuActivity Activity, bool WholePc)> _pendingSteps = new();
    private readonly IdleModelWatcher _idleWatcher = new();
    private readonly object _idleGate = new();
    private double? _idleWatts;
    private DateTimeOffset _historySavedAt = DateTimeOffset.Now;
    /// <summary>The day, week and month charts read the whole history and hardly change within seconds.</summary>
    private static readonly TimeSpan EnergyDetailInterval = TimeSpan.FromSeconds(5);
    private DateTimeOffset _energyDetailsRenderedAt;
    private SystemPowerMonitor? _systemPower;
    private EnergyMonitor? _systemEnergy;
    private string _systemPowerKey = "";
    private string? _systemPowerProblem;

    /// <summary>What the GPU is doing right now, from the latest snapshots. Called on the sampling thread.</summary>
    private GpuActivity CurrentActivity()
        => GpuActivityClassifier.Classify(_hardware.Latest.Gpus.FirstOrDefault()?.UtilizationPercent,
            LoadedOnGpu().Count > 0, _inference.ActiveCount > 0);

    private List<OllamaLoadedModel> LoadedOnGpu()
    {
        var status = _ollama.Latest;
        return status.State != OllamaState.Online
            ? new List<OllamaLoadedModel>()
            : status.Loaded.Where(m => m.SizeVram > 0 || (IsBasalt && m.SizeVram is null)) // a loaded Basalt model always holds VRAM.ToList();
    }

    /// <summary>Applies price, tariff, history and power-meter settings, at start and after a change.</summary>
    private void ApplyEnergySettings()
    {
        if (_energy is not null)
        {
            _energy.PricePerKwh = _config.PowerPricePerKwh;
            _energy.Currency = _config.Currency;
        }
        if (_config.EnergyHistoryEnabled)
        {
            try { _energyHistory ??= new EnergyHistoryRecorder(EnergyHistoryStore.Load(), _config.PowerPricePerKwh, _config.Currency); }
            catch { _energyHistory = null; /* persistence must never break monitoring */ }
            _energyHistory?.UpdatePrice(_config.PowerPricePerKwh, _config.Currency);
        }
        else if (_energyHistory is not null)
        {
            SaveEnergyHistory();
            _energyHistory = null;
        }
        ApplySystemPowerSettings();
    }

    private void ApplySystemPowerSettings()
    {
        var key = string.Join("|", _config.HomeAssistantUrl, _config.HomeAssistantEntity, _config.HomeAssistantTokenProtected);
        if (key == _systemPowerKey) return;
        _systemPowerKey = key;
        _systemPower?.Dispose();
        _systemPower = null;
        _systemEnergy = null;
        _systemPowerProblem = null;
        if (_config.HomeAssistantUrl.Length == 0 || _config.HomeAssistantEntity.Length == 0) return;
        var token = TokenProtector.Unprotect(_config.HomeAssistantTokenProtected);
        if (token.Length == 0) { _systemPowerProblem = "access token missing"; return; }
        try
        {
            _systemPower = new SystemPowerMonitor(new HomeAssistantPowerMeter(_config.HomeAssistantUrl, _config.HomeAssistantEntity, token));
            _systemEnergy = new EnergyMonitor(_systemPower.Power, _config.PowerPricePerKwh, _config.Currency)
            {
                SamplingIntervalSeconds = SystemPowerMonitor.IntervalSeconds,
            };
            _systemEnergy.Integrated += step => _pendingSteps.Enqueue((step, GpuActivity.Unknown, true));
            _systemPower.Start();
        }
        catch (ArgumentException ex) { _systemPowerProblem = ex.Message; }
    }

    /// <summary>GPU energy of one request; used by the probe, the benchmark and the power limit measurement.</summary>
    private RequestEnergy? MeasureRequest(DateTimeOffset start, DateTimeOffset end)
    {
        double? idle;
        lock (_idleGate) idle = _idleWatts;
        return RequestEnergy.Measure(_energy, start, end, idle);
    }

    /// <summary>Moves the queued energy steps into the history and saves it every few minutes.</summary>
    private void RecordEnergyHistory()
    {
        var tariff = Tariff.From(_config);
        while (_pendingSteps.TryDequeue(out var item))
        {
            if (item.Activity == GpuActivity.IdleLoaded)
            {
                var watts = item.Step.Wh * 3600 / (item.Step.To - item.Step.From).TotalSeconds;
                // Slowly following average: one sample taken while the clocks still drop must not dominate.
                lock (_idleGate) _idleWatts = _idleWatts is double known ? known + (watts - known) * 0.05 : watts;
            }
            if (_energyHistory is null) continue;
            var price = tariff.PriceAt(item.Step.From);
            if (item.WholePc) _energyHistory.RecordSystemStep(item.Step, price);
            else _energyHistory.RecordStep(item.Step, item.Activity, price);
        }

        var now = DateTimeOffset.Now;
        _idleWatcher.Observe(now, CurrentActivity(), LoadedOnGpu().Select(m => (m.DisplayName, m.ExpiresAt)).ToList());
        if (now - _historySavedAt >= HistorySaveInterval) SaveEnergyHistory();
    }

    /// <summary>EC03: applies the configured retention and writes energy-history.json.</summary>
    public void SaveEnergyHistory()
    {
        _historySavedAt = DateTimeOffset.Now;
        SaveMetricLog();
        if (_energyHistory is null) return;
        try
        {
            var days = _config.EnergyHistoryRetentionDays;
            if (days > 0) EnergyHistoryStore.Prune(_energyHistory.Document, DateTimeOffset.Now.AddDays(-days));
            EnergyHistoryStore.Save(_energyHistory.Document);
        }
        catch { /* never break monitoring or shutdown over persistence */ }
    }

    private EnergyHistoryEntry? CurrentPeriod(EnergyPeriod period)
    {
        var key = EnergyHistoryStore.KeyFor(period, DateTimeOffset.Now);
        return _energyHistory?.Document.Entries.FirstOrDefault(e => e.Period == period && e.Key == key);
    }

    private string Money(double? value) => value is double v ? Format.Number(v, "0.00") + " " + _config.Currency : Format.Na;

    /// <summary>Amounts of several currencies side by side; they are never added up.</summary>
    private string Money(IReadOnlyDictionary<string, double> costs) => costs.Count == 0 ? Money(0)
        : string.Join(" + ", costs.OrderBy(c => c.Key == _config.Currency ? 0 : 1).ThenBy(c => c.Key, StringComparer.Ordinal)
            .Select(c => $"{Format.Number(c.Value, "0.00")} {c.Key}"));

    private void RenderEnergy()
    {
        if (_energy is null) return;
        if (_view is not (DashboardView.Overview or DashboardView.Energy)) return;

        var now = DateTimeOffset.Now;
        var today = CurrentPeriod(EnergyPeriod.Day);
        // Without a history only the energy since the start of the application is known.
        var todayWh = _energyHistory is null ? _energy.TodayWh : today?.EnergyWh;
        var todayCost = _energyHistory is null ? _energy.FormatCost(todayWh)
            : today is null ? Format.Na : EnergyHistoryStore.FormatCost(today);
        var priceNow = Tariff.From(_config).PriceAt(now);
        var priceText = $"{Fmt.Price(priceNow, _config.Currency)}/kWh";
        if (priceNow > PriceText.ImplausiblePerKwh) priceText = Strings.Get("Please check the price") + ": " + priceText;

        KpiEnergyToday.Label = Strings.Get("Energy today");
        KpiEnergyToday.Value = EnergyMonitor.FormatEnergy(todayWh);
        KpiEnergyToday.Detail = Strings.Get("GPU telemetry only");
        KpiCostToday.Label = Strings.Get("Cost today");
        KpiCostToday.Value = todayCost;
        KpiCostToday.Detail = priceText;
        if (_view != DashboardView.Energy) return;

        TileToday.Label = Strings.Get("Today (GPU)");
        TileToday.Value = todayCost;
        TileToday.Detail = $"{EnergyMonitor.FormatEnergy(todayWh)} · {priceText}";
        RenderMonth(now);
        RenderIdle(now, priceNow);
        RenderWholePc(today);

        var window = ChartWindows.ToWindow(_chartWindowMinutes);
        EnergyText.Text = $"{Strings.Get("GPU power")}: {Fmt.Watts(_energy.CurrentWatts)} · Ø {Fmt.Watts(_energy.AverageWatts(window))} · " +
                          $"max {Fmt.Watts(_energy.MaxWatts(window))} · {Strings.Get("Session")}: {EnergyMonitor.FormatEnergy(_energy.SessionWh)}";
        if (now - _energyDetailsRenderedAt < EnergyDetailInterval) return;
        _energyDetailsRenderedAt = now;
        RenderEfficiency(priceNow);
        RenderEnergyPeriodCharts();
    }

    private void RenderMonth(DateTimeOffset now)
    {
        var forecast = CurrentMonth(now);
        var basis = Strings.Get(forecast.WholePc ? "whole PC" : "GPU only");

        TileMonth.Label = Strings.Get("This month");
        TileMonth.Value = forecast.CostSoFar is null ? Format.Na : Money(forecast.CostsSoFar);
        var mixed = forecast.CostsSoFar.Keys.Any(c => c != _config.Currency);
        TileMonth.Detail = $"{EnergyMonitor.FormatEnergy(forecast.WhSoFar)} · {basis}";

        TileForecast.Label = Strings.Get("Forecast for the month");
        TileForecast.Value = Money(forecast.ProjectedCost);
        TileForecast.Detail = mixed ? Strings.Get("currency changed this month") : forecast.ProjectedCost is null ? Strings.Get("needs one day of data") : basis;

        TileBudget.Label = Strings.Get("Budget");
        if (_config.MonthlyBudget <= 0)
        {
            TileBudget.Value = "–";
            TileBudget.Detail = Strings.Get("can be set in Settings");
        }
        else
        {
            TileBudget.Value = !mixed && forecast.CostSoFar is double cost ? Fmt.Rate(cost / _config.MonthlyBudget) : Format.Na;
            TileBudget.Detail = Strings.Get("of") + " " + Money(_config.MonthlyBudget) +
                (forecast.ProjectedCost > _config.MonthlyBudget ? " · " + Strings.Get("forecast exceeds the budget") : "");
        }
    }

    private void RenderIdle(DateTimeOffset now, double priceNow)
    {
        var month = CurrentPeriod(EnergyPeriod.Month);
        var idle = IdleBreakdown.From(month is null ? null : new[] { month }, _config.Currency);
        TileIdle.Label = Strings.Get("Loaded but idle (month)");
        TileIdle.Value = idle.HasData ? Money(idle.IdleLoadedCosts) : Format.Na;
        TileIdle.Detail = $"Ø {Fmt.Watts(idle.IdleLoadedWatts)} · {Strings.Get("without a model")} Ø {Fmt.Watts(idle.IdleEmptyWatts)}";

        var lines = new List<string>();
        if (idle.HasData)
            lines.Add($"{Strings.Get("GPU energy this month")}: {Strings.Get("computing")} {EnergyMonitor.FormatEnergy(idle.ActiveWh)} · " +
                      $"{Strings.Get("loaded but idle")} {EnergyMonitor.FormatEnergy(idle.IdleLoadedWh)} · " +
                      $"{Strings.Get("without a model")} {EnergyMonitor.FormatEnergy(idle.IdleEmptyWh)}");
        // Information only: unloading stays with Ollama's keep-alive and the buttons in the Backends view.
        if (_idleWatcher.IdleFor(now) is TimeSpan unused && unused >= TimeSpan.FromMinutes(5))
        {
            var text = $"{string.Join(", ", LoadedOnGpu().Select(m => m.DisplayName))}: {Strings.Get("unused for")} {Format.Duration(unused.TotalSeconds)}";
            if (idle.IdleLoadedCostPerYear(priceNow) is double perYear)
                text += $" · {Strings.Get("running all year this would cost")} {Money(perYear)}";
            lines.Add(text);
        }
        EnergyDetailText.Text = string.Join(Environment.NewLine, lines);
    }

    private void RenderWholePc(EnergyHistoryEntry? today)
    {
        TilePc.Label = Strings.Get("Whole PC today");
        var segments = today?.PriceSegments.Where(s => s.SystemWh is not null).ToList();
        if (segments is { Count: > 0 })
        {
            TilePc.Value = Money(segments.GroupBy(s => s.Currency)
                .ToDictionary(g => g.Key, g => g.Sum(s => s.SystemWh!.Value / 1000.0 * s.PricePerKwh)));
            TilePc.Detail = EnergyMonitor.FormatEnergy(segments.Sum(s => s.SystemWh!.Value));
        }
        else { TilePc.Value = "–"; TilePc.Detail = ""; }

        var problem = _systemPowerProblem ?? _systemPower?.Latest.Error;
        var watts = _systemPower?.Latest.Watts;
        var state = problem is not null ? "Home Assistant: " + Strings.Message(problem)
            : watts is not null ? Strings.Get("now") + " " + Fmt.Watts(watts)
            : _systemPower is null ? Strings.Get("metering plug can be set in Settings") : "";
        TilePc.Detail = string.Join(" · ", new[] { TilePc.Detail, state }.Where(t => t.Length > 0));
    }

    /// <summary>
    /// Efficiency of the requests LLM-PILOT sent itself, over exactly the time these requests took. Requests of
    /// other programs are not visible to LLM-PILOT and therefore not included.
    /// </summary>
    private void RenderEfficiency(double priceNow)
    {
        var measured = _inference.MeasuredEnergy();
        var eff = EnergyEfficiencyCalculator.Compute(new EnergyEfficiencyBasis
        {
            RequestCount = measured.Requests,
            GeneratedTokens = measured.Tokens,
            EnergyWh = measured.Requests == 0 ? null : measured.NetWh ?? measured.GrossWh,
            PricePerKwh = priceNow,
            Currency = _config.Currency,
        });
        EfficiencyText.Text = measured.Requests == 0
            ? Strings.Get("Cost per request: start a probe or a benchmark in Analytics to measure it.")
            : $"{Strings.Get("Own requests")} (n={measured.Requests}, {Strings.Get(measured.NetWh is null ? "including idle" : "without idle")}): " +
              $"{Format.Number(eff.WhPerRequest, "0.000")} Wh {Strings.Get("per request")} · {Format.Number(eff.WhPer1kTokens, "0.000")} Wh/1k tokens · " +
              $"{Fmt.Price(eff.CostPer1mTokens, eff.Currency)}/1M tokens";
        IReadOnlyList<string> others = measured.Requests == 0 ? Array.Empty<string>()
            : EnergyEfficiencyCalculator.ForeignProcesses(SafeComputeProcesses(), ownPid: Environment.ProcessId);
        EfficiencyCaveatText.Text = others.Count == 0 ? "" : Strings.Get("caveat: other processes hold GPU memory") + ": " + string.Join(", ", others);
        EfficiencyCaveatText.Visibility = EfficiencyCaveatText.Text.Length == 0
            ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    }

    // ---- power limit measurement -----------------------------------------------------------------------------

    /// <summary>A crash during a measurement can leave a reduced limit behind; put it back at the next start.</summary>
    private void RestorePowerLimitAfterCrash()
    {
        if (PowerLimitSweep.RestorePending(watts => _hardware.SetPowerLimit(0, watts)) is bool restored)
            FooterText.Text = Strings.Get(restored
                ? "The GPU power limit was restored after an interrupted measurement."
                : "The GPU power limit is still changed from an interrupted measurement. Start LLM-PILOT as administrator once, or restart the PC.");
    }

    private async System.Threading.Tasks.Task RunPowerLimitSweepAsync(string model, System.Threading.CancellationToken ct)
    {
        using var client = NewClient(_config.OllamaEndpoint, TimeSpan.FromMinutes(5));
        var parameters = new BenchmarkParameters();
        var sweep = new PowerLimitSweep
        {
            GetLimits = () => _hardware.PowerLimits(0),
            SetLimit = watts => _hardware.SetPowerLimit(0, watts),
            Request = token => client.GenerateStreamAsync(model, PowerLimitSweep.Prompt, PowerLimitSweep.MaxTokens, token, parameters),
            EnergyBetween = (start, end) => _energy?.EnergyBetween(start, end),
            Progress = new Progress<string>(s => BenchmarkStatusText.Text = Strings.Get("Power limit") + ": " + Strings.Message(s)),
        };
        using var fast = _hardware.BoostSampling();
        var result = await System.Threading.Tasks.Task.Run(() => sweep.RunAsync(ct));
        RenderPowerLimitSweep(model, result);
    }

    private void RenderPowerLimitSweep(string model, PowerLimitSweepResult result)
    {
        var lines = new List<string> { $"{Strings.Get("Power limit measurement")} · {model}" };
        foreach (var p in result.Points)
            lines.Add($"{Format.Number(p.LimitWatts, "0")} W: {Fmt.Tps(p.TokensPerSecond)} · {Format.Number(p.WhPer1kTokens, "0.000")} Wh/1k tokens · " +
                      $"Ø {Fmt.Watts(p.AverageWatts)} · {Money(p.WhPer1kTokens * Tariff.From(_config).PriceAt(DateTimeOffset.Now))}/1M tokens");
        if (result.Recommended is { } best)
            lines.Add($"{Strings.Get("Most economical limit with at most 5 % less speed")}: {Format.Number(best.LimitWatts, "0")} W");
        if (result.NeedsAdmin)
            lines.Add(Strings.Get("Windows only allows administrators to change the power limit. Exit LLM-PILOT and start it with \"Run as administrator\" for this measurement."));
        else if (result.Error is not null)
            lines.Add(Strings.Get("Ended early") + ": " + Strings.Message(result.Error));
        if (!result.Restored)
            lines.Add(Strings.Get("The original power limit could not be restored. Restart the PC to reset it."));
        BenchmarkSummaryText.Text = string.Join(Environment.NewLine, lines);
    }
}
