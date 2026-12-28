using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// IA07: one fixed prompt of the reproducible benchmark prompt set. The prompts are constants of
/// <see cref="BenchmarkPromptSet"/> - never generated, randomised or taken from user input - so a run can be
/// repeated and compared.
/// </summary>
public sealed record BenchmarkPrompt(string Id, string Name, string Text, int MaxTokens);

/// <summary>
/// IA07: the fixed, documented prompt set. The canonical order below is the definition; each further model in a
/// run gets the order rotated by its index so that no model systematically occupies the "first, cold" position.
/// Changing a prompt changes <see cref="Fingerprint"/> and therefore marks runs as not comparable.
/// </summary>
public static class BenchmarkPromptSet
{
    /// <summary>Fingerprint of the prompt set (id, prompt length, max tokens per prompt), recorded in every run.</summary>
    public static string Fingerprint =>
        string.Join("|", Default().Select(p => p.Id + ":" + p.Text.Length + ":" + p.MaxTokens));

    /// <summary>The fixed prompt set in canonical order. Never empty, never randomised.</summary>
    public static IReadOnlyList<BenchmarkPrompt> Default() => new BenchmarkPrompt[]
    {
        new("p01-short-answer", "Short factual answer", "Name exactly one capital city of France. Answer with the city name only.", 16),
        new("p02-enumerate", "Short enumeration", "List three primary colours of light. Answer as a comma separated list.", 32),
        new("p03-explain", "Short explanation", "Explain in two sentences why the sky appears blue during the day.", 96),
        new("p04-reproduce", "Deterministic reproduction", "Repeat exactly the following text without any addition: LLM-PILOT benchmark prompt set v1.", 32),
        new("p05-classify", "Classification", "Classify the sentence \"The inference server is running slowly.\" as positive or negative. Answer with one word.", 8),
    };

    /// <summary>
    /// Rotates the canonical order by <paramref name="rotation"/> positions. The rotation is deterministic
    /// (index modulo count), so a repeat run reproduces exactly the same prompt order per model.
    /// </summary>
    public static IReadOnlyList<BenchmarkPrompt> Rotated(int rotation)
    {
        var prompts = Default();
        int n = prompts.Count;
        if (n == 0) return prompts;
        int offset = ((rotation % n) + n) % n;
        return prompts.Skip(offset).Concat(prompts.Take(offset)).ToList();
    }
}

/// <summary>
/// IA07: the fixed generation parameters every benchmarked model receives. They are part of the run, are
/// exported with it and are never changed automatically by the application.
/// </summary>
public sealed record BenchmarkParameters
{
    public double Temperature { get; init; } = 0.0;
    public long Seed { get; init; } = 1234;
    public int NumCtx { get; init; } = 2048;

    /// <summary>Measured requests per prompt (warmup requests are extra and are discarded).</summary>
    public int RequestsPerPrompt { get; init; } = 3;

    /// <summary>Warmup requests per prompt; their results never enter any statistic.</summary>
    public int WarmupPerPrompt { get; init; } = 1;

    /// <summary>Stable text of the fixed parameters plus the prompt-set fingerprint; the comparability key.</summary>
    public string Fingerprint => string.Join(";", new[]
    {
        "temperature=" + Temperature.ToString("0.####", CultureInfo.InvariantCulture),
        "seed=" + Seed.ToString(CultureInfo.InvariantCulture),
        "num_ctx=" + NumCtx.ToString(CultureInfo.InvariantCulture),
        "requests_per_prompt=" + RequestsPerPrompt.ToString(CultureInfo.InvariantCulture),
        "warmup_per_prompt=" + WarmupPerPrompt.ToString(CultureInfo.InvariantCulture),
        "prompts=" + BenchmarkPromptSet.Fingerprint,
    });
}

