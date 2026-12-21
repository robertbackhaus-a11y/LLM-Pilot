using System;
using System.Collections.Generic;
using System.Linq;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// IA04: the four outcome states of one inference request issued by LLM-PILOT.
/// <see cref="Unknown"/> means "n/a": the value is missing or not understood and is therefore
/// never reported as a normal end. This is a classification of Ollama's own <c>done_reason</c>
/// field plus the transport result - it is not an independent measurement.
/// </summary>
public enum InferenceOutcomeKind
{
    /// <summary>n/a - no value or an unknown value.</summary>
    Unknown = 0,
    /// <summary>done_reason = "stop": the model ended normally.</summary>
    NormalEnd = 1,
    /// <summary>done_reason = "length": the token limit was reached.</summary>
    LengthLimit = 2,
    /// <summary>done_reason = "abort": generation was aborted.</summary>
    Aborted = 3,
    /// <summary>Transport/runtime failure: no usable done_reason at all.</summary>
    Error = 4,
}

/// <summary>IA04: classification of a single request.</summary>
public static class InferenceOutcome
{
    /// <summary>
    /// Map Ollama's <c>done_reason</c> plus the request status onto one of the four states.
    /// A failed request is always <see cref="InferenceOutcomeKind.Error"/>; a successful request
    /// without a recognised <c>done_reason</c> stays <see cref="InferenceOutcomeKind.Unknown"/> (n/a).
    /// Matching is case-insensitive and ignores surrounding whitespace.
    /// </summary>
    public static InferenceOutcomeKind Classify(string? doneReason, bool success, string? error = null)
    {
        if (!success || !string.IsNullOrWhiteSpace(error)) return InferenceOutcomeKind.Error;
        switch ((doneReason ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "stop": return InferenceOutcomeKind.NormalEnd;
            case "length": return InferenceOutcomeKind.LengthLimit;
            case "abort": return InferenceOutcomeKind.Aborted;
            default: return InferenceOutcomeKind.Unknown;
        }
    }

    /// <summary>Display label; "n/a" for unknown values.</summary>
    public static string Label(InferenceOutcomeKind kind, string language = "en")
    {
        bool de = language.StartsWith("de", StringComparison.OrdinalIgnoreCase);
        return kind switch
        {
            InferenceOutcomeKind.NormalEnd => de ? "normal" : "normal",
            InferenceOutcomeKind.LengthLimit => de ? "Längenlimit" : "length limit",
            InferenceOutcomeKind.Aborted => de ? "Abbruch" : "aborted",
            InferenceOutcomeKind.Error => de ? "Fehler" : "error",
            _ => "n/a",
        };
    }
}

/// <summary>
/// IA04: outcome distribution for one model over a defined reference period. Rates are null when the
/// sample is empty; they are never 0 for "no data". <see cref="N"/> is the sample size of the period.
/// </summary>
public sealed record InferenceOutcomeStats
{
    public required string Model { get; init; }

    /// <summary>
    /// v0.9.0: backend this group belongs to ("n/a" when the source is unknown). Rates are computed over this
    /// backend's requests only; values of another backend are never mixed in.
    /// </summary>
    public string BackendId { get; init; } = "";

    public int N { get; init; }
    public int NormalEnd { get; init; }
    public int LengthLimit { get; init; }
    public int Aborted { get; init; }
    public int Errors { get; init; }
    public int Unknown { get; init; }
    public DateTimeOffset? First { get; init; }
    public DateTimeOffset? Last { get; init; }

    /// <summary>Share of requests that hit the token limit (0..1), null without samples.</summary>
    public double? TruncationRate => N > 0 ? (double)LengthLimit / N : null;

    /// <summary>Share of requests that failed (0..1), null without samples.</summary>
    public double? ErrorRate => N > 0 ? (double)Errors / N : null;

    /// <summary>Human readable "n = 12" style sample size.</summary>
    public string SampleText => $"n={N}";

    public string PeriodText => First is DateTimeOffset f && Last is DateTimeOffset l
        ? $"{f:yyyy-MM-dd HH:mm:ss} - {l:HH:mm:ss}"
        : "n/a";
}

/// <summary>IA04: aggregation of completed requests into per-model outcome statistics.</summary>
public static class InferenceOutcomeAggregator
{
    /// <summary>
    /// Group completed requests by model and count the four states plus the unknown ones.
    /// Models are returned in first-seen order; the period is the observed time span.
    /// </summary>
    public static IReadOnlyList<InferenceOutcomeStats> ByModel(IReadOnlyList<InferenceResult> completed)
    {
        var order = new List<string>();
        var map = new Dictionary<string, InferenceOutcomeStats>(StringComparer.Ordinal);
        foreach (var r in completed ?? Array.Empty<InferenceResult>())
        {
            var model = string.IsNullOrWhiteSpace(r.Model) ? "n/a" : r.Model;
            if (!map.TryGetValue(model, out var s))
            {
                s = new InferenceOutcomeStats { Model = model };
                map[model] = s;
                order.Add(model);
            }
            map[model] = Add(map[model], r);
        }
        return order.Select(m => map[m]).ToArray();
    }

    /// <summary>
    /// v0.9.0: groups completed requests by **model and backend**. Requests of different backends never form
    /// one population - a backend that only served a subset of the models is reported separately instead of
    /// being averaged into a merged rate. An empty backend identifier becomes "n/a" and stays its own group.
    /// </summary>
    public static IReadOnlyList<InferenceOutcomeStats> ByModelAndBackend(IReadOnlyList<InferenceResult> completed)
    {
        var order = new List<string>();
        var map = new Dictionary<string, InferenceOutcomeStats>(StringComparer.Ordinal);
        foreach (var r in completed ?? Array.Empty<InferenceResult>())
        {
            var model = string.IsNullOrWhiteSpace(r.Model) ? "n/a" : r.Model;
            var backend = PerformanceStats.BackendKey(r.BackendId);
            var key = model + "\u0000" + backend;
            if (!map.TryGetValue(key, out var s))
            {
                s = new InferenceOutcomeStats { Model = model, BackendId = backend };
                map[key] = s;
                order.Add(key);
            }
            map[key] = Add(map[key], r);
        }
        return order.Select(k => map[k]).ToArray();
    }

    private static InferenceOutcomeStats Add(InferenceOutcomeStats s, InferenceResult r)
    {
        var kind = r.Outcome;
        return s with
        {
            N = s.N + 1,
            NormalEnd = s.NormalEnd + (kind == InferenceOutcomeKind.NormalEnd ? 1 : 0),
            LengthLimit = s.LengthLimit + (kind == InferenceOutcomeKind.LengthLimit ? 1 : 0),
            Aborted = s.Aborted + (kind == InferenceOutcomeKind.Aborted ? 1 : 0),
            Errors = s.Errors + (kind == InferenceOutcomeKind.Error ? 1 : 0),
            Unknown = s.Unknown + (kind == InferenceOutcomeKind.Unknown ? 1 : 0),
            First = s.First is DateTimeOffset f ? (r.Timestamp < f ? r.Timestamp : f) : r.Timestamp,
            Last = s.Last is DateTimeOffset l ? (r.Timestamp > l ? r.Timestamp : l) : r.Timestamp,
        };
    }
}
