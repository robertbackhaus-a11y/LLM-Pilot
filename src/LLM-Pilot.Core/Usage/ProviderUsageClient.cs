using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using LLM_Pilot.Core.Metrics;

namespace LLM_Pilot.Core.Usage;

public enum UsageProvider { Anthropic, OpenAi }

/// <summary>
/// Usage billed by a provider. Days are UTC days, as on the provider's invoice. <see cref="DataUntil"/> is the time
/// up to which the provider says its figures are complete; null when it does not say. The rows have no gap from
/// <see cref="Since"/> on.
/// </summary>
public sealed record ProviderUsage(IReadOnlyList<UsageRow> Rows, DateTimeOffset FetchedAt, DateTimeOffset? DataUntil, DateOnly? Since = null);

/// <summary>Carries a short text that can be shown and translated, never the key.</summary>
public sealed class ProviderUsageException(string message, int status = 0) : Exception(message)
{
    /// <summary>HTTP status of a refused request, otherwise 0.</summary>
    public int Status => status;
}

/// <summary>
/// Reads the token usage and the costs of an organization with an admin key. Only GET requests are sent, and only
/// to the fixed address of the provider.
/// </summary>
public abstract class ProviderUsageClient : IDisposable
{
    private const int MaxPages = 100;
    /// <summary>The most days one request covers.</summary>
    internal const int MaxDays = 31;
    private readonly HttpClient _http;
    private string _key = "";
    /// <summary>Names of API keys by id. An id without a known name is its own name, so it is asked for only once.</summary>
    protected readonly Dictionary<string, string> KeyNames = new(StringComparer.Ordinal);

    protected ProviderUsageClient(string baseAddress, HttpMessageHandler? handler)
    {
        // No redirects: the key must only ever reach the provider.
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(baseAddress),
            Timeout = TimeSpan.FromSeconds(30),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("LLM-Pilot");
    }

    protected HttpRequestHeaders Headers => _http.DefaultRequestHeaders;

    public static ProviderUsageClient Create(UsageProvider provider, string key, HttpMessageHandler? handler = null)
    {
        key = key.Trim();
        // Anything else would be rejected by the header with a message that contains the key.
        if (key.Length == 0 || key.Any(c => c is <= ' ' or > '~')) throw new ProviderUsageException("the admin key is not valid");
        ProviderUsageClient client = provider == UsageProvider.Anthropic ? new AnthropicUsageClient(key, handler) : new OpenAiUsageClient(key, handler);
        client._key = key;
        return client;
    }

    /// <summary>
    /// Usage per UTC day from <paramref name="first"/> until the day before <paramref name="end"/>, by default until now.
    /// Throws <see cref="ProviderUsageException"/>.
    /// </summary>
    public async Task<ProviderUsage> ReadAsync(DateOnly first, DateTimeOffset now, DateOnly? end = null, CancellationToken ct = default)
    {
        try
        {
            var rows = new List<UsageRow>();
            DateTimeOffset? until = null;
            // Backwards, so the newest request is never for the running day alone.
            for (var to = end ?? UtcDay(now).AddDays(1); to > first; to = to.AddDays(-MaxDays))
            {
                var from = to.AddDays(-MaxDays) is var start && start > first ? start : first;
                var part = await FetchAsync(from, to, now, ct).ConfigureAwait(false);
                rows.InsertRange(0, part.Rows.Where(r => r.Day >= from && r.Day < to));
                until ??= part.DataUntil;
            }
            return new ProviderUsage(Named(rows), now, until, first);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ProviderUsageException("not reachable");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new ProviderUsageException("unexpected answer");
        }
    }

    /// <summary>Reads at most <see cref="MaxDays"/> days; <paramref name="end"/> is exclusive. The rows only need the id of the key.</summary>
    protected abstract Task<ProviderUsage> FetchAsync(DateOnly first, DateOnly end, DateTimeOffset now, CancellationToken ct);

    /// <summary>First day the provider still has figures for.</summary>
    public virtual DateOnly Oldest(DateOnly today) => today.AddDays(-364);

    /// <summary>Gives the rows the current names of their keys. Different keys with the same name stay apart.</summary>
    public IReadOnlyList<UsageRow> Named(IReadOnlyList<UsageRow> rows)
    {
        var ambiguous = rows.Select(r => r.Key).Distinct().Where(KeyNames.ContainsKey).GroupBy(k => KeyNames[k])
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        return rows.Select(r => !KeyNames.TryGetValue(r.Key, out var name) ? r
            : r with { Program = ambiguous.Contains(name) && r.Key.Length > 4 ? $"{name} (…{r.Key[^4..]})" : name }).ToList();
    }

