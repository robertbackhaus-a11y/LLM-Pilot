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
public sealed partial class OllamaClient : Backends.IModelServerClient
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

    internal static string Normalize(string endpoint)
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
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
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
                // Seconds as a number: Ollama refuses the .NET text form "00:05:00" as an invalid duration.
                keep_alive = keepAlive.TotalSeconds,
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
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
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
            static string? Str(JsonElement root, string name) =>
                root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;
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
                // IA04/IA02/IA03: map only what Ollama actually delivered; absent stays null (never 0).
                DoneReason = Str(root, "done_reason"),
                PromptEvalCachedCount = Num("prompt_eval_cached_count"),
                ContextLength = Num("context_length"),
                // IA03: the contract delivers the actually held context as the `context` token-id array;
                // its length is the used context. "context_length" is not part of this response.
                ContextTokenCount = ContextArrayCount(root),
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            sw.Stop();
            return new OllamaGenerateResult { Success = false, Error = Describe(ex) };
        }
    }

    /// <summary>
    /// IA06: streaming generation (POST /api/generate with <c>stream: true</c>). The response body is a
    /// sequence of NDJSON objects (one per line); each line is parsed with System.Text.Json as it arrives,
    /// never buffered whole. Time to first token is measured with one single <see cref="Stopwatch"/> that is
    /// started right before the request is sent and stopped when the first non-empty content chunk arrives -
    /// it is therefore kept separate from Ollama's own <c>load_duration</c> and <c>total_duration</c>.
    /// TTFT is only defined for streaming: a non-streaming call has no first chunk, so it stays null ("n/a").
    /// </summary>
    public async Task<OllamaGenerateResult> GenerateStreamAsync(string model, string prompt, int maxTokens,
        CancellationToken ct = default, LLM_Pilot.Core.Metrics.BenchmarkParameters? benchmark = null)
    {
        // IA07: when fixed benchmark parameters are supplied (temperature/seed/num_ctx), they are sent with
        // every request so that all benchmarked models run under identical generation settings. Ollama ignores
        // option names it does not know, and it compares them case-sensitively.
        var options = benchmark is null
            ? (object)new { num_predict = maxTokens <= 0 ? 64 : maxTokens }
            : new { num_predict = maxTokens <= 0 ? 64 : maxTokens, temperature = benchmark.Temperature, seed = benchmark.Seed, num_ctx = benchmark.NumCtx };
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            model,
            prompt,
            stream = true,
            keep_alive = "5m",
            options,
        });
        using var content = new ByteArrayContent(payload);
        content.Headers.ContentType = new MediaTypeWithQualityHeaderValue("application/json");

        // One stopwatch for the whole request; the first-token mark is taken from its elapsed time so that
        // TTFT, load duration and total duration all share the same clock base.
        var sw = Stopwatch.StartNew();
        double? firstTokenMs = null;
        long chunks = 0;
        var text = new StringBuilder();
        long? totalDurationNs = null, loadDurationNs = null, promptEvalCount = null, promptEvalDurationNs = null;
        long? evalCount = null, evalDurationNs = null;
        string? doneReason = null; bool done = false; string? error = null;
        long? contextTokens = null; // IA03: length of the `context` token-id array, null when absent

        try
        {
            // ResponseHeadersRead keeps the body unbuffered so chunks are parsed as they arrive.
            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint + "/api/generate") { Content = content };
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            // The client timeout ends with the headers; from here on it applies to the wait for each part.
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
            idle.CancelAfter(_http.Timeout);
            if (!response.IsSuccessStatusCode)
            {
                sw.Stop();
                var body = await response.Content.ReadAsStringAsync(idle.Token).ConfigureAwait(false);
                return new OllamaGenerateResult
                {
                    Success = false,
                    Streamed = true,
                    FirstTokenMs = null,
                    ChunkCount = 0,
                    Error = $"HTTP {(int)response.StatusCode}: {Trim(body)}",
                };
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string? line;
            while ((line = await reader.ReadLineAsync(idle.Token).ConfigureAwait(false)) is not null)
            {
                idle.CancelAfter(_http.Timeout);
                if (line.Length == 0) continue;
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;

                // TTFT: only real content counts - the empty first line, progress-only lines and the final
                // "done" line do not start the clock.
                if (firstTokenMs is null && root.TryGetProperty("response", out var resp) &&
                    resp.ValueKind == JsonValueKind.String && resp.GetString() is string s && s.Length > 0)
                {
                    firstTokenMs = sw.Elapsed.TotalMilliseconds;
                }

                // Only non-empty content chunks are counted, so ChunkCount matches the TTFT definition.
                if (root.TryGetProperty("response", out var r2) && r2.ValueKind == JsonValueKind.String &&
                    r2.GetString() is string chunk && chunk.Length > 0)
                {
                    chunks++;
                    text.Append(chunk);
                }

                totalDurationNs ??= ReadLong(root, "total_duration");
                loadDurationNs ??= ReadLong(root, "load_duration");
                promptEvalCount ??= ReadLong(root, "prompt_eval_count");
                promptEvalDurationNs ??= ReadLong(root, "prompt_eval_duration");
                evalCount ??= ReadLong(root, "eval_count");
                evalDurationNs ??= ReadLong(root, "eval_duration");
                doneReason ??= ReadString(root, "done_reason");
                // IA03: the `context` token-id array is delivered with the final line; take it when present.
                if (contextTokens is null) contextTokens = ContextArrayCount(root);
                if (root.TryGetProperty("done", out var d) && d.ValueKind == JsonValueKind.True) done = true;
                if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
                    error = err.GetString();
                if (ct.IsCancellationRequested) ct.ThrowIfCancellationRequested();
            }
            sw.Stop();
            return new OllamaGenerateResult
            {
                Success = error is null,
                Streamed = true,
                Model = model,
                ResponseText = chunks > 0 ? text.ToString() : null,
                Error = error,
                FirstTokenMs = firstTokenMs,
                ChunkCount = chunks,
                TotalDurationNs = totalDurationNs,
                LoadDurationNs = loadDurationNs,
                PromptEvalCount = promptEvalCount,
                PromptEvalDurationNs = promptEvalDurationNs,
                EvalCount = evalCount,
                EvalDurationNs = evalDurationNs,
                Done = done,
                DoneReason = doneReason,
                ContextTokenCount = contextTokens,
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            sw.Stop();
            return new OllamaGenerateResult
            {
                Success = false,
                Streamed = true,
                Model = model,
                Error = Describe(ex),
                FirstTokenMs = firstTokenMs,
                ChunkCount = chunks,
                TotalDurationNs = totalDurationNs,
                LoadDurationNs = loadDurationNs,
                EvalCount = evalCount,
                EvalDurationNs = evalDurationNs,
                DoneReason = doneReason,
            };
        }
    }

    private static long? ReadLong(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.TryGetInt64(out var v) ? v : null;

    /// <summary>
    /// IA03: number of entries of the <c>context</c> token-id array of an <c>/api/generate</c> response.
    /// This array is the only field that reflects the context the runner actually holds for the request.
    /// Returns null when the field is absent or is not an array - a missing basis stays "n/a" and is never
    /// replaced by the configured context window.
    /// </summary>
    internal static long? ContextArrayCount(JsonElement root)
    {
        if (!root.TryGetProperty("context", out var el)) return null;
        if (el.ValueKind != JsonValueKind.Array) return null;
        long n = 0;
        foreach (var _ in el.EnumerateArray()) n++;
        return n;
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static string Trim(string s)
    {
        s = (s ?? "").Replace('\n', ' ').Trim();
        return s.Length > 200 ? s[..200] + "..." : s;
    }

    internal static string Describe(Exception ex) => ex switch
    {
        OperationCanceledException => "Request timed out / cancelled",
        HttpRequestException hre => hre.InnerException is null ? hre.Message : hre.Message + " (" + hre.InnerException.Message + ")",
        _ => ex.Message,
    };

    public void Dispose() => _http.Dispose();
}
