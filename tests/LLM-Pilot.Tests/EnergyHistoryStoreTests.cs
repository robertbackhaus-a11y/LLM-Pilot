using System;
using System.IO;
using System.Linq;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Models;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// EC03: persistent energy history. All tests use a temporary directory, never %APPDATA%.
/// </summary>
public sealed class EnergyHistoryStoreTests : IDisposable
{
    private readonly string _dir;

    public EnergyHistoryStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "llmpilot-ec03-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string Path0 => System.IO.Path.Combine(_dir, "energy-history.json");

    private static DateTimeOffset At(string local) => DateTimeOffset.Parse(local);

    [Fact]
    public void Value_Survives_Save_And_Load()
    {
        var doc = new EnergyHistoryDocument();
        EnergyHistoryStore.Observe(doc, new EnergyHistoryEntry
        {
            Period = EnergyPeriod.Day,
            Key = "2025-06-01",
            Start = At("2025-06-01T00:00:00"),
            End = At("2025-06-01T01:00:00"),
            EnergyWh = 12.5,
            PricePerKwh = 0.35,
            Currency = "EUR",
        }, At("2025-06-01T01:00:00"));

        EnergyHistoryStore.Save(doc, Path0);
        var reloaded = EnergyHistoryStore.Load(Path0);

        var entry = Assert.Single(reloaded.Entries);
        Assert.Equal("2025-06-01", entry.Key);
        Assert.Equal(EnergyPeriod.Day, entry.Period);
        Assert.Equal(12.5, entry.EnergyWh, 6);
        Assert.Equal(0.35, entry.PricePerKwh, 6);
        Assert.Equal("EUR", entry.Currency);
        Assert.Equal(12.5 / 1000.0 * 0.35, entry.Cost, 9);
    }

    [Fact]
    public void Missing_Days_Are_Absent_Never_Zero()
    {
        var doc = new EnergyHistoryDocument();
        EnergyHistoryStore.Observe(doc, DayEntry("2025-06-01", At("2025-06-01T00:00:00"), At("2025-06-01T01:00:00"), 4.0), At("2025-06-01T01:00:00"));
        EnergyHistoryStore.Observe(doc, DayEntry("2025-06-05", At("2025-06-05T00:00:00"), At("2025-06-05T01:00:00"), 8.0), At("2025-06-05T01:00:00"));
        EnergyHistoryStore.Save(doc, Path0);

        var reloaded = EnergyHistoryStore.Load(Path0);
        var days = EnergyHistoryStore.Select(reloaded, EnergyPeriod.Day);

        Assert.Equal(2, days.Count);
        Assert.Equal(new[] { "2025-06-01", "2025-06-05" }, days.Select(e => e.Key).ToArray());
        Assert.DoesNotContain(days, e => e.EnergyWh == 0);
    }

    [Fact]
    public void Recorder_Writes_A_Step_Into_All_Four_Periods()
    {
        var doc = new EnergyHistoryDocument();
        var rec = new EnergyHistoryRecorder(doc, "EUR");
        var t0 = At("2025-06-01T10:00:00");

        rec.RecordStep(new EnergyStep(t0, t0, 1.0), GpuActivity.Active, 0.35); // no time passed -> nothing recorded
        rec.RecordStep(new EnergyStep(t0, t0.AddMinutes(1), 1.0), GpuActivity.Active, 0.35);

        var days = EnergyHistoryStore.Select(doc, EnergyPeriod.Day);
        var entry = Assert.Single(days);
        Assert.Equal(1.0, entry.EnergyWh, 6);
        Assert.Equal(EnergyPeriod.Day, days[0].Period);
        Assert.Single(EnergyHistoryStore.Select(doc, EnergyPeriod.Week));
        Assert.Single(EnergyHistoryStore.Select(doc, EnergyPeriod.Month));
        Assert.Single(EnergyHistoryStore.Select(doc, EnergyPeriod.Year));
    }

    [Fact]
    public void Retention_Removes_Only_Old_Entries()
    {
        var doc = new EnergyHistoryDocument();
        EnergyHistoryStore.Observe(doc, DayEntry("2025-01-01", At("2025-01-01T00:00:00"), At("2025-01-01T01:00:00"), 5.0), At("2025-01-01T01:00:00"));
        EnergyHistoryStore.Observe(doc, DayEntry("2025-05-01", At("2025-05-01T00:00:00"), At("2025-05-01T01:00:00"), 6.0), At("2025-05-01T01:00:00"));
        EnergyHistoryStore.Observe(doc, DayEntry("2025-06-01", At("2025-06-01T00:00:00"), At("2025-06-01T01:00:00"), 7.0), At("2025-06-01T01:00:00"));

        int removed = EnergyHistoryStore.Prune(doc, At("2025-06-04T00:00:00"), 50);

        Assert.Equal(1, removed);
        var keys = EnergyHistoryStore.Select(doc, EnergyPeriod.Day).Select(e => e.Key).ToArray();
        Assert.Equal(new[] { "2025-05-01", "2025-06-01" }, keys);
    }

