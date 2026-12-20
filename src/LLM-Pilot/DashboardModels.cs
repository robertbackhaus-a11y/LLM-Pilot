using System;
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
    public string ModifiedText => _m.ModifiedAt is DateTimeOffset d ? d.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "-";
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

/// <summary>Display wrapper for one TCP connection to the Ollama port (F06).</summary>
public sealed class ConnectionRow
{
    private readonly LLM_Pilot.Core.Network.OllamaConnectionInfo _c;
    public ConnectionRow(LLM_Pilot.Core.Network.OllamaConnectionInfo c) => _c = c;

    public string State => _c.State;
    public string ScopeText => _c.Scope switch
    {
        LLM_Pilot.Core.Network.ConnectionScope.Local => "local",
        LLM_Pilot.Core.Network.ConnectionScope.PrivateNetwork => "private network",
        _ => "remote",
    };
    public string LocalText => $"{_c.LocalAddress}:{_c.LocalPort}";
    public string RemoteText => $"{_c.RemoteAddress}:{_c.RemotePort}";
    public string ProcessText => _c.ProcessText;
}

/// <summary>Display wrapper for one completed request LLM-PILOT issued itself (F05).</summary>
public sealed class InferenceRow
{
    private readonly InferenceResult _r;
    public InferenceRow(InferenceResult r) => _r = r;

    public string Model => _r.Model;
    public string StatusText => _r.Success ? "ok" : "error: " + (_r.Error ?? "unknown");
    public string PromptTokensText => Fmt.Count(_r.PromptEvalCount);
    public string CompletionTokensText => Fmt.Count(_r.EvalCount);
    public string GenTokensPerSecText => _r.GenerationTokensPerSecond is double g ? g.ToString("0.#") : "n/a";
    public string PromptTokensPerSecText => _r.PromptTokensPerSecond is double p ? p.ToString("0.#") : "n/a";
    public string TotalText => _r.TotalSeconds is double t ? t.ToString("0.00") + " s" : "n/a";
    public string LoadText => _r.LoadSeconds is double l ? l.ToString("0.00") + " s" : "n/a";
    public string WhenText => DateTime.Now.ToString("HH:mm:ss");
}

/// <summary>Formatting helpers shared by the dashboard rows; unknown values stay "n/a".</summary>
public static class Fmt
{
    public static string Bytes(long? bytes) => bytes is long b
        ? b >= 1073741824 ? (b / 1073741824.0).ToString("0.0") + " GiB"
        : (b / 1048576.0).ToString("0") + " MiB"
        : "n/a";

    public static string Count(long? n) => n is long v ? v.ToString("N0") : "n/a";

    public static string Duration(double seconds)
    {
        if (seconds <= 0) return "off";
        if (seconds < 60) return seconds.ToString("0") + " s";
        if (seconds < 3600) return (seconds / 60).ToString("0.#") + " min";
        return (seconds / 3600).ToString("0.#") + " h";
    }

    public static string Pct(double? value) => value is double v ? v.ToString("0.#") + " %" : "n/a";

    public static string Watts(double? value) => value is double v ? v.ToString("0.0") + " W" : "n/a";

    public static string Temp(double? value) => value is double v ? v.ToString("0") + " C" : "n/a";

    public static string Mhz(int? value) => value is int v ? v.ToString("N0") + " MHz" : "n/a";
}