/// <summary>IA07: one measured benchmark request. Missing measurements stay null ("n/a"), never 0.</summary>
public sealed class BenchmarkSample
{
    public string Model { get; set; } = "";
    public string PromptId { get; set; } = "";
    public string PromptName { get; set; } = "";
    public int RequestIndex { get; set; }

    /// <summary>True for warmup requests; excluded from every statistic.</summary>
    public bool IsWarmup { get; set; }

    public DateTimeOffset Timestamp { get; set; }

    /// <summary>Total request duration in seconds (Ollama total_duration); null when not reported.</summary>
    public double? TotalSeconds { get; set; }

    /// <summary>Model load duration in seconds; null when not reported.</summary>
    public double? LoadSeconds { get; set; }

    /// <summary>Time to first token in seconds; null when the server delivered no content chunk.</summary>
    public double? TtftSeconds { get; set; }

    /// <summary>Generation throughput (eval tokens / eval_duration); null without a basis.</summary>
    public double? TokensPerSecond { get; set; }

    /// <summary>Generated tokens; null when not reported.</summary>
    public long? EvalCount { get; set; }

    /// <summary>GPU energy between sending the request and its end; null when it was too short to measure.</summary>
    public double? EnergyWh { get; set; }

    /// <summary><see cref="EnergyWh"/> without the idle consumption of the same time; null without a baseline.</summary>
    public double? NetEnergyWh { get; set; }

    /// <summary>Free GPU memory in GiB observed around the request; null when unavailable.</summary>
    public double? FreeVramGiB { get; set; }

    /// <summary>IA04 outcome of this request (stop/length/abort/error/unknown).</summary>
    public string? Outcome { get; set; }

    /// <summary>Error text when the request failed; null on success.</summary>
    public string? Error { get; set; }
}

/// <summary>
/// IA07: aggregated result for one model. <see cref="Comparable"/> is false when this model did not run under
/// the documented same conditions - such a model is flagged and never compared numerically with the others.
/// </summary>
public sealed class BenchmarkModelResult
{
    public string Model { get; set; } = "";

    /// <summary>
    /// v0.8.0: stable identifier of the backend that served this model's samples (host:port[/path]); empty
    /// means unknown ("n/a"). Samples of different backends are never merged into one summary.
    /// </summary>
    public string BackendId { get; set; } = "";

