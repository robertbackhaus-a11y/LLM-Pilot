namespace LLM_Pilot.Core.Ollama;

/// <summary>
/// Timing fields of a single non-streaming POST /api/generate response. All values are reported by
/// Ollama itself (not estimated); they describe only this request, never traffic from other clients.
/// </summary>
public sealed record OllamaGenerateResult
{
    public bool Success { get; init; }
    public string? Model { get; init; }
    public string? ResponseText { get; init; }
    public string? Error { get; init; }
    public long? TotalDurationNs { get; init; }
    public long? LoadDurationNs { get; init; }
    public long? PromptEvalCount { get; init; }
    public long? PromptEvalDurationNs { get; init; }
    public long? EvalCount { get; init; }
    public long? EvalDurationNs { get; init; }
    public bool Done { get; init; }

    /// <summary>
    /// IA04: raw <c>done_reason</c> string reported by Ollama ("stop", "length", "abort"). Null when the
    /// field is missing or was not delivered - a missing value is never treated as "normal".
    /// </summary>
    public string? DoneReason { get; init; }

    /// <summary>IA02: tokens served from the prompt cache, as reported by Ollama; null when absent.</summary>
    public long? PromptEvalCachedCount { get; init; }

    /// <summary>
    /// IA03: kept only for completeness - the <c>/api/generate</c> contract of Ollama 0.40.21 does NOT
    /// contain a <c>context_length</c> field (verified live, see docs/ANALYSIS.md), so this stays null for
    /// every request. The configured window comes from <c>/api/ps</c> and is a configuration, never a usage.
    /// </summary>
    public long? ContextLength { get; init; }

    /// <summary>
    /// IA03: number of entries of the <c>context</c> array that Ollama returns for this request. This is the
    /// only field that reflects the context the runner actually holds for the request; null when the field is
    /// absent or is not an array. It is never replaced by the configured context window.
    /// </summary>
    public long? ContextTokenCount { get; init; }

    /// <summary>
    /// IA06: time to first token in milliseconds - the wall-clock span from sending the request until the
    /// first non-empty content chunk of the streaming response arrived. Measured by LLM-PILOT with one
    /// Stopwatch, therefore it includes queueing on the server, network transfer and prompt evaluation.
    /// Null ("n/a") for non-streaming requests: they never deliver a first chunk, so no TTFT exists.
    /// </summary>
    public double? FirstTokenMs { get; init; }

    /// <summary>IA06: alias of <see cref="FirstTokenMs"/> for readability at the call sites.</summary>
    public double? TtftMs => FirstTokenMs;

    /// <summary>IA06: true when this result came from a streaming request (the only case with a TTFT).</summary>
    public bool Streamed { get; init; }

    /// <summary>IA06: number of content chunks received while streaming; null when not streamed.</summary>
    public long? ChunkCount { get; init; }

    /// <summary>Generation throughput in tokens/s, computed from eval_count / eval_duration.</summary>
    public double? GenerationTokensPerSecond
        => EvalCount is long ec && ec > 0 && EvalDurationNs is long ed && ed > 0 ? ec / (ed / 1e9) : null;

    /// <summary>Prompt evaluation throughput in tokens/s.</summary>
    public double? PromptTokensPerSecond
        => PromptEvalCount is long pc && pc > 0 && PromptEvalDurationNs is long pd && pd > 0 ? pc / (pd / 1e9) : null;

    /// <summary>Wall-clock duration of the request as reported by Ollama (seconds).</summary>
    public double? TotalSeconds => TotalDurationNs is long td ? td / 1e9 : null;

    /// <summary>Model load time reported by Ollama (seconds); 0 when the model was already resident.</summary>
    public double? LoadSeconds => LoadDurationNs is long ld ? ld / 1e9 : null;
}
