using System;
using System.Linq;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// Energy accounting derived exclusively from the GPU power telemetry (NVML). It reports the GPU
/// board power only - NOT the whole system - and never invents a value while NVML is silent.
/// Integration is a left-sum over the sampled power buffer: Wh = sum(W * dt) / 3600, skipping gaps.
/// </summary>
public sealed class EnergyMonitor
{
    private readonly HistoryBuffer _power;
    private readonly DateTimeOffset _startedAt = DateTimeOffset.Now;
    private DateTimeOffset _sessionStart = DateTimeOffset.Now;
    private double _pricePerKwh;

    public EnergyMonitor(HistoryBuffer powerBuffer, double pricePerKwh, string currency = "EUR")
    {
        _power = powerBuffer;
        _pricePerKwh = pricePerKwh;
        Currency = currency;
    }

    public double PricePerKwh
    {
        get => _pricePerKwh;
        set => _pricePerKwh = Math.Max(0, value);
    }

    private string _currency;

    /// <summary>Currency label used by <see cref="FormatCost"/>; updated live from settings.</summary>
    public string Currency
    {
        get => _currency;
        set => _currency = string.IsNullOrWhiteSpace(value) ? _currency : value;
    }

    /// <summary>Instantaneous GPU power in watts, null while NVML reports nothing.</summary>
    public double? CurrentWatts
    {
        get
        {
            var samples = _power.Window(TimeSpan.FromSeconds(120));
            return samples.Count == 0 ? null : samples[^1].Value;
        }
    }

    /// <summary>Cumulative energy in Wh since <paramref name="since"/>; null when there is no sample.</summary>
    public double? EnergyWh(TimeSpan since)
    {
        var samples = _power.Window(since);
        if (samples.Count == 0) return null;
        // IntegrateWh already returns Wh (watt-seconds / 3600); dividing again collapsed every
        // figure by 3600x, which is why cost always rounded to 0.0000.
        return IntegrateWh(samples);
    }

    /// <summary>
    /// Nominal maximum sample gap (seconds) that is still integrated. The configured sampling
    /// interval is clamped to 60 s (<c>ConfigStore.Sanitize</c>), so this is the boundary value.
    /// </summary>
    public const double MaxGapSeconds = 60;

    /// <summary>
    /// Tolerance for the gap rule: the Windows timer overshoots its interval, so a nominal 60 s
    /// poll arrives as 60.0x s and would otherwise be rejected on every sample, leaving the
    /// integrated energy permanently at 0. Gaps up to 1.5 x <see cref="MaxGapSeconds"/> (90 s)
    /// are still integrated; anything longer is a real monitoring gap and is skipped.
    /// </summary>
    public const double MaxGapToleranceSeconds = MaxGapSeconds * 1.5;

    /// <summary>
    /// Left-sum integration of a power series: Wh = sum(W * dt) / 3600. Samples whose gap to the
    /// previous one is non-positive or longer than <see cref="MaxGapToleranceSeconds"/> are skipped,
    /// so a monitoring gap never invents energy. Pure function, used by the unit tests.
    /// </summary>
    public static double IntegrateWh(System.Collections.Generic.IReadOnlyList<MetricSample> samples)
    {
        if (samples.Count < 2) return 0;
        double wattSeconds = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            var dt = (samples[i].Timestamp - samples[i - 1].Timestamp).TotalSeconds;
            if (dt <= 0 || dt > MaxGapToleranceSeconds) continue;
            wattSeconds += samples[i].Value * dt;
        }
        return wattSeconds / 3600.0;
    }

    /// <summary>Local midnight of <paramref name="now"/> (start of the current day).</summary>
    public static DateTimeOffset StartOfToday(DateTimeOffset now)
        => new DateTimeOffset(new System.DateTime(now.Year, now.Month, now.Day, 0, 0, 0, System.DateTimeKind.Unspecified), now.Offset);

    public double? SessionWh => EnergyWh(DateTimeOffset.Now - _sessionStart);
    public double? SinceStartWh => EnergyWh(DateTimeOffset.Now - _startedAt);

    public double? AverageWatts(TimeSpan window)
    {
        var samples = _power.Window(window);
        return samples.Count == 0 ? null : samples.Average(s => s.Value);
    }

    public double? MaxWatts(TimeSpan window) => _power.Max(window);

    public void ResetSession() => _sessionStart = DateTimeOffset.Now;

    /// <summary>Energy consumed since local midnight (F07 "Energieverbrauch pro Tag"), GPU only.</summary>
    public double? TodayWh
    {
        get
        {
            var now = DateTimeOffset.Now;
            return EnergyWh(now - StartOfToday(now));
        }
    }

    /// <summary>
    /// Tokens per kWh over the current session. Returns null when no energy was integrated or no
    /// self-triggered request was recorded - it is never defaulted to zero or to an estimate.
    /// </summary>
    public string FormatTokensPerKwh(long? tokens)
    {
        if (tokens is not long t || t <= 0) return "n/a";
        var wh = SessionWh;
        if (wh is not double v || v <= 0) return "n/a";
        return (t / (v / 1000.0)).ToString("0.0") + " tokens/kWh";
    }

    /// <summary>Average energy per self-triggered inference; null when nothing to average.</summary>
    public string FormatWhPerInference(long? requests, double? wh)
    {
        if (requests is not long n || n <= 0 || wh is not double v) return "n/a";
        return (v / n).ToString("0.000") + " Wh/request";
    }

    public static string FormatEnergy(double? wh) => wh is double v
        ? v < 1000 ? v.ToString("0.000") + " Wh" : (v / 1000).ToString("0.0000") + " kWh"
        : "n/a";

    public string FormatCost(double? wh)
    {
        if (wh is not double v) return "n/a";
        return (v / 1000.0 * _pricePerKwh).ToString("0.0000") + " " + Currency;
    }
}
