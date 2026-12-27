using System;
using System.Linq;

namespace LLM_Pilot.Core.Metrics;

/// <summary>One integrated step between two consecutive power samples.</summary>
public readonly record struct EnergyStep(DateTimeOffset From, DateTimeOffset To, double Wh);

/// <summary>
/// Energy accounting derived exclusively from sampled power telemetry (GPU board power from NVML, or the
/// reading of an external power meter). It never invents a value while the source is silent.
/// Every new sample is integrated once, when it arrives, into running totals. The totals therefore do not
/// depend on how long the bounded <see cref="HistoryBuffer"/> keeps its samples: Wh = sum(W * dt) / 3600,
/// skipping gaps.
/// </summary>
public sealed class EnergyMonitor
{
    private readonly HistoryBuffer _power;
    private readonly object _gate = new();
    private double _pricePerKwh;
    private MetricSample? _last;
    private double? _sinceStartWh;
    private double? _sessionWh;
    private double? _todayWh;
    private DateTime _today;

    public EnergyMonitor(HistoryBuffer powerBuffer, double pricePerKwh, string currency = "EUR")
    {
        _power = powerBuffer;
        _pricePerKwh = Math.Max(0, pricePerKwh);
        _currency = string.IsNullOrWhiteSpace(currency) ? "EUR" : currency;
        _power.Added += OnSample;
    }

    /// <summary>Raised for every integrated step, on the sampling thread. Gaps raise nothing.</summary>
    public event Action<EnergyStep>? Integrated;

    /// <summary>
    /// Configured sampling interval. A slow background interval (up to 120 s) must not be mistaken for a
    /// monitoring gap, so the accepted gap grows with it.
    /// </summary>
    public double SamplingIntervalSeconds { get; set; } = 1;

    private double AcceptedGapSeconds => Math.Max(MaxGapToleranceSeconds, SamplingIntervalSeconds * 1.5);

    private void OnSample(MetricSample sample)
    {
        EnergyStep step;
        lock (_gate)
        {
            _sinceStartWh ??= 0;
            _sessionWh ??= 0;
            var day = sample.Timestamp.ToLocalTime().Date;
            if (_todayWh is null || day != _today) { _today = day; _todayWh = 0; }

            var last = _last;
            _last = sample;
            if (last is not MetricSample previous) return;
            var dt = (sample.Timestamp - previous.Timestamp).TotalSeconds;
            if (dt <= 0 || dt > AcceptedGapSeconds) return;

            var wh = sample.Value * dt / 3600.0;
            _sinceStartWh += wh;
            _sessionWh += wh;
            // Only the part after local midnight belongs to the new day.
            var midnight = StartOfToday(sample.Timestamp.ToLocalTime());
            _todayWh += previous.Timestamp >= midnight ? wh : wh * (sample.Timestamp - midnight).TotalSeconds / dt;
            step = new EnergyStep(previous.Timestamp, sample.Timestamp, wh);
        }
        Integrated?.Invoke(step);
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

    /// <summary>Instantaneous power in watts, null while the source reports nothing.</summary>
    public double? CurrentWatts
    {
        get
        {
            var samples = _power.Window(TimeSpan.FromSeconds(Math.Max(120, AcceptedGapSeconds)));
            return samples.Count == 0 ? null : samples[^1].Value;
        }
    }

    /// <summary>
    /// Energy between two points in time, for one request. Steps are clipped to the window; after the newest
    /// sample its value is held, but only for one sampling step. Null ("n/a") when fewer than two samples lie
    /// inside the window or the window is no longer covered: such a short request was not really measured.
    /// </summary>
    public double? EnergyBetween(DateTimeOffset start, DateTimeOffset end)
    {
        if (end <= start) return null;
        var samples = _power.Snapshot();
        int inside = 0;
        double wattSeconds = 0;
        double covered = 0;
        for (int i = 0; i < samples.Count; i++)
        {
            if (samples[i].Timestamp >= start && samples[i].Timestamp <= end) inside++;
            if (i == 0) continue;
            var from = samples[i - 1].Timestamp;
            var to = samples[i].Timestamp;
            var dt = (to - from).TotalSeconds;
            if (dt <= 0 || dt > AcceptedGapSeconds) continue;
            var clippedFrom = from > start ? from : start;
            var clippedTo = to < end ? to : end;
            var part = (clippedTo - clippedFrom).TotalSeconds;
            if (part <= 0) continue;
            wattSeconds += samples[i].Value * part;
            covered += part;
        }
        if (inside < 2) return null;
        var tail = (end - samples[^1].Timestamp).TotalSeconds;
        if (tail > 0)
        {
            var step = (samples[^1].Timestamp - samples[^2].Timestamp).TotalSeconds;
            var held = Math.Min(tail, Math.Max(step, 0) * 1.5);
            wattSeconds += samples[^1].Value * held;
            covered += held;
        }
        // A window that is mostly unobserved must not be reported as if it had been measured.
        if (covered < (end - start).TotalSeconds * 0.9) return null;
        return wattSeconds / 3600.0;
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

    /// <summary>Energy since the last <see cref="ResetSession"/>; null before the first sample.</summary>
    public double? SessionWh { get { lock (_gate) return _sessionWh; } }

    /// <summary>Energy since the application started; null before the first sample.</summary>
    public double? SinceStartWh { get { lock (_gate) return _sinceStartWh; } }

    public double? AverageWatts(TimeSpan window)
    {
        var samples = _power.Window(window);
        return samples.Count == 0 ? null : samples.Average(s => s.Value);
    }

    public double? MaxWatts(TimeSpan window) => _power.Max(window);

    public void ResetSession() { lock (_gate) _sessionWh = null; }

    /// <summary>
    /// Energy observed by this process since local midnight. Values of an earlier run of the same day are in
    /// the persisted history, not here.
    /// </summary>
    public double? TodayWh
    {
        get
        {
            lock (_gate) return _todayWh is double wh && _today == DateTime.Now.Date ? wh : null;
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
        return Formatting.Format.Number(t / (v / 1000.0), "0.0") + " tokens/kWh";
    }

    /// <summary>Average energy per self-triggered inference; null when nothing to average.</summary>
    public string FormatWhPerInference(long? requests, double? wh)
    {
        if (requests is not long n || n <= 0 || wh is not double v) return "n/a";
        return Formatting.Format.Number(v / n, "0.000") + " Wh/request";
    }

    public static string FormatEnergy(double? wh) => wh is double v
        ? v < 1000 ? Formatting.Format.Number(v, "0.000") + " Wh" : Formatting.Format.Number(v / 1000, "0.0000") + " kWh"
        : "n/a";

    public string FormatCost(double? wh)
    {
        if (wh is not double v) return "n/a";
        return Formatting.Format.Number(v / 1000.0 * _pricePerKwh, "0.0000") + " " + Currency;
    }
}
