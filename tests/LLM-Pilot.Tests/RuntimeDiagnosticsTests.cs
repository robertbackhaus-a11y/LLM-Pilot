using System;
using System.Collections.Generic;
using System.Linq;
using LLM_Pilot.Core.Diagnostics;
using LLM_Pilot.Core.Models;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// DG04/RT01 (model lifecycle) and DG05/RT02 (per-backend availability) behaviour.
/// </summary>
public class RuntimeDiagnosticsTests
{
    // Histories prune by age relative to the local clock, so tests must use a current base time.
    private static DateTimeOffset T0 => DateTimeOffset.Now;

    private static RuntimeThresholds Thresholds() => new RuntimeThresholds().FromConfig(new AppConfig());

    private static ModelLifecycleHistory Polling(params string[] loaded) => PollingAt(T0, loaded);

    private static ModelLifecycleHistory PollingAt(DateTimeOffset ts, params string[] loaded)
    {
        var h = new ModelLifecycleHistory();
        h.Record(loaded, ts, loaded.Select(m => (Model: m, VramBytes: (long?)null, ExpiresAt: (DateTimeOffset?)null)));
        return h;
    }

    // ---- DG04 thrashing ----

    [Fact]
    public void Thrashing_is_confirmed_when_transitions_reach_the_threshold()
    {
        var t = Thresholds();
        var h = new ModelLifecycleHistory();
        var ts = T0;
        // Alternate one model between loaded and unloaded: every poll pair yields one transition.
        for (var i = 0; i < Math.Max(t.MinSamples, t.ThrashingTransitions + 4); i++)
        {
            ts = ts.AddSeconds(i);
            h.Record(i % 2 == 0 ? new[] { "llama3" } : Array.Empty<string>(), ts);
        }
        var f = RuntimeDiagnosticRules.Thrashing(t, h, "ollama");
        Assert.Equal(DiagnosticFindingStatus.Confirmed, f.Status);
        Assert.Equal("DG04.thrashing", f.RuleId);
        Assert.True(f.Values["transitions"] >= t.ThrashingTransitions);
    }

    [Fact]
    public void Thrashing_is_N_when_the_poll_count_is_below_the_documented_minimum()
    {
        var t = Thresholds();
        var h = new ModelLifecycleHistory();
        var ts = T0;
        for (var i = 0; i < 3; i++)
        {
            ts = ts.AddSeconds(i);
            h.Record(i % 2 == 0 ? new[] { "llama3" } : Array.Empty<string>(), ts);
        }
        var f = RuntimeDiagnosticRules.Thrashing(t, h, "ollama");
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, f.Status);
        Assert.Contains("below the documented minimum", f.NotDetermineableReason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_model_that_stays_loaded_is_no_thrashing()
    {
        var h = new ModelLifecycleHistory();
        for (var i = 0; i < 100; i++) h.Record(new[] { "llama3" }, T0);
        Assert.Equal(100, h.Polls);
        Assert.Single(h.Events);
        var f = RuntimeDiagnosticRules.Thrashing(Thresholds(), h, "ollama");
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, f.Status);
        Assert.True(f.ConditionNotMet);
    }

