using System.Text.Json.Serialization;

namespace LLM_Pilot.Core.Ollama;

/// <summary>Reachability of the configured Ollama endpoint.</summary>
public enum OllamaState
{
    /// <summary>No request has completed yet.</summary>
    Unknown,
    /// <summary>The last probe reached the endpoint.</summary>
    Online,
    /// <summary>The endpoint could not be reached (or returned an error).</summary>
    Offline,
}

/// <summary>Details block of /api/tags and /api/ps (field names verified on Ollama 0.40.21).</summary>
public sealed class OllamaModelDetails
{
    [JsonPropertyName("parent_model")] public string? ParentModel { get; set; }
    [JsonPropertyName("format")] public string? Format { get; set; }
    [JsonPropertyName("family")] public string? Family { get; set; }
    [JsonPropertyName("families")] public string[]? Families { get; set; }
    [JsonPropertyName("parameter_size")] public string? ParameterSize { get; set; }
    [JsonPropertyName("quantization_level")] public string? QuantizationLevel { get; set; }
    // Present in /api/tags details; /api/ps carries context_length at the top level.
    [JsonPropertyName("context_length")] public long? ContextLength { get; set; }
    [JsonPropertyName("embedding_length")] public long? EmbeddingLength { get; set; }
    [JsonPropertyName("runner")] public string? Runner { get; set; }
}

/// <summary>One entry of /api/tags (installed model).</summary>
public sealed class OllamaInstalledModel
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("modified_at")] public DateTimeOffset? ModifiedAt { get; set; }
    [JsonPropertyName("size")] public long? Size { get; set; }
    [JsonPropertyName("digest")] public string? Digest { get; set; }
    [JsonPropertyName("details")] public OllamaModelDetails? Details { get; set; }
    [JsonPropertyName("capabilities")] public string[]? Capabilities { get; set; }

    public string DisplayName => Name ?? Model ?? "?";
}

/// <summary>One entry of /api/ps (currently loaded model).</summary>
public sealed class OllamaLoadedModel
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("size")] public long? Size { get; set; }
    [JsonPropertyName("size_vram")] public long? SizeVram { get; set; }
    [JsonPropertyName("digest")] public string? Digest { get; set; }
    [JsonPropertyName("details")] public OllamaModelDetails? Details { get; set; }
    [JsonPropertyName("expires_at")] public DateTimeOffset? ExpiresAt { get; set; }
    [JsonPropertyName("context_length")] public long? ContextLength { get; set; }
    [JsonPropertyName("runner")] public string? Runner { get; set; }

    public string DisplayName => Name ?? Model ?? "?";

    /// <summary>Resident part that is not on the GPU: size - size_vram (computed).</summary>
    public long? CpuResidentBytes => Size is long s ? s - (SizeVram ?? 0) : null;

    /// <summary>Share of the model (0..1) that runs on the CPU because it did not fit into VRAM; null when unknown.</summary>
    public double? CpuShare => Size is long s and > 0 && SizeVram is long v ? Math.Clamp((s - v) / (double)s, 0, 1) : null;

    /// <summary>Remaining keep-alive in seconds, null when unknown or already expired.</summary>
    public double? SecondsUntilExpiry
    {
        get
        {
            if (ExpiresAt is not DateTimeOffset e) return null;
            var d = (e - DateTimeOffset.UtcNow).TotalSeconds;
            return d < 0 ? 0 : d;
        }
    }
}

/// <summary>Envelope of /api/ps: { "models": [ ... ] }.</summary>
public sealed class OllamaLoadedModelList
{
    [JsonPropertyName("models")] public OllamaLoadedModel[]? Models { get; set; }
}

/// <summary>Envelope of /api/tags: { "models": [ ... ] }.</summary>
public sealed class OllamaInstalledModelList
{
    [JsonPropertyName("models")] public OllamaInstalledModel[]? Models { get; set; }
}

/// <summary>Immutable result of one probe cycle against the endpoint.</summary>
public sealed record OllamaStatus
{
    public OllamaState State { get; init; } = OllamaState.Unknown;
    public string? Version { get; init; }
    public IReadOnlyList<OllamaInstalledModel> Installed { get; init; } = Array.Empty<OllamaInstalledModel>();
    public IReadOnlyList<OllamaLoadedModel> Loaded { get; init; } = Array.Empty<OllamaLoadedModel>();
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    /// <summary>Latency of the successful probe in milliseconds.</summary>
    public double? LatencyMs { get; init; }
    /// <summary>Reason the endpoint is considered offline; null while online.</summary>
    public string? Error { get; init; }
    /// <summary>Consecutive failed probes.</summary>
    public int FailureCount { get; init; }

    public long TotalVramBytes => Loaded.Sum(m => m.SizeVram ?? 0);
    public long TotalModelBytes => Loaded.Sum(m => m.Size ?? 0);
}
