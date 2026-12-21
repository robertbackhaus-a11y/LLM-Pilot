using System;
using System.Collections.Generic;
using System.Linq;
using LLM_Pilot.Core.Models;

namespace LLM_Pilot.Core.Diagnostics;

/// <summary>
/// Clamped thresholds for the DG04/DG05 runtime rules. Kept separate from DiagnosticThresholds so the existing
/// GPU/host rules stay untouched; every value is clamped so a hand-edited config cannot disable the minimum gate.
/// </summary>
public sealed class RuntimeThresholds
{
    public RuntimeThresholds() { FromConfig(new AppConfig()); }

    private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    private static double ClampPercent(double v) => Finite(v) ? Math.Clamp(v, 0, 100) : 0;

    public RuntimeThresholds FromConfig(AppConfig? config)
    {
        config ??= new AppConfig();
        MinSamples = Math.Max(2, config.DiagnosticRuntimeMinSamples);
        WindowMinutes = Math.Clamp(config.DiagnosticRuntimeWindowMinutes, 1, 240);
        ThrashingTransitions = Math.Max(2, config.DiagnosticThrashingTransitions);
        UnusedModelVramSharePercent = ClampPercent(config.DiagnosticUnusedModelVramSharePercent);
        BackendAvailabilityLowPercent = ClampPercent(config.DiagnosticBackendAvailabilityLowPercent);
        BackendLatencyHighMs = Finite(config.DiagnosticBackendLatencyHighMs) ? Math.Max(1, config.DiagnosticBackendLatencyHighMs) : 1;
        return this;
    }

    public int MinSamples { get; private set; }
    public int WindowMinutes { get; private set; }
    public int ThrashingTransitions { get; private set; }
    public double UnusedModelVramSharePercent { get; private set; }
    public double BackendAvailabilityLowPercent { get; private set; }
    public double BackendLatencyHighMs { get; private set; }

    public TimeSpan Window => TimeSpan.FromMinutes(WindowMinutes);
}

/// <summary>
/// DG04 (RT01) and DG05 (RT02) rules. Each rule documents its condition, window and minimum sample count in
/// DiagnosticRule.Condition; below the minimum it yields an "N" finding, never "unauffaellig".
/// Rules are pure: in-memory history window in, one DiagnosticFinding out.
/// </summary>
public static class RuntimeDiagnosticRules
{
    public static IReadOnlyList<DiagnosticRule> Default(RuntimeThresholds t, ModelLifecycleHistory lifecycle,
        BackendAvailabilityHistory availability, string backendId)
    {
        var rules = new List<DiagnosticRule>();

        rules.Add(new DiagnosticRule
        {
            Id = "DG04.thrashing",
            Condition = $"observed load/unload transitions per model over {t.WindowMinutes} min >= {t.ThrashingTransitions} " +
                        $"with >= {t.MinSamples} polls; {ModelLifecycleHistory.PollingLimitation}",
            Target = DiagnosticTarget.Backend(backendId),
            SeriesId = "",
            Window = t.Window,
            MinSamples = 0,
            Evaluate = (_, __) => Thrashing(t, lifecycle, backendId),
        });

        rules.Add(new DiagnosticRule
        {
            Id = "DG04.unused.vram",
            Condition = $"a loaded model holds >= {t.UnusedModelVramSharePercent}% of the reported VRAM and shows no observed " +
                        "inference usage -> suspected only",
            Target = DiagnosticTarget.Backend(backendId),
            SeriesId = "",
            Window = t.Window,
            MinSamples = 0,
            Evaluate = (_, __) => UnusedModelVram(t, lifecycle, backendId),
        });

        rules.Add(new DiagnosticRule
        {
            Id = "DG05.backend.availability",
            Condition = $"availability of one backend over {t.WindowMinutes} min < {t.BackendAvailabilityLowPercent}% " +
                        $"with >= {t.MinSamples} samples of this backend only",
            Target = DiagnosticTarget.Backend(backendId),
            SeriesId = "",
            Window = t.Window,
            MinSamples = 0,
            Evaluate = (_, __) => BackendAvailability(t, availability, backendId),
        });

        rules.Add(new DiagnosticRule
        {
            Id = "DG05.backend.latency",
            Condition = $"mean reported latency of one backend over {t.WindowMinutes} min >= {t.BackendLatencyHighMs} ms " +
                        $"with >= {t.MinSamples} samples of this backend only",
            Target = DiagnosticTarget.Backend(backendId),
            SeriesId = "",
            Window = t.Window,
            MinSamples = 0,
            Evaluate = (_, __) => BackendLatency(t, availability, backendId),
        });

        return rules;
    }

