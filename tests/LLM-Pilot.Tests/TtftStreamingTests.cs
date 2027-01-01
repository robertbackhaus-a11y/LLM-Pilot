using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// IA06: time to first token. TTFT is measured by LLM-PILOT with one Stopwatch from sending the request
/// until the first non-empty content chunk of a *streaming* response arrives. Non-streaming requests never
/// deliver a first chunk, so their TTFT stays null ("n/a") and is never reported as 0.
/// </summary>
public sealed class TtftStreamingTests : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _serveLoop;
    private readonly string _prefix;
    private volatile bool _failNext;

    public TtftStreamingTests()
    {
        // Port 0 lets the OS pick a free port; the listener is torn down with the test class.
        var port = GetFreePort();
        _prefix = $"http://127.0.0.1:{port}/";
        _listener.Prefixes.Add(_prefix);
        _listener.Start();
        _serveLoop = Task.Run(ServeAsync);
    }

    private static int GetFreePort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private async Task ServeAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync().ConfigureAwait(false); }
            catch { return; }
            _ = Task.Run(async () =>
            {
                try
                {
                    // Drain the request body, then answer with a fixed NDJSON body.
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    await reader.ReadToEndAsync().ConfigureAwait(false);
                    var body = new StringBuilder();
                    body.AppendLine("{\"model\":\"fake\",\"response\":\"\",\"done\":false}");
                    body.AppendLine("{\"model\":\"fake\",\"response\":\"one\",\"done\":false}");
                    body.AppendLine("{\"model\":\"fake\",\"response\":\" two\",\"done\":false}");
                    body.AppendLine("{\"model\":\"fake\",\"response\":\" three\",\"done\":true,\"done_reason\":\"stop\",\"eval_count\":3,\"eval_duration\":3000000,\"prompt_eval_count\":5,\"prompt_eval_duration\":2000000,\"load_duration\":1000000,\"total_duration\":9000000}");
                    if (_failNext)
                    {
                        _failNext = false;
                        ctx.Response.StatusCode = 500;
                        var errBytes = Encoding.UTF8.GetBytes("{\"error\":\"injected failure\"}");
                        ctx.Response.ContentType = "application/json";
                        ctx.Response.ContentLength64 = errBytes.Length;
                        await ctx.Response.OutputStream.WriteAsync(errBytes).ConfigureAwait(false);
                        ctx.Response.Close();
                        return;
                    }
                    var bytes = Encoding.UTF8.GetBytes(body.ToString());
                    ctx.Response.ContentType = "application/x-ndjson";
                    ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                    ctx.Response.Close();
                }
                catch { /* client went away */ }
            });
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        try { _listener.Close(); } catch { }
    }

    [Fact]
    public async Task Streaming_request_measures_ttft_and_keeps_it_separate_from_load_and_total()
    {
        using var client = new OllamaClient(_prefix, TimeSpan.FromSeconds(10));
        var result = await client.GenerateStreamAsync("fake", "prompt", 64);

        Assert.True(result.Success);
        Assert.True(result.Streamed);
        Assert.NotNull(result.FirstTokenMs);
        Assert.True(result.FirstTokenMs >= 0, "TTFT must be a measured non-negative duration");
        Assert.Equal(result.FirstTokenMs, result.TtftMs);
        Assert.Equal(3, result.ChunkCount);
        // TTFT is its own value; it is never derived from load_duration or total_duration.
        Assert.Equal(1000000L, result.LoadDurationNs);
        Assert.Equal(9000000L, result.TotalDurationNs);
        Assert.Equal("stop", result.DoneReason);
        Assert.Equal(3, result.EvalCount);
    }

    [Fact]
    public async Task Non_streaming_request_has_no_ttft()
    {
        using var client = new OllamaClient(_prefix, TimeSpan.FromSeconds(10));
        var result = await client.GenerateAsync("fake", "prompt", 64);
        Assert.Null(result.FirstTokenMs);
        Assert.False(result.Streamed);
    }

    [Fact]
    public async Task Ttft_summary_counts_only_streaming_samples()
    {
        var tracker = new InferenceTracker();
        Assert.Empty(tracker.TtftSummaryByBackend());

        tracker.RecordForTests(new InferenceResult { Model = "m", Success = true, Streamed = false, FirstTokenMs = null });
        tracker.RecordForTests(new InferenceResult { Model = "m", Success = true, Streamed = true, FirstTokenMs = 120 });
        tracker.RecordForTests(new InferenceResult { Model = "m", Success = true, Streamed = true, FirstTokenMs = 320 });

        var ttft = Assert.Single(tracker.TtftSummaryByBackend());
        Assert.Equal(2, ttft.N);
        Assert.Equal(220.0, ttft.MeanMs);
        Assert.Equal(120.0, ttft.MinMs);
        Assert.Equal(320.0, ttft.MaxMs);
    }

    // OllamaClient rethrows OperationCanceledException on timeout/cancellation, exactly like the
    // non-streaming GenerateAsync does; the caller (InferenceTracker) turns that into a failed sample
    // whose TTFT stays null ("n/a"), never 0.
    [Fact]
    public async Task Timed_out_streaming_request_throws_so_no_ttft_is_recorded()
    {
        // The server accepts the connection but never answers. A closed port would be refused instead, and
        // whether the refusal or the timeout comes first depends on the machine.
        using var silent = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        using var client = new OllamaClient($"http://127.0.0.1:{port}", TimeSpan.FromSeconds(1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GenerateStreamAsync("fake", "prompt", 64));
    }

    /// <summary>The time limit applies to the wait for each part, so a long answer may take longer than it.</summary>
    [Theory]
    [InlineData("ollama", false)]
    [InlineData("ollama", true)]
    [InlineData("basalt", false)]
    [InlineData("basalt", true)]
    public async Task A_stalled_answer_ends_and_a_slow_one_does_not(string kind, bool stalls)
    {
        using var server = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var part = kind == "ollama" ? "{\"response\":\"x\"}\n" : "data: {\"choices\":[{\"delta\":{\"content\":\"x\"},\"finish_reason\":\"stop\"}]}\n";
        using var closed = new CancellationTokenSource();
        var serving = Task.Run(async () =>
        {
            using var connection = await server.AcceptTcpClientAsync();
            var stream = connection.GetStream();
            _ = await stream.ReadAsync(new byte[4096]);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n" + part));
            if (stalls) { try { await Task.Delay(Timeout.Infinite, closed.Token); } catch (OperationCanceledException) { } return; }
            for (int i = 0; i < 5; i++)
            {
                await Task.Delay(500);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(part));
            }
        });

        var tracker = new InferenceTracker { ClientFactory = (endpoint, timeout) => LLM_Pilot.Core.Backends.BackendFactory.CreateClient(kind, endpoint, timeout) };
        var request = tracker.RunStreamingAsync($"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}", "m", "p", 8, TimeSpan.FromSeconds(2));
        var result = await request.WaitAsync(TimeSpan.FromSeconds(30));
        closed.Cancel();
        await serving;

        Assert.Equal(!stalls, result.Success);
        Assert.Equal(stalls ? "Request timed out / cancelled" : null, result.Error);
        if (!stalls) Assert.Equal(6, result.ChunkCount);
    }

    [Fact]
    public async Task Failed_streaming_request_reports_no_ttft_rather_than_zero()
    {
        // A server that answers with a non-2xx status: the result is a failure and TTFT stays null.
        using var client = new OllamaClient(_prefix, TimeSpan.FromSeconds(10));
        _failNext = true;
        var result = await client.GenerateStreamAsync("fake", "prompt", 64);
        Assert.False(result.Success);
        Assert.Null(result.FirstTokenMs);
        Assert.NotNull(result.Error);
    }
}
