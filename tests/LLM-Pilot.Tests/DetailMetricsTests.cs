using System.IO;
using System.Net;
using System.Text;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;
using Xunit;
using Xunit.Abstractions;

namespace LLM_Pilot.Tests;

/// <summary>Speed calculation, runner activity, host metrics, long-term history and load test.</summary>
public class DetailMetricsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 5, 10, 0, 0, TimeSpan.Zero);
    private readonly ITestOutputHelper _log;
    public DetailMetricsTests(ITestOutputHelper log) => _log = log;

    private static string TempFile() => Path.Combine(Directory.CreateTempSubdirectory("llm-pilot-test").FullName, "file.json");

    // ---- tokens per second ----------------------------------------------------------

    private static readonly OllamaGenerateResult ColdAnswer = new()
    {
        Success = true, EvalCount = 100, EvalDurationNs = 2_000_000_000, LoadDurationNs = 7_000_000_000, TotalDurationNs = 10_000_000_000,
    };

    [Fact]
    public async Task Generation_speed_excludes_loading_everywhere()
    {
        Assert.Equal(50, InferenceResult.From("m", ColdAnswer).GenerationTokensPerSecond);

        var run = await new BenchmarkRunner { Request = (_, _, _, _) => Task.FromResult(ColdAnswer) }.RunAsync(new[] { "m" });
        Assert.Equal(50, run.Models[0].TokensPerSecond.Mean);
        Assert.Null(InferenceResult.From("m", ColdAnswer with { EvalDurationNs = null }).GenerationTokensPerSecond);
    }

    [Fact]
    public void Failed_requests_do_not_pull_the_average_speed_down()
    {
        var tracker = new InferenceTracker();
        tracker.RecordForTests(InferenceResult.From("m", ColdAnswer));
        tracker.RecordForTests(new InferenceResult { Model = "m", Success = false });
        Assert.Equal(50, tracker.Summary().genTokensPerSec);
        Assert.Equal(50, tracker.SummaryByBackend().Single().GenerationTokensPerSecond);
    }

    [Fact]
    public void Milliseconds_of_load_duration_count_as_warm()
    {
        Assert.Equal(InferencePhase.Warm, PerformanceStats.Classify(0.045));
        Assert.Equal(InferencePhase.Cold, PerformanceStats.Classify(7));
    }

    [Fact]
    public void Old_files_lose_their_wrong_speed_but_keep_everything_else()
    {
        var path = TempFile();
        File.WriteAllText(path, """{"Version":1,"Samples":[{"Model":"m","Timestamp":"2026-01-05T10:00:00+00:00","TotalSeconds":3,"LoadSeconds":0.04,"TokensPerSecond":7,"Phase":"Cold"}]}""");
        var sample = Assert.Single(InferenceSampleStore.Load(path).Samples);
        Assert.Null(sample.TokensPerSecond);
        Assert.Equal(3, sample.TotalSeconds);
        Assert.Equal(InferencePhase.Warm, sample.Phase);

        File.WriteAllText(path, """{"Version":1,"Runs":[{"Version":1,"Models":[{"Model":"m","Samples":[{"Model":"m","TotalSeconds":3,"TokensPerSecond":7}]}]}]}""");
        var document = BenchmarkStore.Load(path);
        Assert.Null(document.Runs[0].Models[0].Samples[0].TokensPerSecond);
        document.Runs[0].Models[0].Samples[0].TokensPerSecond = 9; // a new value survives the next load
        BenchmarkStore.Save(document, path);
        Assert.Equal(9, BenchmarkStore.Load(path).Runs[0].Models[0].Samples[0].TokensPerSecond);
    }

    [Fact]
    public async Task Benchmark_options_use_the_names_ollama_knows()
    {
        var port = Random.Shared.Next(20000, 40000);
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var server = Task.Run(async () =>
        {
            var context = await listener.GetContextAsync();
            var body = await new StreamReader(context.Request.InputStream).ReadToEndAsync();
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("{\"done\":true}\n"));
            context.Response.Close();
            return body;
        });
        using var client = new OllamaClient($"http://127.0.0.1:{port}", TimeSpan.FromSeconds(10));
        await client.GenerateStreamAsync("m", "p", 8, default, new BenchmarkParameters());
        var sent = await server;
        Assert.Contains("\"temperature\":0", sent);
        Assert.Contains("\"seed\":1234", sent);
    }

    [Fact]
    public void Cpu_share_is_the_part_outside_vram()
    {
        Assert.Equal(0.25, new OllamaLoadedModel { Size = 40, SizeVram = 30 }.CpuShare);
        Assert.Equal(0, new OllamaLoadedModel { Size = 40, SizeVram = 41 }.CpuShare);
        Assert.Null(new OllamaLoadedModel { Size = 40 }.CpuShare);
    }

    // ---- runner activity --------------------------------------------------------------

    private static string Slots(bool busy, int task, int decoded) =>
        $$"""[{"id":0,"n_ctx":65536,"is_processing":{{(busy ? "true" : "false")}},"id_task":{{task}},"n_prompt_tokens":900,"next_token":[{"n_decoded":{{decoded}}}]}]""";

    [Fact]
    public void Slot_answers_are_read_with_and_without_optional_fields()
    {
        Assert.Equal(new RunnerSlot(0, true, 5, 900, 12), Assert.Single(RunnerActivityTracker.Parse(Slots(true, 5, 12))!));
        Assert.Equal(new RunnerSlot(3, false, null, null, null),
            Assert.Single(RunnerActivityTracker.Parse("""[{"id":3,"is_processing":false}]""")!));
        Assert.Equal(7, RunnerActivityTracker.Parse("""[{"id":0,"is_processing":true,"next_token":{"n_decoded":7}}]""")![0].GeneratedTokens);
        Assert.Null(RunnerActivityTracker.Parse("""{"error":"not supported"}"""));
        Assert.Null(RunnerActivityTracker.Parse("<html>"));
    }

    [Fact]
    public void Activity_counts_requests_and_measures_the_speed_of_other_programs()
    {
        var tracker = new RunnerActivityTracker();
        RunnerActivity See(int second, bool busy, int task, int decoded) =>
            tracker.Observe(new[] { (1, RunnerActivityTracker.Parse(Slots(busy, task, decoded))!) }, T0.AddSeconds(second));

        Assert.Equal(0, See(0, false, 5, 80).RequestsSeen); // finished before the start
        var first = See(2, true, 6, 10);
        Assert.True(first.Busy);
        Assert.Equal(900, first.PromptTokens);
        Assert.Null(first.TokensPerSecond);
        Assert.Equal(1, first.RequestsSeen);
        var second = See(4, true, 6, 110);
        Assert.Equal(50, second.TokensPerSecond);
        Assert.Equal(1, second.RequestsSeen);
        Assert.Equal(1, See(6, false, 6, 150).RequestsSeen);
        Assert.Equal(2, See(8, false, 9, 30).RequestsSeen); // ran completely between two observations
        Assert.False(tracker.Observe(Array.Empty<(int, IReadOnlyList<RunnerSlot>)>(), T0.AddSeconds(10)).Busy);
    }

    // ---- host metrics -------------------------------------------------------------------

    private sealed class FakeProbe : IHostProbe
    {
        public OllamaProcesses? Ollama = new(10, new[] { new OllamaRunner(11, 5000, Path.Combine(Path.GetTempPath(), "blob")) });
        public string? SlotsJson = Slots(true, 1, 1);
        public long BytesRead;
        public Func<int, (long, long)?> MemoryOf = pid => (pid, pid * 2);
        public OllamaProcesses? FindOllama(string endpoint) => Ollama;
        public string? ReadSlots(int port) => SlotsJson;
        public (long WorkingSet, long Private)? Memory(int pid) => MemoryOf(pid);
        public (long Used, long Total)? PageFiles() => throw new InvalidOperationException("no access");
        public string DefaultModelFolder => Path.GetTempPath();
        public (long Free, long Total)? DriveSpace(string root) => (1, 2);
        public long? DriveBytesRead(string root) => BytesRead;
        public double? ThermalZoneCelsius() => null;
    }

    [Fact]
    public void Host_snapshot_combines_all_sources_and_survives_a_failing_one()
    {
        var probe = new FakeProbe();
        using var monitor = new HostMetricsMonitor("http://localhost:11434", probe);
        var first = monitor.Observe(T0);
        Assert.True(first.Activity.Busy);
        Assert.Equal(21, first.OllamaWorkingSetBytes);
        Assert.Equal(42, first.OllamaPrivateBytes);
        Assert.Null(first.PageFileUsedBytes);
        Assert.Null(first.DriveReadBytesPerSecond);
        probe.BytesRead = 4_000_000;
        Assert.Equal(2_000_000, monitor.Observe(T0.AddSeconds(2)).DriveReadBytesPerSecond);

        probe.MemoryOf = pid => pid == 10 ? (10, 20) : null;
        Assert.Null(monitor.Observe(T0.AddSeconds(4)).OllamaWorkingSetBytes);
    }

    [Fact]
    public void Unobservable_activity_is_unknown_and_never_idle()
    {
        var probe = new FakeProbe { SlotsJson = null };
        using var monitor = new HostMetricsMonitor("http://localhost:11434", probe);
        Assert.Null(monitor.Observe(T0).Activity.Busy);
        probe.Ollama = new(10, new[] { new OllamaRunner(11, null, null) });
        Assert.Null(monitor.Observe(T0).Activity.Busy);
        probe.Ollama = null;
        Assert.Null(monitor.Observe(T0).Activity.Busy);
        probe.Ollama = new(10, Array.Empty<OllamaRunner>());
        Assert.False(monitor.Observe(T0).Activity.Busy); // no model loaded, so nothing can compute
        monitor.Endpoint = "http://192.168.1.5:11434";
        var remote = monitor.Observe(T0);
        Assert.Null(remote.Activity.Busy);
        Assert.Null(remote.ModelDrive);
    }

    [Theory]
    [InlineData("""C:\o\llama-server.exe --model C:\m\sha256-1 --port 5""", """C:\m\sha256-1""")]
    [InlineData("""llama-server --port 5 --model "D:\my models\sha256-1" -c 1""", """D:\my models\sha256-1""")]
    [InlineData("llama-server --port 5", null)]
    public void Model_file_is_read_from_the_command_line(string commandLine, string? expected)
        => Assert.Equal(expected, WindowsHostProbe.ModelPath(commandLine));

    [Fact]
    public void Windows_probe_reads_page_file_and_drive()
    {
        if (!OperatingSystem.IsWindows()) return;
        var probe = new WindowsHostProbe();
        var root = Path.GetPathRoot(Environment.SystemDirectory)!;
        _log.WriteLine($"page={probe.PageFiles()} read={probe.DriveBytesRead(root)} space={probe.DriveSpace(root)} thermal={probe.ThermalZoneCelsius()}");
        Assert.True(probe.DriveBytesRead(root) > 0);
        Assert.True(probe.DriveSpace(root)!.Value.Free > 0);
        Assert.NotNull(probe.PageFiles());
        Assert.True(probe.Memory(Environment.ProcessId)!.Value.WorkingSet > 0);
        Assert.Null(probe.FindOllama("http://127.0.0.1:1"));
        using var telemetry = new CpuRamTelemetry();
        Assert.InRange(telemetry.Read().CommittedPercent!.Value, 1, 100);
    }

    // ---- long-term history ----------------------------------------------------------------

    [Fact]
    public void Hourly_averages_are_weighted_by_time_and_skip_gaps()
    {
        var log = new MetricLog();
        void Add(double seconds, double value) => log.Add(MetricSeriesId.GpuPower, new MetricSample(T0.AddSeconds(seconds), value));
        Add(0, 100);
        Add(10, 400);  // 100 W for 10 s
        Add(40, 0);    // 400 W for 30 s
        Add(7200, 50); // two hours without observation
        Add(7210, 50);
        var series = log.Series(MetricSeriesId.GpuPower, T0);
        Assert.Equal(2, series.Count);
        Assert.Equal(325, series[0].Value.Average, 6);
        Assert.Equal(400, series[0].Value.Max);
        Assert.Equal(40, series[0].Value.Seconds);
        Assert.Equal(T0.AddHours(1), Assert.Single(MetricLog.Gaps(series)));
        Assert.Empty(log.Series(MetricSeriesId.GpuPower, T0.AddHours(3)));
    }

    [Fact]
    public void History_survives_a_restart_and_drops_expired_hours()
    {
        var path = TempFile();
        var log = new MetricLog();
        foreach (var start in new[] { T0.AddDays(-100), T0 })
            for (int i = 0; i < 2; i++) log.Add(MetricSeriesId.FanSpeed, new MetricSample(start.AddSeconds(i), 30));
        log.Save(90, T0, path);
        var loaded = MetricLog.Load(path);
        Assert.Equal(T0, Assert.Single(loaded.Series(MetricSeriesId.FanSpeed, DateTimeOffset.MinValue)).Start);
        loaded.WriteCsv(path + ".csv");
        Assert.Contains("FanSpeed;%;30;30;1", File.ReadAllText(path + ".csv"));

        File.WriteAllText(path, "{broken");
        Assert.Empty(MetricLog.Load(path).Series(MetricSeriesId.FanSpeed, DateTimeOffset.MinValue));
        Assert.True(File.Exists(path + ".defekt"));
    }

    [Fact]
    public void Live_history_records_the_detail_metrics()
    {
        var history = new MetricsHistory();
        var log = new MetricLog();
        log.Attach(history);
        var now = DateTimeOffset.Now.AddSeconds(-2);
        for (int i = 0; i < 2; i++)
            history.Record(new HardwareSnapshot
            {
                Timestamp = now.AddSeconds(i),
                Gpus = new[] { new GpuSnapshot { Index = 0, Name = "g", Uuid = "u", ClockLimits = GpuClockLimits.PowerCap,
                    PcieReceiveBytesPerSecond = 3_000_000, PcieTransmitBytesPerSecond = 1_000_000 } },
            });
        Assert.Equal(100, history.Buffer(MetricSeriesId.PowerLimited).Average(TimeSpan.FromMinutes(1)));
        Assert.Equal(0, history.Buffer(MetricSeriesId.ThermalLimited).Average(TimeSpan.FromMinutes(1)));
        Assert.Equal(4, history.Buffer(MetricSeriesId.PcieThroughput).Average(TimeSpan.FromMinutes(1)));
        Assert.Equal(0, history.Buffer(MetricSeriesId.FanSpeed).Count); // not reported, so not recorded
        Assert.Equal(100, log.Series(MetricSeriesId.PowerLimited, now.AddHours(-2)).Single().Value.Average);
    }

    // ---- load test ------------------------------------------------------------------------

    [Fact]
    public async Task Load_test_runs_requests_in_parallel_and_respects_the_context_window()
    {
        int running = 0, peak = 0;
        var prompts = new System.Collections.Concurrent.ConcurrentBag<string>();
        var result = await new LoadTest
        {
            ContextWindow = 4096,
            Request = async (prompt, _, ct) =>
            {
                prompts.Add(prompt);
                var now = Interlocked.Increment(ref running);
                lock (prompts) peak = Math.Max(peak, now);
                await Task.Delay(50, ct);
                Interlocked.Decrement(ref running);
                return new OllamaGenerateResult { Success = true, EvalCount = 100, EvalDurationNs = 1_000_000_000, PromptEvalCount = 60, FirstTokenMs = 5 };
            },
        }.RunAsync();
        Assert.Null(result.Error);
        Assert.Equal(LoadTest.ParallelLevels, result.Parallel.Select(p => p.Parallel));
        Assert.Equal(4, peak);
        Assert.Equal(100, result.Parallel[0].RequestTokensPerSecond);
        Assert.False(result.Queued);
        Assert.Equal(2, result.Context.Count); // 500 and 2000 fit into 4096
        Assert.Equal(prompts.Count, prompts.Select(p => p[..15]).Distinct().Count()); // no prompt cache hits
    }

    [Fact]
    public async Task Load_test_keeps_finished_points_after_an_error()
    {
        int calls = 0;
        var result = await new LoadTest
        {
            ContextWindow = 4096,
            Request = (_, _, _) => Task.FromResult(++calls <= 3
                ? new OllamaGenerateResult { Success = true, EvalCount = 1, EvalDurationNs = 1 }
                : new OllamaGenerateResult { Success = false, Error = "boom" }),
        }.RunAsync();
        Assert.Equal("boom", result.Error);
        Assert.Single(result.Parallel);
    }
}
