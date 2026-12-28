using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Result of one inference request that LLM-PILOT itself issued (F05).</summary>
public sealed record InferenceResult
{
    public required string Model { get; init; }
    public bool Success { get; init; }
    public string? Error { get; init; }
    public long PromptEvalCount { get; init; }
    public long EvalCount { get; init; }
    public long TotalDurationNs { get; init; }
    public long LoadDurationNs { get; init; }
    public long PromptEvalDurationNs { get; init; }
    /// <summary>Pure generation time (eval_duration); 0 when Ollama did not report it.</summary>
    public long EvalDurationNs { get; init; }
    /// <summary>Generated tokens per second of generation time; loading and prompt processing are not part of it.</summary>
    public double? GenerationTokensPerSecond => EvalCount > 0 && EvalDurationNs > 0 ? EvalCount / (EvalDurationNs / 1e9) : null;
    public double? PromptTokensPerSecond => PromptEvalCount > 0 && PromptEvalDurationNs > 0 ? PromptEvalCount / (PromptEvalDurationNs / 1e9) : null;
    public double? TotalSeconds => TotalDurationNs > 0 ? TotalDurationNs / 1e9 : null;
    public double? LoadSeconds => LoadDurationNs > 0 ? LoadDurationNs / 1e9 : null;

    /// <summary>IA04: raw done_reason as reported by Ollama; null when the field is missing.</summary>
    public string? DoneReason { get; init; }

    /// <summary>IA04: transport/runtime failure message; null when the request succeeded.</summary>
    public string? Failure { get; init; }

    /// <summary>IA02: prompt_eval_cached_count as reported by Ollama; null when absent.</summary>
    public long? PromptEvalCachedCount { get; init; }

    /// <summary>
    /// IA03: kept for completeness - <c>/api/generate</c> of Ollama 0.40.21 delivers no <c>context_length</c>
    /// field, so this stays null; the configured window is <see cref="ContextWindowTokens"/>.
    /// </summary>
    public long? ContextLength { get; init; }

    /// <summary>
    /// IA03: length of the <c>context[]</c> token-id array that Ollama returned for this request - the only
    /// value that reflects the context actually held by the runner. Null ("n/a") when the field is absent;
    /// it is never filled from the configured context window.
    /// </summary>
    public long? ContextTokenCount { get; init; }

    /// <summary>
    /// IA03: configured context window of the model (from <c>/api/ps</c> <c>context_length</c>). This is a
    /// configuration figure, never a measurement of usage; null when the model is not listed as loaded.
    /// </summary>
    public long? ContextWindowTokens { get; init; }

    /// <summary>IA03: used/window pair for display; both bases may be unknown independently.</summary>
    public ContextUsage ContextUsage => new(ContextTokenCount, ContextWindowTokens);

    /// <summary>IA04: when this request was recorded (local time), used as the reference period.</summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;

    /// <summary>
    /// IA06: time to first token in ms, measured by LLM-PILOT with one Stopwatch from sending the request
    /// until the first non-empty content chunk arrived. Null ("n/a") for non-streaming requests -
    /// they have no first chunk, so no TTFT exists. It is never derived from load_duration or total_duration.
    /// </summary>
    public double? FirstTokenMs { get; init; }

    /// <summary>IA06: true when the request was issued with stream:true (the only case that can carry a TTFT).</summary>
    public bool Streamed { get; init; }

    /// <summary>Energy measured during this request; null when it was too short or nothing was sampled.</summary>
    public RequestEnergy? Energy { get; init; }

    /// <summary>IA06: TTFT in seconds; null when there is no streaming sample.</summary>
    public double? TtftSeconds => FirstTokenMs is double ms ? ms / 1000.0 : null;

    /// <summary>IA06: number of content chunks received; null when the request was not streamed.</summary>
    public long? ChunkCount { get; init; }

