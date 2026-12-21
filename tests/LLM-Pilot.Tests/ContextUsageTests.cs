using LLM_Pilot.Core.Metrics;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// IA03: context utilisation may only be computed from a stated basis. The used figure is the length of
/// the `context[]` array Ollama returns for the request itself; the configured context window is a
/// configuration value and must never be presented as the used context.
/// </summary>
public class ContextUsageTests
{
    [Fact]
    public void Unknown_has_no_basis_and_no_fraction()
    {
        var u = ContextUsage.Unknown;
        Assert.False(u.HasUsed);
        Assert.False(u.HasWindow);
        Assert.Null(u.Fraction);
    }

    [Fact]
    public void Missing_basis_stays_null_and_is_never_replaced_by_the_window()
    {
        var u = ContextUsage.Unknown.WithWindow(65536);
        Assert.False(u.HasUsed);
        Assert.True(u.HasWindow);
        Assert.Null(u.Fraction);
    }

    [Fact]
    public void Used_tokens_without_window_give_no_fraction()
    {
        var u = new ContextUsage(40, null);
        Assert.True(u.HasUsed);
        Assert.False(u.HasWindow);
        Assert.Null(u.Fraction);
    }

    [Fact]
    public void Fraction_is_used_over_window_only_when_both_bases_exist()
    {
        var u = new ContextUsage(40, 65536);
        Assert.True(u.HasUsed);
        Assert.True(u.HasWindow);
        Assert.Equal(40.0 / 65536.0, u.Fraction!.Value, 12);
    }

    [Fact]
    public void Zero_window_is_treated_as_unknown_not_as_infinite_usage()
    {
        var u = new ContextUsage(40, 0);
        Assert.False(u.HasWindow);
        Assert.Null(u.Fraction);
    }

    [Fact]
    public void InferenceRow_renders_n_a_when_the_context_basis_is_missing()
    {
        var row = new InferenceRow(MakeResult(null, null));
        Assert.Equal("n/a", row.ContextUsedText);
        Assert.Equal("n/a", row.ContextUtilText);
    }

    [Fact]
    public void InferenceRow_shows_measured_tokens_and_marks_unknown_window()
    {
        var row = new InferenceRow(MakeResult(40, null));
        Assert.Equal("40", row.ContextUsedText);
        Assert.Contains("n/a", row.ContextUtilText);
    }

    [Fact]
    public void InferenceRow_computes_utilisation_only_with_both_bases()
    {
        var row = new InferenceRow(MakeResult(40, 65536));
        // Utilisation is the percentage used/window (40/65536 ~= 0.06 %); it must be a real figure now.
        Assert.DoesNotContain("n/a", row.ContextUtilText);
        Assert.Contains("40", row.ContextUsedText);
        // The configured-window column is a separate configuration figure; it is not the used context.
    }

    [Fact]
    public void InferenceRow_never_shows_the_window_as_used_context()
    {
        // Window known, used unknown: the utilisation figure must stay "n/a", not the window.
        var row = new InferenceRow(MakeResult(null, 65536));
        Assert.Equal("n/a", row.ContextUtilText);
    }

    private static InferenceResult MakeResult(long? contextTokenCount, long? contextWindowTokens) => new()
    {
        Model = "test",
        Success = true,
        ContextTokenCount = contextTokenCount,
        ContextWindowTokens = contextWindowTokens,
    };
}
