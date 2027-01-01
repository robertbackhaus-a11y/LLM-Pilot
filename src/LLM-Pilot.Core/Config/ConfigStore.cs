using System.Text.Json;
using System.Text.Json.Serialization;
using LLM_Pilot.Core.Backends;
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
        // Robust deserialization of files written by another (older or newer) version:
        // property names match case-insensitively, numbers may arrive as strings, and an enum
        // value this version does not know falls back to its default instead of throwing.
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
        Converters = { new LenientEnumConverterFactory() },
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
        catch (Exception)
        {
            // Any unreadable/foreign file (malformed JSON, wrong root type, locked file) keeps a copy
            // instead of silently overwriting user data; the caller then starts with defaults.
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
        c.OffPeakPricePerKwh = Limit(c.OffPeakPricePerKwh, 0, 1000, 0.28);
        if (!Metrics.Tariff.TryParseTime(c.OffPeakStart, out _)) c.OffPeakStart = "22:00";
        if (!Metrics.Tariff.TryParseTime(c.OffPeakEnd, out _)) c.OffPeakEnd = "06:00";
        c.MonthlyBudget = Limit(c.MonthlyBudget, 0, 1_000_000, 0);
        c.HomeAssistantUrl = (c.HomeAssistantUrl ?? "").Trim().TrimEnd('/');
        c.HomeAssistantEntity = (c.HomeAssistantEntity ?? "").Trim();
        c.HomeAssistantTokenProtected ??= "";
        c.AnthropicAdminKeyProtected ??= "";
        c.OpenAiAdminKeyProtected ??= "";
        c.BudgetAlertShown ??= "";
        c.UpdateNotified ??= "";
        c.BasaltFolder = (c.BasaltFolder ?? "").Trim().Trim('"').TrimEnd('\\', '/');
        // EC03: retention days are clamped to a sane range; 0 means "keep everything".
        c.EnergyHistoryRetentionDays = Math.Clamp(c.EnergyHistoryRetentionDays, 0, 36500);
        c.MetricHistoryRetentionDays = Math.Clamp(c.MetricHistoryRetentionDays, 1, 730);
        SanitizeDiagnostics(c);
        c.Language = (c.Language ?? "").Trim().ToLowerInvariant().StartsWith("de") ? "de" : "en";
        if (string.IsNullOrWhiteSpace(c.OllamaEndpoint)) c.OllamaEndpoint = "http://127.0.0.1:11434";
        if (string.IsNullOrWhiteSpace(c.Currency)) c.Currency = "EUR";
        MigrateBackends(c);
        c.OverviewSlots_ ??= new();
        c.WindowWidth = LimitNullable(c.WindowWidth, 200, 4096);
        c.WindowHeight = LimitNullable(c.WindowHeight, 150, 4096);
        c.WindowLeft = LimitNullable(c.WindowLeft, -10000, 10000);
        c.WindowTop = LimitNullable(c.WindowTop, -10000, 10000);
        return c;
    }

    /// <summary>
    /// MB03: MB03 migration of the single-endpoint configuration into the backend list. Idempotent: running it
    /// twice on the same configuration yields the same list. A v0.7.0 file (no <c>Backends</c> field, or an empty
    /// one) is filled from <see cref="AppConfig.OllamaEndpoint"/> so nothing is lost; entries with an empty or
    /// duplicate endpoint are dropped, an entry with an unknown backend type is kept but resolves to "N".
    /// <see cref="AppConfig.OllamaEndpoint"/> always mirrors the active entry, so the old field keeps working.
    /// </summary>
    public static void MigrateBackends(AppConfig c)
    {
        c.Backends ??= new List<BackendEndpointConfig>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var kept = new List<BackendEndpointConfig>();
        foreach (var entry in c.Backends)
        {
            if (entry is null) continue;
            entry.Endpoint = (entry.Endpoint ?? "").Trim().TrimEnd('/');
            if (entry.Endpoint.Length == 0) continue;              // nothing usable -> dropped, not invented
            if (!seen.Add(entry.Endpoint)) continue;                // duplicate endpoint -> dropped
            entry.Id = string.IsNullOrWhiteSpace(entry.Id) ? BackendIds.FromEndpoint(entry.Endpoint) : entry.Id.Trim();
            entry.Name = entry.Name ?? "";
            entry.Kind = entry.Kind ?? "";
            kept.Add(entry);
        }
        if (kept.Count == 0)
        {
            // Migration path from v0.7.0: the legacy endpoint becomes the single active backend.
            var endpoint = string.IsNullOrWhiteSpace(c.OllamaEndpoint) ? "http://127.0.0.1:11434" : c.OllamaEndpoint.Trim().TrimEnd('/');
            kept.Add(new BackendEndpointConfig
            {
                Id = BackendIds.FromEndpoint(endpoint),
                Name = "",
                Kind = LLM_Pilot.Core.Backends.BackendKinds.OllamaId,
                Endpoint = endpoint,
                Active = true,
            });
        }
        if (!kept.Any(b => b.Active)) kept[0].Active = true;
        // Exactly one active backend: activating another one deactivates the previous one.
        var active = false;
        foreach (var entry in kept)
        {
            if (!entry.Active) continue;
            if (active) { entry.Active = false; continue; }
            active = true;
        }
        c.Backends = kept;
        var current = kept.First(b => b.Active);
        c.OllamaEndpoint = current.Endpoint;
        c.BackendKind = current.Kind;
    }

    /// <summary>
    /// v0.9.0 (DG02-DG06): clamps the diagnostic thresholds, windows and retention. Idempotent: sanitising an
    /// already sanitised configuration changes nothing. A v0.8.0 file has none of these fields, so they simply keep
    /// their defaults - no backend, price, overview-slot, theme or language setting is touched here, and an unknown
    /// field in the file never causes an exception (System.Text.Json ignores it by default).
    /// </summary>
    public static void SanitizeDiagnostics(AppConfig c)
    {
        c.DiagnosticGpuUtilizationHighPercent = Limit(c.DiagnosticGpuUtilizationHighPercent, 0, 100, 90);
        c.DiagnosticMemoryControllerHighPercent = Limit(c.DiagnosticMemoryControllerHighPercent, 0, 100, 85);
        c.DiagnosticVramHighPercent = Limit(c.DiagnosticVramHighPercent, 0, 100, 90);
        c.DiagnosticRamHighPercent = Limit(c.DiagnosticRamHighPercent, 0, 100, 90);
        c.DiagnosticTemperatureHighCelsius = Limit(c.DiagnosticTemperatureHighCelsius, -40, 200, 83);
        c.DiagnosticWindowMinutes = Math.Clamp(c.DiagnosticWindowMinutes, 1, 60);
        // The minimum sample gate can never be switched off: it stays at least 2.
        c.DiagnosticMinSamples = Math.Max(2, c.DiagnosticMinSamples);
        c.DiagnosticGapFactor = Math.Max(1, c.DiagnosticGapFactor);
        c.DiagnosticRuntimeMinSamples = Math.Max(2, c.DiagnosticRuntimeMinSamples);
        c.DiagnosticRuntimeWindowMinutes = Math.Clamp(c.DiagnosticRuntimeWindowMinutes, 1, 240);
        c.DiagnosticThrashingTransitions = Math.Max(2, c.DiagnosticThrashingTransitions);
        c.DiagnosticUnusedModelVramSharePercent = Limit(c.DiagnosticUnusedModelVramSharePercent, 0, 100, 90);
        c.DiagnosticBackendAvailabilityLowPercent = Limit(c.DiagnosticBackendAvailabilityLowPercent, 0, 100, 50);
        c.DiagnosticBackendLatencyHighMs = Limit(c.DiagnosticBackendLatencyHighMs, 1, 3600000, 2000);
        // DG06 retention: 0 means "keep everything", the count bound is never negative.
        c.DiagnosticHistoryRetentionDays = Math.Clamp(c.DiagnosticHistoryRetentionDays, 0, 36500);
        c.DiagnosticHistoryMaxTransitions = Math.Max(0, c.DiagnosticHistoryMaxTransitions);
    }

    private static double Limit(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static double? LimitNullable(double? value, double min, double max) =>
        value is double v && double.IsFinite(v) ? Math.Clamp(v, min, max) : null;

    /// <summary>Deep copy, e.g. for a worker thread that must not see half-updated state.</summary>
    public static AppConfig Clone(AppConfig config) =>
        JsonSerializer.Deserialize<AppConfig>(JsonSerializer.SerializeToUtf8Bytes(config, Options), Options)!;

    /// <summary>
    /// Copies every setting of <paramref name="source"/> into the configuration object the application runs
    /// with, so a newly added setting can never be forgotten. Window placement and what was already notified
    /// stay: they are no settings, and the running window may have changed them while the dialog was open.
    /// </summary>
    public static void CopyInto(AppConfig source, AppConfig target)
    {
        var copy = Clone(source);
        foreach (var property in typeof(AppConfig).GetProperties())
        {
            if (property.Name is nameof(AppConfig.WindowLeft) or nameof(AppConfig.WindowTop)
                or nameof(AppConfig.WindowWidth) or nameof(AppConfig.WindowHeight) or nameof(AppConfig.WindowMaximized)
                or nameof(AppConfig.BudgetAlertShown) or nameof(AppConfig.UpdateNotified)) continue;
            if (property.CanWrite) property.SetValue(target, property.GetValue(copy));
        }
    }

    public static void Save(AppConfig config, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, Options));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>
/// Reads any enum value without throwing: a name this version does not know (for example a setting written by
/// a newer version) resolves to the enum's default instead of failing the whole configuration load, and a numeric
/// value is accepted as well. Writing always uses the declared name, so an older version can still read the file
/// (System.Text.Json ignores members it does not know).
/// </summary>
public sealed class LenientEnumConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(LenientEnumConverter<>).MakeGenericType(typeToConvert))!;
}

internal sealed class LenientEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var text = reader.GetString();
            return !string.IsNullOrWhiteSpace(text) && Enum.TryParse<T>(text, ignoreCase: true, out var parsed) ? parsed : default;
        }
        if (reader.TokenType == JsonTokenType.Number)
        {
            try
            {
                var number = reader.GetInt64();
                foreach (var defined in Enum.GetValues<T>())
                    if (Convert.ToInt64(defined) == number) return defined;
            }
            catch (Exception) { }
        }
        else if (reader.TokenType != JsonTokenType.Null)
        {
            using var _ = JsonDocument.ParseValue(ref reader);   // consume an unexpected shape, keep loading
        }
        return default;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
