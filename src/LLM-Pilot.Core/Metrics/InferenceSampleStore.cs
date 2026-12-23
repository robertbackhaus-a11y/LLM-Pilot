using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// IA05: phase of a request relative to model residency. "Cold" means the request paid a model load
/// (Ollama reported a load_duration &gt; 0); "Warm" means the model was already resident and no load
/// duration was reported; "Unknown" means the basis is missing, so the sample is never counted as warm.
/// </summary>
public enum InferencePhase
{
    /// <summary>Not classifiable from the reported fields - shown as n/a, never merged into warm.</summary>
    Unknown,
    /// <summary>The request included a model load (load_duration &gt; 0).</summary>
    Cold,
    /// <summary>The model was already resident (load_duration reported as 0).</summary>
    Warm,
}

/// <summary>
/// IA05: one persisted sample of a request that LLM-PILOT itself issued. Missing measurements stay null
/// ("n/a") - they are never stored as 0, so a later statistic cannot mistake "no data" for "zero".
/// </summary>
public sealed class InferenceSample
{
    public string Model { get; set; } = "";

    /// <summary>
    /// v0.8.0: stable identifier of the backend that served the request (host:port[/path]). Empty means
    /// unknown - samples of different backends are never merged into one statistic; the empty value is
    /// shown as "n/a", never as a backend name.
    /// </summary>
    public string BackendId { get; set; } = "";

    /// <summary>When the request completed (local time); the retention clock runs on this value.</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>Total request duration in seconds as reported by Ollama; null when the field is absent.</summary>
    public double? TotalSeconds { get; set; }

    /// <summary>Model load duration in seconds; null when the field is absent.</summary>
    public double? LoadSeconds { get; set; }

    /// <summary>Generation throughput (eval tokens / eval_duration); null when there is no basis.</summary>
    public double? TokensPerSecond { get; set; }

    /// <summary>Time to first token in seconds; null for non-streaming requests (they have no first chunk).</summary>
    public double? TtftSeconds { get; set; }

    /// <summary>true when the request was issued with stream:true.</summary>
    public bool Streamed { get; set; }

    /// <summary>Cold/warm classification derived from the reported load duration; Unknown when absent.</summary>
    public InferencePhase Phase { get; set; } = InferencePhase.Unknown;

    /// <summary>IA04 outcome of this request (stop/length/abort/error); kept so the sample stays interpretable.</summary>
    public string? Outcome { get; set; }
}

/// <summary>Whole persisted sample file: schema version plus the samples, oldest first.</summary>
public sealed class InferenceSampleDocument
{
    public int Version { get; set; } = InferenceSampleStore.Version;
    public List<InferenceSample> Samples { get; set; } = new();
}

/// <summary>
/// IA05: persistent sample store for own inference requests in %APPDATA%\LLM-Pilot\inference-samples.json.
/// Same conventions as <see cref="EnergyHistoryStore"/>: indented JSON, atomic write via a .tmp file and
/// <see cref="File.Move"/>, and an unparseable file is preserved as "&lt;path&gt;.defekt" instead of being
/// overwritten. Retention is bounded by both a maximum sample count and a maximum age.
/// </summary>
public static class InferenceSampleStore
{
    /// <summary>
    /// Version 2: tokens/s is based on eval_duration, and a short load_duration counts as warm. Version 1 divided
    /// by the total duration and called every request with a load_duration above 0 cold.
    /// </summary>
    public const int Version = 2;

    /// <summary>Default upper bound of kept samples (oldest are dropped first).</summary>
    public const int DefaultMaxSamples = 500;

