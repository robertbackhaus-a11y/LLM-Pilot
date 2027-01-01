namespace LLM_Pilot.Core.Usage;

/// <summary>
/// Prepaid credit as the user read it at the provider, in US dollars. The providers do not report it to other programs,
/// so the rest is estimated from the costs since then.
/// </summary>
public sealed class ApiBalance
{
    public const string Currency = "USD";

    public double Amount { get; set; }
    public DateTimeOffset SetAt { get; set; }
    /// <summary>Costs of that UTC day which were already known, and therefore already taken off the amount.</summary>
    public double SpentThatDay { get; set; }

    private static DateOnly UtcDay(DateTimeOffset time) => DateOnly.FromDateTime(time.UtcDateTime);

    private static double Spent(IEnumerable<UsageRow> rows) => UsageTable.Costs(rows).GetValueOrDefault(Currency);

    public static ApiBalance Set(double amount, DateTimeOffset now, IEnumerable<UsageRow> rows)
        => new() { Amount = amount, SetAt = now, SpentThatDay = Spent(UsageTable.Within(rows, UtcDay(now), UtcDay(now))) };

    public double Remaining(IEnumerable<UsageRow> rows)
        => Amount - Math.Max(0, Spent(UsageTable.Within(rows, UtcDay(SetAt), DateOnly.MaxValue)) - SpentThatDay);
}
