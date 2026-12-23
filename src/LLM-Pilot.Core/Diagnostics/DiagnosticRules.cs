using System;
using System.Collections.Generic;
using LLM_Pilot.Core.Metrics;

namespace LLM_Pilot.Core.Diagnostics;

/// <summary>
/// The built-in, deterministic rules. Each rule documents its condition (threshold, window length,
/// minimum sample count) in <see cref="DiagnosticRule.Condition"/>. A rule whose signal has no time
/// series is declared with <c>SourceMissing = true</c> and therefore always yields an "N" finding with
/// a documented reason - it is never guessed from another signal.
/// </summary>
public static class DiagnosticRules
{
    /// <summary>Rules that evaluate a series from <see cref="MetricsHistory"/> (DG02/DG03 core).</summary>
    public static IReadOnlyList<DiagnosticRule> Default(DiagnosticThresholds t, DiagnosticTarget target)
    {
        var rules = new List<DiagnosticRule>();

        // DG02a GPU compute bottleneck: mean GPU utilisation over the window >= threshold.
        rules.Add(new DiagnosticRule
        {
            Id = "DG02.compute",
            Condition = $"mean({MetricSeriesId.GpuUtilization}) over {t.WindowMinutes} min >= {t.GpuUtilizationHighPercent}% with >= {t.MinSamples} samples",
            Target = target,
            SeriesId = nameof(MetricSeriesId.GpuUtilization),
            Window = t.Window,
            MinSamples = t.MinSamples,
            Evaluate = (w, th) => From("DG02.compute", target, w, th, DiagnosticFindingStatus.Confirmed,
                w.Mean >= th.GpuUtilizationHighPercent, ("mean", w.Mean), ("threshold", th.GpuUtilizationHighPercent)),
        });

        // DG02b memory-bandwidth bottleneck: mean memory controller utilisation over the window >= threshold.
        rules.Add(MeanAtLeast("DG02.memory", target, t, MetricSeriesId.MemoryController, th => th.MemoryControllerHighPercent, "diag.memory.met"));

        // DG02e/f: the driver itself names the reason, so the cause is confirmed. The series is 100 while the
        // limit is active, so its mean is the share of the window in which the GPU was slowed down.
        rules.Add(MeanAtLeast("DG02.throttle.power", target, t, MetricSeriesId.PowerLimited, _ => ThrottledSharePercent, "diag.throttle.power.met"));
        rules.Add(MeanAtLeast("DG02.throttle.thermal", target, t, MetricSeriesId.ThermalLimited, _ => ThrottledSharePercent, "diag.throttle.thermal.met"));

        // DG02c VRAM pressure: mean VRAM used percent over the window >= threshold.
        rules.Add(new DiagnosticRule
        {
            Id = "DG02.vram",
            Condition = $"mean({MetricSeriesId.VramUsed}) over {t.WindowMinutes} min >= {t.VramHighPercent}% with >= {t.MinSamples} samples",
            Target = target,
            SeriesId = nameof(MetricSeriesId.VramUsed),
            Window = t.Window,
            MinSamples = t.MinSamples,
            Evaluate = (w, th) => From("DG02.vram", target, w, th, DiagnosticFindingStatus.Confirmed,
                w.Mean >= th.VramHighPercent, ("mean", w.Mean), ("threshold", th.VramHighPercent)),
        });

        // DG02d thermal: mean GPU temperature >= threshold.
        rules.Add(new DiagnosticRule
        {
            Id = "DG02.thermal",
            Condition = $"mean({MetricSeriesId.GpuTemperature}) over {t.WindowMinutes} min >= {t.TemperatureHighCelsius}C with >= {t.MinSamples} samples",
            Target = target,
            SeriesId = nameof(MetricSeriesId.GpuTemperature),
            Window = t.Window,
            MinSamples = t.MinSamples,
            Evaluate = (w, th) => From("DG02.thermal", target, w, th, DiagnosticFindingStatus.Confirmed,
                w.Mean >= th.TemperatureHighCelsius, ("mean", w.Mean), ("threshold", th.TemperatureHighCelsius)),
        });

        // DG03 system RAM pressure: mean RAM used percent >= threshold.
        rules.Add(new DiagnosticRule
        {
            Id = "DG03.ram",
            Condition = $"mean({MetricSeriesId.RamUsed}) over {t.WindowMinutes} min >= {t.RamHighPercent}% with >= {t.MinSamples} samples",
            Target = DiagnosticTarget.Host,
            SeriesId = nameof(MetricSeriesId.RamUsed),
            Window = t.Window,
            MinSamples = t.MinSamples,
            Evaluate = (w, th) => From("DG03.ram", DiagnosticTarget.Host, w, th, DiagnosticFindingStatus.Confirmed,
                w.Mean >= th.RamHighPercent, ("mean", w.Mean), ("threshold", th.RamHighPercent)),
        });

        // DG03 memory commitment: RAM and page files together are nearly used up.
        rules.Add(MeanAtLeast("DG03.paging", DiagnosticTarget.Host, t, MetricSeriesId.CommittedMemory, th => th.RamHighPercent, "diag.paging.met"));

        return rules;
    }

    /// <summary>Share of the window in which a clock limit has to be active before it is reported.</summary>
    public const double ThrottledSharePercent = 50;

    private static DiagnosticRule MeanAtLeast(string id, DiagnosticTarget target, DiagnosticThresholds t,
        MetricSeriesId series, Func<DiagnosticThresholds, double> threshold, string messageKey) => new()
        {
            Id = id,
            Condition = $"mean({series}) over {t.WindowMinutes} min >= {threshold(t)}% with >= {t.MinSamples} samples",
            Target = target,
            SeriesId = series.ToString(),
            Window = t.Window,
            MinSamples = t.MinSamples,
            Evaluate = (w, th) =>
            {
                var finding = From(id, target, w, th, DiagnosticFindingStatus.Confirmed, w.Mean >= threshold(th),
                    ("mean", w.Mean), ("threshold", threshold(th)));
                return finding.IsConfirmed ? finding with { MessageKey = messageKey } : finding;
            },
        };

    /// <summary>A rule whose signal has no time series: it always produces an "N" finding.</summary>
    public static DiagnosticRule SourceMissing(string id, DiagnosticTarget target, DiagnosticThresholds t, string reason) =>
        new()
        {
            Id = id,
            Condition = "NOT EVALUABLE: the required signal has no time series",
            Target = target,
            SeriesId = "",
            Window = t.Window,
            MinSamples = t.MinSamples,
            SourceMissing = true,
            MissingSourceReason = reason,
            Evaluate = (_, __) => throw new InvalidOperationException($"rule {id} has no source and must never be evaluated"),
        };

    private static DiagnosticFinding From(string ruleId, DiagnosticTarget target, DiagnosticWindow w,
        DiagnosticThresholds th, DiagnosticFindingStatus status, bool conditionMet,
        params (string Key, double? Value)[] values)
    {
        var dict = new Dictionary<string, double?>
        {
            ["sample.count"] = w.Count,
            ["gap.count"] = w.GapCount,
        };
        foreach (var (k, v) in values) dict[k] = v;
        return new DiagnosticFinding
        {
            RuleId = ruleId,
            Target = target,
            Status = conditionMet ? status : DiagnosticFindingStatus.NotDetermineable,
            MessageKey = conditionMet ? "diag.condition.met" : "diag.not.determineable",
            Values = dict,
            SampleCount = w.Count,
            NotDetermineableReason = conditionMet ? null : "condition not met",
            ConditionNotMet = !conditionMet,
        };
    }
}
