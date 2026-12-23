using System;
using System.Collections.Generic;
using System.Globalization;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Inclusive value range of a chart's y axis.</summary>
public readonly record struct AxisRange(double Min, double Max)
{
    public double Span => Math.Max(Max - Min, double.Epsilon);
}

/// <summary>
/// Pure axis helpers for the live charts: value-range scaling and time-axis tick labels. They live
/// here (not in the WPF control) so the scaling rules are unit-testable and shared by every chart.
/// Display side only - no telemetry, no sampling, no persistence.
/// </summary>
public static class ChartAxis
{
    /// <summary>Time format used for the chart's x axis.</summary>
    public const string TimeFormat = "HH:mm:ss";

    /// <summary>Axis label format for a time span: seconds for live charts, dates for the long-term history.</summary>
    public static string FormatFor(TimeSpan span) => span.TotalHours <= 2 ? TimeFormat
        : span.TotalHours <= 36 ? "HH:mm" : span.TotalDays <= 10 ? "dd.MM. HH:mm" : "dd.MM.yy";

    /// <summary>
    /// Value range for a series of samples. Rules:
    /// <list type="bullet">
    /// <item>no samples -> <c>0..1</c>, so an empty buffer draws a clean empty plot;</item>
    /// <item>only non-negative samples -> the lower bound is clamped to 0 (never a negative axis);</item>
    /// <item>a constant series -> the range is widened by one unit so the line is not flat on the axis;</item>
    /// <item>otherwise a small symmetric pad keeps the line away from the frame.</item>
    /// </list>
    /// </summary>
    public static AxisRange Range(IReadOnlyList<double> values, double padFraction = 0.1)
    {
        if (values is null || values.Count == 0) return new AxisRange(0, 1);

        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        bool nonNegative = true;
        foreach (var v in values)
        {
            if (double.IsNaN(v)) continue;
            if (v < min) min = v;
            if (v > max) max = v;
            if (v < 0) nonNegative = false;
        }
        if (min > max) return new AxisRange(0, 1); // nothing but NaN

        if (max - min < 1e-9)
        {
            // Constant series: show 0..value for a non-negative metric, otherwise value-1..value+1.
            if (nonNegative) return new AxisRange(0, Math.Abs(max) < 1e-9 ? 1 : max);
            return new AxisRange(min - 1, max + 1);
        }

        var pad = (max - min) * Math.Clamp(padFraction, 0, 0.5);
        var lo = min - pad;
        var hi = max + pad;
        if (nonNegative && lo < 0) lo = 0; // clamp: no negative axis for positive-only measurements
        return new AxisRange(lo, hi);
    }

    /// <summary>
    /// Evenly spaced time ticks covering <paramref name="first"/>..<paramref name="last"/>.
    /// A degenerate span (no or a single sample) yields exactly one tick.
    /// </summary>
    public static IReadOnlyList<TimeTick> TimeTicks(DateTimeOffset first, DateTimeOffset last, int maxTicks = 4, string format = TimeFormat)
    {
        var count = Math.Max(1, maxTicks);
        var span = (last - first).TotalSeconds;
        if (!(span > 0))
            return new[] { new TimeTick(first, Format(first, format)) };

        var ticks = new List<TimeTick>(count);
        for (int i = 0; i < count; i++)
        {
            var t = first + TimeSpan.FromSeconds(span * i / (count - 1.0));
            ticks.Add(new TimeTick(t, Format(t, format)));
        }
        return ticks;
    }

    public static string Format(DateTimeOffset time, string format = TimeFormat)
        => time.ToLocalTime().ToString(format, CultureInfo.CurrentCulture);
}

/// <summary>One labelled position on the chart's time axis.</summary>
public readonly record struct TimeTick(DateTimeOffset Time, string Label);
