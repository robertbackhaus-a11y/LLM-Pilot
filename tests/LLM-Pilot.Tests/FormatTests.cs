using System;
using System.Globalization;
using LLM_Pilot.Core.Formatting;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// ST01 acceptance: the central Format class is the single place for units and number formats.
/// It must render with the culture of the active UI language and must never turn a missing
/// measurement into "0".
/// </summary>
public class FormatTests : IDisposable
{
    public FormatTests() => Format.SetLanguage("en");
    public void Dispose() => Format.SetLanguage("en");

    private static void Use(string lang) => Format.SetLanguage(lang);

    // ---- culture: de vs. en -------------------------------------------------------------------------

    [Fact]
    public void German_Culture_Uses_Comma_As_Decimal_Separator()
    {
        Use("de");
        Assert.Equal("0,5", Format.Number(0.5, "0.#"));
        Assert.Equal("1.234", Format.Count(1234));
    }

    [Fact]
    public void English_Culture_Uses_Dot_As_Decimal_Separator()
    {
        Use("en");
        Assert.Equal("0.5", Format.Number(0.5, "0.#"));
        Assert.Equal("1,234", Format.Count(1234));
    }

    [Fact]
    public void The_Same_Value_Renders_Differently_For_De_And_En()
    {
        Use("de");
        var de = Format.Tps(12.5);
        Use("en");
        var en = Format.Tps(12.5);
        Assert.Equal("12,5 tokens/s", de);
        Assert.Equal("12.5 tokens/s", en);
        Assert.NotEqual(de, en);
    }

    [Fact]
    public void Unknown_Language_Falls_Back_To_English_Without_Throwing()
    {
        Use("xx");
        Assert.Equal("en-US", Format.Culture.Name);
        Assert.Equal("n/a", Format.Temp(null));
    }

    // ---- missing measurements are "n/a", never "0" -------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Missing_Measurements_Render_As_Na_Never_As_Zero(double? value)
    {
        Assert.Equal("n/a", Format.Tps(value));
        Assert.Equal("n/a", Format.Temp(value));
        Assert.Equal("n/a", Format.Watts(value));
        Assert.Equal("n/a", Format.Pct(value));
        Assert.Equal("n/a", Format.Rate(value));
        Assert.Equal("n/a", Format.Ms(value));
        Assert.Equal("n/a", Format.Seconds(value));
        Assert.Equal("n/a", Format.Price(value, "EUR"));
        Assert.Equal("n/a", Format.Number(value, "0.#"));
    }

    [Fact]
    public void A_Real_Zero_Is_Still_Rendered_As_Zero()
    {
        Use("en");
        Assert.Equal("0.0 W", Format.Watts(0.0));
        Assert.Equal("0 tokens/s", Format.Tps(0.0));
        Assert.Equal("0 %", Format.Pct(0.0));
    }

    [Fact]
    public void Missing_Counts_And_Sizes_Render_As_Na()
    {
        long? nothing = null;
        int? noClock = null;
        Assert.Equal("n/a", Format.Count(nothing));
        Assert.Equal("n/a", Format.Count((int?)null));
        Assert.Equal("n/a", Format.Bytes(nothing));
        Assert.Equal("n/a", Format.Mhz(noClock));
        Assert.Equal("n/a", Format.Modified(null));
        Assert.Equal("n/a", Format.Duration(null));
    }

    // ---- unit spelling ------------------------------------------------------------------------------------

    [Fact]
    public void Units_Are_Spelled_Exactly_Once_Per_Unit()
    {
        Use("en");
        Assert.Equal("63 °C", Format.Temp(63.4));
        Assert.Equal("250.0 W", Format.Watts(250.0));
        Assert.Equal("1,750 MHz", Format.Mhz(1750));
        Assert.Equal("42.7 tokens/s", Format.Tps(42.7));
        Assert.Equal("128 ms", Format.Ms(128.0));
        Assert.Equal("1.50 s", Format.Seconds(1.5));
        Assert.Equal("12.5 %", Format.Pct(12.5));
        Assert.Equal("50.0 %", Format.Rate(0.5));
        Assert.Equal("0.0000 EUR", Format.Price(0.0, "EUR"));
        Assert.Equal("1.0 GiB", Format.Bytes(1073741824));
        Assert.Equal("512 MiB", Format.Bytes(512 * 1048576));
    }

    [Fact]
    public void A_Missing_Currency_Does_Not_Invent_One()
    {
        Use("en");
        // A missing currency must not be invented: the amount stays visible, the unit is "n/a".
        Assert.Equal("1.0000 n/a", Format.Price(1.0, null));
        Assert.Equal("1.0000 n/a", Format.Price(1.0, " "));
    }

    [Fact]
    public void Duration_Renders_Off_For_NonPositive_And_Na_For_Missing()
    {
        Use("en");
        Assert.Equal("off", Format.Duration(0));
        Assert.Equal("off", Format.Duration(-5));
        Assert.Equal("n/a", Format.Duration(null));
        Use("de");
        LLM_Pilot.Strings.Set(LLM_Pilot.UiLanguage.German);
        Assert.Equal("aus", Format.Duration(0));
        LLM_Pilot.Strings.Set(LLM_Pilot.UiLanguage.English);
    }

    [Fact]
    public void Switching_The_Ui_Language_Switches_The_Number_Culture()
    {
        LLM_Pilot.Strings.Set(LLM_Pilot.UiLanguage.German);
        Assert.Equal("de-DE", Format.Culture.Name);
        Assert.Equal("1.234", Format.Count(1234));
        LLM_Pilot.Strings.Set(LLM_Pilot.UiLanguage.English);
        Assert.Equal("en-US", Format.Culture.Name);
        Assert.Equal("1,234", Format.Count(1234));
    }

    [Fact]
    public void Time_And_Modified_Follow_The_Culture_Grouping()
    {
        Use("de");
        var when = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        Assert.Contains("2026-01-02", Format.Modified(when));
        Assert.Equal("n/a", Format.Modified(null));
        Assert.Equal(8, Format.Time(new DateTime(2026, 1, 2, 3, 4, 5)).Length);
    }
}
