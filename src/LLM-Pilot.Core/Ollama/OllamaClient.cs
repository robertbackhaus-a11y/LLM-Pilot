using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace LLM_Pilot.Core.Ollama;

/// <summary>Result of a write operation (load/unload) issued by LLM-PILOT itself.</summary>
public sealed record OllamaActionResult(bool Success, string Message)
{
    public static OllamaActionResult Ok(string message) => new(true, message);
    public static OllamaActionResult Fail(string message) => new(false, message);
}

/// <summary>
/// Thin, fully asynchronous client for the Ollama REST API. Every method is async and never
/// blocks the caller; the background poller (OllamaMonitor) calls it on a thread-pool thread.
/// Endpoints used (all verified against Ollama 0.40.21, see docs/ANALYSIS.md):
/// GET /api/version, GET /api/tags, GET /api/ps, POST /api/generate (keep_alive 0 = unload).
/// </summary>
public sealed class OllamaClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly string _endpoint;

    public OllamaClient(string endpoint, TimeSpan timeout)
    {
        _endpoint = Normalize(endpoint);
        _http = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            // Ollama answers /api/ps and /api/tags quickly; keep connections short-lived so a
            // stopped server is detected as offline instead of hanging on a dead socket.
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(10),
        })
        {
            Timeout = timeout,
        };
        _http.DefaultRequestHeaders.Accept.Clear();
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>Normalised endpoint, no trailing slash.</summary>
    public string Endpoint => _endpoint;

    private static string Normalize(string endpoint)
    {
        var e = (endpoint ?? "").Trim().TrimEnd('/');
        if (e.Length == 0) e = "http://127.0.0.1:11434";
        if (!e.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !e.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            e = "http://" + e;
        return e;
    }

    private async Task<T?> GetAsync<T>(string path, CancellationToken ct) where T : class
    {
        using var response = await _http.GetAsync(_endpoint + path, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync<T>(stream, Json, ct).ConfigureAwait(false);
    }

    private async Task<string> GetRawAsync(string path, CancellationToken ct)
    {
        using var response = await _http.GetAsync(_endpoint + path, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Server version string from /api/version, or null when unreachable.</summary>
    public async Task<string?> GetVersionAsync(CancellationToken ct = default)
    {
        try
        {
            var json = await GetRawAsync("/api/version", ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("version", out var v)) return v.GetString();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { /* reported by the caller as offline */ }
        return null;
    }

    /// <summary>Installed models from /api/tags.</summary>
    public async Task<IReadOnlyList<OllamaInstalledModel>> GetTagsAsync(CancellationToken ct = default)
    {
        var list = await GetAsync<OllamaInstalledModelList>("/api/tags", ct).ConfigureAwait(false);
        return list?.Models ?? (IReadOnlyList<OllamaInstalledModel>)Array.Empty<OllamaInstalledModel>();
    }

    /// <summary>Loaded models from /api/ps.</summary>
    public async Task<IReadOnlyList<OllamaLoadedModel>> GetPsAsync(CancellationToken ct = default)
    {
        var list = await GetAsync<OllamaLoadedModelList>("/api/ps", ct).ConfigureAwait(false);
        return list?.Models ?? (IReadOnlyList<OllamaLoadedModel>)Array.Empty<OllamaLoadedModel>();
    }

    /// <summary>
    /// Full probe: version + tags + ps. Returns a status record; on any failure the record carries
    /// State=Offline and the error message instead of throwing.
    /// </summary>
    public async Task<OllamaStatus> ProbeAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var versionTask = GetVersionAsync(ct);
            var tagsTask = GetTagsAsync(ct);
            var psTask = GetPsAsync(ct);
            await Task.WhenAll(versionTask, tagsTask, psTask).ConfigureAwait(false);
            sw.Stop();
            return new OllamaStatus
            {
                State = OllamaState.Online,
                Version = versionTask.Result,
                Installed = tagsTask.Result,
                Loaded = psTask.Result,
                Timestamp = DateTimeOffset.Now,
                LatencyMs = sw.Elapsed.TotalMilliseconds,
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new OllamaStatus
            {
                State = OllamaState.Offline,
                Timestamp = DateTimeOffset.Now,
                LatencyMs = sw.Elapsed.TotalMilliseconds,
                Error = Describe(ex),
            };
        }
    }

    /// <summary>
    /// Unload one model via POST /api/generate with keep_alive=0 and an empty prompt.
    /// This is the documented Ollama mechanism; no process is killed.
    /// </summary>
    public async Task<OllamaActionResult> UnloadModelAsync(string model, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(model)) return OllamaActionResult.Fail("No model name given.");
        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                model,
                keep_alive = 0,
                prompt = "",
                stream = false,
            });
            using var content = new ByteArrayContent(payload);
            content.Headers.ContentType = new MediaTypeWithQualityHeaderValue("application/json");
            using var response = await _http.PostAsync(_endpoint + "/api/generate", content, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return OllamaActionResult.Fail($"HTTP {(int)response.StatusCode}: {Trim(body)}");
            return OllamaActionResult.Ok($"Unloaded '{model}'.");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return OllamaActionResult.Fail(Describe(ex));
        }
    }

    /// <summary>
    /// Load a model into memory without running an inference: POST /api/generate with
    /// <c>keep_alive</c> and an empty prompt (Ollama loads the model, answers immediately and then
    /// keeps it resident for the keep-alive window). <paramref name="keepAlive"/> = 0 would unload it again,
    /// so the caller must pass a positive duration.
    /// </summary>
    public async Task<OllamaActionResult> LoadModelAsync(string model, TimeSpan keepAlive, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(model)) return OllamaActionResult.Fail("No model name given.");
        if (keepAlive <= TimeSpan.Zero) return OllamaActionResult.Fail("Keep-alive must be positive to keep a model loaded.");
        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                model,
                keep_alive = keepAlive.ToString(),
                prompt = "",
                stream = false,
                options = new { num_predict = 0 },
            });
            using var content = new ByteArrayContent(payload);
            content.Headers.ContentType = new MediaTypeWithQualityHeaderValue("application/json");
            using var response = await _http.PostAsync(_endpoint + "/api/generate", content, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return OllamaActionResult.Fail($"HTTP {(int)response.StatusCode}: {Trim(body)}");
            return OllamaActionResult.Ok($"Loaded '{model}' (keep-alive {keepAlive.TotalSeconds}s). Verify in /api/ps.");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return OllamaActionResult.Fail(Describe(ex));
        }
    }

    /// <summary>
    /// Unload every model that Ollama currently reports in /api/ps, one keep_alive=0 request per model.
    /// No Ollama process is touched. Returns the number of successfully unloaded models.
    /// </summary>
    public async Task<(int unloaded, int failed, string message)> UnloadAllAsync(CancellationToken ct = default)
    {
        IReadOnlyList<OllamaLoadedModel> loaded;
        try
        {
            loaded = await GetPsAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return (0, 0, "Cannot read /api/ps: " + Describe(ex));
        }

        if (loaded.Count == 0) return (0, 0, "No model is loaded - nothing to unload.");

        int ok = 0, failed = 0;
        var problems = new List<string>();
        foreach (var m in loaded)
        {
            var name = m.Name ?? m.Model;
            if (string.IsNullOrWhiteSpace(name)) { failed++; continue; }
            var result = await UnloadModelAsync(name, ct).ConfigureAwait(false);
            if (result.Success) ok++; else { failed++; problems.Add($"{name}: {result.Message}"); }
        }
        var message = $"Unloaded {ok} of {loaded.Count} model(s)." + (failed == 0 ? "" : " Failed: " + string.Join("; ", problems.Take(3)));
        return (ok, failed, message);
    }

    /// <summary>
    /// Run one non-streaming generation (POST /api/generate) and return the timing fields Ollama
    /// itself reports. This is a normal API request issued by LLM-PILOT; no client traffic is
    /// intercepted, so these numbers describe only LLM-PILOT's own requests.
    /// </summary>
    public async Task<OllamaGenerateResult> GenerateAsync(string model, string prompt, int maxTokens,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                model,
                prompt,
                stream = false,
                keep_alive = "5m",
                options = new { num_predict = maxTokens <= 0 ? 64 : maxTokens },
            });
            using var content = new ByteArrayContent(payload);
            content.Headers.ContentType = new MediaTypeWithQualityHeaderValue("application/json");
            using var response = await _http.PostAsync(_endpoint + "/api/generate", content, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            sw.Stop();
            if (!response.IsSuccessStatusCode)
                return new OllamaGenerateResult { Success = false, Error = $"HTTP {(int)response.StatusCode}: {Trim(body)}" };

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            long? Num(string name) => root.TryGetProperty(name, out var el) && el.TryGetInt64(out var v) ? v : null;
            return new OllamaGenerateResult
            {
                Success = true,
                Model = model,
                ResponseText = root.TryGetProperty("response", out var r) ? r.GetString() : null,
                TotalDurationNs = Num("total_duration"),
                LoadDurationNs = Num("load_duration"),
                PromptEvalCount = Num("prompt_eval_count"),
                PromptEvalDurationNs = Num("prompt_eval_duration"),
                EvalCount = Num("eval_count"),
                EvalDurationNs = Num("eval_duration"),
                Done = root.TryGetProperty("done", out var d) && d.ValueKind == JsonValueKind.True,
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            sw.Stop();
            return new OllamaGenerateResult { Success = false, Error = Describe(ex) };
        }
    }

    private static string Trim(string s)
    {
        s = (s ?? "").Replace('\n', ' ').Trim();
        return s.Length > 200 ? s[..200] + "..." : s;
    }

    internal static string Describe(Exception ex) => ex switch
    {
        TaskCanceledException => "Request timed out / cancelled",
        HttpRequestException hre => hre.InnerException is null ? hre.Message : hre.Message + " (" + hre.InnerException.Message + ")",
        _ => ex.Message,
    };

    public void Dispose() => _http.Dispose();
}