    /// <summary>Fingerprint of the parameters this model actually ran with.</summary>
    public string ParameterFingerprint { get; set; } = "";

    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }

    public List<BenchmarkSample> Samples { get; set; } = new();

    public int MeasuredCount => Samples.Count(s => !s.IsWarmup);
    public int WarmupCount => Samples.Count(s => s.IsWarmup);
    public int FailedCount => Samples.Count(s => !s.IsWarmup && !string.IsNullOrEmpty(s.Error));

    public PerformanceSummary TotalSeconds => PerformanceStats.Summarise(Measured.Select(s => s.TotalSeconds));
    public PerformanceSummary Ttft => PerformanceStats.Summarise(Measured.Select(s => s.TtftSeconds));
    public PerformanceSummary TokensPerSecond => PerformanceStats.Summarise(Measured.Select(s => s.TokensPerSecond));

    /// <summary>Measured (non-warmup) samples only - warmup requests are never part of a statistic.</summary>
    public List<BenchmarkSample> Measured => Samples.Where(s => !s.IsWarmup).ToList();

    /// <summary>Median free VRAM observed during the measured requests; null when none is known.</summary>
    public double? MedianFreeVramGiB()
    {
        var values = Measured.Select(s => s.FreeVramGiB).Where(v => v is double d).Select(v => (double?)v!.Value).ToList();
        return values.Count == 0 ? null : PerformanceStats.Percentile(values, 0.5);
    }

    /// <summary>Mean tokens/s per GiB of free VRAM; null when no VRAM basis exists (never 0).</summary>
    public double? TokensPerGiBFreeVram
    {
        get
        {
            var tps = TokensPerSecond.Mean;
            var vram = MedianFreeVramGiB();
            return TokensPerSecond.N > 0 && tps is double t && vram is double v && v > 0 ? t / v : null;
        }
    }

    /// <summary>GPU energy in Wh of the measured requests of this model; null when none could be measured.</summary>
    public double? EnergyWh { get; set; }

    /// <summary>
    /// Energy per 1,000 generated tokens over the requests with a measured energy. Idle consumption is removed
    /// only when that is possible for every one of them, so gross and net are never mixed.
    /// </summary>
    public double? WhPer1kTokens
    {
        get
        {
            var basis = Measured.Where(s => string.IsNullOrEmpty(s.Error) && s.EnergyWh is not null && s.EvalCount > 0).ToList();
            if (basis.Count == 0) return null;
            var wh = EnergyIsNet ? basis.Sum(s => s.NetEnergyWh!.Value) : basis.Sum(s => s.EnergyWh!.Value);
            return wh / (basis.Sum(s => s.EvalCount!.Value) / 1000.0);
        }
    }

    /// <summary>True when <see cref="WhPer1kTokens"/> has the idle consumption removed.</summary>
    public bool EnergyIsNet
    {
        get
        {
            var basis = Measured.Where(s => string.IsNullOrEmpty(s.Error) && s.EnergyWh is not null && s.EvalCount > 0).ToList();
            return basis.Count > 0 && basis.All(s => s.NetEnergyWh is not null);
        }
    }

    /// <summary>Price per kWh in force at the end of this model's run; null for older files.</summary>
    public double? PricePerKwh { get; set; }

    /// <summary>Cost per one million generated tokens; null without energy or price.</summary>
    public double? CostPer1mTokens => WhPer1kTokens is double wh && PricePerKwh is double price ? wh * price : null;

    /// <summary>Cost of <see cref="EnergyWh"/>; null when unknown.</summary>
    public double? Cost { get; set; }

    public string? Currency { get; set; }

    /// <summary>True when this model ran under the same documented conditions as the compared group.</summary>
    public bool Comparable { get; set; }

    /// <summary>Reasons why this model is flagged "not comparable" (empty while comparable).</summary>
    public List<string> Caveats { get; set; } = new();
}

/// <summary>IA07: one complete benchmark run: fixed parameters, prompt set and per-model results.</summary>
public sealed class BenchmarkRun
{
    public int Version { get; set; } = BenchmarkStore.Version;
    public string Id { get; set; } = "";
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }
    public string ParameterFingerprint { get; set; } = "";
    public string Endpoint { get; set; } = "";

    /// <summary>v0.8.0: backend identifier of this run (empty = unknown, shown as "n/a").</summary>
    public string BackendId { get; set; } = "";
    public List<BenchmarkModelResult> Models { get; set; } = new();

    /// <summary>Models that ran under the same conditions and may therefore be compared with each other.</summary>
    public IReadOnlyList<BenchmarkModelResult> ComparableModels => Models.Where(m => m.Comparable).ToList();

    /// <summary>Models flagged as not comparable - shown separately, never merged into the comparison.</summary>
    public IReadOnlyList<BenchmarkModelResult> NotComparableModels => Models.Where(m => !m.Comparable).ToList();
}

/// <summary>Whole persisted benchmark file: schema version plus runs, oldest first.</summary>
public sealed class BenchmarkDocument
{
    public int Version { get; set; } = BenchmarkStore.Version;
    public List<BenchmarkRun> Runs { get; set; } = new();
}

/// <summary>
/// IA07: persistent benchmark runs in %APPDATA%\LLM-Pilot\benchmarks.json. Same conventions as
/// <see cref="InferenceSampleStore"/>: indented JSON, atomic write via a .tmp file, and an unparseable file is
/// preserved as "&lt;path&gt;.defekt" instead of being silently overwritten.
/// </summary>
public static class BenchmarkStore
{
    /// <summary>Version 2: tokens/s is based on eval_duration. Version 1 divided by the total duration.</summary>
    public const int Version = 2;

