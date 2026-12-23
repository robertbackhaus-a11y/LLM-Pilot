using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Models;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>Energy totals over hours, cost per request, tariff, forecast, power meter and power limit sweep.</summary>
public sealed class EnergyMeasurementTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("llmpilot-energy-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch { } }

    private static DateTimeOffset Local(int year, int month, int day, int hour = 0, int minute = 0)
        => new(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local));

    private static HistoryBuffer Buffer(int capacity = 3600) => new("gpu", "W", capacity, TimeSpan.FromHours(1));

    private static double TotalWh(EnergyHistoryDocument doc, EnergyPeriod period)
        => EnergyCostAggregator.TotalWh(EnergyHistoryStore.Select(doc, period));

    // ---- totals must not depend on the one-hour buffer ----------------------------------------------------

    [Theory]
    [InlineData(1.0)]
    [InlineData(5.0)]
    public void Eight_hours_are_counted_completely(double interval)
    {
        var buffer = Buffer();
        var energy = new EnergyMonitor(buffer, 0.35);
        var doc = new EnergyHistoryDocument();
        var recorder = new EnergyHistoryRecorder(doc, 0.35, "EUR");
        energy.Integrated += step => recorder.RecordStep(step, GpuActivity.Active, 0.35);
        var t0 = Local(2026, 6, 10, 8);
        for (double s = 0; s <= 8 * 3600; s += interval) buffer.Add(100, t0.AddSeconds(s));

        Assert.Equal(800, energy.SessionWh!.Value, 3);
        Assert.Equal(800, energy.SinceStartWh!.Value, 3);
        foreach (var period in Enum.GetValues<EnergyPeriod>()) Assert.Equal(800, TotalWh(doc, period), 3);
        Assert.Equal("0.2800 EUR", EnergyCostAggregator.FormatCost(EnergyHistoryStore.Select(doc, EnergyPeriod.Day)));
    }

    [Fact]
    public void Reset_clears_the_session_only()
    {
        var buffer = Buffer();
        var energy = new EnergyMonitor(buffer, 0.35);
        var t0 = Local(2026, 6, 10, 8);
        for (int s = 0; s <= 3600; s++) buffer.Add(100, t0.AddSeconds(s));
        energy.ResetSession();
        Assert.Null(energy.SessionWh);
        for (int s = 3601; s <= 5400; s++) buffer.Add(100, t0.AddSeconds(s));
        Assert.Equal(50, energy.SessionWh!.Value, 3);
        Assert.Equal(150, energy.SinceStartWh!.Value, 3);
    }

    [Fact]
    public void Standby_adds_nothing_but_a_slow_background_interval_is_no_gap()
    {
        var buffer = Buffer();
        var energy = new EnergyMonitor(buffer, 0.35);
        var t0 = Local(2026, 6, 10, 8);
        buffer.Add(100, t0);
        buffer.Add(100, t0.AddHours(3));
        Assert.Equal(0, energy.SessionWh!.Value);

        energy.SamplingIntervalSeconds = 120;
        buffer.Add(100, t0.AddHours(3).AddSeconds(120));
        Assert.Equal(100 * 120 / 3600.0, energy.SessionWh!.Value, 6);
    }

    [Fact]
    public void A_step_across_midnight_is_split_between_the_days_months_and_years()
    {
        var doc = new EnergyHistoryDocument();
        var recorder = new EnergyHistoryRecorder(doc, 0.35, "EUR");
        var midnight = Local(2027, 1, 1);
        recorder.RecordStep(new EnergyStep(midnight.AddSeconds(-20), midnight.AddSeconds(40), 6), GpuActivity.IdleEmpty, 0.35);

        var days = EnergyHistoryStore.Select(doc, EnergyPeriod.Day);
        Assert.Equal(new[] { "2026-12-31", "2027-01-01" }, days.Select(d => d.Key));
        Assert.Equal(new[] { 2.0, 4.0 }, days.Select(d => Math.Round(d.EnergyWh, 6)));
        Assert.Equal(new[] { "2026", "2027" }, EnergyHistoryStore.Select(doc, EnergyPeriod.Year).Select(d => d.Key));
        Assert.Equal("2026-W53", Assert.Single(EnergyHistoryStore.Select(doc, EnergyPeriod.Week)).Key);
    }

    [Fact]
    public void Recorder_continues_after_the_counter_was_reset()
    {
        var doc = new EnergyHistoryDocument();
        var recorder = new EnergyHistoryRecorder(doc, 0.35, "EUR");
        var t0 = Local(2026, 6, 10, 8);
        recorder.SetBaseline(t0);
        recorder.Record(t0.AddMinutes(1), 10);
        recorder.Record(t0.AddMinutes(2), 0);
        recorder.Record(t0.AddMinutes(3), 4);
        Assert.Equal(14, TotalWh(doc, EnergyPeriod.Day), 6);
    }

    // ---- weeks around New Year --------------------------------------------------------------------------

    [Fact]
    public void Week_keys_follow_the_iso_year()
    {
        Assert.Equal("2026-W53", EnergyHistoryStore.KeyFor(EnergyPeriod.Week, Local(2026, 12, 31, 12)));
        Assert.Equal("2026-W53", EnergyHistoryStore.KeyFor(EnergyPeriod.Week, Local(2027, 1, 1, 12)));
        Assert.Equal("2027-W01", EnergyHistoryStore.KeyFor(EnergyPeriod.Week, Local(2027, 1, 4, 12)));
        Assert.Equal("2026-W01", EnergyHistoryStore.KeyFor(EnergyPeriod.Week, Local(2025, 12, 30, 12)));
    }

    [Fact]
    public void Misplaced_weeks_of_older_files_are_merged_without_losing_energy()
    {
        var file = Path.Combine(_dir, "history.json");
        var doc = new EnergyHistoryDocument();
        foreach (var (key, day, wh) in new[] { ("2026-W53", Local(2026, 12, 30, 12), 10.0), ("2027-W53", Local(2027, 1, 1, 12), 5.0), ("2027-W01", Local(2027, 1, 5, 12), 7.0) })
            doc.Entries.Add(new EnergyHistoryEntry { Period = EnergyPeriod.Week, Key = key, Start = day, End = day.AddMinutes(5), EnergyWh = wh, PricePerKwh = 0.35 });
        EnergyHistoryStore.Save(doc, file);

        var weeks = EnergyHistoryStore.Select(EnergyHistoryStore.Load(file), EnergyPeriod.Week);
        Assert.Equal(new[] { "2026-W53", "2027-W01" }, weeks.Select(w => w.Key));
        Assert.Equal(new[] { 15.0, 7.0 }, weeks.Select(w => w.EnergyWh));
        Assert.Equal(0, EnergyAnalysis.GapCount(EnergyAnalysis.Series(EnergyHistoryStore.Load(file), EnergyPeriod.Week)));
    }

    // ---- prices ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("0,35", 0.35)]
    [InlineData("0.35", 0.35)]
    [InlineData("0,3095", 0.3095)]
    [InlineData(" 1.234,5 ", 1234.5)]
    [InlineData("12", 12)]
    public void Prices_accept_both_decimal_separators(string text, double expected)
    {
        Assert.True(PriceText.TryParse(text, out var price));
        Assert.Equal(expected, price, 9);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0,35 EUR")]
    public void Unreadable_prices_are_rejected(string text) => Assert.False(PriceText.TryParse(text, out _));

    [Fact]
    public void Night_rate_applies_across_midnight()
    {
        var tariff = new Tariff(0.40, true, 0.20, TimeSpan.FromHours(22), TimeSpan.FromHours(6));
        Assert.Equal(0.40, tariff.PriceAt(Local(2026, 6, 10, 21, 59)));
        Assert.Equal(0.20, tariff.PriceAt(Local(2026, 6, 10, 22)));
        Assert.Equal(0.20, tariff.PriceAt(Local(2026, 6, 11, 5, 59)));
        Assert.Equal(0.40, tariff.PriceAt(Local(2026, 6, 11, 6)));
        Assert.Equal(0.40, (tariff with { OffPeakEnabled = false }).PriceAt(Local(2026, 6, 10, 23)));
    }

    // ---- states, forecast, whole PC ----------------------------------------------------------------------

    [Fact]
    public void Energy_is_split_by_activity_and_survives_a_restart()
    {
        var file = Path.Combine(_dir, "states.json");
        var doc = new EnergyHistoryDocument();
        var recorder = new EnergyHistoryRecorder(doc, 0.40, "EUR");
        var t = Local(2026, 6, 10, 8);
        void Step(double minutes, double watts, GpuActivity activity)
        {
            recorder.RecordStep(new EnergyStep(t, t.AddMinutes(minutes), watts * minutes / 60), activity, 0.40);
            t = t.AddMinutes(minutes);
        }
        Step(30, 400, GpuActivity.Active);
        Step(60, 30, GpuActivity.IdleLoaded);
        Step(60, 12, GpuActivity.IdleEmpty);
        Step(10, 60, GpuActivity.Unknown);
        recorder.RecordSystemStep(new EnergyStep(t, t.AddHours(1), 150), 0.40);
        EnergyHistoryStore.Save(doc, file);

        var day = Assert.Single(EnergyHistoryStore.Select(EnergyHistoryStore.Load(file), EnergyPeriod.Day));
        var idle = IdleBreakdown.From(new[] { day }, "EUR");
        Assert.Equal(252, day.EnergyWh, 6);                       // the whole-PC energy is not added to the GPU
        Assert.Equal((200, 30, 12), (idle.ActiveWh, idle.IdleLoadedWh, idle.IdleEmptyWh));
        Assert.Equal(30, idle.IdleLoadedWatts!.Value, 6);
        Assert.Equal(0.012, idle.IdleLoadedCost, 9);
        Assert.Equal(105.12, idle.IdleLoadedCostPerYear(0.40)!.Value, 6);
        Assert.Equal(150, day.PriceSegments.Sum(s => s.SystemWh ?? 0), 6);
    }

    [Theory]
    [InlineData(95, true, false, GpuActivity.Active)]
    [InlineData(2, true, false, GpuActivity.IdleLoaded)]
    [InlineData(2, false, false, GpuActivity.IdleEmpty)]
    [InlineData(null, true, false, GpuActivity.Unknown)]
    [InlineData(0, true, true, GpuActivity.Active)]
    public void Activity_is_classified(int? utilization, bool loaded, bool own, GpuActivity expected)
        => Assert.Equal(expected, GpuActivityClassifier.Classify(utilization, loaded, own));

    [Fact]
    public void Idle_time_restarts_when_a_request_moved_the_keep_alive_deadline()
    {
        var watcher = new IdleModelWatcher();
        var t0 = Local(2026, 6, 10, 8);
        var first = new[] { ("m", (DateTimeOffset?)t0.AddMinutes(30)) };
        watcher.Observe(t0, GpuActivity.IdleLoaded, first);
        watcher.Observe(t0.AddMinutes(10), GpuActivity.IdleLoaded, first);
        Assert.Equal(TimeSpan.FromMinutes(10), watcher.IdleFor(t0.AddMinutes(10)));
        watcher.Observe(t0.AddMinutes(12), GpuActivity.IdleLoaded, new[] { ("m", (DateTimeOffset?)t0.AddMinutes(42)) });
        Assert.Equal(TimeSpan.Zero, watcher.IdleFor(t0.AddMinutes(12)));
        watcher.Observe(t0.AddMinutes(13), GpuActivity.IdleEmpty, Array.Empty<(string, DateTimeOffset?)>());
        Assert.Null(watcher.IdleFor(t0.AddMinutes(13)));
    }

    [Fact]
    public void Forecast_projects_the_month_and_needs_a_full_day()
    {
        var doc = new EnergyHistoryDocument();
        var recorder = new EnergyHistoryRecorder(doc, 0.50, "EUR");
        recorder.RecordStep(new EnergyStep(Local(2026, 5, 31, 10), Local(2026, 5, 31, 11), 100), GpuActivity.Active, 0.50);
        for (int day = 1; day <= 10; day++)
            recorder.RecordStep(new EnergyStep(Local(2026, 6, day, 10), Local(2026, 6, day, 11), 1000), GpuActivity.Active, 0.50);

        var forecast = MonthForecast.Compute(doc, Local(2026, 6, 11), "EUR", wholePc: false);
        Assert.Equal(5.0, forecast.CostSoFar!.Value, 6);
        Assert.Equal(15.0, forecast.ProjectedCost!.Value, 6);
        Assert.Null(MonthForecast.Compute(doc, Local(2026, 6, 1, 12), "EUR", false).ProjectedCost);
        Assert.Null(MonthForecast.Compute(doc, Local(2026, 6, 11), "EUR", wholePc: true).CostSoFar);
    }

    // ---- energy of one request ---------------------------------------------------------------------------

    [Fact]
    public void Request_energy_covers_exactly_the_request_and_removes_idle()
    {
        var buffer = Buffer();
        var energy = new EnergyMonitor(buffer, 0.35);
        var t0 = Local(2026, 6, 10, 8);
        for (int i = 0; i <= 80; i++) buffer.Add(i is > 20 and <= 60 ? 430 : 30, t0.AddSeconds(i * 0.25));

        var measured = RequestEnergy.Measure(energy, t0.AddSeconds(5), t0.AddSeconds(15), idleWatts: 30)!;
        Assert.Equal(430 * 10 / 3600.0, measured.GrossWh, 6);
        Assert.Equal(400 * 10 / 3600.0, measured.NetWh!.Value, 6);
        Assert.Null(RequestEnergy.Measure(energy, t0, t0.AddSeconds(10), null)!.NetWh);
        // Too short for two samples, and before the first sample: not measured instead of guessed.
        Assert.Null(energy.EnergyBetween(t0.AddSeconds(5.05), t0.AddSeconds(5.2)));
        Assert.Null(energy.EnergyBetween(t0.AddMinutes(-10), t0.AddSeconds(10)));
    }

    [Fact]
    public async Task Benchmark_adds_only_the_measured_requests()
    {
        var runner = new BenchmarkRunner
        {
            Request = (_, _, _, _) => Task.FromResult(new OllamaGenerateResult { Success = true, DoneReason = "stop", EvalCount = 100, TotalDurationNs = 1_000_000_000 }),
            RequestEnergy = (_, _) => new RequestEnergy(0.2, 0.1, 300),
            Price = () => (0.40, "EUR"),
        };
        var model = Assert.Single((await runner.RunAsync(new[] { "m" })).Models);
        Assert.Equal(15, model.MeasuredCount);
        Assert.Equal(3.0, model.EnergyWh!.Value, 9);          // 5 warm-up requests are not included
        Assert.Equal(0.0012, model.Cost!.Value, 9);
        Assert.True(model.EnergyIsNet);
        Assert.Equal(1.0, model.WhPer1kTokens!.Value, 9);
        Assert.Equal(0.40, model.CostPer1mTokens!.Value, 9);  // 1 Wh per 1k tokens = 1 kWh per 1M tokens
    }

    // ---- settings ----------------------------------------------------------------------------------------

    [Fact]
    public void Applying_settings_copies_every_one_except_the_window_placement()
    {
        var running = new AppConfig { WindowLeft = 5 };
        var edited = new AppConfig
        {
            EnergyHistoryEnabled = false, EnergyHistoryRetentionDays = 30, MonthlyBudget = 20, OffPeakEnabled = true, WindowLeft = 99,
            Backends = { new BackendEndpointConfig { Id = "x", Kind = "ollama", Endpoint = "http://10.0.0.2:11434", Active = true } },
        };
        ConfigStore.CopyInto(edited, running);
        Assert.False(running.EnergyHistoryEnabled);
        Assert.Equal(30, running.EnergyHistoryRetentionDays);
        Assert.Equal(20, running.MonthlyBudget);
        Assert.True(running.OffPeakEnabled);
        Assert.Equal("http://10.0.0.2:11434", Assert.Single(running.Backends).Endpoint);
        Assert.NotSame(edited.Backends, running.Backends);
        Assert.Equal(5, running.WindowLeft);
    }

    // ---- Home Assistant ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("""{"state":"153.4","attributes":{"unit_of_measurement":"W"}}""", 153.4)]
    [InlineData("""{"state":"0.25","attributes":{"unit_of_measurement":"kW"}}""", 250.0)]
    [InlineData("""{"state":"12.5","attributes":{"unit_of_measurement":"kWh"}}""", null)]
    [InlineData("""{"state":"unavailable","attributes":{"unit_of_measurement":"W"}}""", null)]
    [InlineData("""{"state":"5"}""", null)]
    [InlineData("""{"message":"x"}""", null)]
    [InlineData("""[]""", null)]
    [InlineData("""<html>""", null)]
    public void Power_meter_accepts_only_a_power_sensor(string json, double? watts)
    {
        var reading = HomeAssistantPowerMeter.Parse(json);
        Assert.Equal(watts, reading.Watts);
        Assert.Equal(watts is null, reading.Error is not null);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }

    [Fact]
    public async Task Power_meter_sends_the_token_and_explains_a_rejection()
    {
        HttpRequestMessage? sent = null;
        using var meter = new HomeAssistantPowerMeter("http://ha.local:8123/", "sensor.pc_power", "secret", new Handler(r =>
        {
            sent = r;
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }));
        var reading = await meter.ReadAsync();
        Assert.Equal("http://ha.local:8123/api/states/sensor.pc_power", sent!.RequestUri!.ToString());
        Assert.Equal("Bearer secret", sent.Headers.Authorization!.ToString());
        Assert.Equal("token rejected", reading.Error);
        Assert.Throws<ArgumentException>(() => new HomeAssistantPowerMeter("file:///x", "e", "t"));
    }

    // ---- power limit sweep -------------------------------------------------------------------------------

    private readonly List<double> _set = new();

    private PowerLimitSweep Sweep(Func<int, OllamaGenerateResult>? answer = null, Func<double, PowerLimitResult>? set = null)
    {
        int calls = 0;
        return new PowerLimitSweep
        {
            GetLimits = () => new GpuPowerLimits(400, 600, 575, 550),
            SetLimit = set ?? (w => { _set.Add(w); return new(true, false, "success"); }),
            Request = _ => Task.FromResult(answer?.Invoke(++calls) ?? new OllamaGenerateResult { Success = true, EvalCount = 512, EvalDurationNs = 5_000_000_000 }),
            EnergyBetween = (_, _) => _set[^1] / 1000,
            Delay = (_, _) => Task.CompletedTask,
            RestoreFile = Path.Combine(_dir, "restore.json"),
        };
    }

    [Fact]
    public async Task Sweep_stays_in_range_recommends_the_cheapest_and_restores_the_limit()
    {
        var result = await Sweep().RunAsync();
        Assert.Null(result.Error);
        Assert.Equal(new[] { 575.0, 518, 460, 402 }, result.Points.Select(p => p.LimitWatts)); // 60 % is below the minimum
        Assert.Equal(402, result.Recommended!.LimitWatts);
        Assert.Equal(550, _set[^1]);
        Assert.True(result.Restored);
        Assert.False(File.Exists(Path.Combine(_dir, "restore.json")));
    }

    [Fact]
    public async Task Sweep_restores_the_limit_after_an_error()
    {
        var result = await Sweep(call => call < 6
            ? new OllamaGenerateResult { Success = true, EvalCount = 512, EvalDurationNs = 5_000_000_000 }
            : new OllamaGenerateResult { Success = false, Error = "boom" }).RunAsync();
        Assert.Equal("boom", result.Error);
        Assert.Single(result.Points);
        Assert.Null(result.Recommended);
        Assert.Equal(550, _set[^1]);
    }

    [Fact]
    public async Task Sweep_without_admin_rights_changes_nothing()
    {
        var result = await Sweep(set: _ => new(false, true, "no permission")).RunAsync();
        Assert.True(result.NeedsAdmin);
        Assert.True(result.Restored);
        Assert.Empty(result.Points);
    }

    [Fact]
    public void An_interrupted_sweep_is_repaired_at_the_next_start()
    {
        var file = Path.Combine(_dir, "pending.json");
        PowerLimitResult Ok(double w) { _set.Add(w); return new(true, false, ""); }
        Assert.Null(PowerLimitSweep.RestorePending(Ok, file));
        File.WriteAllText(file, "575");
        Assert.False(PowerLimitSweep.RestorePending(_ => new(false, true, ""), file));
        Assert.True(PowerLimitSweep.RestorePending(Ok, file));
        Assert.Equal(new[] { 575.0 }, _set);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Slower_limits_are_not_recommended()
    {
        var points = new[] { new PowerLimitPoint(575, 100, 1.5, 560, 3), new PowerLimitPoint(460, 97, 1.2, 450, 3), new PowerLimitPoint(345, 80, 1.0, 340, 3) };
        Assert.Equal(460, PowerLimitSweep.Recommend(points)!.LimitWatts);
        Assert.Null(PowerLimitSweep.Recommend(points[..1]));
    }
}
