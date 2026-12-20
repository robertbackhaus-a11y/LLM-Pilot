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
