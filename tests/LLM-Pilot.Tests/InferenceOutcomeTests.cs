using System;
using System.Collections.Generic;
using LLM_Pilot.Core.Metrics;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// IA04: the four inference outcome states (stop / length / abort / error), the rule that a
/// missing or unknown value stays "n/a" and is never counted as a normal end, and the per-model
/// truncation and error rates each carrying their sample size (n) and reference period.
/// </summary>
public class InferenceOutcomeTests
{
    private static InferenceResult Result(string model, string? doneReason, bool success = true, string? error = null,
        DateTimeOffset? at = null)
    {
        var r = new LLM_Pilot.Core.Ollama.OllamaGenerateResult { Success = success, Error = error, DoneReason = doneReason };
        var mapped = InferenceResult.From(model, r);
        return at is DateTimeOffset t ? mapped with { Timestamp = t } : mapped;
    }

    [Theory]
    [InlineData("stop", InferenceOutcomeKind.NormalEnd)]
    [InlineData("length", InferenceOutcomeKind.LengthLimit)]
    [InlineData("abort", InferenceOutcomeKind.Aborted)]
    public void Classify_maps_the_three_reported_done_reasons(string doneReason, InferenceOutcomeKind expected)
        => Assert.Equal(expected, InferenceOutcome.Classify(doneReason, success: true));

    [Fact]
    public void Classify_missing_done_reason_is_unknown_not_normal()
    {
        Assert.Equal(InferenceOutcomeKind.Unknown, InferenceOutcome.Classify(null, success: true));
        Assert.Equal(InferenceOutcomeKind.Unknown, InferenceOutcome.Classify("", success: true));
        Assert.Equal(InferenceOutcomeKind.Unknown, InferenceOutcome.Classify("   ", success: true));
    }

    [Fact]
    public void Classify_unknown_string_is_unknown_not_normal()
    {
        Assert.Equal(InferenceOutcomeKind.Unknown, InferenceOutcome.Classify("halt", success: true));
        Assert.Equal(InferenceOutcomeKind.Unknown, InferenceOutcome.Classify("length_limit", success: true));
        Assert.Equal(InferenceOutcomeKind.NormalEnd, InferenceOutcome.Classify("STOP", success: true));
        Assert.Equal(InferenceOutcomeKind.Aborted, InferenceOutcome.Classify("\tAbort\r\n", success: true));
    }

    [Fact]
    public void Classify_failed_request_is_error_even_with_a_done_reason()
    {
        Assert.Equal(InferenceOutcomeKind.Error, InferenceOutcome.Classify("stop", success: false, error: "timeout"));
        Assert.Equal(InferenceOutcomeKind.Error, InferenceOutcome.Classify(null, success: false, error: null));
    }

    [Fact]
    public void Classify_is_case_and_whitespace_insensitive()
    {
        Assert.Equal(InferenceOutcomeKind.LengthLimit, InferenceOutcome.Classify("  LENGTH ", success: true));
    }

    [Fact]
    public void Label_reports_na_for_unknown()
    {
        Assert.Equal("n/a", InferenceOutcome.Label(InferenceOutcomeKind.Unknown));
        Assert.Equal("n/a", InferenceOutcome.Label(InferenceOutcomeKind.Unknown, "de"));
        Assert.Equal("length limit", InferenceOutcome.Label(InferenceOutcomeKind.LengthLimit, "en"));
        Assert.Equal("Längenlimit", InferenceOutcome.Label(InferenceOutcomeKind.LengthLimit, "de"));
    }

    [Fact]
    public void Rates_per_model_carry_their_sample_size()
    {
        var t0 = new DateTimeOffset(2025, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var list = new List<InferenceResult>
        {
            Result("a", "stop", at: t0),
            Result("a", "length", at: t0.AddSeconds(1)),
            Result("a", "length", at: t0.AddSeconds(2)),
            Result("a", "abort", at: t0.AddSeconds(3)),
            Result("a", null, success: false, error: "boom", at: t0.AddSeconds(4)),
            Result("b", "stop", at: t0.AddSeconds(5)),
        };

        var stats = InferenceOutcomeAggregator.ByModelAndBackend(list);
        Assert.Equal(2, stats.Count);

        var a = stats[0];
        Assert.Equal("a", a.Model);
        Assert.Equal(5, a.N);
        Assert.Equal(1, a.NormalEnd);
        Assert.Equal(2, a.LengthLimit);
        Assert.Equal(1, a.Aborted);
        Assert.Equal(1, a.Errors);
        Assert.Equal(0, a.Unknown);
        Assert.NotNull(a.TruncationRate);
        Assert.NotNull(a.ErrorRate);
        Assert.Equal(0.4, a.TruncationRate!.Value, 6);
        Assert.Equal(0.2, a.ErrorRate!.Value, 6);
        Assert.Equal("n=5", a.SampleText);
        Assert.Equal(t0, a.First);
        Assert.Equal(t0.AddSeconds(4), a.Last);

        var b = stats[1];
        Assert.Equal("b", b.Model);
        Assert.Equal(1, b.N);
        Assert.Equal(0.0, b.TruncationRate!.Value, 6);
        Assert.Equal(0.0, b.ErrorRate!.Value, 6);
    }

    [Fact]
    public void Rates_are_null_without_samples()
    {
        var stats = InferenceOutcomeAggregator.ByModelAndBackend(new List<InferenceResult>());
        Assert.Empty(stats);

        var empty = new InferenceOutcomeStats { Model = "x" };
        Assert.Equal(0, empty.N);
        Assert.Null(empty.TruncationRate);
        Assert.Null(empty.ErrorRate);
        Assert.Equal("n/a", empty.PeriodText);
    }

    [Fact]
    public void Unknown_model_name_is_grouped_as_na()
    {
        var stats = InferenceOutcomeAggregator.ByModelAndBackend(new List<InferenceResult> { Result("", "stop") });
        Assert.Single(stats);
        Assert.Equal("n/a", stats[0].Model);
        Assert.Equal(1, stats[0].N);
    }

    [Fact]
    public void Tracker_result_exposes_the_outcome()
    {
        var r = Result("m", "length");
        Assert.Equal(InferenceOutcomeKind.LengthLimit, r.Outcome);
        Assert.Equal("length", r.DoneReason);
        Assert.Null(r.Failure);
        Assert.True(r.Success);
    }
}
