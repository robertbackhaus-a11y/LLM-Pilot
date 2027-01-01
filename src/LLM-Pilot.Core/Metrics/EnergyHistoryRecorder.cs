using System;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// EC03: turns the live <see cref="EnergyMonitor"/> signal into persisted, restart-surviving aggregates.
/// It adds every integrated step to the day/week/month/year entries of an
/// <see cref="EnergyHistoryDocument"/>, tagging each entry with the price and currency that were in force
/// at that time. Unobserved periods stay absent; nothing is ever filled with zero.
/// </summary>
public sealed class EnergyHistoryRecorder
{
    private readonly EnergyHistoryDocument _document;
    private string _currency;

    public EnergyHistoryRecorder(EnergyHistoryDocument document, string currency)
    {
        _document = document ?? new EnergyHistoryDocument();
        _currency = string.IsNullOrWhiteSpace(currency) ? "EUR" : currency;
    }

    /// <summary>Follow a live currency change for entries recorded from now on.</summary>
    public void UpdateCurrency(string currency)
    {
        if (!string.IsNullOrWhiteSpace(currency)) _currency = currency;
    }

    /// <summary>Current persisted document (exposed for tests and for saving).</summary>
    public EnergyHistoryDocument Document => _document;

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
}
