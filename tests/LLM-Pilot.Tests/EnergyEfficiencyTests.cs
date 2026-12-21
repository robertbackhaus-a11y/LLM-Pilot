using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Metrics;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// EC05: every efficiency figure and every "no basis" case. A missing basis must render as
/// n/a (null), never as 0.
/// </summary>
public class EnergyEfficiencyTests
{
    private static EnergyEfficiency Compute(long? requests, long? tokens, double? wh, double? price, string? currency = "EUR")
        => EnergyEfficiencyCalculator.Compute(new EnergyEfficiencyBasis
        {
            RequestCount = requests,
            GeneratedTokens = tokens,
            EnergyWh = wh,
            PricePerKwh = price,
            Currency = currency,
        });

    [Fact]
    public void WhPerRequest_needs_requests_and_energy()
    {
        var eff = Compute(requests: 4, tokens: 800, wh: 2.0, price: 0.3);
        Assert.Equal(0.5, eff.WhPerRequest!.Value, 6); // 2 Wh / 4 requests
    }

    [Fact]
    public void WhPer1kTokens_and_TokensPerKwh()
    {
        var eff = Compute(requests: 1, tokens: 2000, wh: 4.0, price: 0.3);
        Assert.Equal(2.0, eff.WhPer1kTokens!.Value, 6);   // 4 Wh / 2k tokens
        Assert.Equal(500000.0, eff.TokensPerKwh!.Value, 6); // 2000 tokens / 0.004 kWh
    }

    [Fact]
    public void CostPer1k_and_1M_Tokens()
    {
        var eff = Compute(requests: 1, tokens: 1_000_000, wh: 1000.0, price: 0.30);
        // total cost = 1000 Wh / 1000 * 0.30 = 0.30 EUR
        Assert.Equal(0.30, eff.TotalCost!.Value, 6);
        // 1M tokens cost 0.30 EUR; 1k tokens cost 0.30/1000 = 0.0003 EUR
        Assert.Equal(0.30, eff.CostPer1mTokens!.Value, 6);
        Assert.Equal(0.0003, eff.CostPer1kTokens!.Value, 9);
    }

    [Fact]
    public void CostPer1kTokens_is_exact()
    {
        var eff = Compute(requests: 1, tokens: 1000, wh: 1000.0, price: 0.30);
        // total cost 0.30 EUR over 1k tokens => 0.30 EUR / 1k tokens
        Assert.Equal(0.30, eff.CostPer1kTokens!.Value, 6);
        Assert.Equal(0.30, eff.CostPer1mTokens!.Value / 1000.0, 6);
    }

    [Fact]
    public void NoRequests_no_energy_all_na_never_zero()
    {
        var eff = Compute(requests: 0, tokens: 0, wh: null, price: null);
        Assert.Null(eff.WhPerRequest);
        Assert.Null(eff.WhPer1kTokens);
        Assert.Null(eff.TokensPerKwh);
        Assert.Null(eff.CostPer1kTokens);
        Assert.Null(eff.CostPer1mTokens);
        Assert.Null(eff.TotalCost);
    }

    [Fact]
    public void Zero_energy_is_a_real_zero_for_request_but_na_for_per_kwh()
    {
        // wh = 0 is an observed value: Wh/request is a real 0, but tokens/kWh divides by it -> n/a.
        var eff = Compute(requests: 2, tokens: 100, wh: 0.0, price: 0.3);
        Assert.Equal(0.0, eff.WhPerRequest!.Value, 6);
        Assert.Null(eff.TokensPerKwh); // division guard
    }

    [Fact]
    public void TokensPerKwh_is_null_when_energy_is_zero()
    {
        var eff = Compute(requests: 2, tokens: 100, wh: 0.0, price: 0.3);
        Assert.Null(eff.TokensPerKwh); // division guard
    }

    [Fact]
    public void Missing_price_leaves_cost_na_but_energy_figures_present()
    {
        var eff = Compute(requests: 4, tokens: 800, wh: 2.0, price: null);
        Assert.NotNull(eff.WhPerRequest);
        Assert.NotNull(eff.WhPer1kTokens);
        Assert.Null(eff.CostPer1kTokens);
        Assert.Null(eff.CostPer1mTokens);
    }

    [Fact]
    public void Null_basis_yields_all_na()
    {
        var eff = EnergyEfficiencyCalculator.Compute(null);
        Assert.Null(eff.WhPerRequest);
        Assert.Null(eff.TotalCost);
    }

    [Fact]
    public void ForeignLoadCaveat_lists_other_processes_only()
    {
        var own = Environment.ProcessId;
        var procs = new[]
        {
            new GpuProcessInfo(own, 100, "LLM-Pilot"),
            new GpuProcessInfo(9999, 200, "OtherApp"),
        };
        var caveat = EnergyEfficiencyCalculator.ForeignLoadCaveat(procs, own);
        Assert.NotNull(caveat);
        Assert.Contains("OtherApp", caveat);
        Assert.DoesNotContain("LLM-Pilot", caveat);
    }

    [Fact]
    public void ForeignLoadCaveat_null_when_only_own_process()
    {
        var own = Environment.ProcessId;
        var procs = new[] { new GpuProcessInfo(own, 100, "LLM-Pilot") };
        Assert.Null(EnergyEfficiencyCalculator.ForeignLoadCaveat(procs, own));
    }

    [Fact]
    public void ForeignLoadCaveat_null_when_no_processes()
    {
        Assert.Null(EnergyEfficiencyCalculator.ForeignLoadCaveat(System.Array.Empty<GpuProcessInfo>(), 1));
    }
}
