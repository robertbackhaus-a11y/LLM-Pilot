using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using LLM_Pilot.Core.Backends;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot.Core.Basalt;

/// <summary>
/// Client for a Basalt server (github.com/jesdga95/basalt). Basalt has no Ollama API: the state comes from /health,
/// /v1/models and /v1/status, requests go to the OpenAI-compatible /v1/chat/completions, whose answer carries a
/// "timings" object in llama.cpp's names.
/// </summary>
public sealed class BasaltClient : IModelServerClient
{
    public const string DefaultEndpoint = "http://127.0.0.1:8080";
    private static readonly TimeSpan VramInterval = TimeSpan.FromSeconds(10);
    private readonly HttpClient _http;
    private (string Model, long? Bytes, Stopwatch Age)? _vram;

    public BasaltClient(string endpoint, TimeSpan timeout)
    {
        var e = (endpoint ?? "").Trim().TrimEnd('/');
        if (e.Length == 0) e = DefaultEndpoint;
        Endpoint = e.Contains("://") ? e : "http://" + e;
        _http = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(10),
        })
        { Timeout = timeout };
    }

    public string Endpoint { get; }

    public async Task<OllamaStatus> ProbeAsync(CancellationToken ct = default)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            // While it starts or loads, Basalt may answer /health with 503. The body still says that it is Basalt.
            using (var response = await _http.GetAsync(Endpoint + "/health", ct).ConfigureAwait(false))
            {
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (!IsBasalt(body)) throw new InvalidOperationException("No Basalt server answers at this address.");
            }
            var modelsTask = GetJsonAsync("/v1/models", ct);
            var statusTask = GetJsonAsync("/v1/status", ct);
            await Task.WhenAll(modelsTask, statusTask).ConfigureAwait(false);
            using var models = modelsTask.Result;
            using var status = statusTask.Result;
            watch.Stop();
            var (installed, loaded) = ReadModels(models.RootElement);
            // The memory figures belong to the engine used last; with several engines they cannot be assigned.
            if (loaded.Count == 1) loaded[0].SizeVram = await VramAsync(loaded[0].DisplayName, ct).ConfigureAwait(false);
            return new OllamaStatus
            {
                State = OllamaState.Online,
                Version = Text(status.RootElement, "engine"),
                Installed = installed,
                Loaded = loaded,
                Timestamp = DateTimeOffset.Now,
                LatencyMs = watch.Elapsed.TotalMilliseconds,
            };
        }
        catch (Exception ex)
        {
            return new OllamaStatus
            {
                State = OllamaState.Offline,
                Timestamp = DateTimeOffset.Now,
                LatencyMs = watch.Elapsed.TotalMilliseconds,
                Error = OllamaClient.Describe(ex),
            };
        }
    }

    /// <summary>True for the answer of /health of a Basalt server; other programs use port 8080 as well.</summary>
    internal static bool IsBasalt(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return Text(document.RootElement, "service") == "basalt";
        }
        catch (JsonException) { return false; }
    }

    internal static (IReadOnlyList<OllamaInstalledModel> Installed, IReadOnlyList<OllamaLoadedModel> Loaded) ReadModels(JsonElement answer)
    {
        var installed = new List<OllamaInstalledModel>();
        var loaded = new List<OllamaLoadedModel>();
        if (Child(answer, "data") is { ValueKind: JsonValueKind.Array } rows)
            foreach (var row in rows.EnumerateArray())
            {
                if (Text(row, "id") is not { Length: > 0 } name) continue;
                var context = Number(row, "context_length") ?? (Number(Child(row, "meta"), "n_ctx") is long n and > 0 ? n : null);
                installed.Add(new OllamaInstalledModel { Name = name, Details = new OllamaModelDetails { ContextLength = context } });
                // A sleeping model has given its VRAM back; its next request or "load" wakes it.
                if (Text(Child(row, "status"), "value") == "loaded" && Child(row, "asleep")?.ValueKind != JsonValueKind.True)
                    loaded.Add(new OllamaLoadedModel { Name = name, ContextLength = context, Runner = "basalt" });
            }
        return (installed, loaded);
    }

    /// <summary>/metrics is a large answer and the memory hardly changes, so it is not read with every probe.</summary>
    private async Task<long?> VramAsync(string model, CancellationToken ct)
    {
        if (_vram is { } known && known.Model == model && known.Age.Elapsed < VramInterval) return known.Bytes;
        long? bytes = null;
        try
        {
            using var metrics = await GetJsonAsync("/metrics", ct).ConfigureAwait(false);
            bytes = VramBytes(metrics.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException) { /* stays "n/a"; the server itself answers */ }
        _vram = (model, bytes, Stopwatch.StartNew());
        return bytes;
    }

    /// <summary>Expert slots and KV cache on all cards. Basalt does not report its other weights separately.</summary>
    internal static long? VramBytes(JsonElement metrics)
    {
        long sum = 0;
        if (Child(Child(metrics, "hardware"), "gpus") is { ValueKind: JsonValueKind.Array } gpus)
            foreach (var gpu in gpus.EnumerateArray())
                if (Child(gpu, "vram_parts") is { } parts)
                    sum += (Number(parts, "experts") ?? 0) + (Number(parts, "kv") ?? 0);
        return sum > 0 ? sum : null;
    }

    public Task<OllamaActionResult> LoadModelAsync(string model, TimeSpan keepAlive, CancellationToken ct = default)
        => ControlAsync("/v1/load", model, $"Loaded '{model}'.", ct); // how long it stays loaded is set in basalt_config.json

    public Task<OllamaActionResult> UnloadModelAsync(string model, CancellationToken ct = default)
        => ControlAsync("/v1/unload", model, $"Unloaded '{model}'.", ct);

    public async Task<(int unloaded, int failed, string message)> UnloadAllAsync(CancellationToken ct = default)
    {
        var status = await ProbeAsync(ct).ConfigureAwait(false);
        if (status.State != OllamaState.Online) return (0, 0, status.Error ?? "");
        if (status.Loaded.Count == 0) return (0, 0, "No model is loaded - nothing to unload.");
        int ok = 0;
        var problems = new List<string>();
        foreach (var model in status.Loaded)
        {
            var result = await UnloadModelAsync(model.DisplayName, ct).ConfigureAwait(false);
            if (result.Success) ok++; else problems.Add($"{model.DisplayName}: {result.Message}");
        }
        return (ok, problems.Count, $"Unloaded {ok} of {status.Loaded.Count} model(s)."
            + (problems.Count == 0 ? "" : " Failed: " + string.Join("; ", problems.Take(3))));
    }

    private async Task<OllamaActionResult> ControlAsync(string path, string model, string success, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model)) return OllamaActionResult.Fail("No model name given.");
        try
        {
            using var response = await _http.PostAsync(Endpoint + path, Json(new { model }), ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? OllamaActionResult.Ok(success)
                : OllamaActionResult.Fail(await ErrorAsync(response, ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { return OllamaActionResult.Fail(OllamaClient.Describe(ex)); }
    }

    public async Task<OllamaGenerateResult> GenerateAsync(string model, string prompt, int maxTokens, CancellationToken ct = default)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            using var response = await _http.PostAsync(Endpoint + "/v1/chat/completions",
                Json(ChatRequest(model, prompt, maxTokens, stream: false, null)), ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new OllamaGenerateResult { Success = false, Model = model, Error = await ErrorAsync(response, ct).ConfigureAwait(false) };
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var answer = new Answer();
            answer.Read(document.RootElement, "message");
            return answer.Result(model, watch.Elapsed) with { ResponseText = answer.Content.ToString() };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return new OllamaGenerateResult { Success = false, Model = model, Error = OllamaClient.Describe(ex) }; }
    }

    public async Task<OllamaGenerateResult> GenerateStreamAsync(string model, string prompt, int maxTokens,
        CancellationToken ct = default, BenchmarkParameters? benchmark = null)
    {
        var watch = Stopwatch.StartNew();
        var answer = new Answer();
        double? firstTokenMs = null;
        long chunks = 0;
        OllamaGenerateResult Finish(string? error) => answer.Result(model, watch.Elapsed) with
        {
            Success = error is null,
            Error = error,
            Streamed = true,
            FirstTokenMs = firstTokenMs,
            ChunkCount = chunks,
            ResponseText = answer.Content.Length > 0 ? answer.Content.ToString() : null,
        };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint + "/v1/chat/completions")
            { Content = Json(ChatRequest(model, prompt, maxTokens, stream: true, benchmark)) };
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            // The client timeout ends with the headers; from here on it applies to the wait for each part.
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
            idle.CancelAfter(_http.Timeout);
            if (!response.IsSuccessStatusCode) return Finish(await ErrorAsync(response, idle.Token).ConfigureAwait(false));

            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), Encoding.UTF8);
            while (await reader.ReadLineAsync(idle.Token).ConfigureAwait(false) is { } line)
            {
                idle.CancelAfter(_http.Timeout);
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue; // keep-alive comments and empty lines
                var data = line[5..].Trim();
                if (data == "[DONE]") break;
                using var document = JsonDocument.Parse(data);
                if (ErrorText(document.RootElement) is { } error) return Finish(error);
                if (!answer.Read(document.RootElement, "delta")) continue;
                firstTokenMs ??= watch.Elapsed.TotalMilliseconds;
                chunks++;
            }
            // A connection that ends without a finish reason was cut off; that is no complete answer.
            return Finish(answer.FinishReason is null ? "The answer ended early." : null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return Finish(OllamaClient.Describe(ex)); }
    }

    /// <summary>The context window is fixed in basalt_config.json, so <see cref="BenchmarkParameters.NumCtx"/> is not sent.</summary>
    private static Dictionary<string, object> ChatRequest(string model, string prompt, int maxTokens, bool stream, BenchmarkParameters? benchmark)
    {
        var request = new Dictionary<string, object>
        {
            ["model"] = model,
            ["messages"] = new[] { new { role = "user", content = prompt } },
            ["max_tokens"] = maxTokens <= 0 ? 64 : maxTokens,
            ["stream"] = stream,
        };
        if (stream) request["stream_options"] = new { include_usage = true };
        if (benchmark is not null)
        {
            request["temperature"] = benchmark.Temperature;
            request["seed"] = benchmark.Seed;
        }
        return request;
    }

    /// <summary>Collects one answer; a streamed one arrives in many parts.</summary>
    private sealed class Answer
    {
        public readonly StringBuilder Content = new();
        public string? FinishReason;
        private long? _prompt, _cached, _generated, _promptNs, _generatedNs;

        /// <summary>True when the part contains generated text. Thinking counts: its tokens are generated as well.</summary>
        public bool Read(JsonElement root, string part)
        {
            if (Child(root, "timings") is { ValueKind: JsonValueKind.Object } timings)
            {
                // prompt_n leaves out what came from the cache, and prompt_ms is the time for exactly those tokens.
                _prompt = Number(timings, "prompt_n");
                _cached = Number(timings, "cache_n");
                _generated = Number(timings, "predicted_n");
                _promptNs = Nanoseconds(timings, "prompt_ms");
                _generatedNs = Nanoseconds(timings, "predicted_ms");
            }
            if (Child(root, "usage") is { ValueKind: JsonValueKind.Object } usage)
            {
                _generated ??= Number(usage, "completion_tokens");
                _prompt ??= Number(usage, "prompt_tokens");
            }
            if (Child(root, "choices") is not { ValueKind: JsonValueKind.Array } choices || choices.GetArrayLength() == 0) return false;
            FinishReason = Text(choices[0], "finish_reason") ?? FinishReason;
            var message = Child(choices[0], part);
            var content = Text(message, "content");
            Content.Append(content);
            return !string.IsNullOrEmpty(content) || !string.IsNullOrEmpty(Text(message, "reasoning_content"));
        }

        public OllamaGenerateResult Result(string model, TimeSpan elapsed) => new()
        {
            Success = true,
            Model = model,
            TotalDurationNs = (long)elapsed.TotalNanoseconds, // Basalt reports no total and no load time
            PromptEvalCount = _prompt,
            PromptEvalCachedCount = _cached,
            PromptEvalDurationNs = _promptNs,
            EvalCount = _generated,
            EvalDurationNs = _generatedNs,
            Done = FinishReason is not null,
            DoneReason = FinishReason,
        };

        private static long? Nanoseconds(JsonElement element, string name)
            => Child(element, name) is { ValueKind: JsonValueKind.Number } ms ? (long)(ms.GetDouble() * 1e6) : null;
    }

    private async Task<JsonDocument> GetJsonAsync(string path, CancellationToken ct)
    {
        using var response = await _http.GetAsync(Endpoint + path, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException(await ErrorAsync(response, ct).ConfigureAwait(false));
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<string> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(body);
            if (ErrorText(document.RootElement) is { } error) return error;
        }
        catch (JsonException) { /* not JSON: show the raw text */ }
        return $"HTTP {(int)response.StatusCode}: {Shorten(body)}";
    }

    private static string? ErrorText(JsonElement root)
        => Text(Child(root, "error"), "message") is { } message ? Shorten(message) : null;

    private static string Shorten(string text)
    {
        text = text.Replace('\n', ' ').Trim();
        return text.Length > 200 ? text[..200] + "..." : text;
    }

    private static JsonElement? Child(JsonElement? element, string name)
        => element is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty(name, out var value) ? value : null;

    private static string? Text(JsonElement? element, string name)
        => Child(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static long? Number(JsonElement? element, string name)
        => Child(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var number) ? number : null;

    public void Dispose() => _http.Dispose();
}
