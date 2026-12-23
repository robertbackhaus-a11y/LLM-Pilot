using System;
using System.Collections.Generic;
using System.Linq;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Models;

namespace LLM_Pilot.Core.Diagnostics;

/// <summary>
/// A time window of one series, handed to every rule. It carries the samples exactly as recorded:
/// nothing is interpolated across a gap and missing values are absent, never 0.
/// </summary>
public sealed class DiagnosticWindow
{
    public DiagnosticWindow(string seriesId, IReadOnlyList<MetricSample> samples, TimeSpan gapThreshold)
    {
        SeriesId = seriesId;
        Samples = samples ?? Array.Empty<MetricSample>();
        GapThreshold = gapThreshold;
    }

    public string SeriesId { get; }
    public IReadOnlyList<MetricSample> Samples { get; }
    /// <summary>Two consecutive samples further apart than this count as a gap; gaps are never filled.</summary>
    public TimeSpan GapThreshold { get; }

    public int Count => Samples.Count;

    /// <summary>Finite samples only (NaN means "not reported", not a measurement).</summary>
    public List<MetricSample> Finite => Samples.Where(s => !double.IsNaN(s.Value)).ToList();

    public double? Mean => Finite.Any() ? Finite.Average(s => s.Value) : null;
    public double? Max => Finite.Any() ? Finite.Max(s => s.Value) : null;
    public double? Min => Finite.Any() ? Finite.Min(s => s.Value) : null;

    /// <summary>Number of gaps between consecutive samples (no interpolation happens).</summary>
    public int GapCount
    {
        get
        {
            int gaps = 0;
            for (int i = 1; i < Samples.Count; i++)
                if (Samples[i].Timestamp - Samples[i - 1].Timestamp > GapThreshold) gaps++;
            return gaps;
        }
    }

    /// <summary>Time span covered by the samples; null when fewer than two exist.</summary>
    public TimeSpan? Span =>
        Samples.Count >= 2 ? Samples[^1].Timestamp - Samples[0].Timestamp : null;
}

/// <summary>
/// One deterministic, documented rule. The condition is a pure function of the observed window, so it
/// is testable without UI or I/O. <see cref="MinSamples"/> is the number of observed samples the rule
/// needs; below it the engine produces an "N" finding instead of evaluating the condition.
/// </summary>
public sealed class DiagnosticRule
{
    public required string Id { get; init; }
    /// <summary>Documented condition in words: threshold, window length, minimum sample count.</summary>
    public required string Condition { get; init; }
    public required DiagnosticTarget Target { get; init; }
    /// <summary>Series the rule reads; "" means the rule needs no series.</summary>
    public required string SeriesId { get; init; }
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(5);
    public int MinSamples { get; init; } = 30;
    /// <summary>True when the underlying signal is not collected; the rule then always yields N.</summary>
    public bool SourceMissing { get; init; }
    public string? MissingSourceReason { get; init; }
    /// <summary>The condition itself; only called when the sample-count gate is passed.</summary>
    public required Func<DiagnosticWindow, DiagnosticThresholds, DiagnosticFinding> Evaluate { get; init; }

    public bool TryEvaluate(DiagnosticWindow window, DiagnosticThresholds thresholds, out DiagnosticFinding finding)
    {
        if (SourceMissing)
        {
            finding = DiagnosticRule.NotDetermineable(this, window, MissingSourceReason ?? "source not collected");
            return false;
        }
        if (window.Count < MinSamples)
        {
            finding = DiagnosticRule.NotDetermineable(this, window,
                $"sample count {window.Count} < minimum {MinSamples}");
            return false;
        }
        finding = Evaluate(window, thresholds);
        return finding.Status != DiagnosticFindingStatus.NotDetermineable;
    }

    public static DiagnosticFinding NotDetermineable(DiagnosticRule rule, DiagnosticWindow window, string reason) =>
        new()
        {
            RuleId = rule.Id,
            Target = rule.Target,
            Status = DiagnosticFindingStatus.NotDetermineable,
            MessageKey = "diag.not.determineable",
            Values = new Dictionary<string, double?> { ["sample.count"] = window.Count },
            SampleCount = window.Count,
            NotDetermineableReason = reason,
        };
}

/// <summary>
/// Thresholds for the diagnostic rules, derived from <see cref="AppConfig"/>. Values are clamped so a
/// hand-edited config cannot disable the minimum-sample protection or produce NaN thresholds.
/// </summary>
public sealed class DiagnosticThresholds
{
    public DiagnosticThresholds() { FromConfig(new AppConfig()); }

