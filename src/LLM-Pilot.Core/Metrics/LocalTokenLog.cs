using System.Globalization;
using System.Text.Json;
using LLM_Pilot.Core.Usage;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// Tokens of the local models per local day, backend and model, in %APPDATA%\LLM-Pilot\token-history.json. A day without observation is
/// absent. Thread-safe: the counters arrive on the monitor thread.
/// </summary>
public sealed class LocalTokenLog
{
    private readonly object _gate = new();
    private readonly SortedDictionary<string, DayTokens> _days = new(StringComparer.Ordinal);

    /// <summary>
    /// One day in the file. Input and output are the sums and were all that version 1.5.0 stored, so older files stay
    /// readable and the part no model accounts for remains visible.
    /// </summary>
    private sealed class DayTokens
    {
        public long Input { get; set; }
        public long Output { get; set; }
        public List<ModelTokens> Models { get; set; } = new();
    }

    private sealed class ModelTokens
    {
        public string Backend { get; set; } = "";
        public string Model { get; set; } = "";
        public long Input { get; set; }
        public long Output { get; set; }
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "token-history.json");

    private static string Key(DateTimeOffset time) => time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Adding 0 marks the day as observed. Without a model the tokens only count for the day.</summary>
    public void Add(long prompt, long generated, DateTimeOffset now, string backend = "", string? model = null)
    {
        (prompt, generated) = (Math.Max(0, prompt), Math.Max(0, generated));
        lock (_gate)
        {
            if (!_days.TryGetValue(Key(now), out var day)) _days[Key(now)] = day = new DayTokens();
            day.Input += prompt;
            day.Output += generated;
            if (string.IsNullOrEmpty(model) || prompt + generated == 0) return;
            var entry = day.Models.Find(m => m.Backend == backend && m.Model == model);
            if (entry is null) day.Models.Add(entry = new ModelTokens { Backend = backend, Model = model });
            entry.Input += prompt;
            entry.Output += generated;
        }
    }

    /// <summary>Null when nothing was observed on that day.</summary>
    public TokenUsage? Day(DateTimeOffset now)
    {
        lock (_gate) return _days.TryGetValue(Key(now), out var day) ? new TokenUsage(day.Input, day.Output) : null;
    }

    /// <summary>All days; tokens without a known model are rows without a backend and a model.</summary>
    public IReadOnlyList<UsageRow> Rows()
    {
        var rows = new List<UsageRow>();
        lock (_gate)
            foreach (var (key, day) in _days)
            {
                if (!DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
                rows.AddRange(day.Models.Select(m => new UsageRow(date, m.Backend, m.Model, new TokenUsage(m.Input, m.Output))));
                var rest = new TokenUsage(Math.Max(0, day.Input - day.Models.Sum(m => m.Input)), Math.Max(0, day.Output - day.Models.Sum(m => m.Output)));
                if (rest.Total > 0) rows.Add(new UsageRow(date, "", "", rest));
            }
        return rows;
    }

    /// <summary>Loads the file; an unreadable one is kept as "*.defekt" and the log starts empty.</summary>
    public static LocalTokenLog Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new LocalTokenLog();
        try
        {
            var log = new LocalTokenLog();
            foreach (var (key, day) in JsonSerializer.Deserialize<Dictionary<string, DayTokens?>>(File.ReadAllText(path)) ?? new())
            {
                if (day is null) continue;
                (day.Models ??= new()).RemoveAll(m => m is null);
                log._days[key] = day;
            }
            return log;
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
            json = JsonSerializer.Serialize(_days);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }
}
