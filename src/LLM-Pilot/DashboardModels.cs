using System;
using System.Collections.Generic;
using System.Windows;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot;

/// <summary>Display wrapper for an installed model row (/api/tags).</summary>
public sealed class InstalledModelRow
{
    private readonly OllamaInstalledModel _m;
    public InstalledModelRow(OllamaInstalledModel m) => _m = m;

    public string DisplayName => _m.DisplayName;
    public string SizeText => Fmt.Bytes(_m.Size);
    public string QuantText => _m.Details?.QuantizationLevel ?? "-";
    public string ParamText => _m.Details?.ParameterSize ?? "-";
    public string ContextText => Fmt.Count(_m.Details?.ContextLength);
    public string ModifiedText => Fmt.Modified(_m.ModifiedAt);
}

/// <summary>Display wrapper for a loaded model row (/api/ps).</summary>
public sealed class LoadedModelRow
{
    private readonly OllamaLoadedModel _m;
    public LoadedModelRow(OllamaLoadedModel m) => _m = m;

    public string Name => _m.Name ?? _m.Model ?? "?";
    public string DisplayName => _m.DisplayName;
    public string SizeText => Fmt.Bytes(_m.Size);
    public string SizeVramText => Fmt.Bytes(_m.SizeVram);
    public string ContextText => Fmt.Count(_m.ContextLength);
    public string ExpiresText => _m.SecondsUntilExpiry is double s ? Fmt.Duration(s) : "-";
}

/// <summary>
/// UX01: one row per model name in the shared model overview. A model that is currently loaded
/// (/api/ps) is merged into its installed entry (/api/tags) so the dashboard shows a single list
/// with the load state, VRAM usage, quantisation/context information and the row actions.
/// </summary>
public sealed class ModelRow
{
    private readonly OllamaInstalledModel? _installed;
    private readonly OllamaLoadedModel? _loaded;

    public ModelRow(string name, OllamaInstalledModel? installed, OllamaLoadedModel? loaded)
    {
        Name = name;
        _installed = installed;
        _loaded = loaded;
    }

    /// <summary>Model identifier used for the load/unload actions.</summary>
    public string Name { get; }

    public OllamaInstalledModel? Installed => _installed;

    /// <summary>Expected VRAM of a model that is not loaded; null while unknown.</summary>
    public VramEstimate? Estimate { get; set; }

    /// <summary>False for a server that cannot download or delete models itself.</summary>
    public bool CanManageFiles { get; init; } = true;
    public Visibility ManageVisibility => CanManageFiles ? Visibility.Visible : Visibility.Collapsed;

    public string UpdateTip => Strings.Get("Update this model");
    public string DeleteTip => Strings.Get("Delete model");

    public string? EstimateTooltip => Estimate is not { } e ? null
        : string.Format(Strings.Get("vram.detail"), Fmt.Count(e.ContextTokens), Fmt.Bytes(e.WeightBytes), Fmt.Bytes(e.ContextBytes),
              Fmt.Bytes(VramEstimate.WorkingBytes), Math.Round(e.AvailableBytes / 1073741824.0) + " GiB")
          + (e.Fit == VramFit.TooLarge ? Environment.NewLine + Strings.Get("vram.partial") : "")
          + (e.LargestContext > 0 ? Environment.NewLine + string.Format(Strings.Get("vram.largest"), Fmt.Count(e.LargestContext / 1024 * 1024)) : "");

    /// <summary>Everything the row shows, to notice a change.</summary>
    public string Signature => string.Join("|", DisplayName, StateText, SizeText, VramText, CpuShareText, QuantText, ParamText, ContextText,
        ModifiedText, ExpiresText, EstimateTooltip, CanManageFiles);

    public bool IsLoaded => _loaded is not null;
    public bool IsInstalled => _installed is not null;

    public string DisplayName => _loaded?.DisplayName ?? _installed?.DisplayName ?? Name;
    public string StateText => Strings.Get(IsLoaded ? "loaded" : Estimate is { } e ? "vram." + e.Fit : "not loaded");
    public string SizeText => _loaded is not null ? Fmt.Bytes(_loaded.Size) : Fmt.Bytes(_installed?.Size);