    /// <summary>Upper bound of kept runs; older runs are dropped first.</summary>
    public const int DefaultMaxRuns = 50;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "benchmarks.json");

    public static BenchmarkDocument Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new BenchmarkDocument();
        try
        {
            var doc = JsonSerializer.Deserialize<BenchmarkDocument>(File.ReadAllText(path), Options) ?? new BenchmarkDocument();
            doc.Runs ??= new List<BenchmarkRun>();
            doc.Runs.RemoveAll(r => r is null);
            doc.Runs.Sort((a, b) => a.Start.CompareTo(b.Start));
            // The generation time was never stored, so an old speed cannot be corrected - it is dropped.
            foreach (var run in doc.Runs.Where(r => r.Version < 2))
            {
                foreach (var sample in run.Models.SelectMany(m => m.Samples)) sample.TokensPerSecond = null;
                run.Version = Version;
            }
            return doc;
        }
        catch (JsonException)
        {
            try { File.Copy(path, path + ".defekt", overwrite: true); } catch { }
            return new BenchmarkDocument();
        }
        catch (IOException)
        {
            return new BenchmarkDocument();
        }
    }

    public static void Save(BenchmarkDocument document, string? path = null)
    {
        path ??= DefaultPath;
        document.Runs ??= new List<BenchmarkRun>();
        document.Version = Version;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(document, Options));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Records a finished run and bounds the file to the newest <paramref name="maxRuns"/> runs.</summary>
    public static BenchmarkDocument Append(BenchmarkDocument document, BenchmarkRun run, int maxRuns = DefaultMaxRuns)
    {
        if (document is null || run is null) return document;
        document.Runs ??= new List<BenchmarkRun>();
        document.Runs.Add(run);
        document.Runs.Sort((a, b) => a.Start.CompareTo(b.Start));
        if (maxRuns > 0 && document.Runs.Count > maxRuns)
            document.Runs.RemoveRange(0, document.Runs.Count - maxRuns);
        return document;
    }
}

/// <summary>
/// IA07: CSV export of persisted benchmark runs. UTF-8 with BOM and the same separator/quoting rules as
/// <see cref="EnergyCsvExporter"/> (<see cref="EnergyCsvExporter.CharFor"/> is reused), so the file opens the
/// same way as the energy export. Missing values are written as "n/a", never as 0.
/// </summary>
public static class BenchmarkCsvExporter
{
    /// <summary>Column headers of the export, each carrying its unit where it has one.</summary>
    public static IReadOnlyList<string> Headers { get; } = new[]
    {
        "run_id", "start", "end", "model", "backend_id", "prompt_id", "prompt_name", "request_index", "warmup",
        "total_seconds", "load_seconds", "ttft_seconds", "tokens_per_second", "free_vram_gib",
        "outcome", "error", "comparable", "caveats", "eval_tokens", "energy_wh", "net_energy_wh",
    };

    public static char CharFor(CsvSeparator separator) => EnergyCsvExporter.CharFor(separator);

    public static string FormatHeader(CsvSeparator separator = CsvSeparator.Semicolon)
        => string.Join(CharFor(separator), Headers.Select(h => Quote(h, separator)));

