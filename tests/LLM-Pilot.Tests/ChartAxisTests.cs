using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LLM_Pilot.Core.Metrics;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// Axis scaling of the live charts (UX01): a positive-only measurement must never produce a
/// negative axis, an empty buffer must render cleanly, and the time axis must be labelled HH:mm:ss.
/// </summary>
public class ChartAxisTests
{
    private static List<double> V(params double[] values) => values.ToList();

    [Fact]
    public void Empty_series_gets_a_clean_unit_range()
    {
        var range = ChartAxis.Range(new List<double>());
        Assert.Equal(0, range.Min);
        Assert.True(range.Max > range.Min);
    }

    [Fact]
    public void Positive_only_data_never_produces_a_negative_axis()
    {
        // A tiny sample of large values would otherwise be padded into negative territory.
        var range = ChartAxis.Range(V(1, 2, 3, 4, 5));
        Assert.True(range.Min >= 0, $"min was {range.Min}");
        Assert.True(range.Max >= 5);
        // A series that only touches zero must be clamped to a zero lower bound.
        Assert.Equal(0, ChartAxis.Range(V(0, 1, 2)).Min);
    }

    [Fact]
    public void All_zero_series_is_clamped_to_zero()
    {
        var range = ChartAxis.Range(V(0, 0, 0));
        Assert.Equal(0, range.Min);
        Assert.True(range.Max > 0);
    }

    [Fact]
    public void Auto_scale_follows_the_data_range()
    {
        var range = ChartAxis.Range(V(10, 40, 90));
        Assert.True(range.Min >= 0);
        Assert.True(range.Max >= 90);
        Assert.True(range.Max < 90 + (90 - 10) * 0.5 + 1e-9);
    }

    [Fact]
    public void Negative_measurements_are_allowed_to_go_below_zero()
    {
        var range = ChartAxis.Range(V(-10, 5, 20));
        Assert.True(range.Min < 0);
        Assert.True(range.Max >= 20);
    }

    [Fact]
    public void Ignored_nan_does_not_break_the_range()
    {
        var range = ChartAxis.Range(V(1, double.NaN, 3));
        Assert.True(range.Min >= 0);
        Assert.True(range.Max >= 3);
    }

    [Fact]
    public void Time_axis_labels_use_the_HH_mm_ss_format()
    {
        // Built in local time so the expected labels do not depend on the machine's time zone.
        var start = new DateTimeOffset(2024, 5, 17, 13, 4, 5, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2024, 5, 17, 13, 4, 5)));
        var ticks = ChartAxis.TimeTicks(start, start.AddSeconds(120), maxTicks: 3);
        Assert.Equal(3, ticks.Count);
        foreach (var tick in ticks)
            Assert.Matches("^\\d{2}:\\d{2}:\\d{2}$", tick.Label);
        Assert.Equal("13:04:05", ticks[0].Label);
        Assert.Equal("13:06:05", ticks[^1].Label);
    }

    [Fact]
    public void Time_axis_of_a_degenerate_span_has_a_single_label()
    {
        var now = new DateTimeOffset(2024, 5, 17, 8, 0, 0, TimeSpan.Zero);
        var ticks = ChartAxis.TimeTicks(now, now);
        var single = Assert.Single(ticks);
        Assert.Matches("^\\d{2}:\\d{2}:\\d{2}$", single.Label);
    }

    [Fact]
    public void Energy_cost_uses_the_configured_currency_and_price()
    {
        var power = new HistoryBuffer("GPU power", "W", capacity: 100, maxAge: TimeSpan.FromHours(1));
        var energy = new EnergyMonitor(power, pricePerKwh: 0.30, currency: "USD");
        for (int i = 0; i < 10; i++) power.Add(1000, DateTimeOffset.UtcNow);
        // 10 samples of 1000 W over one second each is far below a full hour; only assert the
        // currency label and that the price is taken from the configuration, not hardcoded.
        var cost = energy.FormatCost(1000); // 1 kWh at 0.30/kWh
        Assert.Contains("USD", cost);
        // The price comes from the configuration; the decimal separator is culture dependent.
        var number = cost.Split(' ')[0];
        Assert.True(double.TryParse(number, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.CurrentCulture, out var parsed));
        Assert.Equal(0.30, parsed, 4);
        energy.Currency = "EUR";
        Assert.Contains("EUR", energy.FormatCost(1000));
    }
}
