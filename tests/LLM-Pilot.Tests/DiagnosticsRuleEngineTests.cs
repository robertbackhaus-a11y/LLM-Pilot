using System;
using System.Collections.Generic;
using System.Linq;
using LLM_Pilot.Core.Diagnostics;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Models;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// Synthetic time-series tests for the pure diagnostic rule engine. They pin the data-quality rules:
/// missing values are never 0, a sample count below the minimum yields "N" (not "unauffällig"),
/// gaps are never interpolated and every rule yields exactly one finding.
/// </summary>
public class DiagnosticsRuleEngineTests
{
    // The engine windows series relative to the current time, so synthetic samples must be recent.
    private static readonly DateTimeOffset T0 = DateTimeOffset.Now.AddSeconds(-59);

    private static MetricsHistory History(params (double Value, int SecondOffset)[] samples)
    {
        var h = new MetricsHistory();
        foreach (var (value, offset) in samples)
            h.Buffer(MetricSeriesId.GpuUtilization).Add(value, T0.AddSeconds(offset));
        return h;
    }

    private static DiagnosticThresholds Thresholds(int minSamples = 30) =>
        new DiagnosticThresholds().FromConfig(new AppConfig { DiagnosticMinSamples = minSamples });

    private static DiagnosticEngine Engine(MetricsHistory h, DiagnosticThresholds? t = null,
        IEnumerable<DiagnosticRule>? rules = null) =>
        new(h, t ?? Thresholds(), rules ?? DiagnosticRules.Default(Thresholds(), DiagnosticTarget.Gpu(0)));

    private static DiagnosticFinding ByRule(IEnumerable<DiagnosticFinding> findings, string ruleId) =>
        findings.Single(f => f.RuleId == ruleId);

    [Fact]
    public void Empty_History_Yields_N_For_Every_Rule_Not_Calm()
    {
        var findings = Engine(new MetricsHistory()).Evaluate();
        Assert.NotEmpty(findings);
        Assert.All(findings, f => Assert.Equal(DiagnosticFindingStatus.NotDetermineable, f.Status));
        Assert.All(findings, f => Assert.False(string.IsNullOrWhiteSpace(f.NotDetermineableReason)));
        Assert.All(findings, f => Assert.Equal(0, f.SampleCount));
    }

    [Fact]
    public void Single_Sample_Is_Below_Minimum_And_Yields_N()
    {
        var findings = Engine(History((50.0, 0))).Evaluate();
        Assert.All(findings, f => Assert.Equal(DiagnosticFindingStatus.NotDetermineable, f.Status));
    }

    [Fact]
    public void Too_Small_Sample_Count_Yields_N_Not_Calm()
    {
        // 20 samples of 0 % utilisation: the condition would be false, but the sample count gate applies first.
        var samples = Enumerable.Range(0, 20).Select(i => (0.0, i)).ToArray();
        var findings = Engine(History(samples), Thresholds(minSamples: 30)).Evaluate();
        Assert.All(findings, f => Assert.Equal(DiagnosticFindingStatus.NotDetermineable, f.Status));
        Assert.All(findings.Where(f => !string.IsNullOrEmpty(f.NotDetermineableReason) &&
            f.NotDetermineableReason!.StartsWith("N: sample count")),
            f => Assert.Contains("minimum", f.NotDetermineableReason));
        Assert.Contains(findings, f => (f.NotDetermineableReason ?? "").Contains("minimum"));
    }

    [Fact]
    public void High_Gpu_Utilisation_With_Enough_Samples_Is_Confirmed()
    {
        var samples = Enumerable.Range(0, 60).Select(i => (95.0, i)).ToArray();
        var findings = Engine(History(samples)).Evaluate();
        var f = ByRule(findings, "DG02.compute");
        Assert.Equal(DiagnosticFindingStatus.Confirmed, f.Status);
        Assert.Equal(60, f.SampleCount);
        Assert.Equal(95.0, f.Values["mean"]);
    }

    [Fact]
    public void Low_Utilisation_With_Enough_Samples_Is_Not_Confirmed()
    {
        var samples = Enumerable.Range(0, 60).Select(i => (5.0, i)).ToArray();
        var findings = Engine(History(samples)).Evaluate();
        Assert.NotEqual(DiagnosticFindingStatus.Confirmed, ByRule(findings, "DG02.compute").Status);
    }

