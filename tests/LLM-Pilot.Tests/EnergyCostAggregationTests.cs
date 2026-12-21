using System;
using System.IO;
using System.Linq;
using LLM_Pilot.Core.Metrics;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// EC04: cost stays correct after a price change. Cost is always Wh of an observation times the price
/// that was in force for it; historical cost is never repriced and currencies are never blended.
/// </summary>
public sealed class EnergyCostAggregationTests : IDisposable
{
    private readonly string _dir;

    public EnergyCostAggregationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "llmpilot-ec04-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string Path0 => Path.Combine(_dir, "energy-history.json");

    private static DateTimeOffset At(string local) => DateTimeOffset.Parse(local);

    [Fact]
    public void Price_Change_Within_Same_Day_Keeps_Historical_Cost()
    {
        var doc = new EnergyHistoryDocument();
        var rec = new EnergyHistoryRecorder(doc, 0.35, "EUR");
        var t0 = At("2025-06-01T10:00:00");
        rec.SetBaseline(t0);

        rec.Record(t0.AddMinutes(30), 10.0);   // 10 Wh at 0.35 EUR/kWh
        rec.UpdatePrice(0.70, "EUR");
        rec.Record(t0.AddMinutes(60), 20.0);   // 10 Wh at 0.70 EUR/kWh, same day

        var entry = Assert.Single(EnergyHistoryStore.Select(doc, EnergyPeriod.Day));
        Assert.Equal(20.0, entry.EnergyWh, 6);
        // the energy observed at the old price is not repriced by the new price
        var costs = EnergyCostAggregator.CostByCurrency(entry);
        Assert.Equal(new[] { "EUR" }, costs.Keys.ToArray());
        Assert.Equal(10.0 / 1000.0 * 0.35 + 10.0 / 1000.0 * 0.70, costs["EUR"], 9);
        Assert.Equal(2, entry.PriceSegments.Count);
        Assert.Equal(new[] { 0.35, 0.70 }, entry.PriceSegments.Select(s => s.PricePerKwh).OrderBy(p => p).ToArray());
    }

    [Fact]
    public void Price_Change_Does_Not_Rewrite_Historical_Cost_After_Reload()
    {
        var doc = new EnergyHistoryDocument();
        var rec = new EnergyHistoryRecorder(doc, 0.35, "EUR");
        var t0 = At("2025-06-01T23:00:00");
        rec.SetBaseline(t0);

        rec.Record(t0.AddMinutes(30), 10.0);
        rec.UpdatePrice(0.70, "EUR");
        rec.Record(t0.AddMinutes(90), 20.0);

        EnergyHistoryStore.Save(doc, Path0);
        var reloaded = EnergyHistoryStore.Load(Path0);
        var days = EnergyHistoryStore.Select(reloaded, EnergyPeriod.Day);

        var first = days.Single(e => e.Key == "2025-06-01");
        var second = days.Single(e => e.Key == "2025-06-02");
        // historical day keeps its own price and cost
        Assert.Equal(10.0 / 1000.0 * 0.35, EnergyCostAggregator.CostByCurrency(first)["EUR"], 9);
        Assert.Equal(10.0 / 1000.0 * 0.70, EnergyCostAggregator.CostByCurrency(second)["EUR"], 9);
        // total cost equals the sum of the per-entry costs computed from Wh * own price
        var total = EnergyCostAggregator.CostByCurrency(days)["EUR"];
        Assert.Equal(10.0 / 1000.0 * 0.35 + 10.0 / 1000.0 * 0.70, total, 9);
        Assert.Equal(20.0, EnergyCostAggregator.TotalWh(days), 6);
    }

    [Fact]
    public void Currency_Change_Is_Not_Blended_Into_One_Number()
    {
        var doc = new EnergyHistoryDocument();
        EnergyHistoryStore.Observe(doc, new EnergyHistoryEntry
        {
            Period = EnergyPeriod.Day, Key = "2025-06-01",
            Start = At("2025-06-01T00:00:00"), End = At("2025-06-01T01:00:00"),
            EnergyWh = 10.0, PricePerKwh = 0.35, Currency = "EUR",
        }, At("2025-06-01T01:00:00"));
        EnergyHistoryStore.Observe(doc, new EnergyHistoryEntry
        {
            Period = EnergyPeriod.Day, Key = "2025-06-01",
            Start = At("2025-06-01T01:00:00"), End = At("2025-06-01T02:00:00"),
            EnergyWh = 10.0, PricePerKwh = 0.50, Currency = "USD",
        }, At("2025-06-01T02:00:00"));

        var entry = EnergyHistoryStore.Select(doc, EnergyPeriod.Day).Single();
        var costs = EnergyCostAggregator.CostByCurrency(entry);

        Assert.Equal(new[] { "EUR", "USD" }, costs.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.Equal(10.0 / 1000.0 * 0.35, costs["EUR"], 9);
        Assert.Equal(10.0 / 1000.0 * 0.50, costs["USD"], 9);
        var label = EnergyCostAggregator.FormatCost(new[] { entry });
        Assert.Contains("EUR", label);
        Assert.Contains("USD", label);
    }

    [Fact]
    public void Missing_Basis_Reports_Na_Never_Zero()
    {
        Assert.Equal("n/a", EnergyCostAggregator.FormatCost(Enumerable.Empty<EnergyHistoryEntry>()));
        Assert.Equal("n/a", EnergyCostAggregator.DescribePrice(Enumerable.Empty<EnergyHistoryEntry>()));
        Assert.Equal(0.0, EnergyCostAggregator.TotalWh(Enumerable.Empty<EnergyHistoryEntry>()));
    }

    [Fact]
    public void DescribePrice_Lists_Distinct_Prices_Only()
    {
        var doc = new EnergyHistoryDocument();
        var rec = new EnergyHistoryRecorder(doc, 0.35, "EUR");
        var t0 = At("2025-06-01T10:00:00");
        rec.SetBaseline(t0);
        rec.Record(t0.AddMinutes(30), 5.0);
        rec.UpdatePrice(0.70, "EUR");
        rec.Record(t0.AddMinutes(60), 9.0);

        var days = EnergyHistoryStore.Select(doc, EnergyPeriod.Day);
        Assert.Equal("0.3500 EUR/kWh + 0.7000 EUR/kWh", EnergyCostAggregator.DescribePrice(days));
    }
}
