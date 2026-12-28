using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using LLM_Pilot.Core.Backends;
using LLM_Pilot.Core.Basalt;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>Basalt as a backend. The answers are those of a real Basalt 0.11.0 server, shortened.</summary>
public sealed class BasaltTests : IDisposable
{
    private const string Loaded = """{"object":"list","data":[{"id":"qwen4","object":"model","status":{"value":"loaded"},"asleep":false,"meta":{"n_ctx":65536},"basalt":{"gpus":1,"gpu_ids":[0],"kv":"int8"},"context_length":65536}]}""";
    private const string Health = """{"status":"ok","max_context":65536,"model":"qwen4","loaded":true,"loading":false,"service":"basalt","percent":null}""";
    private const string Metrics = """{"hardware":{"gpus":[{"index":0,"mem_used":27204657152,"vram_parts":{"experts":18123587584,"kv":54525952,"other":9026543616}}]}}""";
    private const string Timings = """{"cache_n":29,"prompt_n":4,"prompt_ms":8.0,"predicted_n":116,"predicted_ms":342.4,"predicted_per_second":338.8}""";

    private readonly HttpListener _listener = new();
    private readonly string _endpoint;
    private readonly List<(string Path, string Body)> _requests = new();
    private readonly Dictionary<string, (int Status, string Body)> _answers = new()
    {
        ["/health"] = (200, Health),
        ["/v1/models"] = (200, Loaded),
        ["/v1/status"] = (200, """{"service":"basalt","engine":"0.11.0"}"""),
        ["/metrics"] = (200, Metrics),
        ["/v1/load"] = (200, """{"status":"loaded"}"""),
        ["/v1/unload"] = (200, """{"status":"unloaded"}"""),
    };