    /// <summary>Renders one sample as a CSV line; warmup samples are written with warmup=true.</summary>
    public static string FormatSample(BenchmarkRun run, BenchmarkModelResult model, BenchmarkSample sample,
        CsvSeparator separator = CsvSeparator.Semicolon)
    {
        if (sample is null) return string.Empty;
        var fields = new[]
        {
            run?.Id ?? "",
            run is null ? "" : run.Start.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            run is null ? "" : run.End.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            model?.Model ?? "",
            string.IsNullOrWhiteSpace(model?.BackendId) && string.IsNullOrWhiteSpace(run?.BackendId)
                ? "n/a"
                : (string.IsNullOrWhiteSpace(model?.BackendId) ? run!.BackendId : model!.BackendId),
            sample.PromptId,
            sample.PromptName,
            sample.RequestIndex.ToString(CultureInfo.InvariantCulture),
            sample.IsWarmup ? "true" : "false",
            Num(sample.TotalSeconds),
            Num(sample.LoadSeconds),
            Num(sample.TtftSeconds),
            Num(sample.TokensPerSecond),
            Num(sample.FreeVramGiB),
            sample.Outcome ?? "n/a",
            sample.Error ?? "",
            model is null ? "n/a" : (model.Comparable ? "true" : "false"),
            model is null || model.Caveats.Count == 0 ? "" : string.Join(", ", model.Caveats),
            sample.EvalCount?.ToString(CultureInfo.InvariantCulture) ?? "n/a",
            Num(sample.EnergyWh),
            Num(sample.NetEnergyWh),
        };
        return string.Join(CharFor(separator), fields.Select(f => Quote(f, separator)));
    }

    /// <summary>Builds the full CSV text: header plus one line per sample of every persisted run.</summary>
    public static string Build(BenchmarkDocument? document, CsvSeparator separator = CsvSeparator.Semicolon)
    {
        var sb = new StringBuilder();
        sb.AppendLine(FormatHeader(separator));
        foreach (var run in document?.Runs ?? new List<BenchmarkRun>())
        foreach (var model in run.Models)
        foreach (var sample in model.Samples)
            sb.AppendLine(FormatSample(run, model, sample, separator));
        return sb.ToString();
    }

    public static void Write(string path, BenchmarkDocument? document, CsvSeparator separator = CsvSeparator.Semicolon)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(path, Build(document, separator), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string Num(double? value) =>
        value is double d ? d.ToString("0.######", CultureInfo.InvariantCulture) : "n/a";

    private static string Quote(string field, CsvSeparator separator)
    {
        var sep = CharFor(separator);
        if (field.IndexOf(sep) < 0 && field.IndexOf('"') < 0 && field.IndexOf('\n') < 0 && field.IndexOf('\r') < 0)
            return field;
        return "\"" + field.Replace("\"", "\"\"") + "\"";
    }
}

/// <summary>
/// IA07: maps the Ollama <c>done_reason</c> value onto the four documented outcomes. An unknown or missing
/// value stays "unknown" (shown as n/a) - it is never reported as a normal end.
/// </summary>
public static class BenchmarkOutcome
{
    public const string Stop = "stop";
    public const string Length = "length";
    public const string Abort = "abort";
    public const string Error = "error";
    /// <summary>Unknown or missing <c>done_reason</c> is shown as "n/a", never as a normal end.</summary>
    public const string Unknown = "n/a";

    public static string Of(string? doneReason, bool success, string? error)
    {
        if (!success || !string.IsNullOrEmpty(error)) return Error;
        return (doneReason ?? "").Trim().ToLowerInvariant() switch
        {
            "stop" => Stop,
            "length" => Length,
            "abort" => Abort,
            _ => Unknown,
        };
    }
}

/// <summary>
/// IA07: runs the reproducible model benchmark. A run happens only when the user triggers it explicitly -
/// nothing in the application starts it automatically, at start-up or in the background.
///
/// Comparability rule (documented): models are compared with each other only when they all ran with the same
/// parameter fingerprint (temperature, seed, num_ctx, request count, prompt set) inside one run and when no
/// foreign GPU load was observed. Anything else is flagged "not comparable" and listed separately.
/// </summary>
public sealed class BenchmarkRunner
{
    /// <summary>Issues one benchmark request; injected so tests can supply a deterministic fake.</summary>
    public delegate Task<OllamaGenerateResult> RequestFunc(string model, string prompt, int maxTokens, CancellationToken ct);