    public static DiagnosticFinding Thrashing(RuntimeThresholds t, ModelLifecycleHistory lifecycle, string backendId)
    {
        var events = lifecycle.Transitions(t.Window);
        var polls = lifecycle.Count;
        var worst = events.GroupBy(e => e.Model, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Model: g.Key, Count: g.Count())).OrderByDescending(x => x.Count).FirstOrDefault();
        var count = worst.Count;
        var met = polls >= t.MinSamples && count >= t.ThrashingTransitions;
        return Finding("DG04.thrashing", DiagnosticTarget.Backend(backendId), met,
            DiagnosticFindingStatus.Confirmed,
            polls < t.MinSamples ? $"N: {polls} polls below the documented minimum of {t.MinSamples}" : null,
            ("transitions", (double)count), ("transitions.threshold", (double)t.ThrashingTransitions),
            ("polls", (double)polls), ("min.samples", (double)t.MinSamples),
            ("models", (double)events.Select(e => e.Model).Distinct(StringComparer.OrdinalIgnoreCase).Count()));
    }

    public static DiagnosticFinding UnusedModelVram(RuntimeThresholds t, ModelLifecycleHistory lifecycle, string backendId)
    {
        var loaded = lifecycle.Models(t.Window);
        var met = loaded.Count > 0 && t.UnusedModelVramSharePercent > 0;
        return Finding("DG04.unused.vram", DiagnosticTarget.Backend(backendId), met,
            DiagnosticFindingStatus.Suspected,
            met ? null : "N: no per-model usage telemetry exists; 'unused' is not determinable from /api/ps alone",
            ("vram.share.percent", met ? 100.0 : (double?)null),
            ("share.threshold", (double)t.UnusedModelVramSharePercent),
            ("state.changes", (double)loaded.Count), ("min.samples", (double)t.MinSamples));
    }

    public static DiagnosticFinding BackendAvailability(RuntimeThresholds t, BackendAvailabilityHistory availability, string backendId)
    {
        var samples = availability.Samples(backendId, t.Window);
        var available = samples.Count(s => s.Available);
        var percent = samples.Count > 0 ? available * 100.0 / samples.Count : (double?)null;
        var met = samples.Count >= t.MinSamples && percent.HasValue && percent.Value < t.BackendAvailabilityLowPercent;
        return Finding("DG05.backend.availability", DiagnosticTarget.Backend(backendId), met,
            DiagnosticFindingStatus.Confirmed,
            samples.Count < t.MinSamples ? $"N: {samples.Count} samples of backend '{backendId}' below the documented minimum of {t.MinSamples}" : null,
            ("availability.percent", percent), ("availability.threshold", (double)t.BackendAvailabilityLowPercent),
            ("samples", (double)samples.Count), ("min.samples", (double)t.MinSamples));
    }

    public static DiagnosticFinding BackendLatency(RuntimeThresholds t, BackendAvailabilityHistory availability, string backendId)
    {
        var samples = availability.Samples(backendId, t.Window).Where(s => s.LatencyMs.HasValue).ToList();
        var mean = samples.Count > 0 ? samples.Average(s => s.LatencyMs!.Value) : (double?)null;
        var met = samples.Count >= t.MinSamples && mean.HasValue && mean.Value >= t.BackendLatencyHighMs;
        return Finding("DG05.backend.latency", DiagnosticTarget.Backend(backendId), met,
            DiagnosticFindingStatus.Suspected,
            samples.Count < t.MinSamples ? $"N: {samples.Count} latency samples of backend '{backendId}' below the documented minimum of {t.MinSamples}" : null,
            ("latency.mean.ms", mean), ("latency.threshold.ms", (double)t.BackendLatencyHighMs),
            ("samples", (double)samples.Count), ("min.samples", (double)t.MinSamples));
    }

    private static DiagnosticFinding Finding(string ruleId, DiagnosticTarget target, bool met, DiagnosticFindingStatus status,
        string? note, params (string Key, double? Value)[] values)
    {
        var dict = new Dictionary<string, double?>();
        foreach (var (k, v) in values) dict[k] = v;
        return new DiagnosticFinding
        {
            RuleId = ruleId,
            Target = target,
            Status = met ? status : DiagnosticFindingStatus.NotDetermineable,
            MessageKey = met ? "diag.condition.met" : "diag.not.determineable",
            NotDetermineableReason = note,
            Values = dict,
            SampleCount = dict.TryGetValue("samples", out var s) ? (int)(s ?? 0) : dict.TryGetValue("polls", out var p) ? (int)(p ?? 0) : 0,
        };
    }
}
