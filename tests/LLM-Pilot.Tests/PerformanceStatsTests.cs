using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using LLM_Pilot.Core.Metrics;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// IA05 tests: percentile behaviour for small samples, cold/warm separation and the retention limit.
/// </summary>
public class PerformanceStatsTests
{
    private static List<double?> V(params double?[] v) => v.ToList();

    [Fact]
    public void Percentile_SingleSample_ReturnsThatValue_NoZero()
    {
        var s = PerformanceStats.Summarise(V(4.0));
        Assert.Equal(1, s.N);
        Assert.Equal(4.0, s.P50);
        Assert.Equal(4.0, s.P95);
        Assert.Equal(4.0, s.Mean);
        // dispersion of one observation is not defined -> null, never 0
        Assert.Null(s.StdDev);
    }

    [Fact]
    public void Percentile_TwoSamples_InterpolatesAndHasNoSpreadOnlyAtN2()
    {
        var s = PerformanceStats.Summarise(V(1.0, 3.0));
        Assert.Equal(1, s.N == 2 ? 1 : 0);
        Assert.Equal(2.0, s.P50);          // midpoint of the two order statistics
        Assert.Equal(2.9, s.P95!.Value, 10);     // h = (2-1)*0.95 = 0.95 -> 1 + 0.95*(3-1) = 2.9
        Assert.Equal(2.0, s.Mean);
        Assert.NotNull(s.StdDev);          // sample standard deviation (n-1) = sqrt(2)
        Assert.Equal(Math.Sqrt(2.0), s.StdDev!.Value, 10);
    }

    [Fact]
    public void Percentile_TenSamples_LinearInterpolationMethod()
    {
        var values = V(1, 2, 3, 4, 5, 6, 7, 8, 9, 10);
        var s = PerformanceStats.Summarise(values);
        Assert.Equal(10, s.N);
        // p50: h = (10-1)*0.5 = 4.5 -> between 5 and 6
        Assert.Equal(5.5, s.P50!.Value, 10);
        // p95: h = 9*0.95 = 8.55 -> 9 + 0.55*(10-9)
        Assert.Equal(9.55, s.P95!.Value, 10);
        Assert.Equal(5.5, s.Mean!.Value, 10);
        Assert.Equal(1.0, s.Min);
        Assert.Equal(10.0, s.Max);
        // no value outside the observed range is ever produced
        Assert.InRange(s.P95!.Value, s.Min!.Value, s.Max!.Value);
    }

    [Fact]
    public void Percentile_EmptyOrNull_IsNA_NotZero()
    {
        var s = PerformanceStats.Summarise(new List<double?>());
        Assert.Equal(0, s.N);
        Assert.Null(s.P50);
        Assert.Null(s.P95);
        Assert.Null(s.Mean);
        Assert.False(s.HasData);
        Assert.Contains("n/a", PerformanceStats.Describe(s, "s"));
        // null entries are ignored, never counted as 0
        var withNulls = PerformanceStats.Summarise(V(null, 2.0, null));
        Assert.Equal(1, withNulls.N);
        Assert.Equal(2.0, withNulls.P50);
    }

    [Fact]
    public void Classify_ColdWarmUnknown_OnlyFromLoadDuration()
    {
        Assert.Equal(InferencePhase.Cold, PerformanceStats.Classify(1.5));
        Assert.Equal(InferencePhase.Warm, PerformanceStats.Classify(0.0));
        Assert.Equal(InferencePhase.Unknown, PerformanceStats.Classify(null));
    }

    [Fact]
    public void SplitByPhase_NeverMixesColdAndWarm_AndKeepsUnknownApart()
    {
        var samples = new List<InferenceSample>
        {
            new() { Phase = InferencePhase.Cold, TotalSeconds = 10, TokensPerSecond = 1 },
            new() { Phase = InferencePhase.Warm, TotalSeconds = 2, TokensPerSecond = 10 },
            new() { Phase = InferencePhase.Unknown, TotalSeconds = 5, TokensPerSecond = 5 },
        };
        var (cold, warm, unknown) = PerformanceStats.SplitByPhase(samples);
        Assert.Single(cold); Assert.Single(warm); Assert.Single(unknown);

        var (coldTotal, coldTps) = PerformanceStats.ForPhase(cold);
        var (warmTotal, warmTps) = PerformanceStats.ForPhase(warm);
        Assert.Equal(1, coldTotal.N);
        Assert.Equal(10.0, coldTotal.P50);
        Assert.Equal(1, warmTotal.N);
        Assert.Equal(2.0, warmTotal.P50);
        Assert.Equal(10.0, warmTps.P50);
        // the unknown sample contributes to neither phase summary
        Assert.Equal(1, coldTotal.N);
        Assert.Equal(1, warmTps.N);
    }