    [Fact]
    public void Missing_Source_Rule_Is_Always_N_With_A_Documented_Reason()
    {
        var rule = DiagnosticRules.SourceMissing("X", DiagnosticTarget.Host, Thresholds(), "nothing measures this");
        var finding = Assert.Single(Engine(new MetricsHistory(), rules: new[] { rule }).Evaluate());
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, finding.Status);
        Assert.Contains("nothing measures this", finding.NotDetermineableReason);
    }

    [Theory]
    [InlineData("DG02.memory", MetricSeriesId.MemoryController, 90, 50)]
    [InlineData("DG02.throttle.power", MetricSeriesId.PowerLimited, 60, 40)]
    [InlineData("DG02.throttle.thermal", MetricSeriesId.ThermalLimited, 60, 40)]
    [InlineData("DG03.paging", MetricSeriesId.CommittedMemory, 95, 50)]
    public void Rules_On_The_Detail_Metrics_Read_Their_Own_Series(string rule, MetricSeriesId series, double high, double low)
    {
        DiagnosticFinding With(double value)
        {
            var h = new MetricsHistory();
            for (int i = 0; i < 60; i++) h.Buffer(series).Add(value, T0.AddSeconds(i));
            return ByRule(Engine(h).Evaluate(), rule);
        }
        Assert.Equal(DiagnosticFindingStatus.Confirmed, With(high).Status);
        Assert.NotEqual("diag.condition.met", With(high).MessageKey);
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, With(low).Status);
    }

    [Fact]
    public void Gaps_Are_Not_Interpolated_And_Are_Counted()
    {
        // 30 samples, but each separated by one hour: the buffer prunes by age, so build the window directly.
        var samples = Enumerable.Range(0, 30)
            .Select(i => new MetricSample(T0.AddHours(i), 10.0)).ToList();
        var window = new DiagnosticWindow(nameof(MetricSeriesId.GpuUtilization), samples, TimeSpan.FromSeconds(5));
        Assert.Equal(30, window.Count);
        Assert.Equal(29, window.GapCount);
        Assert.Equal(10.0, window.Mean);

        var rule = DiagnosticRules.Default(Thresholds(minSamples: 30), DiagnosticTarget.Gpu(0))
            .Single(r => r.Id == "DG02.compute");
        var finding = rule.Evaluate(window, Thresholds(minSamples: 30));
        Assert.Equal(29, finding.Values["gap.count"]);
        Assert.NotEqual(DiagnosticFindingStatus.Confirmed, finding.Status);
    }

    [Fact]
    public void Nan_Samples_Are_Not_Measurements_And_Never_Counted_As_Zero()
    {
        var samples = new List<MetricSample>
        {
            new(T0, double.NaN), new(T0.AddSeconds(1), 0.0), new(T0.AddSeconds(2), double.NaN),
        };
        var window = new DiagnosticWindow(nameof(MetricSeriesId.GpuUtilization), samples, TimeSpan.FromSeconds(5));
        Assert.Equal(1, window.Finite.Count);
        Assert.Equal(0.0, window.Mean);           // only the real 0 counts
        Assert.Null(new DiagnosticWindow("x", Array.Empty<MetricSample>(), TimeSpan.FromSeconds(5)).Mean);

        var rule = DiagnosticRules.Default(Thresholds(minSamples: 30), DiagnosticTarget.Gpu(0))
            .Single(r => r.Id == "DG02.compute");
        var finding = rule.Evaluate(window, Thresholds(minSamples: 30));
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, finding.Status);
        Assert.Equal(3, finding.SampleCount);
    }

    [Fact]
    public void Each_Rule_Produces_Exactly_One_Finding()
    {
        var samples = Enumerable.Range(0, 100).Select(i => (80.0, i)).ToArray();
        var findings = Engine(History(samples)).Evaluate();
        var rules = DiagnosticRules.Default(Thresholds(), DiagnosticTarget.Gpu(0));
        Assert.Equal(rules.Count, findings.Count);
        Assert.Equal(rules.Select(r => r.Id).OrderBy(x => x), findings.Select(f => f.RuleId).OrderBy(x => x));
    }

    [Fact]
    public void Vram_Rule_Uses_Its_Own_Series_And_Does_Not_Mix_With_Gpu_Utilisation()
    {
        var h = new MetricsHistory();
        for (int i = 0; i < 60; i++)
        {
            h.Buffer(MetricSeriesId.GpuUtilization).Add(10.0, T0.AddSeconds(i));
            h.Buffer(MetricSeriesId.VramUsed).Add(99.0, T0.AddSeconds(i));
        }
        var findings = Engine(h).Evaluate();
        Assert.Equal(DiagnosticFindingStatus.Confirmed, ByRule(findings, "DG02.vram").Status);
        Assert.NotEqual(DiagnosticFindingStatus.Confirmed, ByRule(findings, "DG02.compute").Status);
    }

    [Fact]
    public void Thresholds_Are_Derived_From_Config_And_Clamped()
    {
        var t = new DiagnosticThresholds().FromConfig(new AppConfig
        {
            DiagnosticGpuUtilizationHighPercent = 80,
            DiagnosticMinSamples = 12,
            DiagnosticWindowMinutes = 15,
            DiagnosticGapFactor = 0,
        });
        Assert.Equal(80, t.GpuUtilizationHighPercent);
        Assert.Equal(12, t.MinSamples);
        Assert.Equal(15, t.WindowMinutes);
        Assert.Equal(TimeSpan.FromMinutes(15), t.Window);
        Assert.Equal(1, t.GapFactor); // clamped: a gap factor of 0 would hide every gap

        var nan = new DiagnosticThresholds().FromConfig(new AppConfig { DiagnosticVramHighPercent = double.NaN });
        Assert.False(double.IsNaN(nan.VramHighPercent));
    }

    [Fact]
    public void Findings_Carry_Their_Target_Identity()
    {
        var samples = Enumerable.Range(0, 60).Select(i => (99.0, i)).ToArray();
        var findings = Engine(History(samples), Thresholds(),
            DiagnosticRules.Default(Thresholds(), DiagnosticTarget.Backend("ollama"))).Evaluate();
        var f = ByRule(findings, "DG02.vram");
        Assert.Equal("backend", f.Target.Kind);
        Assert.Equal("ollama", f.Target.Id);
    }
}
