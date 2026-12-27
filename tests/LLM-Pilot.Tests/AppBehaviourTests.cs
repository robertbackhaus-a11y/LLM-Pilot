using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using LLM_Pilot;
using LLM_Pilot.Core.Metrics;
using Xunit;

namespace LLM_Pilot.Tests;

public class AppBehaviourTests
{
    private static DateTimeOffset Local(int month, int day, int hour = 0)
        => new(DateTime.SpecifyKind(new DateTime(2026, month, day, hour, 0, 0), DateTimeKind.Local));

    /// <summary>One day in EUR, the next one in both currencies.</summary>
    private static EnergyHistoryDocument WithCurrencyChange()
    {
        var doc = new EnergyHistoryDocument();
        var euro = new EnergyHistoryRecorder(doc, 0.50, "EUR");
        euro.RecordStep(new EnergyStep(Local(6, 1, 10), Local(6, 1, 11), 1000), GpuActivity.Active, 0.50);
        euro.RecordStep(new EnergyStep(Local(6, 2, 10), Local(6, 2, 11), 1000), GpuActivity.IdleLoaded, 0.50);
        new EnergyHistoryRecorder(doc, 0.30, "CHF")
            .RecordStep(new EnergyStep(Local(6, 2, 12), Local(6, 2, 13), 1000), GpuActivity.IdleLoaded, 0.30);
        return doc;
    }

    [Fact]
    public void Amounts_of_two_currencies_are_never_added_up()
    {
        var doc = WithCurrencyChange();
        var points = EnergyAnalysis.Series(doc, EnergyPeriod.Day).Where(p => !p.IsGap).ToList();
        Assert.Equal(2, points.Count);
        Assert.Equal(0.50, points[0].Cost, 6);
        Assert.True(double.IsNaN(points[1].Cost));
        var totals = EnergyAnalysis.CostByCurrency(points);
        Assert.Equal(1.00, totals["EUR"], 6);
        Assert.Equal(0.30, totals["CHF"], 6);

        var idle = IdleBreakdown.From(EnergyHistoryStore.Select(doc, EnergyPeriod.Day), "CHF");
        Assert.Equal(0.50, idle.IdleLoadedCosts["EUR"], 6);
        Assert.Equal(0.30, idle.IdleLoadedCosts["CHF"], 6);
    }

    [Fact]
    public void A_month_with_two_currencies_names_both_and_has_no_forecast()
    {
        var forecast = MonthForecast.Compute(WithCurrencyChange(), Local(6, 11), "CHF", wholePc: false);
        Assert.Equal(new[] { "CHF", "EUR" }, forecast.CostsSoFar.Keys.OrderBy(k => k));
        Assert.Equal(1.00, forecast.CostsSoFar["EUR"], 6);
        Assert.Null(forecast.ProjectedCost);
    }

    [Theory]
    [InlineData(@"""C:\Program Files\LLM-Pilot\LLM-Pilot.exe"" --minimized", @"C:\Program Files\LLM-Pilot\LLM-Pilot.exe")]
    [InlineData(@"""C:\App\LLM-Pilot.exe""", @"C:\App\LLM-Pilot.exe")]
    [InlineData(@"C:\My App\LLM-Pilot.exe --minimized", @"C:\My App\LLM-Pilot.exe")]
    [InlineData(@"C:\App\LLM-Pilot.exe", @"C:\App\LLM-Pilot.exe")]
    public void The_program_of_an_autostart_entry_is_found(string command, string expected)
        => Assert.Equal(expected, AutoStart.ExecutableOf(command));

    [Theory]
    [InlineData(100, 100, true)]
    [InlineData(-1800, 50, true)]    // second monitor on the left
    [InlineData(2500, 100, false)]   // monitor on the right was removed
    [InlineData(100, 1070, false)]   // title bar below the screen
    [InlineData(100, -300, false)]
    public void A_window_is_only_restored_where_it_can_be_reached(double left, double top, bool expected)
        => Assert.Equal(expected, MainWindow.IsReachable(left, top, 1120, new Rect(-1920, 0, 3840, 1080)));

    [Fact]
    public void Messages_of_the_core_library_are_translated_and_keep_their_details()
    {
        var previous = Strings.Current;
        try
        {
            Strings.Set(UiLanguage.German);
            Assert.Equal("Token abgelehnt", Strings.Message("token rejected"));
            Assert.Equal("kein Messwert: unavailable", Strings.Message("no reading: unavailable"));
            Assert.Equal("Connection refused (localhost:11434)", Strings.Message("Connection refused (localhost:11434)"));
            Assert.Equal("", Strings.Message(null));
            Assert.Equal("3 geladen", Strings.Get("{0} loaded", 3));
        }
        finally { Strings.Set(previous); }
    }

    /// <summary>The table is rebuilt for every new request; the time must stay that of the request.</summary>
    [Fact]
    public void A_request_keeps_its_own_time()
    {
        var at = new DateTime(2026, 6, 1, 7, 8, 9, DateTimeKind.Local);
        Assert.Equal("07:08:09", new InferenceRow(new InferenceResult { Model = "a", Timestamp = at }).WhenText);
    }

    [Fact]
    public void Every_translation_keeps_the_placeholders()
    {
        var previous = Strings.Current;
        try
        {
            Strings.Set(UiLanguage.German);
            var keys = Strings.Keys.Where(k => k.Contains('{')).ToList();
            Assert.NotEmpty(keys);
            Assert.All(keys, key => Assert.Equal(Placeholders(key), Placeholders(Strings.Get(key))));
        }
        finally { Strings.Set(previous); }

        static IEnumerable<string> Placeholders(string text) => Regex.Matches(text, @"\{\d").Select(m => m.Value).OrderBy(v => v);
    }
}
