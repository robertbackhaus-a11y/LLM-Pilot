using System;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// EC03: turns the live <see cref="EnergyMonitor"/> signal into persisted, restart-surviving aggregates.
/// It accumulates the energy observed since the last call into the day/week/month/year entries of an
/// <see cref="EnergyHistoryDocument"/>, tagging each entry with the price and currency that were in force
/// at that time. Unobserved periods stay absent; nothing is ever filled with zero.
/// </summary>
public sealed class EnergyHistoryRecorder
{
    private readonly EnergyHistoryDocument _document;
    private double _pricePerKwh;
    private string _currency;
    private DateTimeOffset _last;
    private double _lastWh;

    public EnergyHistoryRecorder(EnergyHistoryDocument document, double pricePerKwh, string currency)
    {
        _document = document ?? new EnergyHistoryDocument();
        _pricePerKwh = Math.Max(0, pricePerKwh);
        _currency = string.IsNullOrWhiteSpace(currency) ? "EUR" : currency;
        _last = DateTimeOffset.Now;
    }

    /// <summary>Sets the baseline of the next <see cref="Record"/> call (used by tests and restarts).</summary>
    public void SetBaseline(DateTimeOffset timestamp, double observedWh = 0) { _last = timestamp; _lastWh = Math.Max(0, observedWh); }

    /// <summary>Follow a live price/currency change for entries recorded from now on.</summary>
    public void UpdatePrice(double pricePerKwh, string currency)
    {
        _pricePerKwh = Math.Max(0, pricePerKwh);
        if (!string.IsNullOrWhiteSpace(currency)) _currency = currency;
    }

    /// <summary>Current persisted document (exposed for tests and for saving).</summary>
    public EnergyHistoryDocument Document => _document;

    /// <summary>
    /// Records the energy observed in <c>[<see cref="_last"/>, now]</c> into all four period entries.
    /// <paramref name="sessionWh"/> is the cumulative integrated Wh of the monitor; only the increase since the
    /// previous call is persisted. When it is null or did not grow (no sample / monitoring gap) nothing is
    /// recorded, so a gap never invents energy and nothing is filled with zero.
    /// </summary>
    public void Record(DateTimeOffset now, double? sessionWh)
    {
        if (sessionWh is not double v) { return; }
        var delta = v - _lastWh;
        if (delta <= 0) return;
        var from = _last;
        if (now <= from) { _lastWh = v; return; }
        _lastWh = v;
        Observe(EnergyPeriod.Day, now, from, delta);
        Observe(EnergyPeriod.Week, now, from, delta);
        Observe(EnergyPeriod.Month, now, from, delta);
        Observe(EnergyPeriod.Year, now, from, delta);
        _last = now;
    }

    private void Observe(EnergyPeriod period, DateTimeOffset now, DateTimeOffset from, double wh)
    {
        var entry = new EnergyHistoryEntry
        {
            Period = period,
            Key = EnergyHistoryStore.KeyFor(period, now),
            Start = from,
            End = now,
            EnergyWh = wh,
            PricePerKwh = _pricePerKwh,
            Currency = _currency,
            UpdatedAt = now,
        };
        EnergyHistoryStore.Observe(_document, entry, now);
    }
}
