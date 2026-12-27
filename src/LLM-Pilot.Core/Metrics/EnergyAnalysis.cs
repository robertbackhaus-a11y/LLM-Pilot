using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// One point of the EC06 period chart: an observed period with its integrated energy and its cost, or a
/// <see cref="IsGap"/> marker for a period that was never observed. Gap markers are never zero and never
/// interpolated - they exist only so that a hole in the history is visible in the chart instead of being
/// silently connected.
/// </summary>
public readonly record struct EnergyPeriodPoint
{
    /// <summary>Period key of the point ("2025-06-01", "2025-W22", "2025-06", "2025").</summary>
    public string Key { get; init; }

    /// <summary>Start of the period window in local time; the chart's x position.</summary>
    public DateTimeOffset Start { get; init; }

    /// <summary>End of the period window in local time.</summary>
    public DateTimeOffset End { get; init; }

    /// <summary>Integrated energy of the period in Wh; <see cref="NaN"/> for a gap marker.</summary>
    public double EnergyWh { get; init; }

    /// <summary>
    /// Cost of the period in the entry's currency; <see cref="NaN"/> for a gap marker and for a period with
    /// several currencies, see <see cref="Costs"/>.
    /// </summary>
    public double Cost { get; init; }

    /// <summary>Currency of <see cref="Cost"/>; empty for a gap marker.</summary>
    public string Currency { get; init; }

    /// <summary>Cost per currency; amounts of different currencies are never added up.</summary>
    public IReadOnlyDictionary<string, double>? Costs { get; init; }

    /// <summary>Price per kWh that was in force for this period; <see cref="NaN"/> for a gap marker.</summary>
    public double PricePerKwh { get; init; }

    /// <summary>True when this point marks a period that was never observed (history hole).</summary>
    public bool IsGap { get; init; }

    /// <summary>Number of missing periods between this point and the previous one (0 for observed periods).</summary>
    public int MissingBefore { get; init; }

    public static EnergyPeriodPoint Gap(string key, DateTimeOffset start, DateTimeOffset end, int missingBefore)
        => new()
        {
            Key = key,
            Start = start,
            End = end,
            EnergyWh = double.NaN,
            Cost = double.NaN,
            Currency = string.Empty,
            PricePerKwh = double.NaN,
            IsGap = true,
            MissingBefore = missingBefore,
        };

    public static EnergyPeriodPoint Observed(EnergyHistoryEntry entry)
    {
        var costs = EnergyCostAggregator.CostByCurrency(entry);
        var currency = costs.Count == 1 ? costs.Keys.First() : string.Join("+", costs.Keys.OrderBy(k => k, StringComparer.Ordinal));
        var cost = costs.Count == 1 ? costs.Values.First() : double.NaN;
        var prices = entry.PriceSegments.Select(s => Math.Max(0, s.PricePerKwh)).ToList();
        var price = prices.Count == 0 ? double.NaN : prices.Count == 1 ? prices[0] : double.NaN;
        return new EnergyPeriodPoint
        {
            Key = entry.Key,
            Start = entry.Start,
            End = entry.End,
            EnergyWh = Math.Max(0, entry.EnergyWh),
            Cost = cost,
            Costs = costs,
            Currency = currency,
            PricePerKwh = price,
            IsGap = false,
            MissingBefore = 0,
        };
    }
}

/// <summary>
/// EC06: pure aggregation of the persisted energy history (EC03 store) into the day / week / month series
/// that the charts show. It only re-reads and labels entries that really exist; it never fills a missing
/// period with zero and never interpolates. A hole in the history becomes a
/// <see cref="EnergyPeriodPoint.IsGap"/> marker so that the chart can break the line there.
/// </summary>
public static class EnergyAnalysis
{
    /// <summary>Default number of periods shown by a chart; older periods fall out of the window.</summary>
    public const int DefaultWindow = 30;

