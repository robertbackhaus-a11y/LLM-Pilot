using System;
using System.Collections.Generic;
using System.Linq;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// IA05: one distribution summary. Every summary carries its own sample size <see cref="N"/>; an empty
/// distribution has N = 0 and null values - it is never reported as 0, because "no data" and "zero" are
/// different statements.
/// </summary>
public sealed class PerformanceSummary
{
    /// <summary>Number of samples that contributed to this summary (missing values are excluded, not zeroed).</summary>
    public int N { get; init; }

    /// <summary>Arithmetic mean; null when N = 0.</summary>
    public double? Mean { get; init; }

    /// <summary>Median (p50); null when N = 0.</summary>
    public double? P50 { get; init; }

    /// <summary>95th percentile; null when N = 0.</summary>
    public double? P95 { get; init; }

    /// <summary>Smallest observed value; null when N = 0.</summary>
    public double? Min { get; init; }

    /// <summary>Largest observed value; null when N = 0.</summary>
    public double? Max { get; init; }

    /// <summary>
    /// Spread of the distribution: standard deviation of the sample (n-1 denominator) when N &gt;= 2, otherwise
    /// null. A mean is never shown without this value.
    /// </summary>
    public double? StdDev { get; init; }

    /// <summary>True when there is at least one sample, i.e. when the values are meaningful.</summary>
    public bool HasData => N > 0;

    public static PerformanceSummary Empty { get; } = new() { N = 0 };
}

/// <summary>
/// IA05: percentile and dispersion statistics over request samples.
///
/// Interpolation method (documented, used for p50 and p95): the values are sorted ascending and the
/// percentile is taken with linear interpolation between the two neighbouring order statistics - the
/// "inclusive"/linear-interpolation method (equivalent to numpy's default and to R's type 7):
///   h = (n - 1) * q,  value = x[floor(h)] + (h - floor(h)) * (x[floor(h)+1] - x[floor(h)])
/// Consequences that are intentional and documented: for n = 1 every percentile equals that single value,
/// and no value outside the observed range is ever produced (no extrapolation).
///
/// Cold and warm samples are kept in separate summaries. A sample whose load duration is missing is
/// <see cref="InferencePhase.Unknown"/> and belongs to neither - it is never counted as warm.
/// </summary>
public static class PerformanceStats
{
    /// <summary>
    /// Load duration from which a request counts as cold. Ollama reports a few milliseconds of scheduling time
    /// even when the model is already resident, so "greater than 0" would call every request cold.
    /// </summary>
    public const double ColdLoadSeconds = 0.5;

    /// <summary>
    /// Classifies a request by model residency using only the reported load duration: at least
    /// <see cref="ColdLoadSeconds"/> means the request paid a load (cold), less means the model was already
    /// resident (warm), and a missing value (null) is Unknown. Nothing is inferred from the total duration.
    /// </summary>
    public static InferencePhase Classify(double? loadSeconds) => loadSeconds switch
    {
        null => InferencePhase.Unknown,
        >= ColdLoadSeconds => InferencePhase.Cold,
        _ => InferencePhase.Warm,
    };

    /// <summary>Percentile of an unsorted value list using the documented linear-interpolation method.</summary>
    /// <param name="values">Values to summarise; null or empty entries are ignored, never treated as 0.</param>
    /// <param name="quantile">q in [0,1].</param>
    /// <returns>The percentile, or null when there is no value at all.</returns>
    public static double? Percentile(IEnumerable<double?> values, double quantile)
    {
        if (values is null) return null;
        var sorted = values.Where(v => v is double d).Select(v => v!.Value).OrderBy(v => v).ToList();
        if (sorted.Count == 0) return null;
        if (quantile <= 0) return sorted[0];
        if (quantile >= 1) return sorted[^1];
        double h = (sorted.Count - 1) * quantile;
        int lo = (int)Math.Floor(h);
        int hi = Math.Min(lo + 1, sorted.Count - 1);
        double frac = h - lo;
        return frac == 0 ? sorted[lo] : sorted[lo] + frac * (sorted[hi] - sorted[lo]);
    }