    public BasaltTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _endpoint = $"http://127.0.0.1:{port}";
        _listener.Prefixes.Add(_endpoint + "/");
        _listener.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); } catch { return; }
                var path = context.Request.Url!.AbsolutePath;
                var body = await new StreamReader(context.Request.InputStream).ReadToEndAsync();
                lock (_requests) _requests.Add((path, body));
                var (status, text) = _answers.GetValueOrDefault(path, (404, """{"error":{"message":"not found"}}"""));
                context.Response.StatusCode = status;
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text));
                context.Response.Close();
            }
        });
    }

    public void Dispose() => _listener.Close();

    private BasaltClient Client() => new(_endpoint, TimeSpan.FromSeconds(10));

    [Fact]
    public async Task A_loaded_model_is_reported_with_version_context_and_memory()
    {
        using var client = Client();
        var status = await client.ProbeAsync();
        await client.ProbeAsync();

        Assert.Equal(OllamaState.Online, status.State);
        Assert.Equal("0.11.0", status.Version);
        Assert.Equal("qwen4", Assert.Single(status.Installed).Name);
        var model = Assert.Single(status.Loaded);
        Assert.Equal(65536, model.ContextLength);
        Assert.Equal(18123587584 + 54525952, model.SizeVram);
        Assert.Null(model.CpuShare);
        lock (_requests)
        {
            Assert.Single(_requests, r => r.Path == "/metrics");
            Assert.DoesNotContain(_requests, r => r.Path.Contains("chat")); // a chat request would load the model again
        }
    }

    [Theory]
    [InlineData("\"unloaded\"", "false")]
    [InlineData("\"loading\"", "false")]
    [InlineData("\"loaded\"", "true")] // asleep: the VRAM is free
    public async Task A_model_without_vram_is_not_loaded(string value, string asleep)
    {
        _answers["/v1/models"] = (200, Loaded.Replace("\"loaded\"", value).Replace("\"asleep\":false", "\"asleep\":" + asleep));
        using var client = Client();
        var status = await client.ProbeAsync();
        Assert.Equal(OllamaState.Online, status.State);
        Assert.Single(status.Installed);
        Assert.Empty(status.Loaded);
    }

    [Fact]
    public async Task A_starting_server_is_online_although_it_answers_503()
    {
        _answers["/health"] = (503, """{"status":"starting","service":"basalt","api_key":false}""");
        _answers["/v1/models"] = (200, """{"object":"list","data":[{"id":"qwen4","status":{"value":"starting"},"meta":{"n_ctx":65536},"context_length":65536}]}""");
        using var client = Client();
        Assert.Equal(OllamaState.Online, (await client.ProbeAsync()).State);
    }

    [Fact]
    public async Task Another_program_on_the_port_is_no_basalt_server()
    {
        _answers["/health"] = (200, """{"status":"ok"}""");
        using var client = Client();
        var status = await client.ProbeAsync();
        Assert.Equal(OllamaState.Offline, status.State);
        Assert.Equal("No Basalt server answers at this address.", status.Error);
    }

    [Fact]
    public async Task A_streamed_answer_carries_speed_and_first_token()
    {
        _answers["/v1/chat/completions"] = (200, string.Join("\n\n",
            """data: {"choices":[{"index":0,"delta":{"role":"assistant","content":""},"finish_reason":null}]}""",
            ": keep-alive",
            """data: {"choices":[{"index":0,"delta":{"reasoning_content":"The"},"finish_reason":null}]}""",
            """data: {"choices":[{"index":0,"delta":{"content":"A"},"finish_reason":null}]}""",
            """data: {"choices":[{"index":0,"delta":{"content":"."},"finish_reason":null}]}""",
            """data: {"choices":[{"index":0,"delta":{},"finish_reason":"stop"}],"usage":null,"timings":TIMINGS}""".Replace("TIMINGS", Timings),
            """data: {"choices":[],"usage":{"prompt_tokens":33,"completion_tokens":116,"total_tokens":149}}""",
            "data: [DONE]", ""));
        using var client = Client();
        var result = await client.GenerateStreamAsync("qwen4", "p", 128, default, new BenchmarkParameters());

        Assert.True(result.Success, result.Error);
        Assert.Equal("A.", result.ResponseText);
        Assert.Equal(3, result.ChunkCount);
        Assert.NotNull(result.FirstTokenMs);
        Assert.Equal("stop", result.DoneReason);
        Assert.Equal(116, result.EvalCount);
        Assert.Equal(338.8, result.GenerationTokensPerSecond!.Value, 1);
        Assert.Equal(500, result.PromptTokensPerSecond!.Value, 1); // cached tokens do not count as speed
        Assert.Equal(29, result.PromptEvalCachedCount);
        lock (_requests)
        {
            var sent = _requests.Single(r => r.Path == "/v1/chat/completions").Body;
            Assert.Contains("\"temperature\":0", sent);
            Assert.Contains("\"seed\":1234", sent);
            Assert.Contains("\"max_tokens\":128", sent);
        }
    }

    [Fact]
    public async Task An_answer_that_breaks_off_is_an_error()
    {
        _answers["/v1/chat/completions"] = (200, """data: {"choices":[{"index":0,"delta":{"content":"A"},"finish_reason":null}]}""" + "\n\n");
        using var client = Client();
        Assert.False((await client.GenerateStreamAsync("qwen4", "p", 8)).Success);

        _answers["/v1/chat/completions"] = (200, """data: {"error":{"message":"out of memory"}}""" + "\n\ndata: [DONE]\n\n");
        Assert.Equal("out of memory", (await client.GenerateStreamAsync("qwen4", "p", 8)).Error);
    }

    [Fact]
    public async Task A_plain_answer_is_measured_through_the_tracker()
    {
        _answers["/v1/chat/completions"] = (200, """{"choices":[{"index":0,"message":{"role":"assistant","content":"Hi"},"finish_reason":"length"}],"timings":TIMINGS}""".Replace("TIMINGS", Timings));
        var tracker = new InferenceTracker { ClientFactory = (endpoint, timeout) => BackendFactory.CreateClient("basalt", endpoint, timeout) };
        var result = await tracker.RunAsync(_endpoint, "qwen4", "p", 8, TimeSpan.FromSeconds(10));
        Assert.Equal(InferenceOutcomeKind.LengthLimit, result.Outcome);
        Assert.Equal(338.8, result.GenerationTokensPerSecond!.Value, 1);
    }

    [Fact]
    public async Task Load_and_unload_name_the_model_and_report_a_busy_server()
    {
        using var backend = BackendFactory.Create("basalt", _endpoint, TimeSpan.FromSeconds(10));
        Assert.Equal(BackendKind.Basalt, backend.Kind);
        Assert.True((await backend.LoadModelAsync("qwen4", TimeSpan.Zero)).Success);
        var all = await backend.UnloadAllAsync();
        Assert.Equal(1, all.UnloadedCount);
        lock (_requests) Assert.Equal("""{"model":"qwen4"}""", _requests.Single(r => r.Path == "/v1/unload").Body);

        _answers["/v1/unload"] = (409, """{"error":{"message":"a request is running or queued"}}""");
        var busy = await backend.UnloadModelAsync("qwen4");
        Assert.False(busy.Success);
        Assert.Equal("a request is running or queued", busy.Message);
    }

    [Fact]
    public void Slots_of_basalt_give_activity_and_speed()
    {
        static string Slot(bool busy, int generated) => busy
            ? $$"""[{"id":0,"is_processing":true,"state":"decoding","generated":{{generated}},"prompt_tokens":33,"started":1798451010.9335089}]"""
            : """[{"id":0,"is_processing":false,"state":"idle","generated":0,"prompt_tokens":0,"started":null}]""";
        var tracker = new RunnerActivityTracker();
        var start = DateTimeOffset.UnixEpoch;
        RunnerActivity See(int second, string json) => tracker.Observe(new[] { (1, RunnerActivityTracker.Parse(json)!) }, start.AddSeconds(second));

        Assert.False(See(0, Slot(false, 0)).Busy);
        Assert.Equal(33, See(2, Slot(true, 100)).PromptTokens);
        var second = See(4, Slot(true, 700));
        Assert.Equal(300, second.TokensPerSecond);
        Assert.Equal(1, second.RequestsSeen);
        Assert.Equal(1, See(6, Slot(false, 0)).RequestsSeen);
    }

    // ---- start and stop -----------------------------------------------------------------

    private const string Local = "http://127.0.0.1:8080";
    // Path.Combine follows the system the tests run on.
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "Basalt");

    private sealed class FakeHost : IOllamaServerHost
    {
        public readonly Dictionary<int, OllamaProcessInfo> Processes = new();
        public readonly List<OllamaLaunch> Launches = new();
        public readonly List<int> Killed = new();
        public int? Listener;
        public bool Installed = true;

        public string? OllamaHostVariable => null;
        public int? FindListener(IPAddress address, int port) => Listener;
        public OllamaProcessInfo? GetProcess(int id) => Processes.GetValueOrDefault(id);
        public IReadOnlyList<int> FindProcesses(string name) => Array.Empty<int>();
        public string? FindExecutable(string fileName) => null;
        public bool FileExists(string path) => Installed && path.StartsWith(Folder);
        public void Start(OllamaLaunch launch) { Launches.Add(launch); Listener = 900; }
        public void KillTree(int id) { Killed.Add(id); Listener = null; }
        public Task<bool> IsRespondingAsync(string endpoint, CancellationToken ct) => throw new NotSupportedException();

        /// <summary>The process tree seen on a real installation, started from a terminal.</summary>
        public FakeHost Running()
        {
            Processes[1] = new(1, "powershell", null, 0);
            Processes[2] = new(2, "basalt", BasaltServerControl.ExecutableIn(Folder), 1);
            Processes[3] = new(3, "python", null, 2);
            Processes[4] = new(4, "python", null, 3);
            Processes[5] = new(5, "basalt", BasaltServerControl.ExecutableIn(Folder), 4);
            Listener = 4;
            return this;
        }
    }

    private static BasaltServerControl Control(FakeHost host) => new(host, (_, _) => Task.FromResult(host.Listener is not null))
    {
        StartTimeout = TimeSpan.FromMilliseconds(30), StopTimeout = TimeSpan.FromMilliseconds(30), PollInterval = TimeSpan.FromMilliseconds(5),
    };

    [Fact]
    public async Task Stop_ends_basalt_but_not_the_terminal_and_start_brings_it_back()
    {
        var host = new FakeHost().Running();
        var control = Control(host);
        Assert.Equal(OllamaServerOutcome.Stopped, (await control.StopAsync(Local)).Outcome);
        Assert.Equal(new[] { 2 }, host.Killed);

        Assert.Equal(OllamaServerOutcome.Started, (await control.StartAsync(Local, "")).Outcome);
        var launch = Assert.Single(host.Launches);
        Assert.Equal(BasaltServerControl.ExecutableIn(Folder), launch.FileName);
        Assert.Equal(Folder, launch.WorkingDirectory);
        Assert.Contains("--port 8080", launch.Arguments);
    }

    [Theory]
    [InlineData("python")] // some other Python web server on port 8080
    [InlineData("com.docker.backend")]
    public async Task Stop_never_ends_another_program(string name)
    {
        var host = new FakeHost { Listener = 7 };
        host.Processes[7] = new(7, name, null, 0);
        Assert.Equal(OllamaServerOutcome.PortOwnedByOther, (await Control(host).StopAsync(Local)).Outcome);
        Assert.Empty(host.Killed);
    }

    [Fact]
    public async Task Start_needs_a_folder_with_basalt()
    {
        Assert.Equal(OllamaServerOutcome.NotInstalled, (await Control(new FakeHost()).StartAsync(Local, "")).Outcome);
        Assert.Equal(OllamaServerOutcome.NotInstalled, (await Control(new FakeHost { Installed = false }).StartAsync(Local, Folder)).Outcome);
        Assert.Equal(OllamaServerOutcome.AlreadyRunning, (await Control(new FakeHost().Running()).StartAsync(Local, Folder)).Outcome);
        Assert.Equal(OllamaServerOutcome.NotLocal, (await Control(new FakeHost()).StartAsync("http://192.168.1.20:8080", Folder)).Outcome);
    }
}
