using System.Globalization;
using System.Text.Json;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// Tokens of the local models per local day, in %APPDATA%\LLM-Pilot\token-history.json. A day without observation is
/// absent. Thread-safe: the counters arrive on the monitor thread.
/// </summary>
public sealed class LocalTokenLog
{
    private readonly object _gate = new();
    private readonly SortedDictionary<string, TokenUsage> _days;

    public LocalTokenLog() : this(new SortedDictionary<string, TokenUsage>(StringComparer.Ordinal)) { }
    private LocalTokenLog(SortedDictionary<string, TokenUsage> days) => _days = days;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "token-history.json");

    private static string Key(DateTimeOffset time) => time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Adding 0 marks the day as observed.</summary>
    public void Add(long prompt, long generated, DateTimeOffset now)
    {
        lock (_gate)
        {
            _days.TryGetValue(Key(now), out var day);
            _days[Key(now)] = day + new TokenUsage(Math.Max(0, prompt), Math.Max(0, generated));
        }
    }

    /// <summary>Null when nothing was observed on that day.</summary>
    public TokenUsage? Day(DateTimeOffset now)
    {
        lock (_gate) return _days.TryGetValue(Key(now), out var day) ? day : null;
    }

    /// <summary>Loads the file; an unreadable one is kept as "*.defekt" and the log starts empty.</summary>
    public static LocalTokenLog Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new LocalTokenLog();
        try
        {
            var days = JsonSerializer.Deserialize<Dictionary<string, TokenUsage>>(File.ReadAllText(path)) ?? new();
            return new LocalTokenLog(new SortedDictionary<string, TokenUsage>(days, StringComparer.Ordinal));
        }
        catch (JsonException)
        {
            File.Copy(path, path + ".defekt", overwrite: true);
            return new LocalTokenLog();
        }
    }

    /// <summary>Drops expired days and writes the file atomically.</summary>
    public void Save(int retentionDays, DateTimeOffset now, string? path = null)
    {
        path ??= DefaultPath;
        string json;
        lock (_gate)
        {
            var oldest = Key(now.AddDays(-retentionDays));
            foreach (var day in _days.Keys.Where(d => string.CompareOrdinal(d, oldest) < 0).ToList()) _days.Remove(day);
            json = JsonSerializer.Serialize(_days.ToDictionary(d => d.Key, d => new { d.Value.Input, d.Value.Output }));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }
}
