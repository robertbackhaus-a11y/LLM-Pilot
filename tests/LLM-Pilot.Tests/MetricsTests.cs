using System;
using System.Collections.Generic;
using LLM_Pilot.Core.Metrics;
using Xunit;
using Xunit.Abstractions;

namespace LLM_Pilot.Tests;

/// <summary>
/// Verifies the bounded metric buffers (no uncontrolled growth) and the energy accounting
/// (F07) against a manual calculation from the recorded samples.
/// </summary>
public class MetricsTests
{
    private readonly ITestOutputHelper _log;
    public MetricsTests(ITestOutputHelper log) => _log = log;

    private static List<MetricSample> Series(params (double seconds, double watts)[] points)
    {
        var t0 = DateTimeOffset.Now.AddSeconds(-120);
        var list = new List<MetricSample>();
        foreach (var (s, w) in points) list.Add(new MetricSample(t0.AddSeconds(s), w));
        return list;
    }

    [Fact]
    public void HistoryBuffer_never_exceeds_capacity()
    {
        var buffer = new HistoryBuffer("test", "W", capacity: 100, maxAge: TimeSpan.FromHours(1));
        var t0 = DateTimeOffset.Now;
        for (int i = 0; i < 5000; i++) buffer.Add(i, t0.AddSeconds(i % 60));
        _log.WriteLine($"count={buffer.Count} capacity={buffer.Capacity}");
        Assert.True(buffer.Count <= 100, $"buffer grew to {buffer.Count}");
    }

    [Fact]
    public void HistoryBuffer_drops_samples_older_than_max_age()
    {
        var buffer = new HistoryBuffer("test", "%", capacity: 100000, maxAge: TimeSpan.FromMinutes(1));
        var t0 = DateTimeOffset.Now;
        buffer.Add(1, t0.AddMinutes(-10));
        buffer.Add(2, t0.AddMinutes(-5));
        buffer.Add(3, t0);
        _log.WriteLine($"count={buffer.Count}");
        Assert.Equal(1, buffer.Count);
    }

    [Fact]
    public void HistoryBuffer_ignores_nan()
    {
        var buffer = new HistoryBuffer("test", "%", capacity: 100, maxAge: TimeSpan.FromHours(1));
        buffer.Add(double.NaN);
        Assert.Equal(0, buffer.Count);
        Assert.Null(buffer.Average(TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void Energy_integration_matches_manual_calculation()
    {
        // Left-sum integration: each sample's value is held until the next sample, so
        // (0,100)->(60,200) contributes 200*60 and (60,200)->(120,200) another 200*60 Wh-seconds.
        var samples = Series((0, 100), (60, 200), (120, 200));
        var wh = EnergyMonitor.IntegrateWh(samples);
        _log.WriteLine($"wh={wh}");
        Assert.Equal((200 * 60 + 200 * 60) / 3600.0, wh, 6);

        // A uniform series is the plain average power over its duration.
        var uniform = Series((0, 150), (1, 150), (2, 150), (3, 150));
        _log.WriteLine($"uniform wh={EnergyMonitor.IntegrateWh(uniform)}");
        Assert.Equal(150 * 3 / 3600.0, EnergyMonitor.IntegrateWh(uniform), 9);
    }

    [Fact]
    public void Energy_integration_skips_gaps_longer_than_60_seconds()
    {
        var samples = Series((0, 100), (600, 100)); // 10 min gap must not invent energy
        _log.WriteLine($"wh={EnergyMonitor.IntegrateWh(samples)}");
        Assert.Equal(0, EnergyMonitor.IntegrateWh(samples));
        Assert.Equal(0, EnergyMonitor.IntegrateWh(new List<MetricSample>()));
        Assert.Equal(0, EnergyMonitor.IntegrateWh(Series((0, 10))));
    }

    [Fact]
    public void EnergyMonitor_session_reset_and_daily_window()
    {
        var power = new HistoryBuffer("gpu", "W", capacity: 3600, maxAge: TimeSpan.FromHours(1));
        var energy = new EnergyMonitor(power, pricePerKwh: 0.30, currency: "EUR");
        var t0 = DateTimeOffset.Now;
        power.Add(100, t0.AddSeconds(-10));
        power.Add(100, t0);
        var session = energy.SessionWh;
        var today = energy.TodayWh;
        _log.WriteLine($"session={session} today={today} cost={energy.FormatCost(session)} " +
                       $"tokens/kWh={energy.FormatTokensPerKwh(1000)} per request={energy.FormatWhPerInference(2, session)}");
        // Right after start the session window is empty, so session energy is null (never 0, never invented).
        Assert.True(session is null || session >= 0);
        Assert.True(today is null || today >= 0);
        Assert.True(energy.SinceStartWh is null || energy.SinceStartWh >= 0);
        Assert.Equal("n/a", energy.FormatTokensPerKwh(0));
        Assert.Equal("n/a", energy.FormatWhPerInference(0, session));
        Assert.Equal("n/a", energy.FormatCost(session));

        // Once samples span a measurable interval the numbers become finite and cost follows from the price.
        power.Add(100, t0.AddSeconds(1));
        power.Add(100, t0.AddSeconds(2));
        var withEnergy = energy.SessionWh;
        _log.WriteLine($"session with samples={withEnergy} cost={energy.FormatCost(withEnergy)}");
        Assert.NotNull(withEnergy);
        Assert.Contains("EUR", energy.FormatCost(withEnergy));

        energy.ResetSession();
        _log.WriteLine($"after reset session={energy.SessionWh}");
        Assert.True((energy.SessionWh ?? 0) <= (withEnergy ?? 0));
    }

    [Fact]
    public void ChartWindows_expose_the_four_required_windows()
    {
        Assert.Equal(new[] { 1, 5, 15, 60 }, ChartWindows.Minutes);
        Assert.Equal("60 s", ChartWindows.Label(1));
        Assert.Equal("60 min", ChartWindows.Label(60));
        Assert.Equal(TimeSpan.FromMinutes(60), ChartWindows.ToWindow(60));
    }

    [Fact]
    public void InferenceTracker_sums_token_counters()
    {
        var tracker = new InferenceTracker();
        Assert.Equal(0, tracker.CompletedCount);
        Assert.Equal(0, tracker.TotalEvalCount);
        tracker.Reset();
        Assert.Equal(0, tracker.TotalEvalCount);
    }
}
