using System;
using LLM_Pilot.Core.Alerts;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

public class AlertTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_lasting_condition_notifies_once()
    {
        var monitor = new AlertMonitor();
        Assert.False(monitor.ShouldNotify(AlertKind.Temperature, false, Start));
        Assert.True(monitor.ShouldNotify(AlertKind.Temperature, true, Start));
        for (int minute = 1; minute < 120; minute++)
            Assert.False(monitor.ShouldNotify(AlertKind.Temperature, true, Start.AddMinutes(minute)));
        Assert.True(monitor.ShouldNotify(AlertKind.Vram, true, Start.AddMinutes(1)));
    }

    [Fact]
    public void A_value_around_its_limit_does_not_notify_again_but_a_new_episode_does()
    {
        var monitor = new AlertMonitor();
        Assert.True(monitor.ShouldNotify(AlertKind.Vram, true, Start));
        Assert.False(monitor.ShouldNotify(AlertKind.Vram, false, Start.AddMinutes(1)));
        Assert.False(monitor.ShouldNotify(AlertKind.Vram, true, Start.AddMinutes(2)));
        Assert.True(monitor.ShouldNotify(AlertKind.Vram, true, Start.AddMinutes(12)));
    }

    [Fact]
    public void Only_a_server_that_was_reachable_and_stays_away_is_an_outage()
    {
        var detector = new OutageDetector();
        Assert.False(detector.IsOut(OllamaState.Offline, Start));
        Assert.False(detector.IsOut(OllamaState.Offline, Start.AddHours(1)));

        Assert.False(detector.IsOut(OllamaState.Online, Start));
        Assert.False(detector.IsOut(OllamaState.Offline, Start.AddSeconds(1)));
        Assert.False(detector.IsOut(OllamaState.Online, Start.AddSeconds(20)));
        Assert.False(detector.IsOut(OllamaState.Offline, Start.AddSeconds(25)));
        Assert.False(detector.IsOut(OllamaState.Offline, Start.AddSeconds(54)));
        Assert.True(detector.IsOut(OllamaState.Offline, Start.AddSeconds(55)));

        detector.Reset(Start.AddMinutes(2)); // stopped with the button
        Assert.False(detector.IsOut(OllamaState.Online, Start.AddMinutes(1))); // an older probe does not count
        Assert.False(detector.IsOut(OllamaState.Offline, Start.AddMinutes(5)));
    }

    [Fact]
    public void Budget_notifies_once_at_80_and_once_at_100_percent()
    {
        Assert.Null(BudgetAlert.Due("", 7.9, 10, Start, out _));
        Assert.Equal(80, BudgetAlert.Due("", 8, 10, Start, out var shown));
        Assert.Null(BudgetAlert.Due(shown, 9.9, 10, Start, out _));
        Assert.Equal(100, BudgetAlert.Due(shown, 10, 10, Start, out shown));
        Assert.Null(BudgetAlert.Due(shown, 15, 10, Start, out _));
        Assert.Equal(80, BudgetAlert.Due(shown, 17, 20, Start, out _));           // a new budget starts over
        Assert.Equal(100, BudgetAlert.Due(shown, 12, 10, Start.AddMonths(1), out _)); // and so does a new month
    }

    [Fact]
    public void Without_budget_or_costs_there_is_no_budget_notification()
    {
        Assert.Null(BudgetAlert.Due(null, 50, 0, Start, out _));
        Assert.Null(BudgetAlert.Due(null, null, 10, Start, out _));
    }
}