    /// <summary>IA04: the four-state classification; Unknown means "n/a", never "normal".</summary>
    public InferenceOutcomeKind Outcome => InferenceOutcome.Classify(DoneReason, Success, Failure);

    /// <summary>
    /// MB03/v0.8.0: stable identifier of the backend that served this request (host:port[/path], see
    /// <see cref="Backends.BackendIds.FromEndpoint"/>). Empty ("n/a") when the source is unknown - it is
    /// never assumed to be Ollama, so values of different backends stay separable.
    /// </summary>
    public string BackendId { get; init; } = "";

    /// <summary>Derive the backend identifier of an endpoint; empty stays empty ("n/a"), never "Ollama".</summary>
    public static string BackendIdOf(string? endpoint)
        => string.IsNullOrWhiteSpace(endpoint) ? "" : Backends.BackendIds.FromEndpoint(endpoint);

    /// <summary>Map the raw Ollama response fields onto this record (no value is invented).</summary>
    public static InferenceResult From(string model, Ollama.OllamaGenerateResult r, string? backendId = null) => new()
    {
        Model = model,
        BackendId = BackendIdOf(backendId),
        Success = r.Success,
        Error = r.Error,
        DoneReason = r.DoneReason,
        Failure = r.Success ? null : (r.Error ?? "unknown error"),
        PromptEvalCachedCount = r.PromptEvalCachedCount,
        ContextLength = r.ContextLength,
        ContextTokenCount = r.ContextTokenCount,
        FirstTokenMs = r.FirstTokenMs,
        Streamed = r.Streamed,
        ChunkCount = r.ChunkCount,
        PromptEvalCount = r.PromptEvalCount ?? 0,
        EvalCount = r.EvalCount ?? 0,
        TotalDurationNs = r.TotalDurationNs ?? 0,
        LoadDurationNs = r.LoadDurationNs ?? 0,
        PromptEvalDurationNs = r.PromptEvalDurationNs ?? 0,
        EvalDurationNs = r.EvalDurationNs ?? 0,
    };
}

/// <summary>
/// v0.9.0: throughput of exactly one backend. <see cref="BackendId"/> is the normalised identifier
/// ("n/a" when the source is unknown); no value is ever taken from another backend.
/// </summary>
public sealed record BackendThroughput(string BackendId, double? GenerationTokensPerSecond, double? PromptTokensPerSecond, int N);

/// <summary>
/// v0.9.0: TTFT of exactly one backend over its own streaming requests; N = 0 means "no sample", never 0 ms.
/// </summary>
public sealed record BackendTtft(string BackendId, int N, double? MeanMs, double? MinMs, double? MaxMs);

/// <summary>
/// Collects inference metrics for requests LLM-PILOT triggers itself (POST /api/generate).
/// Requests from other clients cannot be observed without a proxy, so only own requests are
/// counted - this limitation is documented in docs/DATA-SOURCES.md.
/// </summary>
public sealed class InferenceTracker
{
    private readonly object _gate = new();
    private readonly List<InferenceResult> _completed = new();
    private int _active;
    private const int MaxKept = 200;

    /// <summary>Measures the energy between two points in time; not set = no energy per request.</summary>
    public Func<DateTimeOffset, DateTimeOffset, RequestEnergy?>? EnergyProbe { get; set; }

    /// <summary>
    /// Requests with a measured energy. Only these may be divided by each other: energy of idle time or of
    /// other programs outside the requests is not part of it.
    /// </summary>
    public (int Requests, long Tokens, double GrossWh, double? NetWh) MeasuredEnergy()
    {
        var measured = Completed.Where(r => r.Success && r.Energy is not null && r.EvalCount > 0).ToList();
        return (measured.Count, measured.Sum(r => r.EvalCount), measured.Sum(r => r.Energy!.GrossWh),
            measured.Count > 0 && measured.All(r => r.Energy!.NetWh is not null) ? measured.Sum(r => r.Energy!.NetWh!.Value) : null);
    }