    public DiagnosticThresholds FromConfig(AppConfig? config)
    {
        config ??= new AppConfig();
        GpuUtilizationHighPercent = Clamp(config.DiagnosticGpuUtilizationHighPercent, 1, 100);
        MemoryControllerHighPercent = Clamp(config.DiagnosticMemoryControllerHighPercent, 1, 100);
        VramHighPercent = Clamp(config.DiagnosticVramHighPercent, 1, 100);
        RamHighPercent = Clamp(config.DiagnosticRamHighPercent, 1, 100);
        TemperatureHighCelsius = Clamp(config.DiagnosticTemperatureHighCelsius, 1, 120);
        WindowMinutes = Math.Clamp(config.DiagnosticWindowMinutes, 1, 60);
        MinSamples = Math.Max(2, config.DiagnosticMinSamples);
        GapFactor = Math.Clamp(config.DiagnosticGapFactor, 1, 1000);
        return this;
    }

    public double GpuUtilizationHighPercent { get; private set; }
    public double MemoryControllerHighPercent { get; private set; }
    public double VramHighPercent { get; private set; }
    public double RamHighPercent { get; private set; }
    public double TemperatureHighCelsius { get; private set; }
    public int WindowMinutes { get; private set; }
    public int MinSamples { get; private set; }
    /// <summary>A gap counts when consecutive samples are further apart than this many poll intervals.</summary>
    public int GapFactor { get; private set; }

    public TimeSpan Window => TimeSpan.FromMinutes(WindowMinutes);

    private static double Clamp(double v, double lo, double hi) =>
        double.IsNaN(v) ? lo : Math.Clamp(v, lo, hi);
}

/// <summary>
/// Applies rules to the bounded series buffers of <see cref="MetricsHistory"/>. Pure computation: no UI,
/// no file access, no automatic corrective action. Every rule yields exactly one finding - confirmed,
/// suspected or N.
/// </summary>
public sealed class DiagnosticEngine
{
    private readonly List<DiagnosticRule> _rules;
    private readonly DiagnosticThresholds _thresholds;
    private readonly int _pollIntervalMs;

    public DiagnosticEngine(MetricsHistory history, DiagnosticThresholds thresholds,
        IEnumerable<DiagnosticRule> rules, int pollIntervalMs = 1000)
    {
        History = history ?? throw new ArgumentNullException(nameof(history));
        _thresholds = thresholds ?? new DiagnosticThresholds();
        _rules = (rules ?? Enumerable.Empty<DiagnosticRule>()).ToList();
        _pollIntervalMs = Math.Max(1, pollIntervalMs);
    }

    public MetricsHistory History { get; }
    public DiagnosticThresholds Thresholds => _thresholds;
    public IReadOnlyList<DiagnosticRule> Rules => _rules;

    /// <summary>Window of one series, pruned to the given length and with the gap threshold applied.</summary>
    public DiagnosticWindow WindowFor(string seriesId, TimeSpan? window = null)
    {
        if (string.IsNullOrWhiteSpace(seriesId))
            return new DiagnosticWindow("", Array.Empty<MetricSample>(), TimeSpan.Zero);
        var id = (MetricSeriesId)Enum.Parse(typeof(MetricSeriesId), seriesId);
        var samples = History.Buffer(id).Window(window ?? _thresholds.Window);
        return new DiagnosticWindow(seriesId, samples,
            TimeSpan.FromMilliseconds(_pollIntervalMs * (double)_thresholds.GapFactor));
    }

    public IReadOnlyList<DiagnosticFinding> Evaluate()
    {
        var findings = new List<DiagnosticFinding>();
        var windows = new Dictionary<string, DiagnosticWindow>();
        foreach (var rule in _rules)
        {
            if (!windows.TryGetValue(rule.SeriesId, out var window))
            {
                window = WindowFor(rule.SeriesId, rule.Window);
                windows[rule.SeriesId] = window;
            }
            findings.Add(rule.SourceMissing
                ? NotDetermineable(rule, window, $"N: no source - {rule.MissingSourceReason}")
                : EvaluateRule(rule, window));
        }
        return findings;
    }

    private DiagnosticFinding EvaluateRule(DiagnosticRule rule, DiagnosticWindow window)
    {
        // Data-quality gate: a sample count below the documented minimum is "N", never "unauffällig".
        if (window.Finite.Count < rule.MinSamples)
            return NotDetermineable(rule, window,
                $"N: sample count {window.Finite.Count} below the documented minimum of {rule.MinSamples}");
        return rule.TryEvaluate(window, _thresholds, out var finding) || finding.ConditionNotMet ? finding
            : NotDetermineable(rule, window, "N: rule declined to evaluate this window");
    }

    private DiagnosticFinding NotDetermineable(DiagnosticRule rule, DiagnosticWindow window, string reason) =>
        new()
        {
            RuleId = rule.Id,
            Target = rule.Target,
            Status = DiagnosticFindingStatus.NotDetermineable,
            MessageKey = "diag.not.determineable",
            Values = new Dictionary<string, double?>
            {
                ["sample.count"] = window.Finite.Count,
                ["gap.count"] = window.GapCount,
            },
            SampleCount = window.Finite.Count,
            NotDetermineableReason = reason,
        };
}
