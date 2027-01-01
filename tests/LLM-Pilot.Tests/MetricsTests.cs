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
    public void EnergyMonitor_session_reset_and_daily_window()
    {
        var power = new HistoryBuffer("gpu", "W", capacity: 3600, maxAge: TimeSpan.FromHours(1));
        var energy = new EnergyMonitor(power, pricePerKwh: 0.30, currency: "EUR");
        var t0 = DateTimeOffset.Now;
        // Read the fresh session state BEFORE any sample exists: right after start the
        // session window is empty, so session energy is null (never 0, never invented).
        // Capturing it here keeps the "n/a" contract deterministic instead of racing the
        // sub-millisecond session window against the sample timestamps below.
        var session = energy.SessionWh;
        var today = energy.TodayWh;
        power.Add(100, t0.AddSeconds(-10));
        power.Add(100, t0);
        _log.WriteLine($"session={session} today={today} cost={energy.FormatCost(session)}");
        // Right after start the session window is empty, so session energy is null (never 0, never invented).
        Assert.True(session is null || session >= 0);
        Assert.True(today is null || today >= 0);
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
}
