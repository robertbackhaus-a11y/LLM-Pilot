using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Reads prices typed with either decimal separator.</summary>
public static class PriceText
{
    /// <summary>
    /// The last separator is the decimal one, so "0,35", "0.35" and "1.234,50" all mean what they look like.
    /// Parsing with thousands separators allowed used to turn "0,35" into 35.
    /// </summary>
    public static bool TryParse(string? text, out double price)
    {
        price = 0;
        var value = (text ?? "").Trim();
        int decimalAt = Math.Max(value.LastIndexOf(','), value.LastIndexOf('.'));
        if (decimalAt >= 0)
        {
            var whole = value[..decimalAt].Replace(",", "").Replace(".", "");
            value = whole + "." + value[(decimalAt + 1)..];
        }
        return double.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out price) && double.IsFinite(price);
    }

    /// <summary>Above this a price per kWh is almost certainly a typing error or the old "0,35" bug.</summary>
    public const double ImplausiblePerKwh = 5;
}

/// <summary>Electricity price with an optional cheaper time window that may cross midnight.</summary>
public sealed record Tariff(double PricePerKwh, bool OffPeakEnabled = false, double OffPeakPricePerKwh = 0,
    TimeSpan OffPeakStart = default, TimeSpan OffPeakEnd = default)
{
    public double PriceAt(DateTimeOffset time)
    {
        if (!OffPeakEnabled || OffPeakStart == OffPeakEnd) return PricePerKwh;
        var clock = time.ToLocalTime().TimeOfDay;
        var inside = OffPeakStart < OffPeakEnd
            ? clock >= OffPeakStart && clock < OffPeakEnd
            : clock >= OffPeakStart || clock < OffPeakEnd;
        return inside ? OffPeakPricePerKwh : PricePerKwh;
    }

    public static bool TryParseTime(string? text, out TimeSpan time)
        => TimeSpan.TryParseExact((text ?? "").Trim(), new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out time)
           && time < TimeSpan.FromDays(1);

    public static Tariff From(Models.AppConfig config)
    {
        var valid = TryParseTime(config.OffPeakStart, out var start) & TryParseTime(config.OffPeakEnd, out var end);
        return new Tariff(config.PowerPricePerKwh, config.OffPeakEnabled && valid, config.OffPeakPricePerKwh, start, end);
    }
}

/// <summary>Cost of the running month, its projection to the month's end, and the budget state.</summary>
public sealed record MonthForecast
{
    /// <summary>True when the figures come from the whole-PC meter, false when they are GPU only.</summary>
    public bool WholePc { get; init; }
    /// <summary>Cost so far in the current month; null without any observation.</summary>
    public double? CostSoFar { get; init; }
    /// <summary>Cost so far per currency; more than one after a change of the currency within the month.</summary>
    public IReadOnlyDictionary<string, double> CostsSoFar { get; init; } = new Dictionary<string, double>();
    public double? WhSoFar { get; init; }
    /// <summary>Projected cost of the whole month; null until a full day has been observed, and in a month with two currencies.</summary>
    public double? ProjectedCost { get; init; }

    /// <summary>
    /// Projects the average cost per elapsed hour to the end of the month. Hours in which the PC was off count
    /// as elapsed, so usual switch-off times are part of the projection.
    /// </summary>
    public static MonthForecast Compute(EnergyHistoryDocument? document, DateTimeOffset now, string currency, bool wholePc)
    {
        var local = now.ToLocalTime();
        var monthStart = new DateTime(local.Year, local.Month, 1);
        var days = EnergyHistoryStore.Select(document, EnergyPeriod.Day)
            .Where(e => !wholePc || e.PriceSegments.Any(s => s.SystemWh is not null)).ToList();
        var current = days.Where(e => e.Start.ToLocalTime().DateTime >= monthStart && e.Start <= now).ToList();
        if (current.Count == 0) return new MonthForecast { WholePc = wholePc };

        double Wh(EnergyHistoryEntry.EnergyPriceSegment s) => wholePc ? s.SystemWh ?? 0 : s.Wh;
        var segments = current.SelectMany(e => e.PriceSegments).ToList();
        var cost = segments.Where(s => s.Currency == currency).Sum(s => Wh(s) / 1000.0 * s.PricePerKwh);

        var costs = segments.Where(s => Wh(s) > 0).GroupBy(s => s.Currency)
            .ToDictionary(g => g.Key, g => g.Sum(s => Wh(s) / 1000.0 * s.PricePerKwh));

        // Observation that began before this month covers the month from its first hour.
        var first = days.Any(e => e.Start.ToLocalTime().DateTime < monthStart)
            ? monthStart
            : current.Min(e => e.Start).ToLocalTime().DateTime;
        var elapsed = (local.DateTime - first).TotalHours;
        var remaining = (monthStart.AddMonths(1) - local.DateTime).TotalHours;
        return new MonthForecast
        {
            WholePc = wholePc,
            CostSoFar = cost,
            CostsSoFar = costs,
            WhSoFar = segments.Sum(Wh),
            ProjectedCost = elapsed >= 24 && costs.Keys.All(c => c == currency) ? cost + cost / elapsed * remaining : null,
        };
    }
}