    /// <summary>
    /// Full summary (mean, p50, p95, min, max, sample standard deviation) over the non-null values.
    /// StdDev is null for N &lt; 2 because a dispersion of one observation is not defined, not zero.
    /// </summary>
    public static PerformanceSummary Summarise(IEnumerable<double?> values)
    {
        var list = values?.Where(v => v is double d).Select(v => v!.Value).ToList() ?? new List<double>();
        int n = list.Count;
        if (n == 0) return PerformanceSummary.Empty;
        double sum = list.Sum();
        double mean = sum / n;
        double? sd = null;
        if (n >= 2)
        {
            double sq = list.Sum(v => (v - mean) * (v - mean));
            sd = Math.Sqrt(sq / (n - 1));
        }
        return new PerformanceSummary
        {
            N = n,
            Mean = mean,
            P50 = Percentile(list.Select(v => (double?)v).ToList(), 0.50),
            P95 = Percentile(list.Select(v => (double?)v).ToList(), 0.95),
            Min = list.Min(),
            Max = list.Max(),
            StdDev = sd,
        };
    }

    /// <summary>
    /// v0.8.0: normalises the backend identifier of a sample for grouping: an empty/whitespace identifier is
    /// "n/a" (backend not reported), never an empty key that would silently merge with a real backend.
    /// </summary>
    public static string BackendKey(string? backendId)
        => string.IsNullOrWhiteSpace(backendId) ? "n/a" : backendId.Trim();

    /// <summary>
    /// v0.8.0: groups samples by their backend identifier so that values from different backends are never
    /// merged into one sample/population. Order of first appearance is preserved.
    /// </summary>
    public static IEnumerable<IGrouping<string, InferenceSample>> ByBackend(IEnumerable<InferenceSample> samples)
        => (samples ?? Enumerable.Empty<InferenceSample>())
            .Where(s => s is not null)
            .GroupBy(s => BackendKey(s.BackendId));

    /// <summary>
    /// v0.8.0: cold/warm duration and tokens/s summaries computed per backend, i.e. one summary set per
    /// backend instead of one merged population. A backend without data yields N = 0 summaries, never 0 values.
    /// </summary>
    public static Dictionary<string, (PerformanceSummary TotalSeconds, PerformanceSummary TokensPerSecond)>
        ForPhasePerBackend(IEnumerable<InferenceSample> samples)
    {
        var result = new Dictionary<string, (PerformanceSummary, PerformanceSummary)>();
        foreach (var group in ByBackend(samples))
        {
            var (cold, warm, _) = SplitByPhase(group);
            result[group.Key] = (ForPhase(cold).TotalSeconds, ForPhase(warm).TokensPerSecond);
        }
        return result;
    }

    /// <summary>Splits samples into cold, warm and unknown-phase lists (order preserved).</summary>
    public static (List<InferenceSample> Cold, List<InferenceSample> Warm, List<InferenceSample> Unknown) SplitByPhase(IEnumerable<InferenceSample> samples)
    {
        var cold = new List<InferenceSample>();
        var warm = new List<InferenceSample>();
        var unknown = new List<InferenceSample>();
        foreach (var s in samples ?? Enumerable.Empty<InferenceSample>())
        {
            if (s is null) continue;
            switch (s.Phase)
            {
                case InferencePhase.Cold: cold.Add(s); break;
                case InferencePhase.Warm: warm.Add(s); break;
                default: unknown.Add(s); break;
            }
        }
        return (cold, warm, unknown);
    }

    /// <summary>
    /// Request-duration (total seconds) and generation tokens/s summaries for one phase only. Cold and warm are
    /// never merged into a single number.
    /// </summary>
    public static (PerformanceSummary TotalSeconds, PerformanceSummary TokensPerSecond) ForPhase(IEnumerable<InferenceSample> samples)
    {
        var list = (samples ?? Enumerable.Empty<InferenceSample>()).Where(s => s is not null).ToList();
        return (Summarise(list.Select(s => s.TotalSeconds)), Summarise(list.Select(s => s.TokensPerSecond)));
    }

    /// <summary>One-line, human readable description of a summary; "n/a" whenever there is no data.</summary>
    public static string Describe(PerformanceSummary s, string unit)
    {
        if (s is null || s.N == 0) return $"n/a (n=0)";
        string F(double? v) => v is double d ? d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "n/a";
        return $"n={s.N} · p50 {F(s.P50)} {unit} · p95 {F(s.P95)} {unit} · avg {F(s.Mean)} {unit} · σ {F(s.StdDev)} {unit} · min {F(s.Min)} / max {F(s.Max)} {unit}";
    }
}
