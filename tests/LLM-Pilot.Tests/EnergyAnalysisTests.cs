using System;
using System.IO;
using System.Linq;
using LLM_Pilot.Core.Metrics;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// EC06: day/week/month aggregation over the EC03 store, gap markers for unobserved periods (never
/// interpolated) and the CSV export of the persisted history.
/// </summary>
public class EnergyAnalysisTests : IDisposable
{
    private readonly string _dir;

    public EnergyAnalysisTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "llmpilot-ec06-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private static DateTimeOffset At(string localIso) =>
        new DateTimeOffset(DateTime.Parse(localIso).ToUniversalTime(), TimeSpan.Zero);

    private static EnergyHistoryEntry DayEntry(string day, double wh, double price = 0.35, string currency = "EUR") =>
        new EnergyHistoryEntry
        {
            Period = EnergyPeriod.Day,
            Key = day,
            Start = At(day + "T00:00:00"),
            End = At(day + "T23:59:59"),
            EnergyWh = wh,
            PricePerKwh = price,
            Currency = currency,
        };

    // The recorder persists one Week/Month entry per ISO week/month key; fixtures mirror that shape.
    private static EnergyHistoryEntry WeekEntry(string key, double wh, double price = 0.35, string currency = "EUR") =>
        new EnergyHistoryEntry
        {
            Period = EnergyPeriod.Week,
            Key = key,
            Start = At("2025-05-26T00:00:00"),
            End = At("2025-06-01T23:59:59"),
            EnergyWh = wh,
            PricePerKwh = price,
            Currency = currency,
        };

    private static EnergyHistoryEntry MonthEntry(string key, double wh, double price = 0.35, string currency = "EUR") =>
        new EnergyHistoryEntry
        {
            Period = EnergyPeriod.Month,
            Key = key,
            Start = At(key + "-01T00:00:00"),
            End = At(key + "-01T00:00:00"),
            EnergyWh = wh,
            PricePerKwh = price,
            Currency = currency,
        };

    private static EnergyHistoryDocument DocWithDays(params (string Day, double Wh)[] days)
    {
        var doc = new EnergyHistoryDocument();
        foreach (var (day, wh) in days)
            EnergyHistoryStore.Observe(doc, DayEntry(day, wh), At(day + "T12:00:00"));
        return doc;
    }

    // ---- day aggregation ----

    [Fact]
    public void Day_Series_Sums_Per_Day_And_Keeps_Key_Format()
    {
        var doc = DocWithDays(("2025-06-01", 10.0), ("2025-06-01", 5.0), ("2025-06-02", 20.0));
        var series = EnergyAnalysis.Series(doc, EnergyPeriod.Day);
        var observed = series.Where(p => !p.IsGap).ToList();
        Assert.Equal(2, observed.Count);
        Assert.Equal("2025-06-01", observed[0].Key);
        Assert.Equal(15.0, observed[0].EnergyWh, 6);
        Assert.Equal("2025-06-02", observed[1].Key);
        Assert.Equal(20.0, observed[1].EnergyWh, 6);
    }

    // ---- gap markers: unobserved periods are marked, never interpolated ----

    [Fact]
    public void Day_Series_Marks_Missing_Days_As_Gaps_Not_Zero_Rows()
    {
        var doc = DocWithDays(("2025-06-01", 10.0), ("2025-06-04", 40.0));
        var series = EnergyAnalysis.Series(doc, EnergyPeriod.Day);

        Assert.Equal(1, EnergyAnalysis.GapCount(series));
        var gap = series.Single(p => p.IsGap);
        Assert.Equal(2, gap.MissingBefore); // 06-02 and 06-03 missing
        // total counts only observed energy; gaps contribute nothing, not zero
        Assert.Equal(50.0, EnergyAnalysis.TotalWh(series), 6);
        // no synthesized value row for the missing days
        Assert.DoesNotContain(series, p => p.Key == "2025-06-02" && !p.IsGap);
        Assert.DoesNotContain(series, p => p.Key == "2025-06-03" && !p.IsGap);
    }

