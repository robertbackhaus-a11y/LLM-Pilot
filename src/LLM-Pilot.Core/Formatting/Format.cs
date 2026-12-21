using System;
using System.Globalization;

namespace LLM_Pilot.Core.Formatting;

/// <summary>
/// ST01: the single place where every unit and number format of LLM-PILOT is defined.
/// Binding rules for the whole application:
/// - a missing, null, NaN or infinite measurement renders as <see cref="Na"/> and never as "0";
/// - every number is rendered with <see cref="Culture"/>, i.e. the culture of the active UI language,
///   so the German UI shows "1.234" / "0,5" while the English UI shows "1,234" / "0.5";
/// - units are spelled once per unit here ("°C", "W", "%", "tokens/s", "MHz", "GiB", "s", "ms").
/// Persistence, CSV export and benchmark parameter strings deliberately keep their invariant, machine
/// readable format and must not be routed through this class.
/// </summary>
public static class Format
{
    /// <summary>The only text that stands for "no measurement". Never "0", never empty.</summary>
    public const string Na = "n/a";

    private const double Gib = 1073741824.0;
    private const double Mib = 1048576.0;

    /// <summary>Culture used for every rendered number; follows the UI language via <see cref="SetLanguage"/>.</summary>
    public static CultureInfo Culture { get; private set; } = new("en-US");

    /// <summary>
    /// Word used for a non-positive duration ("off"). Language dependent, set by the UI layer
    /// (<see cref="LLM_Pilot.Strings"/>) so that no unit word is hard-coded here.
    /// </summary>
    public static Func<string> OffText { get; set; } = () => "off";

    /// <summary>Sets the rendering culture from the configured UI language ("de" -> de-DE, otherwise en-US).</summary>
    public static void SetLanguage(string? configured)
    {
        var name = string.Equals(configured, "de", StringComparison.OrdinalIgnoreCase) ? "de-DE" : "en-US";
        try
        {
            Culture = new CultureInfo(name);
        }
        catch (CultureNotFoundException)
        {
            Culture = new CultureInfo("en-US");
        }
    }

    // ---- primitives ---------------------------------------------------------------------------------

    private static bool IsUsable(double? value) => value is double v && !double.IsNaN(v) && !double.IsInfinity(v);

    /// <summary>Renders a number with the given custom format, or <see cref="Na"/> when it is missing.</summary>
    public static string Number(double? value, string format)
        => IsUsable(value) ? value!.Value.ToString(format, Culture) : Na;

    /// <summary>Grouped integer count (token counts, sample sizes, core counts).</summary>
    public static string Count(long? value) => value is long v ? v.ToString("N0", Culture) : Na;

    public static string Count(int? value) => value is int v ? v.ToString("N0", Culture) : Na;

    /// <summary>Fraction 0..1 as a percentage. "n/a" without a sample.</summary>
    public static string Rate(double? fraction) => IsUsable(fraction) ? Number(fraction * 100.0, "0.0") + " %" : Na;

    /// <summary>Already-scaled percentage 0..100; "n/a" without a sample.</summary>
    public static string Pct(double? value) => IsUsable(value) ? Number(value, "0.#") + " %" : Na;

    // ---- units --------------------------------------------------------------------------------------------

    /// <summary>Temperature in °C; "n/a" when the sensor did not report.</summary>
    public static string Temp(double? value) => IsUsable(value) ? Number(value, "0") + " °C" : Na;

    /// <summary>Power draw in W.</summary>
    public static string Watts(double? value) => IsUsable(value) ? Number(value, "0.0") + " W" : Na;

    /// <summary>Clock rate in MHz.</summary>
    public static string Mhz(int? value) => value is int v ? v.ToString("N0", Culture) + " MHz" : Na;

    /// <summary>Throughput in tokens/s; "n/a" without a sample (never 0 for "no data").</summary>
    public static string Tps(double? value) => IsUsable(value) ? Number(value, "0.#") + " tokens/s" : Na;

    /// <summary>Duration in milliseconds.</summary>
    public static string Ms(double? value) => IsUsable(value) ? Number(value, "0.#") + " ms" : Na;

    /// <summary>Duration in seconds with two decimals.</summary>
    public static string Seconds(double? value) => IsUsable(value) ? Number(value, "0.00") + " s" : Na;

    /// <summary>Monetary amount with the configured currency code; "n/a" without a measurement.</summary>
    public static string Price(double? value, string? currency) =>
        IsUsable(value) ? Number(value, "0.0000") + " " + (string.IsNullOrWhiteSpace(currency) ? Na : currency) : Na;

    /// <summary>Byte count scaled to GiB/MiB; "n/a" when the size is unknown.</summary>
    public static string Bytes(long? bytes)
    {
        if (bytes is not long b) return Na;
        return b >= Gib ? Number(b / Gib, "0.0") + " GiB" : Number(b / Mib, "0") + " MiB";
    }

    /// <summary>Human duration; a non-positive value means "off", not "0 s".</summary>
    public static string Duration(double? seconds)
    {
        if (seconds is not double s || double.IsNaN(s)) return Na;
        if (s <= 0) return (OffText ?? (() => "off")).Invoke();
        if (s < 60) return Number(s, "0") + " s";
        if (s < 3600) return Number(s / 60.0, "0.#") + " min";
        return Number(s / 3600.0, "0.#") + " h";
    }

    /// <summary>Local wall-clock time stamp used by the live tables.</summary>
    public static string Time(DateTime value) => value.ToString("HH:mm:ss", Culture);

    /// <summary>Local date and minute of a model timestamp; "n/a" when it is unknown.</summary>
    public static string Modified(DateTimeOffset? value)
        => value is DateTimeOffset d ? d.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Culture) : Na;
}
