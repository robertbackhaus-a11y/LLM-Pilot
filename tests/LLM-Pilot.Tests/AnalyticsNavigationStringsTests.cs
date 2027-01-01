using LLM_Pilot;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// IA01: the "Analytics" navigation area owns the self-triggered inference view. Its labels and
/// tooltips are maintained in Strings.cs for both languages, so they are checked here.
/// </summary>
public class AnalyticsNavigationStringsTests
{
    private static string Translate(string key, UiLanguage language)
    {
        var previous = Strings.Current;
        try
        {
            Strings.Set(language);
            return Strings.Get(key);
        }
        finally
        {
            Strings.Set(previous);
        }
    }

    [Theory]
    [InlineData("Diagnostics", "Diagnostics", "Diagnose")]
    [InlineData("diag.state.confirmed", "issue found", "auffällig")]
    [InlineData("diag.state.suspected", "suspected issue", "Verdacht")]
    [InlineData("diag.state.n", "cannot be checked", "nicht prüfbar")]
    [InlineData("diag.state.notmet", "no issue", "unauffällig")]
    public void Diagnostics_labels_are_translated(string key, string english, string german)
    {
        Assert.Equal(english, Translate(key, UiLanguage.English));
        Assert.Equal(german, Translate(key, UiLanguage.German));
    }

    [Theory]
    [InlineData("Analytics", "Analytics", "Analyse")]
    [InlineData("Analytics (own requests only)", "Analytics (own requests only)", "Analyse (nur eigene Anfragen)")]
    [InlineData("Overview", "Overview", "\u00dcbersicht")]
    [InlineData("Energy & Costs", "Energy & Costs", "Energie & Kosten")]
    public void Navigation_labels_are_translated(string key, string english, string german)
    {
        Assert.Equal(english, Translate(key, UiLanguage.English));
        Assert.Equal(german, Translate(key, UiLanguage.German));
    }

    [Theory]
    [InlineData("Show the analytics view: own inference requests, sample size, n/a rules")]
    [InlineData("Show the hardware overview: KPIs, live history and client connections")]
    [InlineData("Show the energy and cost view")]
    [InlineData("Show the Ollama connection status and the model tables")]
    public void Navigation_tooltips_exist_in_both_languages(string key)
    {
        var english = Translate(key, UiLanguage.English);
        var german = Translate(key, UiLanguage.German);

        Assert.Equal(key, english);          // the XAML source text is the key
        Assert.False(string.IsNullOrWhiteSpace(german));
    }

    [Fact]
    public void Unknown_key_falls_back_to_the_key_itself()
    {
        Assert.Equal("no such label", Translate("no such label", UiLanguage.German));
    }
}