    /// <summary>Creates the client for the server behind an endpoint; the dashboard sets it to the active kind of server.</summary>
    public Func<string, TimeSpan, Backends.IModelServerClient> ClientFactory { get; set; } = (endpoint, timeout) => new Ollama.OllamaClient(endpoint, timeout);

    public int ActiveCount { get { lock (_gate) return _active; } }

    public IReadOnlyList<InferenceResult> Completed
    {
        get { lock (_gate) return _completed.ToArray(); }
    }

    /// <summary>Throughput statistics over the completed requests kept so far.</summary>
    public (double? genTokensPerSec, double? promptTokensPerSec, int count) Summary()
    {
        var items = Completed;
        if (items.Count == 0) return (null, null, 0);
        // Average over the measured values only: a failed request has no speed, not a speed of 0.
        return (items.Average(r => r.GenerationTokensPerSecond), items.Average(r => r.PromptTokensPerSecond), items.Count);
    }

    /// <summary>
    /// v0.9.0: throughput means **per backend**. Requests of different backends are never merged into one
    /// population - each backend gets its own entry with its own sample size, and an unknown source stays
    /// "n/a" instead of being folded into a real backend. Order of first appearance is preserved.
    /// </summary>
    public IReadOnlyList<BackendThroughput> SummaryByBackend()
    {
        var (keys, groups) = GroupByBackend(Completed);
        var result = new List<BackendThroughput>(keys.Count);
        foreach (var key in keys)
        {
            var items = groups[key];
            result.Add(new BackendThroughput(key, items.Average(r => r.GenerationTokensPerSecond),
                items.Average(r => r.PromptTokensPerSecond), items.Count));
        }
        return result;
    }

    /// <summary>
    /// v0.9.0: TTFT statistics **per backend** over the streaming requests of that backend only. A backend
    /// without a streaming sample yields N = 0 (never 0 ms), and no value is shared between backends.
    /// </summary>
    public IReadOnlyList<BackendTtft> TtftSummaryByBackend()
    {
        var (keys, groups) = GroupByBackend(Completed);
        var result = new List<BackendTtft>(keys.Count);
        foreach (var key in keys)
        {
            int n = 0; double sum = 0, min = double.NaN, max = double.NaN;
            foreach (var r in groups[key])
            {
                if (r.FirstTokenMs is not double ms) continue;
                n++;
                sum += ms;
                if (double.IsNaN(min) || ms < min) min = ms;
                if (double.IsNaN(max) || ms > max) max = ms;
            }
            result.Add(new BackendTtft(key, n, n == 0 ? null : sum / n, n == 0 ? null : min, n == 0 ? null : max));
        }
        return result;
    }