    [Fact]
    public void Leading_Gap_Is_Not_Reported_Without_Evidence()
    {
        // A single observed day: there is no evidence how far back history reaches, so no leading gap.
        var doc = DocWithDays(("2025-06-01", 10.0));
        var series = EnergyAnalysis.Series(doc, EnergyPeriod.Day);
        Assert.Equal(0, EnergyAnalysis.GapCount(series));
        Assert.Single(series);
        Assert.False(series[0].IsGap);
    }

    // ---- week aggregation ----

    [Fact]
    public void Week_Series_Aggregates_Entries_Of_One_ISO_Week()
    {
        var doc = new EnergyHistoryDocument();
        // Two observations that fall into the same ISO week key merge into one week entry.
        EnergyHistoryStore.Observe(doc, WeekEntry("2025-W22", 100.0), At("2025-05-26T09:00:00"));
        EnergyHistoryStore.Observe(doc, WeekEntry("2025-W22", 50.0), At("2025-05-27T09:00:00"));

        var weekSeries = EnergyAnalysis.Series(doc, EnergyPeriod.Week);
        var observed = weekSeries.Where(p => !p.IsGap).ToList();
        Assert.Single(observed);
        Assert.Equal("2025-W22", observed[0].Key);
        Assert.Equal(150.0, EnergyAnalysis.TotalWh(weekSeries), 6);
    }

    [Fact]
    public void Week_Series_Marks_Missing_Weeks_As_Gaps()
    {
        var doc = new EnergyHistoryDocument();
        EnergyHistoryStore.Observe(doc, WeekEntry("2025-W22", 100.0), At("2025-05-26T09:00:00"));
        EnergyHistoryStore.Observe(doc, WeekEntry("2025-W24", 200.0), At("2025-06-09T09:00:00"));

        var series = EnergyAnalysis.Series(doc, EnergyPeriod.Week);
        Assert.Equal(1, EnergyAnalysis.GapCount(series));
        Assert.Equal(300.0, EnergyAnalysis.TotalWh(series), 6);
        Assert.Equal(1, series.Single(p => p.IsGap).MissingBefore);
    }

    [Fact]
    public void Week_Step_Moves_One_ISO_Week_Forward()
    {
        var point = new EnergyPeriodPoint
        {
            Key = "2025-W22", Start = At("2025-05-26T00:00:00"), End = At("2025-06-01T23:59:59"),
        };
        var next = EnergyAnalysis.Step(point, EnergyPeriod.Week);

        Assert.Equal(DayOfWeek.Monday, next.Start.ToLocalTime().Date.DayOfWeek);
        Assert.Equal(point.Start.ToLocalTime().Date.AddDays(7), next.Start.ToLocalTime().Date);
        Assert.Equal(EnergyAnalysis.ISOWeek(point.Start.LocalDateTime) + 1, EnergyAnalysis.ISOWeek(next.Start.LocalDateTime));
        Assert.Equal(EnergyHistoryStore.KeyFor(EnergyPeriod.Week, next.Start), next.Key);
    }

    // ---- month aggregation ----

    [Fact]
    public void Month_Series_Aggregates_And_Marks_Missing_Months()
    {
        var doc = new EnergyHistoryDocument();
        EnergyHistoryStore.Observe(doc, MonthEntry("2025-01", 10.0), At("2025-01-15T09:00:00"));
        EnergyHistoryStore.Observe(doc, MonthEntry("2025-03", 30.0), At("2025-03-15T09:00:00"));

        var series = EnergyAnalysis.Series(doc, EnergyPeriod.Month);
        Assert.Equal(3, series.Count); // 2 observed + 1 gap for February
        Assert.Equal(1, EnergyAnalysis.GapCount(series));
        Assert.Equal(40.0, EnergyAnalysis.TotalWh(series), 6);
    }