    /// <summary>The month's costs and the budget warning add up its days.</summary>
    [Fact]
    public void A_short_retention_keeps_the_running_month()
    {
        var doc = new EnergyHistoryDocument();
        foreach (var day in new[] { "2025-05-30", "2025-06-01", "2025-06-15", "2025-06-27" })
            EnergyHistoryStore.Observe(doc, DayEntry(day, At(day + "T00:00:00"), At(day + "T01:00:00"), 5.0), At(day + "T01:00:00"));

        Assert.Equal(1, EnergyHistoryStore.Prune(doc, At("2025-06-28T12:00:00"), 7));
        Assert.Equal(new[] { "2025-06-01", "2025-06-15", "2025-06-27" }, EnergyHistoryStore.Select(doc, EnergyPeriod.Day).Select(e => e.Key));
    }

    [Fact]
    public void The_file_holds_no_calculated_values()
    {
        var doc = new EnergyHistoryDocument { Entries = { DayEntry("2025-06-01", At("2025-06-01T00:00:00"), At("2025-06-01T01:00:00"), 5.0) } };
        EnergyHistoryStore.Save(doc, Path0);
        var json = File.ReadAllText(Path0);
        Assert.DoesNotContain("PriceSegments", json);
        Assert.DoesNotContain("\"Cost", json);
        Assert.Equal(5.0, EnergyHistoryStore.Load(Path0).Entries.Single().EnergyWh);
    }

    [Fact]
    public void Corrupt_File_Is_Preserved_As_Defekt_And_Not_Overwritten()
    {
        File.WriteAllText(Path0, "{ this is not json !!!");

        var doc = EnergyHistoryStore.Load(Path0);

        Assert.Empty(doc.Entries);
        Assert.True(File.Exists(Path0 + ".defekt"));
        Assert.Contains("not json", File.ReadAllText(Path0 + ".defekt"));
    }

    [Fact]
    public void Price_Change_Does_Not_Rewrite_Historical_Cost()
    {
        var doc = new EnergyHistoryDocument();
        var rec = new EnergyHistoryRecorder(doc, "EUR");
        var t0 = At("2025-06-01T23:00:00");

        rec.RecordStep(new EnergyStep(t0, t0.AddMinutes(30), 10.0), GpuActivity.Active, 0.35);
        rec.RecordStep(new EnergyStep(t0.AddMinutes(61), t0.AddMinutes(90), 10.0), GpuActivity.Active, 0.70); // next day

        var days = EnergyHistoryStore.Select(doc, EnergyPeriod.Day);
        Assert.Equal(new[] { "2025-06-01", "2025-06-02" }, days.Select(e => e.Key).ToArray());
        var first = days.Single(e => e.Key == "2025-06-01");
        var second = days.Single(e => e.Key == "2025-06-02");
        Assert.Equal(0.35, first.PricePerKwh, 6);
        Assert.Equal(0.70, second.PricePerKwh, 6);
        Assert.Equal(10.0 / 1000.0 * 0.35, first.Cost, 9);
        Assert.Equal(10.0 / 1000.0 * 0.70, second.Cost, 9);
    }

    [Fact]
    public void Period_Keys_Are_Stable()
    {
        Assert.Equal("2025-06-01", EnergyHistoryStore.KeyFor(EnergyPeriod.Day, At("2025-06-01T13:45:00")));
        Assert.Equal("2025-W22", EnergyHistoryStore.KeyFor(EnergyPeriod.Week, At("2025-06-01T13:45:00")));
        Assert.Equal("2025-06", EnergyHistoryStore.KeyFor(EnergyPeriod.Month, At("2025-06-01T13:45:00")));
        Assert.Equal("2025", EnergyHistoryStore.KeyFor(EnergyPeriod.Year, At("2025-06-01T13:45:00")));
    }

    [Fact]
    public void Config_Sanitize_Clamps_Retention()
    {
        var cfg = new AppConfig { EnergyHistoryRetentionDays = -5 };
        LLM_Pilot.Core.Config.ConfigStore.Sanitize(cfg);
        Assert.True(cfg.EnergyHistoryRetentionDays >= 0);

        var big = new AppConfig { EnergyHistoryRetentionDays = int.MaxValue };
        LLM_Pilot.Core.Config.ConfigStore.Sanitize(big);
        Assert.True(big.EnergyHistoryRetentionDays <= 36500);
    }

    private static EnergyHistoryEntry DayEntry(string key, DateTimeOffset start, DateTimeOffset end, double wh) => new()
    {
        Period = EnergyPeriod.Day,
        Key = key,
        Start = start,
        End = end,
        EnergyWh = wh,
        PricePerKwh = 0.35,
        Currency = "EUR",
    };
}