    /// <summary>Reports free GPU memory in GiB; null means unknown ("n/a", never 0).</summary>
    public delegate double? FreeVramFunc();

    /// <summary>Measures the GPU energy of one request; null when it was too short or not sampled.</summary>
    public delegate RequestEnergy? RequestEnergyFunc(DateTimeOffset start, DateTimeOffset end);

    public BenchmarkParameters Parameters { get; set; } = new();
    public string Endpoint { get; set; } = "http://127.0.0.1:11434";
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>Foreign GPU load observed during the run (processes that do not belong to this application).</summary>
    public bool ForeignGpuLoadObserved { get; set; }

    public string ForeignGpuLoadNote { get; set; } = "";

    /// <summary>Creates the client for the server behind <see cref="Endpoint"/>.</summary>
    public Func<string, TimeSpan, Backends.IModelServerClient> ClientFactory { get; set; } = (endpoint, timeout) => new OllamaClient(endpoint, timeout);

    public RequestFunc? Request { get; set; }
    public FreeVramFunc? FreeVram { get; set; }
    public RequestEnergyFunc? RequestEnergy { get; set; }

    /// <summary>Price and currency in force; asked once per model, because a tariff may change during a run.</summary>
    public Func<(double PricePerKwh, string Currency)>? Price { get; set; }

    /// <summary>Progress reporting for the UI (model, prompt, request index).</summary>
    public IProgress<string>? Progress { get; set; }

    /// <summary>
    /// Runs the benchmark over <paramref name="models"/>. Never called automatically - the caller decides when a
    /// run starts. Cancellation stops the run and returns the samples collected so far.
    /// </summary>
    public async Task<BenchmarkRun> RunAsync(IReadOnlyList<string> models, CancellationToken ct = default)
    {
        var run = new BenchmarkRun
        {
            Id = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture),
            Start = DateTimeOffset.Now,
            Endpoint = Endpoint,
            BackendId = InferenceResult.BackendIdOf(Endpoint),
            ParameterFingerprint = Parameters.Fingerprint,
        };

        int rotation = 0;
        foreach (var model in models ?? Array.Empty<string>())
        {
            ct.ThrowIfCancellationRequested();
            run.Models.Add(await RunModelAsync(model, rotation, ct).ConfigureAwait(false));
            rotation++;
        }

        run.End = DateTimeOffset.Now;
        MarkComparability(run, ForeignGpuLoadObserved, ForeignGpuLoadNote);
        return run;
    }

    private async Task<BenchmarkModelResult> RunModelAsync(string model, int rotation, CancellationToken ct)
    {
        var result = new BenchmarkModelResult
        {
            Model = model,
            BackendId = InferenceResult.BackendIdOf(Endpoint),
            Start = DateTimeOffset.Now,
            ParameterFingerprint = Parameters.Fingerprint,
        };
        using var client = ClientFactory(Endpoint, Timeout);

        foreach (var prompt in BenchmarkPromptSet.Rotated(rotation))
        {
            for (int i = 0; i < Parameters.WarmupPerPrompt; i++)
            {
                Progress?.Report($"{model}: warmup {prompt.Id}");
                result.Samples.Add(await IssueAsync(client, model, prompt, 0, true, ct).ConfigureAwait(false));
            }

            for (int i = 0; i < Parameters.RequestsPerPrompt; i++)
            {
                Progress?.Report($"{model}: {prompt.Id} ({i + 1}/{Parameters.RequestsPerPrompt})");
                result.Samples.Add(await IssueAsync(client, model, prompt, i + 1, false, ct).ConfigureAwait(false));
            }
        }

        result.End = DateTimeOffset.Now;
        ApplyEnergy(result);
        return result;
    }