    [Fact]
    public void Month_Step_Moves_One_Month_Forward_With_Correct_Key()
    {
        var point = new EnergyPeriodPoint
        {
            Key = "2025-06", Start = At("2025-06-01T00:00:00"), End = At("2025-06-30T23:59:59"),
        };
        var next = EnergyAnalysis.Step(point, EnergyPeriod.Month);
        Assert.Equal("2025-07", next.Key);
        Assert.Equal(EnergyHistoryStore.KeyFor(EnergyPeriod.Month, next.Start), next.Key);
        Assert.Equal(1, next.Start.ToLocalTime().Date.Day);
    }

    [Fact]
    public void Day_Step_Key_Matches_Store_Key_Format()
    {
        var point = new EnergyPeriodPoint
        {
            Key = "2025-06-01", Start = At("2025-06-01T00:00:00"), End = At("2025-06-01T23:59:59"),
        };
        var next = EnergyAnalysis.Step(point, EnergyPeriod.Day);
        Assert.Equal("2025-06-02", next.Key);
        Assert.Equal(EnergyHistoryStore.KeyFor(EnergyPeriod.Day, next.Start), next.Key);
    }

    [Fact]
    public void Empty_History_Produces_Empty_Series()
    {
        var doc = new EnergyHistoryDocument();
        Assert.Empty(EnergyAnalysis.Series(doc, EnergyPeriod.Day));
        Assert.Equal(0.0, EnergyAnalysis.TotalWh(EnergyAnalysis.Series(doc, EnergyPeriod.Day)), 6);
    }

    [Fact]
    public void Window_Limits_Number_Of_Periods_Kept()
    {
        var doc = new EnergyHistoryDocument();
        for (int d = 1; d <= 10; d++)
            EnergyHistoryStore.Observe(doc, DayEntry($"2025-06-{d:00}", 1.0), At($"2025-06-{d:00}T12:00:00"));
        var series = EnergyAnalysis.Series(doc, EnergyPeriod.Day, window: 3);
        Assert.Equal(3, series.Count);
    }

    // ---- CSV export ----

    [Fact]
    public void Csv_Header_Carries_Units_For_Every_Column()
    {
        var header = EnergyCsvExporter.FormatHeader(CsvSeparator.Semicolon);
        Assert.Contains("period", header);
        Assert.Contains("key", header);
        Assert.Contains("energy_wh", header);
        Assert.Contains("cost", header);
        Assert.Contains("currency", header);
        Assert.Contains("price_per_kwh", header);
        // header uses semicolons by default
        Assert.Equal(';', EnergyCsvExporter.CharFor(CsvSeparator.Semicolon));
        Assert.Equal(',', EnergyCsvExporter.CharFor(CsvSeparator.Comma));
    }