    /// <summary>VRAM occupied by this model, or the estimate ("≈") while it is not resident.</summary>
    public string VramText => _loaded is not null ? Fmt.Bytes(_loaded.SizeVram) : Estimate is { } e ? "≈ " + Fmt.Bytes(e.TotalBytes) : "-";

    /// <summary>Part of the model that did not fit into VRAM and runs on the CPU; "-" while it is not resident.</summary>
    public string CpuShareText => _loaded is null ? "-" : Fmt.Pct(_loaded.CpuShare * 100);

    public string QuantText => (_loaded?.Details ?? _installed?.Details)?.QuantizationLevel ?? "-";
    public string ParamText => (_loaded?.Details ?? _installed?.Details)?.ParameterSize ?? "-";
    public string ContextText => Fmt.Count(_loaded?.ContextLength ?? _installed?.Details?.ContextLength);
    public string ModifiedText => Fmt.Modified(_installed?.ModifiedAt);
    public string ExpiresText => _loaded?.SecondsUntilExpiry is double s ? Fmt.Duration(s) : "-";

    public string LoadText => Strings.Get("Load");
    public string UnloadText => Strings.Get("Unload");

    /// <summary>Row actions are only meaningful for the current state.</summary>
    public Visibility LoadVisibility => IsLoaded ? Visibility.Collapsed : Visibility.Visible;
    public Visibility UnloadVisibility => IsLoaded ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>Display wrapper for one TCP connection to the Ollama port (F06).</summary>
public sealed class ConnectionRow
{
    private readonly LLM_Pilot.Core.Network.OllamaConnectionInfo _c;
    public ConnectionRow(LLM_Pilot.Core.Network.OllamaConnectionInfo c) => _c = c;

    public string State => Strings.Get(_c.IsEstablished ? "Established" : "Inactive TCP state");
    public string ScopeText => _c.Scope switch
    {
        LLM_Pilot.Core.Network.ConnectionScope.Local => Strings.Get("local"),
        LLM_Pilot.Core.Network.ConnectionScope.PrivateNetwork => Strings.Get("private network"),
        _ => Strings.Get("remote"),
    };
    public string LocalText => $"{_c.LocalAddress}:{_c.LocalPort}";
    public string RemoteText => $"{_c.RemoteAddress}:{_c.RemotePort}";
    public string ProcessText => Strings.Get(_c.ProcessText);

    /// <summary>True when the owning process is LLM-PILOT itself (hidden by the default filter).</summary>
    public bool IsOwnProcess => _c.IsOwnProcess;

    /// <summary>UX03: a TCP connection is not a running inference; it only proves an open socket.</summary>
    public string NoteText => _c.IsOwnProcess
        ? Strings.Get("own LLM-PILOT connection - not an inference")
        : Strings.Get("TCP connection only - not a running inference");
}

/// <summary>
/// DG01: display wrapper for one rule finding. A missing source is shown as "N" with its reason, never as "okay".
/// </summary>
public sealed class DiagnosticFindingRow
{
    private readonly LLM_Pilot.Core.Diagnostics.DiagnosticFinding _f;
    private readonly string? _backendLabel;

    /// <param name="backendLabel">Name and address of the backend the finding is about; null shows its id.</param>
    public DiagnosticFindingRow(LLM_Pilot.Core.Diagnostics.DiagnosticFinding f, string? backendLabel = null)
    {
        _f = f;
        _backendLabel = backendLabel;
    }

    public string RuleId => _f.RuleId;
    public string RuleText => Strings.IsKnown("diag.rule." + RuleId) ? Strings.Get("diag.rule." + RuleId) : RuleId;
    public string TargetText => _backendLabel ?? Strings.Get(_f.Target.Describe());

    public string StateText => _f.Status switch
    {
        LLM_Pilot.Core.Diagnostics.DiagnosticFindingStatus.Confirmed => Strings.Get("diag.state.confirmed"),
        LLM_Pilot.Core.Diagnostics.DiagnosticFindingStatus.Suspected => Strings.Get("diag.state.suspected"),
        _ => Strings.Get(_f.ConditionNotMet ? "diag.state.notmet" : "diag.state.n")
    };

