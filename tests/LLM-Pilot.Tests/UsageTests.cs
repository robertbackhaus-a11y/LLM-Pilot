using System.IO;
using System.Net;
using System.Net.Http;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;
using LLM_Pilot.Core.Usage;
using Xunit;

namespace LLM_Pilot.Tests;

public sealed class UsageTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 20, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly First = new(2027, 1, 1);
    private readonly string _root = Directory.CreateTempSubdirectory("llm-pilot-usage").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Answers by the start of path and query and keeps what was asked.</summary>
    private sealed class Server(params (string Start, string Body)[] answers) : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Requests = new();
        public HttpStatusCode Status = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            // The most specific answer first: a following page is the same address with more behind it.
            var asked = request.RequestUri!.PathAndQuery;
            var body = answers.Where(a => a.Start.Split('*') is var parts && asked.StartsWith(parts[0]) && (parts.Length == 1 || asked.EndsWith(parts[1])))
                .OrderByDescending(a => a.Start.Length).Select(a => a.Body).FirstOrDefault();
            return Task.FromResult(new HttpResponseMessage(body is null ? HttpStatusCode.NotFound : Status) { Content = new StringContent(body ?? "{}") });
        }
    }

    private static string Row(string key, string model, string kind, string values, string day = "2027-01-19") =>
        $$$"""{"starting_at":"{{{day}}}T00:00:00Z","group":{"api_key_id":{{{key}}},"model":{{{model}}}},"{{{kind}}}":{{{values}}}}""";

    private static Server Anthropic() => new(
        ("/v1/organizations/analytics/usage", $$"""
            {"data":[{{Row("\"apikey_1111\"", "\"claude-a\"", "usage", """{"uncached_input_tokens":100,"cache_creation":{"ephemeral_1h_input_tokens":5,"ephemeral_5m_input_tokens":20},"cache_read_input_tokens":900,"output_tokens":30}""")}}],
             "has_more":true,"next_page":"p/2","data_refreshed_at":"2027-01-20T08:00:00Z"}
            """),
        ("/v1/organizations/analytics/usage*&page=p%2F2", $$"""
            {"data":[{{Row("\"apikey_2222\"", "\"claude-a\"", "usage", """{"uncached_input_tokens":7,"cache_creation":null,"cache_read_input_tokens":0,"output_tokens":3}""")}},
                     {{Row("null", "\"claude-a\"", "usage", """{"uncached_input_tokens":1,"output_tokens":1}""")}}],"has_more":false,"next_page":null}
            """),
        ("/v1/organizations/analytics/cost", $$"""
            {"data":[{{Row("\"apikey_1111\"", "\"claude-a\"", "cost", """{"currency":"USD","amount":"1234.500000"}""")}},
                     {{Row("\"apikey_1111\"", "null", "cost", """{"currency":"USD","amount":"50.000000"}""")}}],"has_more":false,"next_page":null}
            """),
        ("/v1/organizations/api_keys", """{"data":[{"id":"apikey_1111","name":"Editor"},{"id":"apikey_2222","name":"Editor"}],"has_more":false,"last_id":"apikey_2222"}"""));

    [Fact]
    public async Task Anthropic_usage_and_costs_are_joined_per_key_and_model()
    {
        var server = Anthropic();
        using var client = ProviderUsageClient.Create(UsageProvider.Anthropic, " sk-ant-admin-x ", server);
        var usage = await client.ReadAsync(First, Now);

        var day = new DateOnly(2027, 1, 19);
        Assert.Equal(new[]
        {
            new UsageRow(day, "Editor (…1111)", "claude-a", new TokenUsage(125, 30, 900), 12.345, "USD", "apikey_1111"), // cents; the same name twice
            new UsageRow(day, "Editor (…2222)", "claude-a", new TokenUsage(7, 3), Key: "apikey_2222"),
            new UsageRow(day, "", "claude-a", new TokenUsage(1, 1)),
            new UsageRow(day, "Editor (…1111)", "", default, 0.5, "USD", "apikey_1111"), // e.g. a web search
        }, usage.Rows);
        Assert.Equal(new DateTimeOffset(2027, 1, 20, 8, 0, 0, TimeSpan.Zero), usage.DataUntil);
        Assert.All(server.Requests, r =>
        {
            Assert.Equal(HttpMethod.Get, r.Method);
            Assert.Equal("api.anthropic.com", r.RequestUri!.Host);
            Assert.Equal("sk-ant-admin-x", Assert.Single(r.Headers.GetValues("x-api-key")));
        });
        Assert.Contains("starting_at=2027-01-01T00:00:00Z&ending_at=2027-01-21T00:00:00Z", server.Requests[0].RequestUri!.Query);

        var asked = server.Requests.Count;
        await client.ReadAsync(First, Now);
        Assert.Equal(asked + 3, server.Requests.Count); // the names are known by now
    }

    [Fact]
    public async Task OpenAi_usage_and_costs_are_joined_per_key_and_model()
    {
        const string bucket = "{\"data\":[{\"start_time\":1800316800,\"results\":[";
        var server = new Server(
            ("/v1/organization/usage/completions", bucket + """
                {"input_tokens":1000,"input_cached_tokens":400,"output_tokens":50,"project_id":"proj_1","api_key_id":"key_1","model":"gpt-a"}]}],"has_more":false,"next_page":null}
                """),
            ("/v1/organization/costs", bucket + """
                {"amount":{"value":0.25,"currency":"usd"},"line_item":"gpt-a, input_tokens","model":"gpt-a","project_id":"proj_1","api_key_id":"key_1"},
                {"amount":{"value":"0.5","currency":"usd"},"line_item":"gpt-a, output_tokens","model":null,"project_id":"proj_1","api_key_id":"key_1"},
                {"amount":{"value":0,"currency":"usd"},"line_item":"storage","project_id":"proj_2","api_key_id":null}]}],"has_more":false,"next_page":null}
                """),
            ("/v1/organization/projects?", """{"data":[{"id":"proj_1","name":"Home"}],"has_more":false,"last_id":"proj_1"}"""),
            ("/v1/organization/projects/proj_1/api_keys", """{"data":[{"id":"key_1","name":"Script"}],"has_more":false,"last_id":"key_1"}"""));
        using var client = ProviderUsageClient.Create(UsageProvider.OpenAi, "sk-admin-x", server);
        var row = Assert.Single((await client.ReadAsync(First, Now)).Rows);
        Assert.Equal(new UsageRow(new DateOnly(2027, 1, 19), "Script · Home", "gpt-a", new TokenUsage(600, 50, 400), 0.75, "USD", "key_1"), row);
        Assert.All(server.Requests, r => Assert.Equal("Bearer sk-admin-x", r.Headers.Authorization!.ToString()));
        Assert.Contains("start_time=1798761600&", server.Requests[0].RequestUri!.Query);
    }

    /// <summary>Refuses costs per key the way OpenAI does for some organizations.</summary>
    private sealed class NoCostsPerKey(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Refused;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (!request.RequestUri!.PathAndQuery.Contains("/costs?") || !request.RequestUri.Query.Contains("api_key_id")) return base.SendAsync(request, ct);
            Refused++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                { Content = new StringContent("""{"error":{"message":"group_by=api_key_id is unavailable for this organization."}}""") });
        }
    }

    [Fact]
    public async Task OpenAi_costs_per_project_go_to_a_key_only_when_that_is_certain()
    {
        const string bucket = "{\"data\":[{\"start_time\":1800316800,\"results\":[";
        static string Use(string key, string model) => $$"""{"input_tokens":10,"output_tokens":1,"project_id":"proj_1","api_key_id":"{{key}}","model":"{{model}}"}""";
        static string Cost(string item, string value) => $$"""{"amount":{"value":{{value}},"currency":"usd"},"line_item":"{{item}}","project_id":"proj_1","api_key_id":null}""";
        var refusing = new NoCostsPerKey(new Server(
            ("/v1/organization/usage/completions", bucket + Use("key_1", "gpt-a") + "," + Use("key_1", "gpt-b") + "," + Use("key_2", "gpt-b") + "]}],\"has_more\":false}"),
            ("/v1/organization/costs", bucket + Cost("gpt-a, input", "1") + "," + Cost("gpt-b, input", "2") + "," + Cost("storage", "4") + "]}],\"has_more\":false}"),
            ("/v1/organization/projects?", """{"data":[{"id":"proj_1","name":"Home"}],"has_more":false}"""),
            ("/v1/organization/projects/proj_1/api_keys", """{"data":[{"id":"key_1","name":"One"},{"id":"key_2","name":"Two"}],"has_more":false}""")));
        using var client = ProviderUsageClient.Create(UsageProvider.OpenAi, "sk-admin-x", refusing);
        var rows = (await client.ReadAsync(First, Now)).Rows;
        Assert.Equal(new[] { ("One · Home", "gpt-a", 11L, 1.0), ("One · Home", "gpt-b", 11L, 0.0), ("Two · Home", "gpt-b", 11L, 0.0), ("project:Home", "gpt-b", 0L, 2.0), ("project:Home", "storage", 0L, 4.0) },
            rows.Select(r => (r.Program, r.Model, r.Tokens.Total, r.Cost ?? 0)).OrderBy(r => r.Program, StringComparer.Ordinal).ThenBy(r => r.Model));
        await client.ReadAsync(First, Now);
        Assert.Equal(1, refusing.Refused);
    }

    [Theory]
    [InlineData(401, "admin key rejected")]
    [InlineData(403, "the key may not read the usage; an admin key is needed")]
    [InlineData(500, "HTTP 500 (analytics/usage)")]
    public async Task A_refused_request_is_named(int status, string expected)
    {
        var server = Anthropic();
        server.Status = (HttpStatusCode)status;
        using var client = ProviderUsageClient.Create(UsageProvider.Anthropic, "k", server);
        Assert.Equal(expected, (await Assert.ThrowsAsync<ProviderUsageException>(() => client.ReadAsync(First, Now))).Message);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task The_reason_of_a_refused_request_is_shown_without_the_key()
    {
        var server = new Server(("/v1/organization/usage/completions", """{"error":{"message":"Invalid\n value for sk-admin-x: 'limit'","type":"invalid_request_error"}}""")) { Status = HttpStatusCode.BadRequest };
        using var client = ProviderUsageClient.Create(UsageProvider.OpenAi, "sk-admin-x", server);
        var ex = await Assert.ThrowsAsync<ProviderUsageException>(() => client.ReadAsync(First, Now));
        Assert.Equal("HTTP 400 (usage/completions): Invalid value for …: 'limit'", ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\nb")]
    [InlineData("schlüssel")]
    public void A_key_that_is_no_header_value_never_reaches_a_message(string key)
        => Assert.Equal("the admin key is not valid", Assert.Throws<ProviderUsageException>(() => ProviderUsageClient.Create(UsageProvider.OpenAi, key)).Message);

    [Fact]
    public async Task The_monitor_keeps_the_figures_and_asks_rarely()
    {
        var path = Path.Combine(_root, "usage.json");
        var server = Anthropic();
        using (var monitor = new ProviderUsageMonitor(UsageProvider.Anthropic, ProviderUsageClient.Create(UsageProvider.Anthropic, "secret-key", server), path))
        {
            await monitor.RefreshAsync(Now);
            await monitor.RefreshAsync(Now.AddMinutes(10));
            Assert.Equal(4, monitor.Latest!.Rows.Count);
            server.Status = HttpStatusCode.Unauthorized;
            await monitor.RefreshAsync(Now.AddMinutes(20));
            Assert.Equal("admin key rejected", monitor.Error);
            Assert.Equal(4, monitor.Latest!.Rows.Count); // the last figures stay
        }
        Assert.DoesNotContain("secret-key", File.ReadAllText(path));

        var silent = new Server();
        using var restarted = new ProviderUsageMonitor(UsageProvider.Anthropic, ProviderUsageClient.Create(UsageProvider.Anthropic, "k", silent), path);
        await restarted.RefreshAsync(Now.AddMinutes(5));
        Assert.Equal(4, restarted.Latest!.Rows.Count);
        Assert.Empty(silent.Requests);
    }

    [Fact]
    public void A_table_lists_groups_with_their_details()
    {
        var day = new DateOnly(2027, 1, 19);
        var rows = new[]
        {
            new UsageRow(day, "A", "x", new TokenUsage(10, 1), 1, "USD"),
            new UsageRow(day.AddDays(1), "A", "y", new TokenUsage(20, 2), 2, "USD"),
            new UsageRow(day, "B", "x", new TokenUsage(900, 90)),
        };
        static string Text(IEnumerable<UsageLine> lines) => string.Join(" ", lines.Select(l => (l.Parent is null ? "" : "-") + l.Name + "=" + l.Tokens.Total));
        Assert.Equal("A=33 -y=22 -x=11 B=990 -x=990", Text(UsageTable.Build(rows, UsageGrouping.Program))); // costs before tokens
        Assert.Equal("y=22 -A=22 x=1001 -A=11 -B=990", Text(UsageTable.Build(rows, UsageGrouping.Model)));
        Assert.Equal("2027-01-20=22 -A=22 2027-01-19=1001 -A=11 -B=990", Text(UsageTable.Build(rows, UsageGrouping.Day)));
        Assert.Equal(3, UsageTable.Costs(rows)["USD"]);
        Assert.Empty(UsageTable.Costs(rows[2..]));
    }

    /// <summary>Has one row on the first day of every request and can refuse requests for older days.</summary>
    private sealed class Months : HttpMessageHandler
    {
        public readonly List<(DateOnly First, DateOnly End)> Asked = new();
        public DateOnly RefuseBefore;
        public string Name = "Editor";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!;
            var (status, body) = (HttpStatusCode.OK, """{"data":[],"has_more":false}""");
            if (url.AbsolutePath.EndsWith("/api_keys")) body = $$"""{"data":[{"id":"apikey_1111","name":"{{Name}}"}],"has_more":false}""";
            else if (url.AbsolutePath.EndsWith("/usage"))
            {
                DateOnly Day(string name) => DateOnly.Parse(url.Query.Split(name + "=")[1][..10]);
                var first = Day("starting_at");
                if (first < RefuseBefore) status = HttpStatusCode.TooManyRequests;
                else Asked.Add((first, Day("ending_at")));
                body = $$"""{"data":[{{Row("\"apikey_1111\"", "\"claude-a\"", "usage", """{"uncached_input_tokens":1}""", $"{first:yyyy-MM-dd}")}}],"has_more":false}""";
            }
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Older_months_are_read_once_and_kept()
    {
        var path = Path.Combine(_root, "months.json");
        ProviderUsageMonitor Monitor(Months server) => new(UsageProvider.Anthropic, ProviderUsageClient.Create(UsageProvider.Anthropic, "k", server), path);
        var server = new Months { RefuseBefore = new DateOnly(2026, 9, 1) };
        using (var monitor = Monitor(server))
        {
            await monitor.RefreshAsync(Now);
            Assert.Null(monitor.Error); // the current figures are there
            Assert.False(monitor.HistoryComplete(Now));
            server.RefuseBefore = default;
            await monitor.RefreshAsync(Now.AddMinutes(20));
            Assert.True(monitor.HistoryComplete(Now));
            Assert.Equal(new DateOnly(2026, 1, 21), monitor.Latest!.Since);
            // Without a gap, without an overlap and never too long.
            var asked = server.Asked.Where(a => a.First != First).OrderBy(a => a.First).ToList();
            Assert.All(server.Asked, a => Assert.InRange(a.End.DayNumber - a.First.DayNumber, 1, 31));
            Assert.Equal(asked.Skip(1).Select(a => a.First), asked.SkipLast(1).Select(a => a.End));
        }
        server = new Months { Name = "Renamed" };
        using var later = Monitor(server);
        var months = Now.AddDays(70);
        await later.RefreshAsync(months);
        Assert.Equal(new DateOnly(2027, 1, 18), server.Asked.Min(a => a.First)); // from the last known day on
        Assert.Equal(new DateOnly(2026, 1, 21), later.Latest!.Since);
        Assert.Equal(new DateOnly(2026, 1, 21), later.Latest!.Rows[0].Day); // the provider no longer has it
        Assert.All(later.Latest.Rows, r => Assert.Equal("Renamed", r.Program));
    }

    [Fact]
    public async Task Exchange_rates_are_read_rarely_and_kept()
    {
        const string xml = """<?xml version="1.0"?><gesmes:Envelope xmlns:gesmes="http://www.gesmes.org/xml/2002-08-01" xmlns="http://www.ecb.int/vocabulary/2002-08-01/eurofxref"><Cube><Cube time='2026-12-31'><Cube currency='USD' rate='1.25'/><Cube currency='GBP' rate='0.5'/></Cube></Cube></gesmes:Envelope>""";
        var path = Path.Combine(_root, "rates.json");
        var server = new Server(("/stats/eurofxref/eurofxref-daily.xml", xml));
        var monitor = new ExchangeRateMonitor(path, server);
        await monitor.RefreshAsync(Now);
        await monitor.RefreshAsync(Now.AddHours(2));
        Assert.Single(server.Requests);
        var rates = new ExchangeRateMonitor(path, server).Latest!;
        Assert.Equal(new DateOnly(2026, 12, 31), rates.Day);
        Assert.Equal(1.25, rates.Rate("USD", "EUR"));
        Assert.Equal(2.5, rates.Rate("USD", "GBP"));
        Assert.Null(rates.Rate("USD", "XXX"));
        Assert.Null(ExchangeRates.Parse("<html>", Now));
        Assert.Null(ExchangeRates.Parse("<a/>", Now));
    }

    [Fact]
    public void The_credit_shrinks_by_the_costs_since_it_was_entered()
    {
        static UsageRow Cost(int day, double cost, string currency = "USD") => new(new DateOnly(2027, 1, day), "A", "x", default, cost, currency);
        var balance = ApiBalance.Set(50, Now, new[] { Cost(19, 9), Cost(20, 2) });
        Assert.Equal(50, balance.Remaining(new[] { Cost(19, 9), Cost(20, 2) }));
        Assert.Equal(45.5, balance.Remaining(new[] { Cost(19, 9), Cost(20, 3), Cost(21, 3.5), Cost(21, 8, "EUR") }));
        Assert.Equal(50, balance.Remaining(Array.Empty<UsageRow>()));
    }

    [Fact]
    public void Months_are_ranges_and_groups()
    {
        var today = new DateOnly(2027, 1, 1);
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), (UsageTable.First(UsageRange.LastMonth, today), UsageTable.Last(UsageRange.LastMonth, today)));
        Assert.Equal((today, today), (UsageTable.First(UsageRange.Month, today), UsageTable.Last(UsageRange.Month, today)));
        var rows = new[] { -40, -2, -1, 0 }.Select(d => new UsageRow(today.AddDays(d), "A", "x", new TokenUsage(1, 0)));
        Assert.Equal(new[] { ("2027-01", 1L), ("2026-12", 2L), ("2026-11", 1L) },
            UsageTable.Build(rows, UsageGrouping.Month).Where(l => l.Parent is null).Select(l => (l.Name, l.Tokens.Total)));
    }

    [Theory]
    [InlineData("2027-01-03", "2026-12-28")]
    [InlineData("2027-01-31", "2027-01-01")]
    public void The_window_covers_every_range_within_31_days(string today, string first)
        => Assert.Equal(DateOnly.Parse(first), UsageTable.Earliest(DateOnly.Parse(today)));

    [Fact]
    public void A_runner_is_named_by_the_manifest_of_its_file()
    {
        void Manifest(string path, string digest)
        {
            var file = Path.Combine(_root, "manifests", path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, $$"""{"layers":[{"mediaType":"application/vnd.ollama.image.license","digest":"sha256:cc"},{"mediaType":"application/vnd.ollama.image.model","digest":"sha256:{{digest}}"}]}""");
        }
        Manifest("registry.ollama.ai/library/qwen3/8b", "aa");
        Manifest("registry.ollama.ai/library/qwen3/latest", "aa");
        Manifest("registry.ollama.ai/someone/tool/v1", "bb");
        Manifest("hf.co/org/model/Q4", "dd");
        string Blob(string digest) => Path.Combine(_root, "blobs", "sha256-" + digest);
        var names = new OllamaModelNames();
        Assert.Equal("qwen3:latest", names.Find(Blob("aa"), new[] { "qwen3:latest" }));
        Assert.Equal("qwen3:8b", names.Find(Blob("aa"), Array.Empty<string>()));
        Assert.Equal("someone/tool:v1", names.Find(Blob("bb"), Array.Empty<string>()));
        Assert.Equal("hf.co/org/model:Q4", names.Find(Blob("dd"), Array.Empty<string>()));
        Assert.Null(names.Find(Blob("cc"), Array.Empty<string>())); // only a licence
        Assert.Null(names.Find(@"C:\models\example.gguf", Array.Empty<string>()));
        Assert.Null(names.Find(null, Array.Empty<string>()));
    }

    [Fact]
    public void Tokens_are_split_by_runner()
    {
        var tracker = new RunnerActivityTracker();
        IReadOnlyList<RunnerSlot> Slot(long prompt, long generated) => new[] { new RunnerSlot(0, true, 1, prompt, generated) };
        tracker.Observe(new[] { (1, Slot(100, 0)), (2, Slot(50, 5)) }, Now);
        var activity = tracker.Observe(new[] { (1, Slot(100, 40)), (2, Slot(50, 5)) }, Now.AddSeconds(2));
        Assert.Equal(new[] { (1, 0L, 40L) }, activity.NewTokensByRunner);
    }
}