    [Fact]
    public void Retention_CountLimit_DropsOldest()
    {
        var doc = new InferenceSampleDocument();
        var t0 = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (int i = 0; i < 10; i++)
            InferenceSampleStore.Append(doc, new InferenceSample { Timestamp = t0.AddMinutes(i), Model = "m", TotalSeconds = i }, maxSamples: 5);
        Assert.Equal(5, doc.Samples.Count);
        // the five newest survive, order stays ascending by timestamp
        Assert.Equal(new[] { 5.0, 6.0, 7.0, 8.0, 9.0 }, doc.Samples.Select(s => s.TotalSeconds!.Value));
        Assert.True(doc.Samples.Select(s => s.Timestamp).SequenceEqual(doc.Samples.Select(s => s.Timestamp).OrderBy(t => t)));
    }

    [Fact]
    public void Retention_AgeLimit_DropsExpiredSamplesOnly()
    {
        var doc = new InferenceSampleDocument();
        var now = new DateTimeOffset(2024, 6, 30, 12, 0, 0, TimeSpan.Zero);
        InferenceSampleStore.Append(doc, new InferenceSample { Timestamp = now.AddDays(-45), TotalSeconds = 1 });
        InferenceSampleStore.Append(doc, new InferenceSample { Timestamp = now.AddDays(-10), TotalSeconds = 2 });
        InferenceSampleStore.Append(doc, new InferenceSample { Timestamp = now, TotalSeconds = 3 });
        int removed = InferenceSampleStore.Prune(doc, now, maxAgeDays: 30, maxSamples: 100);
        Assert.Equal(1, removed);
        Assert.Equal(new double[] { 2, 3 }, doc.Samples.Select(s => s.TotalSeconds!.Value));
        // maxAgeDays = 0 disables the age limit
        var doc2 = new InferenceSampleDocument();
        InferenceSampleStore.Append(doc2, new InferenceSample { Timestamp = now.AddDays(-400) });
        Assert.Equal(0, InferenceSampleStore.Prune(doc2, now, maxAgeDays: 0, maxSamples: 0));
        Assert.Single(doc2.Samples);
    }

    [Fact]
    public void Store_RoundTrip_MissingValuesStayNull()
    {
        string path = Path.Combine(Path.GetTempPath(), "llmpilot-ia05-" + Guid.NewGuid().ToString("N"), "inference-samples.json");
        try
        {
            var doc = new InferenceSampleDocument();
            InferenceSampleStore.Append(doc, new InferenceSample { Model = "m", Timestamp = DateTimeOffset.Now, TotalSeconds = null, LoadSeconds = null, TtftSeconds = null, Phase = InferencePhase.Unknown });
            InferenceSampleStore.Save(doc, path);
            Assert.True(File.Exists(path));
            Assert.False(File.Exists(path + ".tmp")); // atomic write leaves no tmp file behind

            var loaded = InferenceSampleStore.Load(path);
            var s = Assert.Single(loaded.Samples);
            Assert.Null(s.TotalSeconds);
            Assert.Null(s.LoadSeconds);
            Assert.Null(s.TtftSeconds);
            Assert.Equal(InferencePhase.Unknown, s.Phase);
            Assert.Equal(PerformanceStats.Classify(s.LoadSeconds), s.Phase);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(path)!, true); } catch { }
        }
    }

    [Fact]
    public void Store_CorruptFile_IsPreservedNotDestroyed()
    {
        string dir = Path.Combine(Path.GetTempPath(), "llmpilot-ia05-bad-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "inference-samples.json");
        File.WriteAllText(path, "{ this is not json");
        try
        {
            var doc = InferenceSampleStore.Load(path);
            Assert.Empty(doc.Samples);           // degrades to n/a, never throws
            Assert.True(File.Exists(path + ".defekt")); // user data is kept as evidence
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Store_MissingFile_LoadsEmpty()
    {
        string path = Path.Combine(Path.GetTempPath(), "llmpilot-ia05-none-" + Guid.NewGuid().ToString("N"), "inference-samples.json");
        var doc = InferenceSampleStore.Load(path);
        Assert.Empty(doc.Samples);
        Assert.Equal(0, PerformanceStats.Summarise(doc.Samples.Select(s => s.TotalSeconds)).N);
    }

    [Fact]
    public void ToSample_PhaseFollowsReportedLoadDuration()
    {
        var cold = InferenceSampleStore.ToSample(new InferenceResult { Model = "m", TotalDurationNs = 10_000_000_000, LoadDurationNs = 2_000_000_000, EvalCount = 100, EvalDurationNs = 10_000_000_000 });
        var warm = InferenceSampleStore.ToSample(new InferenceResult { Model = "m", TotalDurationNs = 10_000_000_000, LoadDurationNs = 0, EvalCount = 100, EvalDurationNs = 10_000_000_000 });
        Assert.Equal(InferencePhase.Cold, cold.Phase);
        Assert.Equal(InferencePhase.Warm, warm.Phase);
        Assert.Equal(2.0, cold.LoadSeconds);
        Assert.Equal(10.0, cold.TotalSeconds);
        Assert.Equal(10.0, cold.TokensPerSecond);
    }
}
