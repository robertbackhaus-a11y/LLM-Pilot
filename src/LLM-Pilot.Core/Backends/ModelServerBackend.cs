using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot.Core.Backends;

/// <summary>
/// MB01: <see cref="IBackendClient"/> on top of an <see cref="IModelServerClient"/>. It only adapts the client; every
/// value produced carries the backend id, so a value can never be attributed to another backend.
/// </summary>
public class ModelServerBackend : IBackendClient
{
    private readonly IModelServerClient _client;

    public ModelServerBackend(IModelServerClient client, BackendKind kind)
    {
        _client = client;
        Kind = kind;
        BackendId = kind.ToString().ToLowerInvariant() + ":" + client.Endpoint;
    }

    public string BackendId { get; }
    public BackendKind Kind { get; }
    public string Endpoint => _client.Endpoint;

    public async Task<BackendStatus> ProbeAsync(CancellationToken ct = default)
    {
        var s = await _client.ProbeAsync(ct).ConfigureAwait(false);
        return new BackendStatus
        {
            BackendId = BackendId,
            Kind = Kind,
            State = s.State == OllamaState.Online ? BackendState.Online : BackendState.Offline,
            Version = s.Version,
            Installed = s.Installed.Select(FromInstalled).ToArray(),
            Loaded = s.Loaded.Select(FromLoaded).ToArray(),
            Timestamp = s.Timestamp,
            LatencyMs = s.LatencyMs,
            FailureCount = s.FailureCount,
            Failure = s.State == OllamaState.Online ? null : new BackendFailure
            {
                BackendId = BackendId,
                Kind = Kind,
                ErrorKind = BackendErrorKind.Unreachable,
                Message = s.Error,
            },
        };
    }

    public async Task<BackendGenerationResult> GenerateAsync(string model, string prompt, int maxTokens, CancellationToken ct = default)
        => FromGeneration(await _client.GenerateAsync(model, prompt, maxTokens, ct).ConfigureAwait(false));

    public async Task<BackendGenerationResult> GenerateStreamAsync(string model, string prompt, int maxTokens, CancellationToken ct = default)
        => FromGeneration(await _client.GenerateStreamAsync(model, prompt, maxTokens, ct).ConfigureAwait(false));

    public async Task<BackendActionResult> LoadModelAsync(string model, TimeSpan keepAlive, CancellationToken ct = default)
        => FromAction(await _client.LoadModelAsync(model, keepAlive, ct).ConfigureAwait(false));

    public async Task<BackendActionResult> UnloadModelAsync(string model, CancellationToken ct = default)
        => FromAction(await _client.UnloadModelAsync(model, ct).ConfigureAwait(false));

    public async Task<BackendActionResult> UnloadAllAsync(CancellationToken ct = default)
    {
        var (ok, failed, message) = await _client.UnloadAllAsync(ct).ConfigureAwait(false);
        return new BackendActionResult
        {
            BackendId = BackendId,
            Kind = Kind,
            Success = failed == 0 && ok > 0,
            Message = message,
            UnloadedCount = ok,
            FailedCount = failed,
            Failure = failed == 0 ? null : new BackendFailure
            {
                BackendId = BackendId,
                Kind = Kind,
                ErrorKind = BackendErrorKind.BackendReported,
                Message = message,
            },
        };
    }

    public void Dispose() => _client.Dispose();

    private static BackendModelInfo FromInstalled(OllamaInstalledModel m)
        => new()
        {
            Name = m.DisplayName,
            SizeBytes = m.Size,
            SizeVramBytes = null, // /api/tags does not deliver a VRAM size - stays "n/a"
            ContextLength = m.Details?.ContextLength,
            Details = m.Details?.ParameterSize,
            Loaded = false,
        };

    private static BackendModelInfo FromLoaded(OllamaLoadedModel m)
        => new()
        {
            Name = m.DisplayName,
            SizeBytes = m.Size,
            SizeVramBytes = m.SizeVram,
            ContextLength = m.ContextLength,
            Details = m.Runner,
            Loaded = true,
        };

    private BackendGenerationResult FromGeneration(OllamaGenerateResult r)
        => new()
        {
            BackendId = BackendId,
            Kind = Kind,
            Success = r.Success,
            Model = r.Model,
            ResponseText = r.ResponseText,
            TotalDurationNs = r.TotalDurationNs,
            LoadDurationNs = r.LoadDurationNs,
            PromptEvalCount = r.PromptEvalCount,
            PromptEvalDurationNs = r.PromptEvalDurationNs,
            EvalCount = r.EvalCount,
            EvalDurationNs = r.EvalDurationNs,
            Done = r.Done,
            DoneReason = r.DoneReason,
            PromptEvalCachedCount = r.PromptEvalCachedCount,
            ContextLength = r.ContextLength,
            ContextTokenCount = r.ContextTokenCount,
            Streamed = r.Streamed,
            FirstTokenMs = r.FirstTokenMs,
            ChunkCount = r.ChunkCount,
            Failure = r.Success ? null : new BackendFailure
            {
                BackendId = BackendId,
                Kind = Kind,
                ErrorKind = BackendErrorKind.BackendReported,
                Message = r.Error,
            },
        };

    private BackendActionResult FromAction(OllamaActionResult r)
        => new()
        {
            BackendId = BackendId,
            Kind = Kind,
            Success = r.Success,
            Message = r.Message,
            Failure = r.Success ? null : new BackendFailure
            {
                BackendId = BackendId,
                Kind = Kind,
                ErrorKind = BackendErrorKind.BackendReported,
                Message = r.Message,
            },
        };
}

/// <summary>The Ollama implementation; request behaviour and timing are those of <see cref="OllamaClient"/>.</summary>
public sealed class OllamaBackend : ModelServerBackend
{
    public OllamaBackend(string endpoint, TimeSpan timeout) : this(new OllamaClient(endpoint, timeout)) { }

    /// <summary>Wraps an already configured client (used by tests and by existing call sites).</summary>
    public OllamaBackend(OllamaClient client) : base(client, BackendKind.Ollama) { }
}