    /// <summary>
    /// Series of the given period, oldest first: one point per persisted entry plus one gap marker per run of
    /// unobserved periods between two entries. A leading run of unobserved periods (before the first entry)
    /// is not reported - there is no evidence for how far back the history reaches.
    /// </summary>
    public static IReadOnlyList<EnergyPeriodPoint> Series(
        EnergyHistoryDocument? document, EnergyPeriod period, int window = DefaultWindow, DateTimeOffset? now = null)
    {
        var entries = EnergyHistoryStore.Select(document, period);
        if (entries.Count == 0) return Array.Empty<EnergyPeriodPoint>();
        if (window <= 0) window = DefaultWindow;
        if (entries.Count > window) entries = entries.Skip(entries.Count - window).ToList();

        var points = new List<EnergyPeriodPoint>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (i > 0)
            {
                int missing = MissingBetween(entries[i - 1], entry, period);
                if (missing > 0)
                {
                    var firstMissing = Step(entries[i - 1], period, 1);
                    points.Add(EnergyPeriodPoint.Gap(firstMissing.Key, firstMissing.Start, firstMissing.End, missing));
                }
            }
            points.Add(EnergyPeriodPoint.Observed(entry));
        }
        return points;
    }

    /// <summary>Values of a series for the chart's value axis; gaps are <see cref="double.NaN"/> and ignored.</summary>
    public static IReadOnlyList<double> Values(IReadOnlyList<EnergyPeriodPoint> points)
        => (points ?? Array.Empty<EnergyPeriodPoint>()).Select(p => p.EnergyWh).ToList();

    /// <summary>Energy in Wh of the observed points of a series (gaps contribute nothing, not zero).</summary>
    public static double TotalWh(IReadOnlyList<EnergyPeriodPoint>? points)
        => (points ?? Array.Empty<EnergyPeriodPoint>()).Where(p => !p.IsGap).Sum(p => Math.Max(0, p.EnergyWh));

    /// <summary>Cost per currency over the observed points; an empty dictionary means "no basis" -> n/a.</summary>
    public static Dictionary<string, double> CostByCurrency(IReadOnlyList<EnergyPeriodPoint>? points)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var p in points ?? Array.Empty<EnergyPeriodPoint>())
        {
            if (!p.IsGap && p.Costs is not null)
            {
                foreach (var (currency, cost) in p.Costs)
                    result[currency] = result.TryGetValue(currency, out var known) ? known + cost : cost;
                continue;
            }
            if (p.IsGap || p.Currency.Length == 0 || double.IsNaN(p.Cost)) continue;
            result[p.Currency] = result.TryGetValue(p.Currency, out var c) ? c + p.Cost : p.Cost;
        }
        return result;
    }

    /// <summary>Number of gap markers in a series, i.e. how many history holes the chart shows.</summary>
    public static int GapCount(IReadOnlyList<EnergyPeriodPoint>? points)
        => (points ?? Array.Empty<EnergyPeriodPoint>()).Count(p => p.IsGap);

    /// <summary>Number of periods that are missing between two consecutive observed entries (0 when adjacent).</summary>
    private static int MissingBetween(EnergyHistoryEntry previous, EnergyHistoryEntry next, EnergyPeriod period)
    {
        var step = Step(previous, period, 1);
        int count = 0;
        while (count < 10_000 && !string.Equals(step.Key, next.Key, StringComparison.Ordinal))
        {
            count++;
            step = Step(step, period, 1);
        }
        return count;
    }

    /// <summary>
    /// Key and window of the period that follows <paramref name="point"/> by <paramref name="offset"/> steps.
    /// Derived from the period key itself, so week numbering and month lengths stay consistent with the
    /// keys the store writes.
    /// </summary>
    public static EnergyPeriodPoint Step(EnergyPeriodPoint point, EnergyPeriod period, int offset = 1)
    {
        if (period == EnergyPeriod.Day)
        {
            var d = point.Start.ToLocalTime().Date.AddDays(offset);
            return new EnergyPeriodPoint { Key = EnergyHistoryStore.KeyFor(EnergyPeriod.Day, d), Start = d, End = d.AddDays(1).AddTicks(-1) };
        }
        if (period == EnergyPeriod.Month)
        {
            var first = new DateTimeOffset(point.Start.ToLocalTime().Year, point.Start.ToLocalTime().Month, 1,
                0, 0, 0, point.Start.Offset);
            var m = first.AddMonths(offset);
            return new EnergyPeriodPoint
            {
                Key = EnergyHistoryStore.KeyFor(EnergyPeriod.Month, m),
                Start = m,
                End = m.AddMonths(1).AddTicks(-1),
            };
        }
        if (period == EnergyPeriod.Week)
        {
            var monday = StartOfWeek(point.Start.ToLocalTime().Date);
            var target = monday.AddDays(7L * offset);
            var key = EnergyHistoryStore.WeekKey(target);
            return new EnergyPeriodPoint { Key = key, Start = target, End = target.AddDays(7).AddTicks(-1) };
        }
        // Year: fall back to the calendar year of the shifted timestamp.
        var year = point.Start.ToLocalTime().Year + offset;
        return new EnergyPeriodPoint
        {
            Key = year.ToString("0000", CultureInfo.InvariantCulture),
            Start = new DateTimeOffset(year, 1, 1, 0, 0, 0, point.Start.Offset),
            End = new DateTimeOffset(year, 12, 31, 23, 59, 59, point.Start.Offset),
        };
    }

    /// <summary>Step overload for a persisted entry.</summary>
    public static EnergyPeriodPoint Step(EnergyHistoryEntry entry, EnergyPeriod period, int offset = 1)
        => Step(new EnergyPeriodPoint { Key = entry.Key, Start = entry.Start, End = entry.End }, period, offset);

    /// <summary>Local Monday of the week containing <paramref name="localDate"/> (ISO-8601 week).</summary>
    public static DateTime StartOfWeek(DateTime localDate)
    {
        int diff = (7 + (localDate.DayOfWeek - DayOfWeek.Monday)) % 7;
        return localDate.AddDays(-diff);
    }

    /// <summary>ISO-8601 week number of a local date.</summary>
    public static int ISOWeek(DateTime localDate) => System.Globalization.ISOWeek.GetWeekOfYear(localDate.Date);
}
