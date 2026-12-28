using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot.Core.Backends;

/// <summary>
/// MB01: known backend kinds, Ollama and Basalt; anything else is
/// reported as <see cref="Unknown"/> ("N"), never guessed or silently mapped onto Ollama.
/// </summary>
public enum BackendKind
{
    Unknown,
    Ollama,
    Basalt,
}

/// <summary>
/// MB01: failure classes kept distinguishable - a failure of one backend is never reported as the
/// failure of another, and the kind is not flattened into a single "error" string.
/// </summary>
public enum BackendErrorKind
{
    /// <summary>No failure recorded.</summary>
    None,
    /// <summary>The endpoint could not be reached (connection refused / DNS / no listener).</summary>
    Unreachable,
    /// <summary>The endpoint did not answer within the configured timeout.</summary>
    Timeout,
    /// <summary>The endpoint answered with a non-success HTTP status.</summary>
    HttpError,
    /// <summary>The endpoint answered with a body that is not the expected payload.</summary>
    UnexpectedPayload,
    /// <summary>The backend itself reported an error in its payload.</summary>
    BackendReported,
}

/// <summary>Backend-neutral description of one failure, always attributed to exactly one backend.</summary>
public sealed record BackendFailure
{
    public required string BackendId { get; init; }
    public BackendKind Kind { get; init; }
    public BackendErrorKind ErrorKind { get; init; }
    public string? Message { get; init; }

    public override string ToString() => $"[{BackendId}] {ErrorKind}: {Message ?? "-"}";
}

/// <summary>Reachability of one backend endpoint.</summary>
public enum BackendState
{
    Unknown,
    Online,
    Offline,
}

/// <summary>One model entry as delivered by a backend; fields the backend does not deliver stay null ("n/a").</summary>
public sealed record BackendModelInfo
{
    public required string Name { get; init; }
    public long? SizeBytes { get; init; }
    public long? SizeVramBytes { get; init; }
    public long? ContextLength { get; init; }
    public string? Details { get; init; }
    /// <summary>True when this entry came from the "loaded models" view rather than the installed list.</summary>
    public bool Loaded { get; init; }
}

/// <summary>Immutable snapshot of one probe cycle against one backend.</summary>
public sealed record BackendStatus
{
    public required string BackendId { get; init; }
    public BackendKind Kind { get; init; }
    public BackendState State { get; init; } = BackendState.Unknown;
    public string? Version { get; init; }
    public IReadOnlyList<BackendModelInfo> Installed { get; init; } = Array.Empty<BackendModelInfo>();
    public IReadOnlyList<BackendModelInfo> Loaded { get; init; } = Array.Empty<BackendModelInfo>();
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public double? LatencyMs { get; init; }
    public BackendFailure? Failure { get; init; }
    public int FailureCount { get; init; }

    public long TotalVramBytes => Loaded.Sum(m => m.SizeVramBytes ?? 0);
    public long TotalModelBytes => Loaded.Sum(m => m.SizeBytes ?? 0);
}

/// <summary>Backend-neutral result of one generation request issued by LLM-PILOT itself.</summary>
public sealed record BackendGenerationResult
{
    public required string BackendId { get; init; }
    public BackendKind Kind { get; init; }
    public bool Success { get; init; }
    public string? Model { get; init; }
    public string? ResponseText { get; init; }
    public BackendFailure? Failure { get; init; }
    public long? TotalDurationNs { get; init; }
    public long? LoadDurationNs { get; init; }
    public long? PromptEvalCount { get; init; }
    public long? PromptEvalDurationNs { get; init; }
    public long? EvalCount { get; init; }
    public long? EvalDurationNs { get; init; }
    public bool Done { get; init; }
    public string? DoneReason { get; init; }
    public long? PromptEvalCachedCount { get; init; }
    public long? ContextLength { get; init; }
    public long? ContextTokenCount { get; init; }
    public bool Streamed { get; init; }
    public double? FirstTokenMs { get; init; }
    public long? ChunkCount { get; init; }

