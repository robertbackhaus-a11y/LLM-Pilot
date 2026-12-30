using System;
using System.Collections.Generic;
using System.Linq;
using LLM_Pilot.Core.Diagnostics;
using LLM_Pilot.Core.Models;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// DG04/DG05 runtime rules as the Diagnostics view consumes them: every finding is attributed to exactly one
/// backend, and a backend whose sample count is below the documented minimum stays "N" instead of borrowing
/// the value of another backend.
/// </summary>
public class BackendDiagnosticScopeTests
{
    private static DateTimeOffset T0 => DateTimeOffset.Now;

    private static RuntimeThresholds Thresholds() => new RuntimeThresholds().FromConfig(new AppConfig());

    private static ModelLifecycleHistory ThrashingHistory(int polls)
    {
        var h = new ModelLifecycleHistory();
        var ts = T0;
        for (var i = 0; i < polls; i++)
        {
            ts = ts.AddSeconds(i);
            h.Record(i % 2 == 0 ? new[] { "llama3" } : Array.Empty<string>(), ts);
        }
        return h;
    }

    private static BackendAvailabilityHistory Availability(int polls, double latencyMs, bool available)
    {
        var h = new BackendAvailabilityHistory();
        var ts = T0;
        for (var i = 0; i < polls; i++)
        {
            ts = ts.AddSeconds(i);
            h.Record(new BackendAvailabilitySample
            {
                BackendId = "ollama",
                Timestamp = ts,
                Available = available,
                LatencyMs = latencyMs,
            });
        }
        return h;
    }

    [Fact]
    public void Every_finding_carries_the_backend_id_it_was_measured_on()
    {
        var t = Thresholds();
        var scope = new BackendDiagnosticScope(t, ThrashingHistory(t.ThrashingTransitions + 4),
            Availability(40, 10, true), "ollama");
        var findings = scope.Evaluate();
        Assert.NotEmpty(findings);
        Assert.All(findings, f => Assert.Equal("backend", f.Target.Kind));
        Assert.All(findings.Where(f => f.Target.Id.Length > 0), f => Assert.Equal("ollama", f.Target.Id));
        Assert.Contains("DG04.thrashing", findings.Select(f => f.RuleId));
        Assert.Contains("DG05.backend.availability", findings.Select(f => f.RuleId));
        Assert.Contains("DG05.backend.latency", findings.Select(f => f.RuleId));
    }

    [Fact]
    public void Findings_are_grouped_per_backend_and_never_merged_across_backends()
    {
        var t = Thresholds();
        var availability = new BackendAvailabilityHistory();
        var ts = T0;
        for (var i = 0; i < 40; i++)
        {
            ts = ts.AddSeconds(i);
            availability.Record(new BackendAvailabilitySample { BackendId = "ollama", Timestamp = ts, Available = true, LatencyMs = 5 });
            availability.Record(new BackendAvailabilitySample { BackendId = "other", Timestamp = ts, Available = i % 4 == 0, LatencyMs = 9000 });
        }
        var scope = new BackendDiagnosticScope(t, null, availability);
        var findings = scope.Evaluate();

        // one backend owns the outage finding, the healthy one does not
        Assert.Single(findings, f => f.RuleId == "DG05.backend.availability" && f.Status == DiagnosticFindingStatus.Confirmed);
        Assert.All(findings.Where(f => f.RuleId == "DG05.backend.availability" && f.Status == DiagnosticFindingStatus.Confirmed),
            f => Assert.Equal("other", f.Target.Id));

        // sample counts stay separate: no backend inherits the other's measurement
        Assert.Equal(40, availability.Samples("ollama", t.Window).Count);
        Assert.Equal(40, availability.Samples("other", t.Window).Count);
        Assert.All(availability.Samples("ollama", t.Window), s => Assert.True(s.Available));

        // the backend list is derived from the observed ids and stays stable
        Assert.Equal(new[] { "ollama", "other" }, scope.BackendIds());
    }

    [Fact]
    public void A_backend_with_too_few_samples_is_labelled_N_and_does_not_inherit_another_backend_value()
    {
        var t = Thresholds();
        var availability = new BackendAvailabilityHistory();
        var ts = T0;
        for (var i = 0; i < 40; i++)
        {
            ts = ts.AddSeconds(i);
            availability.Record(new BackendAvailabilitySample { BackendId = "ollama", Timestamp = ts, Available = i % 4 == 0, LatencyMs = 9000 });
        }
        availability.Record(new BackendAvailabilitySample { BackendId = "small", Timestamp = T0, Available = false, LatencyMs = 1 });

        var scope = new BackendDiagnosticScope(t, null, availability);
        var findings = scope.Evaluate();
        var small = findings.Where(f => f.Target.Id == "small").ToList();
        Assert.NotEmpty(small);
        Assert.All(small, f => Assert.Equal(DiagnosticFindingStatus.NotDetermineable, f.Status));
        Assert.All(small, f => Assert.False(string.IsNullOrEmpty(f.NotDetermineableReason)));
        Assert.Contains(small, f => f.RuleId == "DG05.backend.availability");
        Assert.Contains(small, f => f.RuleId == "DG05.backend.latency");
    }

