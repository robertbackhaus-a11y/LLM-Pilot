using System;
using System.Collections.Generic;

namespace LLM_Pilot.Core.Diagnostics;

/// <summary>
/// How firmly a finding is backed by observed data. The three states are mutually exclusive and are
/// never collapsed: a finding that could not be evaluated is <see cref="NotDetermineable"/> ("N"),
/// never "unauffaellig".
/// </summary>
public enum DiagnosticFindingStatus
{
    /// <summary>The documented condition was met by measured samples in the window.</summary>
    Confirmed,
    /// <summary>Only indirect evidence exists (e.g. the underlying signal is not collected).</summary>
    Suspected,
    /// <summary>Not determinable: too few samples, empty history or a missing source.</summary>
    NotDetermineable,
}

/// <summary>Identity of the object a finding is about (GPU index, backend id, host).</summary>
public readonly record struct DiagnosticTarget(string Kind, string Id)
{
    public static DiagnosticTarget Host => new("host", "");
    public static DiagnosticTarget Gpu(int index) => new("gpu", index.ToString());
    public static DiagnosticTarget Backend(string backendId) => new("backend", backendId ?? "");
    public string Describe() => string.IsNullOrEmpty(Id) ? Kind : Kind + ":" + Id;
}

/// <summary>
/// One deterministic result of one rule. <see cref="MessageKey"/> is a language-neutral key resolved by
/// the UI (see Strings.cs); <see cref="Values"/> carries the measurements that triggered it. Missing
/// measurements are stored as <c>null</c> and are never replaced by 0.
/// </summary>
public sealed record DiagnosticFinding
{
    public required string RuleId { get; init; }
    public required DiagnosticTarget Target { get; init; }
    public required DiagnosticFindingStatus Status { get; init; }
    /// <summary>Key of the plain-language statement (de/en), e.g. "diag.gpu.compute.confirmed".</summary>
    public required string MessageKey { get; init; }
    /// <summary>Measurements that triggered the finding; null value = not reported.</summary>
    public IReadOnlyDictionary<string, double?> Values { get; init; } = new Dictionary<string, double?>();
    /// <summary>Number of samples actually observed for the rule (never an interpolated count).</summary>
    public int SampleCount { get; init; }
    /// <summary>Documented reason for an N finding (missing source, sample below minimum, ...).</summary>
    public string? NotDetermineableReason { get; init; }
    /// <summary>
    /// True when enough samples were evaluated and the condition was not met. The status stays
    /// <see cref="DiagnosticFindingStatus.NotDetermineable"/>, because one unmet condition is no proof of health.
    /// </summary>
    public bool ConditionNotMet { get; init; }
    public DateTimeOffset ObservedAt { get; init; } = DateTimeOffset.Now;

    public bool IsConfirmed => Status == DiagnosticFindingStatus.Confirmed;
}