    private async Task<BenchmarkSample> IssueAsync(Backends.IModelServerClient client, string model, BenchmarkPrompt prompt,
        int requestIndex, bool warmup, CancellationToken ct)
    {
        double? freeVram = FreeVram?.Invoke();
        OllamaGenerateResult r;
        var start = DateTimeOffset.Now;
        try
        {
            // an injected request function (tests, offline reproduction) replaces the live call; otherwise the
            // real streaming path with the fixed benchmark parameters is used.
            r = Request is not null
                ? await Request(model, prompt.Text, prompt.MaxTokens, ct).ConfigureAwait(false)
                : await client.GenerateStreamAsync(model, prompt.Text, prompt.MaxTokens, ct, Parameters).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            r = new OllamaGenerateResult { Success = false, Error = ex.Message };
        }

        var energy = r.Success ? RequestEnergy?.Invoke(start, DateTimeOffset.Now) : null;
        return new BenchmarkSample
        {
            EvalCount = r.EvalCount,
            EnergyWh = energy?.GrossWh,
            NetEnergyWh = energy?.NetWh,
            Model = model,
            PromptId = prompt.Id,
            PromptName = prompt.Name,
            RequestIndex = requestIndex,
            IsWarmup = warmup,
            Timestamp = DateTimeOffset.Now,
            TotalSeconds = r.TotalDurationNs is long tns ? tns / 1e9 : null,
            LoadSeconds = r.LoadDurationNs is long lns ? lns / 1e9 : null,
            TtftSeconds = r.FirstTokenMs is double ftm ? ftm / 1000.0 : null,
            TokensPerSecond = r.EvalCount is long ec && r.EvalDurationNs is long edn && ec > 0 && edn > 0 ? ec / (edn / 1e9) : null,
            FreeVramGiB = freeVram,
            Outcome = BenchmarkOutcome.Of(r.DoneReason, r.Success, r.Error),
            Error = r.Error,
        };
    }

    /// <summary>Adds up the energy of the measured requests; warm-up requests and pauses are not part of it.</summary>
    private void ApplyEnergy(BenchmarkModelResult result)
    {
        var measured = result.Measured.Where(s => s.EnergyWh is not null).ToList();
        if (measured.Count == 0) return;
        result.EnergyWh = measured.Sum(s => s.EnergyWh!.Value);
        if (Price?.Invoke() is not (double price, string currency)) return;
        result.PricePerKwh = price;
        result.Cost = result.EnergyWh / 1000.0 * price;
        result.Currency = currency;
    }

    /// <summary>
    /// Applies the documented comparability rule: models are comparable only when they all share one parameter
    /// fingerprint, have a measured sample and no foreign GPU load was observed. Flagged models stay in the
    /// result but are listed separately and never merged numerically.
    /// </summary>
    public static void MarkComparability(BenchmarkRun run, bool foreignGpuLoadObserved = false, string foreignNote = "")
    {
        if (run is null) return;
        run.Models ??= new List<BenchmarkModelResult>();
        bool parametersUniform = run.Models.Select(m => m.ParameterFingerprint ?? "").Distinct(StringComparer.Ordinal).Count() <= 1;

        foreach (var model in run.Models)
        {
            model.Caveats ??= new List<string>();
            var reasons = new List<string>();
            if (!parametersUniform)
                reasons.Add("Parameter-Weichendurchgang: nicht unter gleichen Bedingungen (anderer Parameter-Fingerprint).");
            if (foreignGpuLoadObserved)
                reasons.Add("Fremde GPU-Last beobachtet - Werte nicht unter gleichen Bedingungen.");
            if (model.MeasuredCount == 0)
                reasons.Add("Keine gemessene Stichprobe (n=0).");
            if (model.MedianFreeVramGiB() is not double vram)
                reasons.Add("Freier VRAM nicht messbar - tokens/s pro GiB ist n/a.");

            model.Comparable = reasons.Count == 0;
            foreach (var reason in reasons)
                if (!model.Caveats.Contains(reason)) model.Caveats.Add(reason);
        }
    }
}