    [Fact]
    public void Thrashing_is_N_in_the_diagnostics_view_when_the_lifecycle_sample_count_is_below_the_minimum()
    {
        var t = Thresholds();
        var scope = new BackendDiagnosticScope(t, ThrashingHistory(3), new BackendAvailabilityHistory(), "ollama");
        var thrashing = scope.Evaluate().Single(f => f.RuleId == "DG04.thrashing");
        Assert.Equal(DiagnosticFindingStatus.NotDetermineable, thrashing.Status);
        Assert.Contains("below the documented minimum", thrashing.NotDetermineableReason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_backend_that_is_never_polled_produces_no_finding_instead_of_a_zero()
    {
        var t = Thresholds();
        var scope = new BackendDiagnosticScope(t, null, new BackendAvailabilityHistory());
        Assert.Empty(scope.BackendIds());
        Assert.Empty(scope.Evaluate());
    }

    [Fact]
    public void The_lifecycle_backend_stays_visible_even_when_it_has_no_availability_sample()
    {
        var t = Thresholds();
        var scope = new BackendDiagnosticScope(t, ThrashingHistory(t.ThrashingTransitions + 4),
            new BackendAvailabilityHistory(), "ollama");
        Assert.Equal(new[] { "ollama" }, scope.BackendIds());
        Assert.Contains(scope.Evaluate(), f => f.RuleId == "DG04.thrashing" && f.Target.Id == "ollama");
    }

    [Fact]
    public void Only_an_inactive_backend_that_is_offline_counts_as_unused()
    {
        var availability = new BackendAvailabilityHistory();
        void Poll(string id, params bool[] answers)
        {
            for (var i = 0; i < answers.Length; i++)
                availability.Record(new BackendAvailabilitySample { BackendId = id, Timestamp = T0.AddSeconds(i - 10), Available = answers[i] });
        }
        Poll("active-offline", true, false);
        Poll("stopped", true, false);
        Poll("restarted", false, true);

        var scope = new BackendDiagnosticScope(Thresholds(), null, availability, "active-offline");
        Assert.False(scope.IsUnused("active-offline"));
        Assert.True(scope.IsUnused("stopped"));
        Assert.False(scope.IsUnused("restarted"));
        Assert.False(scope.IsUnused("never-polled"));
        Assert.False(new BackendDiagnosticScope(Thresholds(), null, availability).IsUnused("stopped")); // active one unknown
    }

    [Fact]
    public void The_UI_row_shows_the_measurement_and_its_limit_in_plain_words()
    {
        var previous = Strings.Current;
        try
        {
            Strings.Set(UiLanguage.German);
            var t = Thresholds();
            var findings = new BackendDiagnosticScope(t, ThrashingHistory(3), Availability(40, 10, true), "ollama").Evaluate();
            DiagnosticFindingRow Row(string rule) => new(findings.Single(f => f.RuleId == rule), "Basalt (127.0.0.1:8080)");

            var availability = Row("DG05.backend.availability");
            Assert.Equal("Erreichbarkeit", availability.RuleText);
            Assert.Equal("Basalt (127.0.0.1:8080)", availability.TargetText);
            Assert.Equal("unauffällig", availability.StateText);
            Assert.Equal("100 % der Abfragen beantwortet, mindestens 50 % erwartet", availability.FindingText);
            Assert.Equal("Im Mittel 10 ms, Grenze 2.000 ms", Row("DG05.backend.latency").FindingText);
            Assert.Equal("nicht prüfbar", Row("DG04.unused.vram").StateText);
            Assert.DoesNotContain("Ollama", Row("DG04.unused.vram").FindingText);
            Assert.All(findings, f => Assert.NotEqual(f.RuleId, new DiagnosticFindingRow(f).RuleText));
        }
        finally { Strings.Set(previous); }
    }

    [Fact]
    public void The_UI_row_labels_the_backend_target()
    {
        var finding = new DiagnosticFinding
        {
            RuleId = "DG05.backend.availability",
            Target = DiagnosticTarget.Backend("ollama"),
            Status = DiagnosticFindingStatus.Confirmed,
            MessageKey = "diag.condition.met",
            SampleCount = 40,
        };
        var row = new DiagnosticFindingRow(finding);
        Assert.Equal("backend:ollama", row.TargetText);
        Assert.Equal("DG05.backend.availability", row.RuleId);
    }
}
