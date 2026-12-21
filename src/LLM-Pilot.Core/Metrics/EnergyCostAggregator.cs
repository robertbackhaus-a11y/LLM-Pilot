using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// EC04: pure cost/energy aggregation over persisted energy entries. Cost is always derived from the
/// energy of an entry times the price that was in force for that energy - never from the current price
/// applied to the whole history. Several currencies are never blended into one number: they are kept
/// apart and reported separately.
/// </summary>
public static class EnergyCostAggregator
{
    /// <summary>Cost per currency of one entry (Wh * price of the matching segment / 1000).</summary>
    public static Dictionary<string, double> CostByCurrency(EnergyHistoryEntry? entry)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        if (entry is null) return result;
        foreach (var (currency, cost) in SegmentCosts(entry))
            result[currency] = result.TryGetValue(currency, out var c) ? c + cost : cost;
        return result;
    }

    /// <summary>Cost per currency over a set of entries. An empty result means "no basis" -> "n/a", never 0.</summary>
    public static Dictionary<string, double> CostByCurrency(IEnumerable<EnergyHistoryEntry>? entries)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var entry in entries ?? Enumerable.Empty<EnergyHistoryEntry>())
            foreach (var kv in CostByCurrency(entry))
                result[kv.Key] = result.TryGetValue(kv.Key, out var c) ? c + kv.Value : kv.Value;
        return result;
    }

    /// <summary>Integrated energy in Wh over a set of entries; 0 only when there really is no entry.</summary>
    public static double TotalWh(IEnumerable<EnergyHistoryEntry>? entries)
        => (entries ?? Enumerable.Empty<EnergyHistoryEntry>()).Sum(e => Math.Max(0, e.EnergyWh));

    /// <summary>
    /// Formats the cost of a set of entries. One currency is formatted as a single number; several
    /// currencies stay separated ("... EUR + ... USD") instead of being converted or blended.
    /// </summary>
    public static string FormatCost(IEnumerable<EnergyHistoryEntry>? entries)
    {
        var costs = CostByCurrency(entries);
        if (costs.Count == 0) return "n/a";
        return string.Join(" + ", costs.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Value.ToString("0.0000", CultureInfo.InvariantCulture) + " " + kv.Key));
    }

    /// <summary>
    /// Price description valid for the given entries: the single price when all of them share it,
    /// otherwise the distinct prices listed. Never invents a price where none was recorded.
    /// </summary>
    public static string DescribePrice(IEnumerable<EnergyHistoryEntry>? entries)
    {
        var prices = (entries ?? Enumerable.Empty<EnergyHistoryEntry>())
            .SelectMany(e => e.PriceSegments)
            .Select(s => (s.Currency, s.PricePerKwh))
            .Distinct()
            .OrderBy(p => p.Currency, StringComparer.Ordinal)
            .ThenBy(p => p.PricePerKwh)
            .ToList();
        if (prices.Count == 0) return "n/a";
        if (prices.Count == 1)
            return prices[0].PricePerKwh.ToString("0.0000", CultureInfo.InvariantCulture) + " " + prices[0].Currency + "/kWh";
        return string.Join(" + ", prices.Select(p =>
            p.PricePerKwh.ToString("0.0000", CultureInfo.InvariantCulture) + " " + p.Currency + "/kWh"));
    }

    private static IEnumerable<(string Currency, double Cost)> SegmentCosts(EnergyHistoryEntry entry)
    {
        foreach (var segment in entry.PriceSegments)
        {
            var currency = string.IsNullOrWhiteSpace(segment.Currency) ? "EUR" : segment.Currency;
            yield return (currency, Math.Max(0, segment.Wh) / 1000.0 * Math.Max(0, segment.PricePerKwh));
        }
    }
}
