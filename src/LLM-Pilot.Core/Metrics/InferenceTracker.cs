using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    public double? GenerationTokensPerSecond => EvalCount > 0 && TotalDurationNs > 0 ? EvalCount / (TotalDurationNs / 1e9) : null;
    public double? PromptTokensPerSecond => PromptEvalCount > 0 && PromptEvalDurationNs > 0 ? PromptEvalCount / (PromptEvalDurationNs / 1e9) : null;
    public double? TotalSeconds => TotalDurationNs > 0 ? TotalDurationNs / 1e9 : null;
    public double? LoadSeconds => LoadDurationNs > 0 ? LoadDurationNs / 1e9 : null;

    /// <summary>Map the raw Ollama response fields onto this record (no value is invented).</summary>
    public static InferenceResult From(string model, Ollama.OllamaGenerateResult r) => new()
    {
        Model = model,
        Success = r.Success,
        Error = r.Error,
        PromptEvalCount = r.PromptEvalCount ?? 0,
        EvalCount = r.EvalCount ?? 0,
        TotalDurationNs = r.TotalDurationNs ?? 0,
        LoadDurationNs = r.LoadDurationNs ?? 0,
        PromptEvalDurationNs = r.PromptEvalDurationNs ?? 0,
    };
}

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
        double gen = 0, prompt = 0;
        foreach (var r in items) { gen += r.GenerationTokensPerSecond ?? 0; prompt += r.PromptTokensPerSecond ?? 0; }
        return (gen / items.Count, prompt / items.Count, items.Count);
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
            using var client = new Ollama.OllamaClient(endpoint, timeout);
            var result = await client.GenerateAsync(model, prompt, maxTokens, ct).ConfigureAwait(false);
            var recorded = InferenceResult.From(model, result);
            End(recorded);
            return recorded;
        }
        catch (Exception ex)
        {
            var failed = new InferenceResult { Model = model, Success = false, Error = Ollama.OllamaClient.Describe(ex) };
            End(failed);
            return failed;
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
