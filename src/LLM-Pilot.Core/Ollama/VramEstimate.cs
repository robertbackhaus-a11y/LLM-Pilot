using System.Text.Json;

namespace LLM_Pilot.Core.Ollama;

/// <summary>What /api/show tells about the memory a model needs. Missing values stay null.</summary>
public sealed record ModelMemoryFacts
{
    public long? Layers { get; init; }
    /// <summary>Attention heads that store keys and values; an average when the layers differ.</summary>
    public double? KvHeads { get; init; }
    public double? KeyLength { get; init; }
    public double? ValueLength { get; init; }
    /// <summary>Longest context the model supports.</summary>
    public long? MaxContext { get; init; }
    /// <summary>Context fixed by the model or by the server configuration; null = Ollama chooses.</summary>
    public long? FixedContext { get; init; }
    /// <summary>The model runs in the cloud and needs no local memory.</summary>
    public bool Remote { get; init; }
    public bool EmbeddingOnly { get; init; }

    /// <summary>Bytes of context memory per token with 16-bit values; null when the metadata is incomplete.</summary>
    public double? KvBytesPerToken => EmbeddingOnly ? 0 : Layers * KvHeads * (KeyLength + ValueLength) * 2;

    public static ModelMemoryFacts Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (Text(root, "remote_host") is { Length: > 0 }) return new ModelMemoryFacts { Remote = true };

        var info = root.TryGetProperty("model_info", out var mi) && mi.ValueKind == JsonValueKind.Object ? mi : default;
        var arch = Text(info, "general.architecture");
        double? Value(string name) => arch is null ? null : Number(info, arch + "." + name);
        var heads = Value("attention.head_count");
        var headLength = Value("embedding_length") / heads;
        var capabilities = root.TryGetProperty("capabilities", out var c) && c.ValueKind == JsonValueKind.Array
            ? c.EnumerateArray().Select(e => e.ToString()).ToList() : new List<string>();
        return new ModelMemoryFacts
        {
            Layers = (long?)Value("block_count"),
            // Per-layer lists are not delivered; the full head count then gives an upper bound.
            KvHeads = Value("attention.head_count_kv") ?? heads,
            KeyLength = Value("attention.key_length") ?? headLength,
            ValueLength = Value("attention.value_length") ?? headLength,
            MaxContext = (long?)Value("context_length"),
            FixedContext = Number(root, "serving_context_length") is double serving and > 0 ? (long)serving : NumCtx(Text(root, "parameters")),
            EmbeddingOnly = capabilities.Contains("embedding") && !capabilities.Contains("completion"),
        };
    }

    /// <summary>The model's own num_ctx from the parameter text ("num_ctx    32768", one parameter per line).</summary>
    private static long? NumCtx(string? parameters)
    {
        foreach (var line in (parameters ?? "").Split('\n'))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[0] == "num_ctx" && long.TryParse(parts[1], out var value) && value > 0) return value;
        }
        return null;
    }

    private static string? Text(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    private static double? Number(JsonElement parent, string name)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var e)) return null;
        if (e.ValueKind == JsonValueKind.Array)
        {
            var values = e.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Number).Select(v => v.GetDouble()).ToList();
            return values.Count == 0 ? null : values.Average();
        }
        return e.ValueKind == JsonValueKind.Number && e.GetDouble() is var number and > 0 ? number : null;
    }
}

/// <summary>Server settings that change the need for memory, read from the environment like Ollama does.</summary>
public sealed record OllamaMemorySettings(long? ContextLength = null, double KvBytesPerValue = 2, int Parallel = 1)
{
    public static OllamaMemorySettings FromEnvironment(Func<string, string?> read)
    {
        long.TryParse(read("OLLAMA_CONTEXT_LENGTH"), out var context);
        int.TryParse(read("OLLAMA_NUM_PARALLEL"), out var parallel);
        return new OllamaMemorySettings(context > 0 ? context : null, read("OLLAMA_KV_CACHE_TYPE")?.Trim().ToLowerInvariant() switch
        {
            "q8_0" => 34 / 32.0, // 32 values and a 2-byte scale
            "q4_0" => 18 / 32.0,
            _ => 2,
        }, Math.Max(1, parallel));
    }
}

public enum VramFit { Fits, FitsAfterUnload, TooLarge }

/// <summary>
/// Rough need for GPU memory before a model is loaded: file size, context memory and a flat share for working buffers.
/// The formula is the one Ollama uses for its own prediction. Models with a sliding window or shared layers need less.
/// </summary>
public sealed record VramEstimate
{
    public const long WorkingBytes = 512L * 1024 * 1024;
    private const double GiB = 1024.0 * 1024 * 1024;

    public required long ContextTokens { get; init; }
    public required long WeightBytes { get; init; }
    public required long ContextBytes { get; init; }
    public long TotalBytes => WeightBytes + ContextBytes + WorkingBytes;
    /// <summary>Free memory plus what the loaded models would release.</summary>
    public required long AvailableBytes { get; init; }
    public required VramFit Fit { get; init; }
    /// <summary>Longest context that still fits completely, in steps of 1024; 0 = not even the model itself fits.</summary>
    public required long LargestContext { get; init; }

    /// <summary>Null when the metadata does not allow an estimate.</summary>
    public static VramEstimate? Compute(ModelMemoryFacts facts, long? sizeBytes, long totalVram, long freeVram, long heldByModels, OllamaMemorySettings settings)
    {
        if (facts.Remote || sizeBytes is not long weights || weights <= 0 || totalVram <= 0 || facts.KvBytesPerToken is not double perToken) return null;
        perToken *= settings.KvBytesPerValue / 2 * settings.Parallel;
        var limit = facts.MaxContext ?? long.MaxValue;
        var context = Math.Min(limit, facts.FixedContext ?? settings.ContextLength ?? DefaultContext(totalVram));
        var available = Math.Min(totalVram, freeVram + heldByModels);
        var need = weights + (long)(perToken * context) + WorkingBytes;
        var room = available - weights - WorkingBytes;
        var largest = room < 0 ? 0 : perToken <= 0 ? context : (long)Math.Min(limit, room / perToken);
        return new VramEstimate
        {
            ContextTokens = context,
            WeightBytes = weights,
            ContextBytes = (long)(perToken * context),
            AvailableBytes = available,
            Fit = need <= freeVram ? VramFit.Fits : need <= available ? VramFit.FitsAfterUnload : VramFit.TooLarge,
            LargestContext = largest == limit ? largest : largest / 1024 * 1024,
        };
    }

    /// <summary>Context Ollama chooses when nothing is configured; it depends on the total GPU memory.</summary>
    public static long DefaultContext(long totalVram) => totalVram >= 47 * GiB ? 262144 : totalVram >= 23 * GiB ? 32768 : 4096;
}
