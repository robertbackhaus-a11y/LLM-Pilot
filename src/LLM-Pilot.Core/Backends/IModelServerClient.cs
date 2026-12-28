using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot.Core.Backends;

/// <summary>
/// What the dashboard, the measurements and the model actions need from a model server. The records were introduced
/// for Ollama; other servers fill them with the values they report and leave the rest null ("n/a").
/// </summary>
public interface IModelServerClient : IDisposable
{
    string Endpoint { get; }

    /// <summary>Never throws for an unreachable server; the status then says why it is offline.</summary>
    Task<OllamaStatus> ProbeAsync(CancellationToken ct = default);
    Task<OllamaGenerateResult> GenerateAsync(string model, string prompt, int maxTokens, CancellationToken ct = default);
    Task<OllamaGenerateResult> GenerateStreamAsync(string model, string prompt, int maxTokens, CancellationToken ct = default,
        BenchmarkParameters? benchmark = null);
    Task<OllamaActionResult> LoadModelAsync(string model, TimeSpan keepAlive, CancellationToken ct = default);
    Task<OllamaActionResult> UnloadModelAsync(string model, CancellationToken ct = default);
    Task<(int unloaded, int failed, string message)> UnloadAllAsync(CancellationToken ct = default);
}