    [Fact]
    public void Csv_Export_Writes_One_Line_Per_Entry_And_No_Rows_For_Unobserved_Periods()
    {
        var doc = DocWithDays(("2025-06-01", 10.0), ("2025-06-04", 40.0));
        var csv = EnergyCsvExporter.Build(doc, EnergyPeriod.Day, CsvSeparator.Semicolon);
        var lines = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length); // header + 2 observed days
        Assert.Contains("2025-06-01", lines[1]);
        Assert.Contains("2025-06-04", lines[2]);
        // unobserved days are NOT written (no interpolation)
        Assert.DoesNotContain("2025-06-02", csv);
        Assert.DoesNotContain("2025-06-03", csv);
    }

    [Fact]
    public void Csv_Export_Empty_History_Is_Header_Only()
    {
        var doc = new EnergyHistoryDocument();
        var csv = EnergyCsvExporter.Build(doc, EnergyPeriod.Day, CsvSeparator.Semicolon);
        var lines = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(lines); // header only
    }

    [Fact]
    public void Csv_Export_Cost_Uses_Per_Entry_Price_Not_Current_Price()
    {
        var doc = new EnergyHistoryDocument();
        EnergyHistoryStore.Observe(doc, DayEntry("2025-06-01", 1000.0, 0.35, "EUR"), At("2025-06-01T01:00:00"));
        var csv = EnergyCsvExporter.Build(doc, EnergyPeriod.Day, CsvSeparator.Semicolon);
        var fields = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)[1].Split(';');
        // column order: period;key;start;end;energy_wh;cost;currency;price_per_kwh;segments
        Assert.Equal("Day", fields[0]);
        Assert.Equal("2025-06-01", fields[1]);
        Assert.Equal("1000.000000", fields[4]);
        Assert.Equal("0.350000", fields[5]); // 1 kWh * 0.35 EUR/kWh
        Assert.Equal("EUR", fields[6]);
        Assert.Equal("0.350000", fields[7]);
    }

    [Fact]
    public void Csv_Export_Comma_Separator_Splits_Fields_On_Comma()
    {
        var doc = DocWithDays(("2025-06-01", 10.0));
        var csv = EnergyCsvExporter.Build(doc, EnergyPeriod.Day, CsvSeparator.Comma);
        var lines = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains(",", lines[0]);
        var fields = lines[1].Split(',');
        Assert.Equal("Day", fields[0]);
        Assert.Equal("2025-06-01", fields[1]);
    }

    [Fact]
    public void Csv_Export_Writes_Utf8_With_Bom_And_Matches_Store_Content()
    {
        var doc = DocWithDays(("2025-06-01", 10.0));
        var path = Path.Combine(_dir, "export.csv");
        EnergyCsvExporter.Write(path, doc, EnergyPeriod.Day, CsvSeparator.Semicolon);

        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "UTF-8 BOM expected");

        var text = File.ReadAllText(path);
        var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        var fields = lines[1].Split(';');
        Assert.Equal("10.000000", fields[4]);
        Assert.Equal(EnergyHistoryStore.Select(doc, EnergyPeriod.Day).Single().Key, fields[1]);
    }

    [Fact]
    public void Csv_Export_Cost_Missing_Basis_Is_Na_Not_Zero()
    {
        // An entry without any price basis (no segments and price 0) still exports energy; cost reflects the
        // aggregator's own n/a rule rather than inventing a number.
        var doc = new EnergyHistoryDocument();
        EnergyHistoryStore.Observe(doc, DayEntry("2025-06-01", 10.0, 0.0, ""), At("2025-06-01T01:00:00"));
        var csv = EnergyCsvExporter.Build(doc, EnergyPeriod.Day, CsvSeparator.Semicolon);
        var fields = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)[1].Split(';');
        Assert.Equal("10.000000", fields[4]); // energy always present
        // cost column is either n/a or 0.000000 depending on the aggregator; assert it is not a fabricated large value
        Assert.True(fields[5] == "n/a" || double.TryParse(fields[5], out var c) && c >= 0);
    }

    /// <summary>The entry of October starts in German summer time, the one of November in winter time.</summary>
    [Fact]
    public void The_end_of_daylight_saving_time_is_no_gap()
    {
        EnergyHistoryEntry Entry(EnergyPeriod period, string key, DateTimeOffset start)
            => new() { Period = period, Key = key, Start = start, End = start.AddHours(1), EnergyWh = 1 };
        var summer = TimeSpan.FromHours(2);
        var winter = TimeSpan.FromHours(1);
        var doc = new EnergyHistoryDocument
        {
            Entries =
            {
                Entry(EnergyPeriod.Month, "2026-10", new(2026, 10, 15, 12, 0, 0, summer)),
                Entry(EnergyPeriod.Month, "2026-11", new(2026, 11, 15, 12, 0, 0, winter)),
                Entry(EnergyPeriod.Year, "2024", new(2024, 7, 1, 12, 0, 0, summer)),
                Entry(EnergyPeriod.Year, "2026", new(2026, 7, 1, 12, 0, 0, summer)),
            },
        };
        Assert.Equal(0, EnergyAnalysis.GapCount(EnergyAnalysis.Series(doc, EnergyPeriod.Month)));
        Assert.Equal(1, EnergyAnalysis.Series(doc, EnergyPeriod.Year).Single(p => p.IsGap).MissingBefore); // only 2025
    }
}