    /// <summary>Follows "next_page" and hands over every element of "data". Returns the first page.</summary>
    protected async Task<JsonElement> PagesAsync(string url, Action<JsonElement> read, CancellationToken ct)
    {
        JsonElement? start = null;
        string? page = null;
        for (var i = 0; i < MaxPages; i++)
        {
            var root = await GetAsync(page is null ? url : url + "&page=" + Uri.EscapeDataString(page), ct).ConfigureAwait(false);
            start ??= root;
            foreach (var item in root.GetProperty("data").EnumerateArray()) read(item);
            page = Text(root, "next_page");
            if (string.IsNullOrEmpty(page) || !IsTrue(root, "has_more")) return start.Value;
        }
        throw new ProviderUsageException("unexpected answer"); // an incomplete sum must not look like a complete one
    }

    /// <summary>The lists of the admin APIs continue after the last id instead of with a page cursor.</summary>
    protected async Task ListAsync(string url, string cursor, Action<JsonElement> read, CancellationToken ct)
    {
        string? last = null;
        for (var i = 0; i < MaxPages; i++)
        {
            var root = await GetAsync(last is null ? url : $"{url}&{cursor}={Uri.EscapeDataString(last)}", ct).ConfigureAwait(false);
            foreach (var item in root.GetProperty("data").EnumerateArray()) read(item);
            last = Text(root, "last_id");
            if (string.IsNullOrEmpty(last) || !IsTrue(root, "has_more")) return;
        }
    }

