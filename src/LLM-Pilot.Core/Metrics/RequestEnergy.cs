using System;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// Energy measured during one request. <see cref="NetWh"/> has the idle consumption of the same period removed,
/// so it shows what the request itself added; it is null while no idle power was measured yet.
/// </summary>
public sealed record RequestEnergy(double GrossWh, double? NetWh, double AverageWatts)
{
    /// <summary>The figure used for comparisons: net where an idle baseline exists, otherwise gross.</summary>
    public double ComparableWh => NetWh ?? GrossWh;

    public static RequestEnergy? Measure(EnergyMonitor? monitor, DateTimeOffset start, DateTimeOffset end, double? idleWatts)
    {
        if (monitor?.EnergyBetween(start, end) is not double gross) return null;
        var hours = (end - start).TotalHours;
        double? net = idleWatts is double idle ? Math.Max(0, gross - idle * hours) : null;
        return new RequestEnergy(gross, net, gross / hours);
    }
}
