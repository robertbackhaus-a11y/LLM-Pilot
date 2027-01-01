using LLM_Pilot.Core.Metrics;

namespace LLM_Pilot.Core.Usage;

/// <summary>
/// Tokens of one day, program and model. An empty program or model means that the source did not name it.
/// <see cref="Cost"/> is null when the source reports no cost, which is not the same as 0. <see cref="Key"/> is the id of
/// the API key behind the program, so that a renamed key keeps its older days.
/// </summary>
public sealed record UsageRow(DateOnly Day, string Program, string Model, TokenUsage Tokens, double? Cost = null, string Currency = "", string Key = "");

public enum UsageRange { Today, Week, Month, LastMonth, All }
public enum UsageGrouping { Program, Model, Day, Month }

/// <summary>One line of a usage table; <see cref="Parent"/> is set for the details below a group.</summary>
public sealed record UsageLine(string Name, string? Parent, TokenUsage Tokens, IReadOnlyDictionary<string, double> Costs);

/// <summary>Turns usage rows into the lines of a table.</summary>
public static class UsageTable
{
    /// <summary>Starts a program name that stands for all keys of a project, where the provider only bills per project.</summary>
    public const string ProjectPrefix = "project:";

    public static DateOnly First(UsageRange range, DateOnly today) => range switch
    {
        UsageRange.Today => today,
        UsageRange.Week => today.AddDays(-6),
        UsageRange.Month => MonthOf(today),
        UsageRange.LastMonth => MonthOf(today).AddMonths(-1),
        _ => Beginning,
    };

    public static DateOnly Last(UsageRange range, DateOnly today) => range == UsageRange.LastMonth ? MonthOf(today).AddDays(-1) : today;

    /// <summary>Before any usage; stands for "everything that is recorded".</summary>
    public static readonly DateOnly Beginning = new(2020, 1, 1);

    private static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    /// <summary>First day of the running month and the last seven days; never more than 31 days including today.</summary>
    public static DateOnly Earliest(DateOnly today)
    {
        var month = First(UsageRange.Month, today);
        var week = First(UsageRange.Week, today);
        return month < week ? month : week;
    }

    public static IEnumerable<UsageRow> Within(IEnumerable<UsageRow> rows, DateOnly first, DateOnly last)
        => rows.Where(r => r.Day >= first && r.Day <= last);

    public static TokenUsage Sum(IEnumerable<UsageRow> rows) => rows.Aggregate(default(TokenUsage), (sum, r) => sum + r.Tokens);

    /// <summary>Costs per currency; currencies are never added up. Empty when no row has a cost.</summary>
    public static IReadOnlyDictionary<string, double> Costs(IEnumerable<UsageRow> rows)
        => rows.Where(r => r.Cost is not null).GroupBy(r => r.Currency).ToDictionary(g => g.Key, g => g.Sum(r => r.Cost!.Value));

    /// <summary>
    /// Every group is followed by its details: the models of a program, otherwise the programs. Days and months are listed
    /// newest first, everything else by cost and then by tokens.
    /// </summary>
    public static IReadOnlyList<UsageLine> Build(IEnumerable<UsageRow> rows, UsageGrouping grouping)
    {
        Func<UsageRow, string> group = grouping switch
        {
            UsageGrouping.Program => r => r.Program,
            UsageGrouping.Model => r => r.Model,
            UsageGrouping.Month => r => r.Day.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
            _ => r => r.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        };
        Func<UsageRow, string> detail = grouping == UsageGrouping.Program ? r => r.Model : r => r.Program;

        var groups = Lines(rows, group, null);
        if (grouping is UsageGrouping.Day or UsageGrouping.Month) groups = groups.OrderByDescending(g => g.Line.Name, StringComparer.Ordinal);
        return groups.SelectMany(g => Lines(g.Rows, detail, g.Line.Name).Select(d => d.Line).Prepend(g.Line)).ToList();
    }

    private static IEnumerable<(UsageLine Line, List<UsageRow> Rows)> Lines(IEnumerable<UsageRow> rows, Func<UsageRow, string> key, string? parent)
        => rows.GroupBy(key).Select(g => (Line: new UsageLine(g.Key, parent, Sum(g), Costs(g)), Rows: g.ToList()))
            .OrderByDescending(g => g.Line.Costs.Values.Sum()).ThenByDescending(g => g.Line.Tokens.Total).ThenBy(g => g.Line.Name, StringComparer.Ordinal);
}