    /// <summary>Default retention age in days; samples older than this are dropped.</summary>
    public const int DefaultMaxAgeDays = 30;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "inference-samples.json");

    /// <summary>
    /// Loads the samples. A missing file yields an empty document; a file that cannot be parsed is kept as
    /// "&lt;path&gt;.defekt" and an empty document is returned - user data is never destroyed.
    /// </summary>
    public static InferenceSampleDocument Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new InferenceSampleDocument();
        try
        {
            var doc = JsonSerializer.Deserialize<InferenceSampleDocument>(File.ReadAllText(path), Options);
            doc ??= new InferenceSampleDocument();
            doc.Samples ??= new List<InferenceSample>();
            doc.Samples.RemoveAll(s => s is null);
            doc.Samples.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
            if (doc.Version < 2)
            {
                foreach (var sample in doc.Samples)
                {
                    // The generation time was never stored, so an old speed cannot be corrected - it is dropped.
                    sample.TokensPerSecond = null;
                    if (sample.LoadSeconds is double load) sample.Phase = PerformanceStats.Classify(load);
                }
                doc.Version = Version;
            }
            return doc;
        }
        catch (JsonException)
        {
            try { File.Copy(path, path + ".defekt", overwrite: true); } catch { }
            return new InferenceSampleDocument();
        }
        catch (IOException)
        {
            return new InferenceSampleDocument();
        }
    }

    /// <summary>Writes the document atomically; the previous file is replaced only after the tmp write succeeded.</summary>
    public static void Save(InferenceSampleDocument document, string? path = null)
    {
        path ??= DefaultPath;
        document.Samples ??= new List<InferenceSample>();
        document.Version = Version;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(document, Options));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// Appends one sample, keeping the list sorted by timestamp. The count bound is applied immediately so a
    /// caller cannot grow the file without limit; the age bound is applied by <see cref="Prune"/>.
    /// </summary>
    public static void Append(InferenceSampleDocument document, InferenceSample sample, int maxSamples = DefaultMaxSamples)
    {
        if (document is null || sample is null) return;
        document.Samples ??= new List<InferenceSample>();
        document.Samples.Add(sample);
        document.Samples.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
        if (maxSamples > 0 && document.Samples.Count > maxSamples)
            document.Samples.RemoveRange(0, document.Samples.Count - maxSamples);
    }

    /// <summary>
    /// Retention: drops samples that are older than <paramref name="maxAge"/> days or that exceed
    /// <paramref name="maxSamples"/> (oldest first). Only clearly expired samples are removed; nothing is
    /// added, zeroed or reclassified.
    /// </summary>
    public static int Prune(InferenceSampleDocument document, DateTimeOffset now, int maxAgeDays = DefaultMaxAgeDays, int maxSamples = DefaultMaxSamples)
    {
        if (document?.Samples is null) return 0;
        int before = document.Samples.Count;
        if (maxAgeDays > 0)
        {
            var cutoff = now.AddDays(-maxAgeDays);
            document.Samples.RemoveAll(s => s.Timestamp < cutoff);
        }
        if (maxSamples > 0 && document.Samples.Count > maxSamples)
            document.Samples.RemoveRange(0, document.Samples.Count - maxSamples);
        return before - document.Samples.Count;
    }

    /// <summary>
    /// Converts an in-memory <see cref="InferenceResult"/> into a persisted sample. The phase comes from the
    /// reported load duration only: a missing load duration yields <see cref="InferencePhase.Unknown"/> and
    /// is never treated as warm.
    /// </summary>
    public static InferenceSample ToSample(InferenceResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new InferenceSample
        {
            Model = r.Model,
            BackendId = r.BackendId ?? "",
            Timestamp = r.Timestamp,
            TotalSeconds = r.TotalSeconds,
            LoadSeconds = r.LoadSeconds,
            TokensPerSecond = r.GenerationTokensPerSecond,
            TtftSeconds = r.TtftSeconds,
            Streamed = r.Streamed,
            // IA05: residency comes from the reported load_duration. Ollama reports it for every request, also
            // for a resident model, so 0 or a few milliseconds mean "warm".
            Phase = PerformanceStats.Classify(r.LoadDurationNs / 1e9),
            Outcome = r.Outcome.ToString(),
        };
    }

    /// <summary>Converts a batch of results, oldest first.</summary>
    public static List<InferenceSample> ToSamples(IEnumerable<InferenceResult> results)
        => results?.Select(ToSample).ToList() ?? new List<InferenceSample>();
}
