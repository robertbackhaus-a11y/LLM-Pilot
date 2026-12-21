using System.Text.Json;
using System.Text.Json.Serialization;
using LLM_Pilot.Core.Models;

namespace LLM_Pilot.Core.Config;

/// <summary>
/// JSON configuration in %APPDATA%\LLM-Pilot\config.json. Adapted from LuefterPilot.Core.ConfigStore:
/// indented JSON, enum names, atomic write via a temporary file, and a Sanitize step that clamps
/// values loaded from a file the user (or another program) may have edited.
/// </summary>
public static class ConfigStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "config.json");

    public static AppConfig? Load(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Options);
            return config is null ? null : Sanitize(config);
        }
        catch (JsonException)
        {
            // Keep the broken file instead of silently overwriting user data.
            try { File.Copy(path, path + ".defekt", overwrite: true); } catch { }
            return null;
        }
    }

    /// <summary>Bring a loaded configuration into valid ranges; the file may be edited externally.</summary>
    public static AppConfig Sanitize(AppConfig c)
    {
        c.UpdateIntervalMs = Math.Clamp(c.UpdateIntervalMs, 250, 60000);
        c.BackgroundUpdateIntervalMs = Math.Clamp(c.BackgroundUpdateIntervalMs, 500, 120000);
        c.ChartWindowMinutes = Math.Clamp(c.ChartWindowMinutes, 1, 1440);
        c.DefaultKeepAliveSeconds = Math.Clamp(c.DefaultKeepAliveSeconds, 0, 7 * 24 * 3600);
        c.PowerPricePerKwh = Limit(c.PowerPricePerKwh, 0, 1000, 0.35);
        // EC03: retention days are clamped to a sane range; 0 means "keep everything".
        c.EnergyHistoryRetentionDays = Math.Clamp(c.EnergyHistoryRetentionDays, 0, 36500);
        c.Language = (c.Language ?? "").Trim().ToLowerInvariant().StartsWith("de") ? "de" : "en";
        if (string.IsNullOrWhiteSpace(c.OllamaEndpoint)) c.OllamaEndpoint = "http://127.0.0.1:11434";
        if (string.IsNullOrWhiteSpace(c.Currency)) c.Currency = "EUR";
        c.OverviewSlots_ ??= new();
        c.WindowWidth = LimitNullable(c.WindowWidth, 200, 4096);
        c.WindowHeight = LimitNullable(c.WindowHeight, 150, 4096);
        c.WindowLeft = LimitNullable(c.WindowLeft, -10000, 10000);
        c.WindowTop = LimitNullable(c.WindowTop, -10000, 10000);
        return c;
    }

    private static double Limit(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static double? LimitNullable(double? value, double min, double max) =>
        value is double v && double.IsFinite(v) ? Math.Clamp(v, min, max) : null;

    /// <summary>Deep copy, e.g. for a worker thread that must not see half-updated state.</summary>
    public static AppConfig Clone(AppConfig config) =>
        JsonSerializer.Deserialize<AppConfig>(JsonSerializer.SerializeToUtf8Bytes(config, Options), Options)!;

    public static void Save(AppConfig config, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, Options));
        File.Move(tmp, path, overwrite: true);
    }
}
