using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Time-weighted average, maximum and observed time of one metric inside one hour.</summary>
public sealed class MetricHourValue
{
    public double Average { get; set; }
    public double Max { get; set; }
    /// <summary>Seconds really observed; the rest of the hour is unknown, not 0.</summary>
    public double Seconds { get; set; }

    internal void Add(double value, double seconds)
    {
        Max = Seconds > 0 ? Math.Max(Max, value) : value;
        Seconds += seconds;
        Average += (value - Average) * seconds / Seconds;
    }
}

public sealed class MetricHour
{
    /// <summary>Start of the hour in UTC.</summary>
    public DateTimeOffset Start { get; set; }
    /// <summary>Values by <see cref="MetricSeriesId"/> name; unknown names of newer versions are kept.</summary>
    public Dictionary<string, MetricHourValue> Values { get; set; } = new();
}

public sealed class MetricLogDocument
{
    public int Version { get; set; } = 1;
    public List<MetricHour> Hours { get; set; } = new();
}

/// <summary>
/// Long-term history of every charted metric as hourly averages in %APPDATA%\LLM-Pilot\metric-history.json. Hours
/// without observation are absent. All members are thread-safe: samples arrive on the monitor threads.
/// </summary>
public sealed class MetricLog
{
    /// <summary>A longer pause between two samples is a gap and is not counted as observed time.</summary>
    private const double MaxGapSeconds = 90;

    private readonly object _gate = new();
    private readonly Dictionary<MetricSeriesId, MetricSample> _last = new();
    private readonly MetricLogDocument _document;

    public MetricLog(MetricLogDocument? document = null) => _document = document ?? new MetricLogDocument();

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "metric-history.json");

    /// <summary>Records every new sample of all series of a live history.</summary>
    public void Attach(MetricsHistory history)
    {
        foreach (var id in history.Series) history.Buffer(id).Added += sample => Add(id, sample);
    }

    /// <summary>A sample holds until the next one, so each pair adds the earlier value for the time between them.</summary>
    public void Add(MetricSeriesId id, MetricSample sample)
    {
        lock (_gate)
        {
            var known = _last.TryGetValue(id, out var before);
            _last[id] = sample;
            if (!known) return;
            var seconds = (sample.Timestamp - before.Timestamp).TotalSeconds;
            if (seconds <= 0 || seconds > MaxGapSeconds) return;
            var values = HourOf(before.Timestamp).Values;
            if (!values.TryGetValue(id.ToString(), out var value)) values[id.ToString()] = value = new MetricHourValue();
            value.Add(before.Value, seconds);
        }
    }

    private MetricHour HourOf(DateTimeOffset time)
    {
        var utc = time.UtcDateTime;
        var start = new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero);
        var index = _document.Hours.FindLastIndex(h => h.Start <= start);
        if (index >= 0 && _document.Hours[index].Start == start) return _document.Hours[index];
        var hour = new MetricHour { Start = start };
        _document.Hours.Insert(index + 1, hour);
        return hour;
    }

    /// <summary>Hourly values of one series since a point in time, oldest first.</summary>
    public IReadOnlyList<(DateTimeOffset Start, MetricHourValue Value)> Series(MetricSeriesId id, DateTimeOffset since)
    {
        lock (_gate)
            return _document.Hours.Where(h => h.Start >= since && h.Values.ContainsKey(id.ToString()))
                .Select(h => (h.Start, Copy(h.Values[id.ToString()]))).ToList();
    }

    private static MetricHourValue Copy(MetricHourValue v) => new() { Average = v.Average, Max = v.Max, Seconds = v.Seconds };

    /// <summary>First missing hour of every hole between the given hours.</summary>
    public static IReadOnlyList<DateTimeOffset> Gaps(IReadOnlyList<(DateTimeOffset Start, MetricHourValue Value)> series)
        => series.Zip(series.Skip(1)).Where(p => p.Second.Start - p.First.Start > TimeSpan.FromHours(1))
            .Select(p => p.First.Start.AddHours(1)).ToList();

    /// <summary>Loads the file; an unreadable one is kept as "*.defekt" and the log starts empty.</summary>
    public static MetricLog Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new MetricLog();
        try
        {
            var document = JsonSerializer.Deserialize<MetricLogDocument>(File.ReadAllText(path)) ?? new MetricLogDocument();
            document.Hours = (document.Hours ?? new()).Where(h => h?.Values is not null).OrderBy(h => h.Start).ToList();
            return new MetricLog(document);
        }
        catch (JsonException)
        {
            File.Copy(path, path + ".defekt", overwrite: true);
            return new MetricLog();
        }
    }

    /// <summary>Drops expired hours and writes the file atomically.</summary>
    public void Save(int retentionDays, DateTimeOffset now, string? path = null)
    {
        path ??= DefaultPath;
        string json;
        lock (_gate)
        {
            _document.Hours.RemoveAll(h => h.Start < now.AddDays(-retentionDays));
            json = JsonSerializer.Serialize(_document);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>CSV with one line per hour and metric, UTF-8 with BOM like the other exports.</summary>
    public void WriteCsv(string path)
    {
        var csv = new StringBuilder("hour_local;metric;unit;average;maximum;observed_seconds").AppendLine();
        lock (_gate)
            foreach (var hour in _document.Hours)
                foreach (var (name, value) in hour.Values)
                    csv.AppendLine(string.Join(';', hour.Start.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), name,
                        Enum.TryParse<MetricSeriesId>(name, out var id) ? MetricsHistory.UnitOf(id) : "",
                        value.Average.ToString("0.###", CultureInfo.InvariantCulture), value.Max.ToString("0.###", CultureInfo.InvariantCulture),
                        value.Seconds.ToString("0", CultureInfo.InvariantCulture)));
        File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
    }
}