    protected async Task<JsonElement> GetAsync(string url, CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            throw new ProviderUsageException(status switch
            {
                401 => "admin key rejected",
                403 => "the key may not read the usage; an admin key is needed",
                429 => "too many requests, next try later",
                _ => $"HTTP {status.ToString(CultureInfo.InvariantCulture)} ({url.Split('?')[0]})" + Reason(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)),
            }, status);
        }
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return document.RootElement.Clone();
    }

    /// <summary>What the provider says about a refused request, as one short line without the key; empty without a text.</summary>
    private string Reason(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("error", out var error) || Text(error, "message") is not { Length: > 0 } text) return "";
            text = string.Join(' ', text.Replace(_key, "…").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return ": " + (text.Length > 300 ? text[..300] + "…" : text);
        }
        catch (JsonException) { return ""; }
    }

    /// <summary>Joins tokens and costs, which come from two requests, per day, key and model.</summary>
    protected sealed class Collector
    {
        private readonly Dictionary<(DateOnly Day, string Key, string Model), (TokenUsage Tokens, double? Cost, string Currency)> _rows = new();

        public IEnumerable<string> Keys => _rows.Keys.Select(k => k.Key).Where(k => k.Length > 0).Distinct();

        public void Add(DateOnly day, string? key, string? model, TokenUsage tokens)
        {
            _rows.TryGetValue((day, key ?? "", model ?? ""), out var row);
            _rows[(day, key ?? "", model ?? "")] = (row.Tokens + tokens, row.Cost, row.Currency ?? "");
        }

        public void Add(DateOnly day, string? key, string? model, double cost, string currency)
        {
            _rows.TryGetValue((day, key ?? "", model ?? ""), out var row);
            _rows[(day, key ?? "", model ?? "")] = (row.Tokens, (row.Cost ?? 0) + cost, currency.ToUpperInvariant());
        }

        public IReadOnlyList<UsageRow> Rows()
            => _rows.Where(r => r.Value.Tokens != default || r.Value.Cost is not (null or 0))
                .Select(r => new UsageRow(r.Key.Day, r.Key.Key, r.Key.Model, r.Value.Tokens, r.Value.Cost, r.Value.Currency, r.Key.Key))
                .OrderBy(r => r.Day).ToList();
    }

    protected static DateOnly UtcDay(DateTimeOffset time) => DateOnly.FromDateTime(time.UtcDateTime);

    protected static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    protected static long Count(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0;

    private static bool IsTrue(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>Amounts are sent as a number or as a decimal text.</summary>
    protected static double Amount(JsonElement element, string name)
    {
        var value = element.GetProperty(name);
        return value.ValueKind == JsonValueKind.String ? double.Parse(value.GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture) : value.GetDouble();
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>Usage and Cost Analytics API (beta). Its predecessor cannot split the costs by API key.</summary>
public sealed class AnthropicUsageClient : ProviderUsageClient
{
    internal AnthropicUsageClient(string key, HttpMessageHandler? handler) : base("https://api.anthropic.com/v1/organizations/", handler)
    {
        Headers.Add("x-api-key", key);
        Headers.Add("anthropic-version", "2026-10-21");
        Headers.Add("anthropic-beta", "analytics-usage-cost-2026-08-24");
    }

    /// <summary>The API has no figures before 2026 and none older than 365 days.</summary>
    public override DateOnly Oldest(DateOnly today) => base.Oldest(today) is var day && day > new DateOnly(2026, 1, 1) ? day : new DateOnly(2026, 1, 1);

    protected override async Task<ProviderUsage> FetchAsync(DateOnly first, DateOnly end, DateTimeOffset now, CancellationToken ct)
    {
        var today = UtcDay(now);
        try { return await ReadRangeAsync(first, end, now, ct).ConfigureAwait(false); }
        // The documentation does not say whether an end in the future is allowed.
        catch (ProviderUsageException ex) when (ex.Status == 400 && end > today && first < today) { return await ReadRangeAsync(first, today, now, ct).ConfigureAwait(false); }
    }

    private async Task<ProviderUsage> ReadRangeAsync(DateOnly first, DateOnly end, DateTimeOffset now, CancellationToken ct)
    {
        var collector = new Collector();
        var range = $"?starting_at={first:yyyy-MM-dd}T00:00:00Z&ending_at={end:yyyy-MM-dd}T00:00:00Z"
                    + "&time_bucket_width=1d&group_by%5B%5D=api_key_id&group_by%5B%5D=model&order_by=time&limit=1000";
        var start = await PagesAsync("analytics/usage" + range, row =>
        {
            var usage = row.GetProperty("usage");
            var written = usage.TryGetProperty("cache_creation", out var c) ? Count(c, "ephemeral_1h_input_tokens") + Count(c, "ephemeral_5m_input_tokens") : 0;
            var group = row.GetProperty("group");
            collector.Add(Day(row), Text(group, "api_key_id"), Text(group, "model"),
                new TokenUsage(Count(usage, "uncached_input_tokens") + written, Count(usage, "output_tokens"), Count(usage, "cache_read_input_tokens")));
        }, ct).ConfigureAwait(false);
        await PagesAsync("analytics/cost" + range, row =>
        {
            var cost = row.GetProperty("cost");
            var group = row.GetProperty("group");
            collector.Add(Day(row), Text(group, "api_key_id"), Text(group, "model"), Amount(cost, "amount") / 100, Text(cost, "currency") ?? "USD"); // sent in cents
        }, ct).ConfigureAwait(false);

        if (collector.Keys.Any(k => !KeyNames.ContainsKey(k)))
        {
            try { await ListAsync("api_keys?limit=1000", "after_id", k => KeyNames[Text(k, "id") ?? ""] = Text(k, "name") ?? "", ct).ConfigureAwait(false); }
            catch (ProviderUsageException) { /* the figures are worth showing without names */ }
            foreach (var key in collector.Keys) KeyNames.TryAdd(key, key);
        }
        DateTimeOffset? until = start.TryGetProperty("data_refreshed_at", out var at) && at.ValueKind == JsonValueKind.String ? at.GetDateTimeOffset() : null;
        return new ProviderUsage(collector.Rows(), now, until);
    }

    private static DateOnly Day(JsonElement row) => UtcDay(row.GetProperty("starting_at").GetDateTimeOffset());
}

/// <summary>Usage API and Costs API of an OpenAI organization.</summary>
public sealed class OpenAiUsageClient : ProviderUsageClient
{
    private readonly Dictionary<string, string> _projects = new(StringComparer.Ordinal);
    /// <summary>False after the provider refused to split the costs of this organization by API key.</summary>
    private bool _costsPerKey = true;

    internal OpenAiUsageClient(string key, HttpMessageHandler? handler) : base("https://api.openai.com/v1/organization/", handler)
        => Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

    protected override async Task<ProviderUsage> FetchAsync(DateOnly first, DateOnly end, DateTimeOffset now, CancellationToken ct)
    {
        var collector = new Collector();
        var projectOfKey = new Dictionary<string, string>(StringComparer.Ordinal);
        static long Start(DateOnly day) => new DateTimeOffset(day, TimeOnly.MinValue, TimeSpan.Zero).ToUnixTimeSeconds();
        // Without an end the range reaches until now.
        var range = $"?start_time={Start(first)}" + (end > UtcDay(now) ? "" : $"&end_time={Start(end)}") + "&bucket_width=1d&limit=31&group_by=project_id";
        var keysOfModel = new Dictionary<(DateOnly Day, string Project, string Model), HashSet<string>>();

        string Key(JsonElement result)
        {
            var key = Text(result, "api_key_id") ?? "";
            if (key.Length > 0 && Text(result, "project_id") is string project) projectOfKey[key] = project;
            return key;
        }
        await PagesAsync("usage/completions" + range + "&group_by=api_key_id&group_by=model", bucket =>
        {
            foreach (var result in bucket.GetProperty("results").EnumerateArray())
            {
                var cached = Count(result, "input_cached_tokens"); // part of the input here
                var use = (Day(bucket), Text(result, "project_id") ?? "", Text(result, "model") ?? "");
                if (!keysOfModel.TryGetValue(use, out var keys)) keysOfModel[use] = keys = new(StringComparer.Ordinal);
                keys.Add(Key(result));
                collector.Add(Day(bucket), Key(result), Text(result, "model"),
                    new TokenUsage(Math.Max(0, Count(result, "input_tokens") - cached), Count(result, "output_tokens"), cached));
            }
        }, ct).ConfigureAwait(false);
        if (_costsPerKey)
        {
            try { await ReadCostsAsync("&group_by=api_key_id").ConfigureAwait(false); }
            // Not every organization gets its costs per key.
            catch (ProviderUsageException ex) when (ex.Status == 400 && ex.Message.Contains("api_key_id", StringComparison.Ordinal)) { _costsPerKey = false; }
        }
        if (!_costsPerKey) await ReadCostsAsync("").ConfigureAwait(false);

        // A cost belongs to a key for certain when only that key used the model in the project on that day.
        string CostKey(DateOnly day, JsonElement result, string? model)
        {
            if (_costsPerKey || Text(result, "project_id") is not { Length: > 0 } project) return Key(result);
            return keysOfModel.TryGetValue((day, project, model ?? ""), out var keys) && keys.Count == 1 ? keys.First() : project;
        }
        Task ReadCostsAsync(string perKey) => PagesAsync("costs" + range + perKey + "&group_by=line_item", bucket =>
        {
            foreach (var result in bucket.GetProperty("results").EnumerateArray())
            {
                if (!result.TryGetProperty("amount", out var amount) || amount.ValueKind != JsonValueKind.Object) continue;
                // Without a model it is a service such as storage; its name says more than "other".
                var model = Text(result, "model") ?? Text(result, "line_item")?.Split(", ")[0];
                collector.Add(Day(bucket), CostKey(Day(bucket), result, model), model, Amount(amount, "value"), Text(amount, "currency") ?? "USD");
            }
        }, ct);

        async Task ReadProjectsAsync(string project)
        {
            if (!_projects.ContainsKey(project))
                await ListAsync("projects?limit=100&include_archived=true", "after", p => _projects[Text(p, "id") ?? ""] = Text(p, "name") ?? "", ct).ConfigureAwait(false);
        }
        foreach (var project in collector.Keys.Where(k => k.StartsWith("proj_", StringComparison.Ordinal)).ToList())
        {
            try { await ReadProjectsAsync(project).ConfigureAwait(false); }
            catch (ProviderUsageException) { /* as below */ }
            KeyNames[project] = UsageTable.ProjectPrefix + (_projects.GetValueOrDefault(project) is { Length: > 0 } name ? name : project);
        }
        foreach (var project in collector.Keys.Where(k => !KeyNames.ContainsKey(k)).Select(k => projectOfKey.GetValueOrDefault(k)).OfType<string>().Distinct().ToList())
        {
            try
            {
                await ReadProjectsAsync(project).ConfigureAwait(false);
                var suffix = _projects.GetValueOrDefault(project) is { Length: > 0 } name ? $" · {name}" : "";
                await ListAsync($"projects/{Uri.EscapeDataString(project)}/api_keys?limit=100", "after",
                    k => { if (Text(k, "id") is string id) KeyNames[id] = (Text(k, "name") is { Length: > 0 } n ? n : id) + suffix; }, ct).ConfigureAwait(false);
            }
            catch (ProviderUsageException) { /* e.g. an archived project; the figures are worth showing without names */ }
        }
        foreach (var key in collector.Keys) KeyNames.TryAdd(key, key);
        return new ProviderUsage(collector.Rows(), now, null);
    }

    private static DateOnly Day(JsonElement bucket) => UtcDay(DateTimeOffset.FromUnixTimeSeconds(bucket.GetProperty("start_time").GetInt64()));
}
