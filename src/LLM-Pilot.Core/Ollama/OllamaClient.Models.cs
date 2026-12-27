using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace LLM_Pilot.Core.Ollama;

/// <summary>State of a running download. The byte counts are null while Ollama reports none (manifest, checksum).</summary>
public sealed record PullProgress(string Status, long? CompletedBytes, long? TotalBytes)
{
    public double? Percent => TotalBytes is > 0 && CompletedBytes is long done ? Math.Clamp(done * 100.0 / TotalBytes.Value, 0, 100) : null;
}

/// <summary>Installing, updating and deleting models, and the metadata for the VRAM estimate.</summary>
public sealed partial class OllamaClient
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Downloads a model, or updates an installed one (POST /api/pull). Ollama only transfers layers it does not have
    /// yet and keeps partial ones, so a cancelled download continues where it stopped.
    /// </summary>
    public async Task<OllamaActionResult> PullModelAsync(string model, IProgress<PullProgress>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(model)) return OllamaActionResult.Fail("No model name given.");
        try
        {
            using var request = JsonRequest(HttpMethod.Post, "/api/pull", new { model, stream = true });
            // The client timeout only covers the response headers here, not the download itself.
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return await FailureAsync(response, ct).ConfigureAwait(false);

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var layers = new Dictionary<string, (long Completed, long Total)>();
            var sinceReport = Stopwatch.StartNew();
            string? lastStatus = null;
            while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (line.Length == 0) continue;
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (ReadString(root, "error") is { } error) return OllamaActionResult.Fail(Trim(error));
                var status = ReadString(root, "status") ?? "";
                if (status == "success") return OllamaActionResult.Ok(status);
                if (ReadString(root, "digest") is { } digest && ReadLong(root, "total") is long total)
                    layers[digest] = (ReadLong(root, "completed") ?? 0, total);
                if (status == lastStatus && sinceReport.Elapsed < ProgressInterval) continue;
                lastStatus = status;
                sinceReport.Restart();
                progress?.Report(layers.Count == 0
                    ? new PullProgress(status, null, null)
                    : new PullProgress(status, layers.Values.Sum(l => l.Completed), layers.Values.Sum(l => l.Total)));
            }
            return OllamaActionResult.Fail("The connection ended before the download was complete.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { return OllamaActionResult.Fail(Describe(ex)); }
    }

    /// <summary>Deletes an installed model from disk (DELETE /api/delete). Layers other models share are kept by Ollama.</summary>
    public async Task<OllamaActionResult> DeleteModelAsync(string model, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(model)) return OllamaActionResult.Fail("No model name given.");
        try
        {
            using var request = JsonRequest(HttpMethod.Delete, "/api/delete", new { model });
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? OllamaActionResult.Ok(model) : await FailureAsync(response, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { return OllamaActionResult.Fail(Describe(ex)); }
    }

    /// <summary>Metadata for the VRAM estimate (POST /api/show). Throws when the server does not answer.</summary>
    public async Task<ModelMemoryFacts> GetMemoryFactsAsync(string model, CancellationToken ct = default)
    {
        using var request = JsonRequest(HttpMethod.Post, "/api/show", new { model });
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        // An answer such as 404 is final for this model; only an unreachable server is worth another try.
        if (!response.IsSuccessStatusCode) return new ModelMemoryFacts();
        return ModelMemoryFacts.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    private HttpRequestMessage JsonRequest(HttpMethod method, string path, object body) => new(method, _endpoint + path)
    {
        Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
    };

    /// <summary>Ollama answers errors as {"error": "..."}; only that text is worth showing.</summary>
    private static async Task<OllamaActionResult> FailureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (ReadString(doc.RootElement, "error") is { } error) return OllamaActionResult.Fail(Trim(error));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { /* not JSON: show the raw text */ }
        return OllamaActionResult.Fail($"HTTP {(int)response.StatusCode}: {Trim(body)}");
    }
}