    public double? GenerationTokensPerSecond
        => EvalCount is long ec && ec > 0 && EvalDurationNs is long ed && ed > 0 ? ec / (ed / 1e9) : null;
    public double? PromptTokensPerSecond
        => PromptEvalCount is long pc && pc > 0 && PromptEvalDurationNs is long pd && pd > 0 ? pc / (pd / 1e9) : null;
    public double? TotalSeconds => TotalDurationNs is long td ? td / 1e9 : null;
    public double? LoadSeconds => LoadDurationNs is long ld ? ld / 1e9 : null;
}

/// <summary>Result of a load/unload write operation against one backend.</summary>
public sealed record BackendActionResult
{
    public required string BackendId { get; init; }
    public BackendKind Kind { get; init; }
    public bool Success { get; init; }
    public string? Message { get; init; }
    public BackendFailure? Failure { get; init; }
    /// <summary>Only set by "unload all": how many models the backend actually released. Null = n/a.</summary>
    public long? UnloadedCount { get; init; }
    /// <summary>Only set by "unload all": how many releases the backend reported as failed. Null = n/a.</summary>
    public long? FailedCount { get; init; }
}

/// <summary>
/// MB01: the narrow backend surface the UI actually needs today - reachability/probe, installed and
/// loaded models, generation (plain and streaming), unload of one model and of all. No "for later"
/// members.
/// </summary>
public interface IBackendClient : IDisposable
{
    /// <summary>Stable identifier of this backend instance (endpoint), used to attribute every value.</summary>
    string BackendId { get; }
    BackendKind Kind { get; }
    string Endpoint { get; }

    Task<BackendStatus> ProbeAsync(CancellationToken ct = default);
    Task<BackendGenerationResult> GenerateAsync(string model, string prompt, int maxTokens, CancellationToken ct = default);
    Task<BackendGenerationResult> GenerateStreamAsync(string model, string prompt, int maxTokens, CancellationToken ct = default);
    Task<BackendActionResult> LoadModelAsync(string model, TimeSpan keepAlive, CancellationToken ct = default);
    Task<BackendActionResult> UnloadModelAsync(string model, CancellationToken ct = default);
    Task<BackendActionResult> UnloadAllAsync(CancellationToken ct = default);
}

/// <summary>
/// MB01: maps a configured backend type onto a known <see cref="BackendKind"/>. An unrecognised type
/// yields <see cref="BackendKind.Unknown"/> (reported as "N"), it is never guessed.
/// </summary>
public static class BackendKinds
{
    public const string OllamaId = "ollama";
    public const string BasaltId = "basalt";

    public static BackendKind Resolve(string? kind)
        => (kind ?? "").Trim().ToLowerInvariant() switch
        {
            OllamaId => BackendKind.Ollama,
            BasaltId => BackendKind.Basalt,
            _ => BackendKind.Unknown,
        };

    public static string Describe(BackendKind kind) => kind switch
    {
        BackendKind.Ollama => "Ollama",
        BackendKind.Basalt => "Basalt",
        _ => "N (unknown backend)",
    };
}

/// <summary>
/// MB03: stable identifiers for configured backend endpoints. The id is derived from the endpoint so it
/// survives a restart and is unique per endpoint; it is what attributes every value to one backend.
/// </summary>
public static class BackendIds
{
    /// <summary>Derive a stable, non-empty identifier from an endpoint URL (host:port or path).</summary>
    public static string FromEndpoint(string? endpoint)
    {
        var value = (endpoint ?? "").Trim().TrimEnd('/');
        if (value.Length == 0) return "backend";
        try
        {
            var uri = new Uri(value);
            var hostPort = uri.Host + (uri.IsDefaultPort ? "" : ":" + uri.Port);
            var path = uri.AbsolutePath.Trim('/');
            return path.Length == 0 ? hostPort : hostPort + "/" + path;
        }
        catch
        {
            return value; // not a parseable URL: keep it as configured rather than inventing an id
        }
    }
}

/// <summary>Raised when a configured backend type is not supported; the value stays "N".</summary>
public sealed class BackendNotSupportedException : Exception
{
    public BackendNotSupportedException(string kind) : base($"Unsupported backend type '{kind}' - reported as N.")
    { Kind = BackendKind.Unknown; }

    public BackendKind Kind { get; }
}
