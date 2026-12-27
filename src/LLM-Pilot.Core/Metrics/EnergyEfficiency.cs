using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// EC05: the raw basis of the efficiency figures. Every member is nullable on purpose - <c>null</c>
/// means "no basis was observed", which is rendered as <c>n/a</c> and never as 0.
/// </summary>
public sealed record EnergyEfficiencyBasis
{
    /// <summary>Number of completed requests LLM-PILOT itself triggered (InferenceTracker.CompletedCount).</summary>
    public long? RequestCount { get; init; }

    /// <summary>Sum of completion tokens over those requests (InferenceTracker.TotalEvalCount).</summary>
    public long? GeneratedTokens { get; init; }

    /// <summary>Integrated energy in Wh (GPU telemetry only); null while NVML is silent.</summary>
    public double? EnergyWh { get; init; }

    /// <summary>Price per kWh that is in force; null when no price is configured.</summary>
    public double? PricePerKwh { get; init; }

    /// <summary>Currency label of the price.</summary>
    public string? Currency { get; init; }
}

/// <summary>
/// EC05: the efficiency figures over the requests LLM-PILOT triggered itself and the energy the GPU
/// telemetry integrated for them. All values are derived; none of them is a whole-system figure, so
/// every GPU-derived number is labelled "GPU only" in the UI. A figure stays <c>null</c> (displayed
/// as "n/a") whenever its basis is missing - it is never defaulted to zero.
/// </summary>
public sealed record EnergyEfficiency
{
    /// <summary>Wh per measurable request; null without requests or without energy.</summary>
    public double? WhPerRequest { get; init; }

    /// <summary>Wh per 1,000 generated tokens; null without tokens or without energy.</summary>
    public double? WhPer1kTokens { get; init; }

    /// <summary>Generated tokens per kWh; null without tokens or without energy.</summary>
    public double? TokensPerKwh { get; init; }

    /// <summary>Cost per 1,000 generated tokens; null without tokens, energy or price.</summary>
    public double? CostPer1kTokens { get; init; }

    /// <summary>Cost per 1,000,000 generated tokens; null without tokens, energy or price.</summary>
    public double? CostPer1mTokens { get; init; }

    /// <summary>Total cost of the observed energy in the configured currency; null without basis.</summary>
    public double? TotalCost { get; init; }

    /// <summary>Currency label of the cost figures; "n/a" when none is known.</summary>
    public string Currency { get; init; } = EfficiencyText.Na;

    private static string Num(double? value, string format) =>
        value is double v ? v.ToString(format, CultureInfo.InvariantCulture) : EfficiencyText.Na;

    public string FormatWhPerRequest() => Num(WhPerRequest, "0.000") + " Wh/request";
    public string FormatWhPer1kTokens() => Num(WhPer1kTokens, "0.000") + " Wh/1k tokens";
    public string FormatTokensPerKwh() => Num(TokensPerKwh, "0.0") + " tokens/kWh";
    public string FormatCostPer1kTokens() => Num(CostPer1kTokens, "0.0000") + " " + Currency + "/1k tokens";
    public string FormatCostPer1mTokens() => Num(CostPer1mTokens, "0.0000") + " " + Currency + "/1M tokens";

    /// <summary>
    /// Single-line summary of all five figures for the energy area. GPU-derived figures are marked
    /// "GPU only"; figures without a basis are "n/a" and never 0.
    /// </summary>
    public string Describe()
        => $"efficiency (GPU only): {FormatWhPerRequest()} · {FormatWhPer1kTokens()} · {FormatTokensPerKwh()} · " +
           $"cost {FormatCostPer1kTokens()} · {FormatCostPer1mTokens()}";
}

/// <summary>Shared "no basis" label. Kept internal so UI and core agree on the exact text.</summary>
internal static class EfficiencyText
{
    public const string Na = "n/a";
}

/// <summary>
/// EC05: pure computation of the efficiency figures. Kept free of UI, NVML and file access so that
/// every formula and every "no basis" case can be unit-tested.
/// </summary>
public static class EnergyEfficiencyCalculator
{
    /// <summary>
    /// Computes the efficiency figures from the observed basis. Rules:
    /// <list type="bullet">
    /// <item>Wh/request needs at least one request and an energy value (null energy = no sample).</item>
    /// <item>Wh/1k tokens and tokens/kWh need at least one generated token and an energy value.</item>
    /// <item>Cost figures additionally need a price; currencies are never blended.</item>
    /// <item>A missing basis yields <c>null</c>, never 0 - 0 only comes from real inputs.</item>
    /// </list>
    /// </summary>
    public static EnergyEfficiency Compute(EnergyEfficiencyBasis? basis)
    {
        if (basis is null) return new EnergyEfficiency();
        var requests = basis.RequestCount is long r && r > 0 ? r : (long?)null;
        var tokens = basis.GeneratedTokens is long t && t > 0 ? t : (long?)null;
        var wh = basis.EnergyWh is double v && v >= 0 ? v : (double?)null;
        var price = basis.PricePerKwh is double p && p >= 0 ? p : (double?)null;
        var currency = string.IsNullOrWhiteSpace(basis.Currency) ? EfficiencyText.Na : basis.Currency;

        double? totalCost = wh is double w && price is double pr ? w / 1000.0 * pr : (double?)null;

        return new EnergyEfficiency
        {
            WhPerRequest = requests is long n && wh is double whv ? whv / n : (double?)null,
            WhPer1kTokens = tokens is long tk && wh is double whk ? whk / (tk / 1000.0) : (double?)null,
            TokensPerKwh = tokens is long t2 && wh is double wh2 && wh2 > 0 ? t2 / (wh2 / 1000.0) : (double?)null,
            CostPer1kTokens = tokens is long tk3 && totalCost is double c1 ? c1 / (tk3 / 1000.0) : (double?)null,
            CostPer1mTokens = tokens is long tk4 && totalCost is double c2 ? c2 / (tk4 / 1_000_000.0) : (double?)null,
            TotalCost = totalCost,
            Currency = currency,
        };
    }

    /// <summary>
    /// Caveat about simultaneous foreign GPU load, or null when nothing foreign is observable.
    /// Only used as a hint: the efficiency figures stay GPU-only and are never corrected by it.
    /// </summary>
    public static string? ForeignLoadCaveat(IEnumerable<LLM_Pilot.Core.Hardware.GpuProcessInfo>? processes, int? ownPid)
    {
        var names = ForeignProcesses(processes, ownPid);
        if (names.Count == 0) return null;
        return "caveat: other processes hold GPU memory (" + string.Join(", ", names) +
               ") - the energy of this GPU is shared, so the figures above are not attributable to LLM-PILOT alone";
    }

    /// <summary>Names of up to five other processes that hold GPU memory.</summary>
    public static IReadOnlyList<string> ForeignProcesses(IEnumerable<LLM_Pilot.Core.Hardware.GpuProcessInfo>? processes, int? ownPid)
        => (processes ?? Enumerable.Empty<LLM_Pilot.Core.Hardware.GpuProcessInfo>())
            .Where(p => p.Pid != (ownPid ?? Environment.ProcessId))
            .Select(p => p.ProcessName ?? ("pid " + p.Pid)).Distinct().Take(5).ToList();
}
