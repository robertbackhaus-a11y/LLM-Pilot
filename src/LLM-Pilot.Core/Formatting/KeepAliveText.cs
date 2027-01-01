using LLM_Pilot.Core.Metrics;

namespace LLM_Pilot.Core.Formatting;

/// <summary>Keep-alive times as typed in the settings: "30s", "5m", "1.5h"; a plain number means seconds.</summary>
public static class KeepAliveText
{
    public const int MaxSeconds = 7 * 24 * 3600;

    public static string Format(int seconds)
    {
        if (seconds <= 0) return "0";
        if (seconds % 3600 == 0) return (seconds / 3600) + "h";
        if (seconds % 60 == 0) return (seconds / 60) + "m";
        return seconds + "s";
    }

    /// <summary>Either decimal separator works, whatever the language of Windows.</summary>
    public static bool TryParse(string? text, out int seconds)
    {
        seconds = 0;
        var value = (text ?? "").Trim().ToLowerInvariant();
        int unit = value.Length == 0 ? 1 : value[^1] switch { 'h' => 3600, 'm' => 60, _ => 1 };
        if (value.EndsWith('h') || value.EndsWith('m') || value.EndsWith('s')) value = value[..^1];
        if (!PriceText.TryParse(value, out var number) || number < 0 || number * unit > MaxSeconds) return false;
        seconds = (int)Math.Ceiling(number * unit); // 0 unloads at once, so a fraction of a second must not become 0
        return true;
    }
}