    [Fact]
    public void Thrashing_is_N_for_an_empty_history()
    {
        var f = RuntimeDiagnosticRules.Thrashing(Thresholds(), new ModelLifecycleHistory(), "ollama");
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, f.Status);
    }

    [Fact]
    public void A_load_and_unload_inside_one_poll_interval_stays_invisible()
    {
        var t = Thresholds();
        var h = new ModelLifecycleHistory();
        h.Record(new[] { "llama3" }, T0);
        h.Record(new[] { "llama3" }, T0.AddSeconds(1));
        // The model stayed loaded across both polls, so no unload transition can be observed.
        Assert.DoesNotContain(h.Transitions(t.Window, T0.AddMinutes(1)),
            e => e.Transition == LLM_Pilot.Core.Diagnostics.LifecycleTransition.Unload);
        Assert.Contains("invisible", ModelLifecycleHistory.PollingLimitation, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unobserved_poll_is_not_recorded_as_nothing_loaded()
    {
        var h = new ModelLifecycleHistory();
        h.Record(new[] { "llama3" }, T0);
        h.Record(null!, T0.AddSeconds(1));
        Assert.DoesNotContain(h.Transitions(TimeSpan.FromMinutes(5), T0.AddMinutes(1)),
            e => e.Transition == LLM_Pilot.Core.Diagnostics.LifecycleTransition.Unload);
    }

    [Fact]
    public void A_loaded_model_alone_is_no_evidence_of_unused_vram()
    {
        var f = RuntimeDiagnosticRules.UnusedModelVram(Thresholds(), Polling("llama3"), "ollama");
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, f.Status);
        Assert.False(f.ConditionNotMet);
    }

    [Fact]
    public void Unused_vram_is_N_without_a_loaded_model()
    {
        var f = RuntimeDiagnosticRules.UnusedModelVram(Thresholds(), new ModelLifecycleHistory(), "ollama");
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, f.Status);
    }

    // ---- DG05 backend availability ----

    private static BackendAvailabilityHistory Availability()
    {
        var h = new BackendAvailabilityHistory();
        var ts = T0;
        for (var i = 0; i < 40; i++)
        {
            ts = ts.AddSeconds(1);
            h.Record(new BackendAvailabilitySample { BackendId = "ollama", Timestamp = ts, Available = true, LatencyMs = 10 });
            h.Record(new BackendAvailabilitySample { BackendId = "other", Timestamp = ts, Available = i % 4 == 0, LatencyMs = 5000 });
        }
        return h;
    }

    [Fact]
    public void A_backend_outage_does_not_change_the_values_of_another_backend()
    {
        var t = Thresholds();
        var h = Availability();
        var healthy = RuntimeDiagnosticRules.BackendAvailability(t, h, "ollama");
        var failing = RuntimeDiagnosticRules.BackendAvailability(t, h, "other");

        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, healthy.Status); // healthy backend: no outage finding
        Assert.Equal(DiagnosticFindingStatus.Confirmed, failing.Status);
        Assert.True(failing.Values["availability.percent"] < t.BackendAvailabilityLowPercent);

        // per-backend sample counts stay separate
        Assert.Equal(40, h.Samples("ollama", t.Window).Count);
        Assert.Equal(40, h.Samples("other", t.Window).Count);
        Assert.All(h.Samples("ollama", t.Window), s => Assert.True(s.Available));
    }

    [Fact]
    public void Backend_latency_is_evaluated_per_backend_only()
    {
        var t = Thresholds();
        var h = Availability();
        var other = RuntimeDiagnosticRules.BackendLatency(t, h, "other");
        var ollama = RuntimeDiagnosticRules.BackendLatency(t, h, "ollama");
        Assert.Equal(DiagnosticFindingStatus.Suspected, other.Status);
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, ollama.Status);
        Assert.True(other.Values["latency.mean.ms"] > ollama.Values["latency.mean.ms"]);
    }

    [Fact]
    public void Backend_rules_are_N_when_the_sample_count_is_below_the_minimum()
    {
        var t = Thresholds();
        var h = new BackendAvailabilityHistory();
        h.Record(new BackendAvailabilitySample { BackendId = "ollama", Timestamp = T0, Available = false, LatencyMs = 9999 });
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, RuntimeDiagnosticRules.BackendAvailability(t, h, "ollama").Status);
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, RuntimeDiagnosticRules.BackendLatency(t, h, "ollama").Status);
    }

    [Fact]
    public void Samples_without_a_backend_id_are_not_recorded()
    {
        var h = new BackendAvailabilityHistory();
        h.Record(new BackendAvailabilitySample { BackendId = "", Timestamp = T0, Available = true });
        Assert.Empty(h.Samples("", TimeSpan.FromMinutes(5), T0.AddMinutes(1)));
    }

    [Fact]
    public void Runtime_thresholds_are_clamped_to_sane_values()
    {
        var t = new RuntimeThresholds().FromConfig(new AppConfig
        {
            DiagnosticRuntimeMinSamples = -5,
            DiagnosticRuntimeWindowMinutes = 0,
            DiagnosticThrashingTransitions = -1,
            DiagnosticBackendAvailabilityLowPercent = double.NaN,
        });
        Assert.True(t.MinSamples >= 1);
        Assert.True(t.WindowMinutes >= 1);
        Assert.True(t.ThrashingTransitions >= 1);
        Assert.True(t.BackendAvailabilityLowPercent >= 0 && t.BackendAvailabilityLowPercent <= 100);
    }

    [Fact]
    public void Default_runtime_rules_carry_documented_conditions_and_targets()
    {
        var rules = RuntimeDiagnosticRules.Default(Thresholds(), new ModelLifecycleHistory(), new BackendAvailabilityHistory(), "ollama");
        Assert.Equal(4, rules.Count);
        Assert.All(rules, r =>
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Condition));
            Assert.False(string.IsNullOrWhiteSpace(r.Id));
        });
    }
}