    /// <summary>Groups the given results by normalised backend identifier, preserving first-seen order.</summary>
    private static (List<string> Keys, Dictionary<string, List<InferenceResult>> Groups)
        GroupByBackend(IReadOnlyList<InferenceResult> items)
    {
        var keys = new List<string>();
        var groups = new Dictionary<string, List<InferenceResult>>(StringComparer.Ordinal);
        foreach (var r in items)
        {
            var key = PerformanceStats.BackendKey(r.BackendId);
            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<InferenceResult>();
                groups[key] = list;
                keys.Add(key);
            }
            list.Add(r);
        }
        return (keys, groups);
    }

    public void Reset() { lock (_gate) _completed.Clear(); }

    /// <summary>Sum of completion tokens over the completed requests kept so far.</summary>
    public long TotalEvalCount { get { lock (_gate) { long s = 0; foreach (var r in _completed) s += r.EvalCount; return s; } } }

    /// <summary>Sum of prompt-evaluation tokens over the completed requests kept so far.</summary>
    public long TotalPromptEvalCount { get { lock (_gate) { long s = 0; foreach (var r in _completed) s += r.PromptEvalCount; return s; } } }

    /// <summary>Number of completed requests kept so far.</summary>
    public int CompletedCount { get { lock (_gate) return _completed.Count; } }

    /// <summary>
    /// Run one non-streaming generation and record its metrics. The request is a normal Ollama API
    /// call; nothing is intercepted and no Ollama process is touched.
    /// </summary>
    public async Task<InferenceResult> RunAsync(string endpoint, string model, string prompt,
        int maxTokens, TimeSpan timeout, CancellationToken ct = default)
    {
        Begin();
        try
        {
            using var client = ClientFactory(endpoint, timeout);
            var start = DateTimeOffset.Now;
            var result = await client.GenerateAsync(model, prompt, maxTokens, ct).ConfigureAwait(false);
            var recorded = InferenceResult.From(model, result, endpoint) with { Energy = EnergyProbe?.Invoke(start, DateTimeOffset.Now) };
            End(recorded);
            return recorded;
        }
        catch (Exception ex)
        {
            var failed = new InferenceResult
            {
                Model = model,
                Success = false,
                Error = Ollama.OllamaClient.Describe(ex),
                BackendId = InferenceResult.BackendIdOf(endpoint),
            };
            End(failed);
            return failed;
        }
    }

    /// <summary>
    /// IA06: run one *streaming* generation (stream:true) and record its metrics, including the time to the
    /// first content chunk. This path is only ever entered from an explicit user action (the "Probe with
    /// streaming" button); nothing calls it at start-up or from the background poller, and no request is
    /// ever issued in the background. Non-streaming <see cref="RunAsync"/> calls keep FirstTokenMs = null.
    /// </summary>
    public async Task<InferenceResult> RunStreamingAsync(string endpoint, string model, string prompt,
        int maxTokens, TimeSpan timeout, CancellationToken ct = default)
    {
        Begin();
        try
        {
            using var client = ClientFactory(endpoint, timeout);
            var start = DateTimeOffset.Now;
            var result = await client.GenerateStreamAsync(model, prompt, maxTokens, ct).ConfigureAwait(false);
            var recorded = InferenceResult.From(model, result, endpoint) with { Energy = EnergyProbe?.Invoke(start, DateTimeOffset.Now) };
            End(recorded);
            return recorded;
        }
        catch (Exception ex)
        {
            var failed = new InferenceResult
            {
                Model = model,
                Success = false,
                Error = Ollama.OllamaClient.Describe(ex),
                BackendId = InferenceResult.BackendIdOf(endpoint),
                Streamed = true,
                FirstTokenMs = null, // no first chunk arrived - TTFT stays "n/a", never 0
            };
            End(failed);
            return failed;
        }
    }

    /// <summary>
    /// IA06: TTFT statistics over the completed *streaming* requests only. Non-streaming requests are
    /// excluded (they have no TTFT) and are never counted as 0; the sample size is returned with the values.
    /// </summary>
    public (double? meanMs, double? minMs, double? maxMs, int n) TtftSummary()
    {
        var items = Completed;
        int n = 0; double sum = 0, min = double.NaN, max = double.NaN;
        foreach (var r in items)
        {
            if (r.FirstTokenMs is not double ms) continue;
            n++;
            sum += ms;
            if (double.IsNaN(min) || ms < min) min = ms;
            if (double.IsNaN(max) || ms > max) max = ms;
        }
        if (n == 0) return (null, null, null, 0);
        return (sum / n, min, max, n);
    }

    /// <summary>
    /// IA06: record an externally produced sample. Only used by tests and by callers that already
    /// measured a request; it never issues a request itself.
    /// </summary>
    public void RecordForTests(InferenceResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        lock (_gate)
        {
            _completed.Add(result);
            if (_completed.Count > MaxKept) _completed.RemoveAt(0);
        }
    }

    private void Begin() { lock (_gate) _active++; }

    private void End(InferenceResult result)
    {
        lock (_gate)
        {
            if (_active > 0) _active--;
            _completed.Add(result);
            if (_completed.Count > MaxKept) _completed.RemoveAt(0);
        }
    }
}