    public string FindingText
    {
        get
        {
            if (!_f.ConditionNotMet && !string.IsNullOrWhiteSpace(_f.NotDetermineableReason)) return Reason(_f.NotDetermineableReason);
            var measured = Measured();
            if (_f.ConditionNotMet) return measured ?? Strings.Get("diag.condition.notmet");
            if (measured is null) return Strings.Get(_f.MessageKey);
            return _f.MessageKey == "diag.condition.met" ? measured : Strings.Get(_f.MessageKey) + ": " + measured;
        }
    }

    /// <summary>The measurement next to its limit, or null for a finding without them.</summary>
    private string? Measured()
    {
        string? Pair(string text, string value, string limit, string unit)
            => _f.Values.GetValueOrDefault(value) is double v && _f.Values.GetValueOrDefault(limit) is double l
                ? Strings.Get(text, Number(v) + unit, Number(l) + unit) : null;
        // One decimal, so that a value just below its limit does not look as if it had reached it.
        static string Number(double value) => LLM_Pilot.Core.Formatting.Format.Number(value, "#,0.#");

        return RuleId switch
        {
            "DG02.thermal" => Pair("diag.value.mean", "mean", "threshold", " °C"),
            "DG02.throttle.power" or "DG02.throttle.thermal" => Pair("diag.value.throttled", "mean", "threshold", " %"),
            "DG04.thrashing" => Pair("diag.value.transitions", "transitions", "transitions.threshold", ""),
            "DG05.backend.availability" => Pair("diag.value.availability", "availability.percent", "availability.threshold", " %"),
            "DG05.backend.latency" => Pair("diag.value.mean", "latency.mean.ms", "latency.threshold.ms", " ms"),
            _ => Pair("diag.value.mean", "mean", "threshold", " %"),
        };
    }

    /// <summary>The rules state their reason in English for logs and exports; the common ones are translated here.</summary>
    private string Reason(string reason)
    {
        var text = reason.StartsWith("N: ", StringComparison.Ordinal) ? reason[3..] : reason;
        var minimum = System.Text.RegularExpressions.Regex.Match(text, @"minimum of (\d+)$");
        return minimum.Success
            ? Strings.Get("too few samples: {0} of at least {1}", _f.SampleCount, minimum.Groups[1].Value)
            : Strings.Message(text);
    }

    /// <summary>Everything the row shows, to notice a change.</summary>
    public string Text => string.Join("|", RuleText, TargetText, StateText, FindingText, SampleText);

    public string SampleText => _f.SampleCount <= 0 ? LLM_Pilot.Core.Formatting.Format.Na : Fmt.Count(_f.SampleCount);
}

/// <summary>Display wrapper for one completed request LLM-PILOT issued itself (F05).</summary>
public sealed class InferenceRow
{
    private readonly InferenceResult _r;
    private readonly long? _contextWindow;
    public InferenceRow(InferenceResult r) : this(r, null) { }

    /// <param name="contextWindow">
    /// IA03: configured context window of the model (from <c>/api/ps</c>), shown as a separate *configuration*
    /// column. It is never used as the used-context figure; null keeps that column "n/a".
    /// </param>
    public InferenceRow(InferenceResult r, long? contextWindow)
    {
        _r = r;
        _contextWindow = contextWindow;
    }

    public string Model => _r.Model;
    public string StatusText => _r.Success ? "ok" : Strings.Get("error") + ": " + Strings.Message(_r.Error ?? "unknown");

    /// <summary>IA04: raw done_reason as reported by Ollama; "n/a" when the field is missing.</summary>
    public string DoneReasonText => string.IsNullOrWhiteSpace(_r.DoneReason) ? LLM_Pilot.Core.Formatting.Format.Na : _r.DoneReason;

    /// <summary>IA04: the four-state classification; unknown stays "n/a", never "normal".</summary>
    public string OutcomeText => InferenceOutcome.Label(_r.Outcome, Strings.Current.ToString());

    /// <summary>IA02: prompt_eval_cached_count; "n/a" when Ollama did not deliver the field.</summary>
    public string CachedText => Fmt.Count(_r.PromptEvalCachedCount);

    /// <summary>
    /// IA03: length of the <c>context[]</c> array Ollama returned for this request - the only measured basis
    /// for context utilisation. "n/a" when the field is absent; never replaced by the configured window.
    /// </summary>
    public string ContextUsedText => Fmt.Count(_r.ContextTokenCount);

    /// <summary>IA03: configured context window of the model; "n/a" when unknown. A configuration, not usage.</summary>
    public string ContextWindowText => Fmt.Count(_contextWindow);

