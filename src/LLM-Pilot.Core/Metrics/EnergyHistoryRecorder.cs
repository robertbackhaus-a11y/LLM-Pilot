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
        // The counter went backwards (session reset): continue from the new value instead of waiting until
        // it exceeds the old one, which would silently drop everything in between.
        if (delta < 0) { _lastWh = v; _last = now; return; }
        if (delta == 0) return;
        var from = _last;
        if (now <= from) { _lastWh = v; return; }
        _lastWh = v;
        Observe(EnergyPeriod.Day, now, from, delta);
        Observe(EnergyPeriod.Week, now, from, delta);
        Observe(EnergyPeriod.Month, now, from, delta);
        Observe(EnergyPeriod.Year, now, from, delta);
        _last = now;
    }

    /// <summary>
    /// Records one integrated GPU step together with what the GPU was doing. A step that crosses local
    /// midnight (and with it possibly a week, month or year) is split, so no period receives foreign energy.
    /// </summary>
    public void RecordStep(EnergyStep step, GpuActivity activity, double pricePerKwh)
        => RecordSplit(step, pricePerKwh, (segment, wh, seconds) => segment.AddGpu(wh, seconds, activity));

    /// <summary>Records one integrated step of the external whole-PC power meter.</summary>
    public void RecordSystemStep(EnergyStep step, double pricePerKwh)
        => RecordSplit(step, pricePerKwh, (segment, wh, _) => segment.SystemWh = (segment.SystemWh ?? 0) + wh);

    private void RecordSplit(EnergyStep step, double pricePerKwh,
        Action<EnergyHistoryEntry.EnergyPriceSegment, double, double> add)
    {
        var total = (step.To - step.From).TotalSeconds;
        if (total <= 0 || step.Wh < 0) return;
        var midnight = EnergyMonitor.StartOfToday(step.To.ToLocalTime());
        if (step.From < midnight && step.To > midnight)
        {
            var before = (midnight - step.From).TotalSeconds;
            RecordPart(step.From, midnight.AddTicks(-1), step.Wh * before / total, before, pricePerKwh, add);
            RecordPart(midnight, step.To, step.Wh * (total - before) / total, total - before, pricePerKwh, add);
        }
        else RecordPart(step.From, step.To, step.Wh, total, pricePerKwh, add);
    }

    private void RecordPart(DateTimeOffset from, DateTimeOffset to, double wh, double seconds, double pricePerKwh,
        Action<EnergyHistoryEntry.EnergyPriceSegment, double, double> add)
    {
        foreach (var period in Enum.GetValues<EnergyPeriod>())
        {
            var segment = new EnergyHistoryEntry.EnergyPriceSegment(pricePerKwh, _currency, 0);
            add(segment, wh, seconds);
            EnergyHistoryStore.Observe(_document, new EnergyHistoryEntry
            {
                Period = period,
                Key = EnergyHistoryStore.KeyFor(period, to),
                Start = from,
                End = to,
                EnergyWh = segment.Wh,
                PricePerKwh = segment.PricePerKwh,
                Currency = _currency,
                Segments = { segment },
            }, to);
        }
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