    /// <summary>IA03: utilisation = used/window, "n/a" whenever either basis is missing.</summary>
    public string ContextUtilText => Fmt.Rate(_r.ContextUsage.Fraction);

    /// <summary>IA03: basis note for the row - which figures are measured and which are configuration.</summary>
    public string ContextBasisText => _r.ContextTokenCount is null
        ? Strings.Get("context basis: n/a - Ollama delivered no context[] for this request")
        : _contextWindow is long w && w > 0
            ? Strings.Get("context basis: measured context[] tokens vs. configured window")
            : Strings.Get("context basis: measured context[] tokens, window unknown (model not loaded)");
    public string PromptTokensText => Fmt.Count(_r.PromptEvalCount);
    public string CompletionTokensText => Fmt.Count(_r.EvalCount);
    public string GenTokensPerSecText => Fmt.Tps(_r.GenerationTokensPerSecond);
    public string PromptTokensPerSecText => Fmt.Tps(_r.PromptTokensPerSecond);
    /// <summary>
    /// IA06: time to first content chunk; "n/a" for non-streaming requests, which never deliver a first chunk.
    /// It is shown separately from the load and total durations.
    /// </summary>
    public string TtftText => Fmt.Ms(_r.FirstTokenMs);

    public string TotalText => Fmt.Seconds(_r.TotalSeconds);
    public string LoadText => Fmt.Seconds(_r.LoadSeconds);

    /// <summary>GPU energy of this request; "n/a" when it was too short to measure.</summary>
    public string EnergyText => _r.Energy is { } e ? LLM_Pilot.Core.Formatting.Format.Number(e.ComparableWh, "0.0000") + " Wh" : LLM_Pilot.Core.Formatting.Format.Na;
    public string WhenText => LLM_Pilot.Core.Formatting.Format.Time(_r.Timestamp.LocalDateTime);

    /// <summary>IA06: "streamed" / "non-streaming" marker so the TTFT column is not read as missing data.</summary>
    public string StreamText => _r.Streamed ? "stream" : "no stream";
}

/// <summary>
/// ST01: thin facade over <see cref="LLM_Pilot.Core.Formatting.Format"/>, kept so that the existing call sites in
/// the UI layer do not change. Every unit and number format is defined once, in Core.Formatting.Format;
/// this class only forwards. Missing values stay "n/a" and are never rendered as 0.
/// </summary>
public static class Fmt
{
    public static string Bytes(long? bytes) => LLM_Pilot.Core.Formatting.Format.Bytes(bytes);

    public static string Count(long? n) => LLM_Pilot.Core.Formatting.Format.Count(n);

    public static string Count(int? n) => LLM_Pilot.Core.Formatting.Format.Count(n);

    /// <summary>IA04: a rate as percentage; "n/a" when there is no sample (never 0 for "no data").</summary>
    public static string Rate(double? value) => LLM_Pilot.Core.Formatting.Format.Rate(value);

    public static string Duration(double? seconds) => LLM_Pilot.Core.Formatting.Format.Duration(seconds);

    public static string Pct(double? value) => LLM_Pilot.Core.Formatting.Format.Pct(value);

    public static string Watts(double? value) => LLM_Pilot.Core.Formatting.Format.Watts(value);

    public static string Temp(double? value) => LLM_Pilot.Core.Formatting.Format.Temp(value);

    public static string Mhz(int? value) => LLM_Pilot.Core.Formatting.Format.Mhz(value);

    /// <summary>v0.9.0: throughput value; "n/a" when there is no sample (never 0 for "no data").</summary>
    public static string Tps(double? value) => LLM_Pilot.Core.Formatting.Format.Tps(value);

    /// <summary>v0.9.0: duration in milliseconds; "n/a" when there is no sample (never 0 for "no data").</summary>
    public static string Ms(double? value) => LLM_Pilot.Core.Formatting.Format.Ms(value);

    public static string Seconds(double? value) => LLM_Pilot.Core.Formatting.Format.Seconds(value);

    public static string Price(double? value, string? currency) => LLM_Pilot.Core.Formatting.Format.Price(value, currency);

    public static string Modified(DateTimeOffset? value) => LLM_Pilot.Core.Formatting.Format.Modified(value);
}
