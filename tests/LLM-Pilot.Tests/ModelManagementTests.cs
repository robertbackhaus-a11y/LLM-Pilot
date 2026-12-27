using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

public sealed class ModelManagementTests : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly OllamaClient _client;
    private readonly List<(string Method, string Path, string Body)> _requests = new();
    private int _status = 200;
    private string _answer = "";
    /// <summary>Keeps the answer open after its text, like a running download.</summary>
    private bool _hang;

    public ModelManagementTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        _client = new OllamaClient($"http://127.0.0.1:{port}", TimeSpan.FromSeconds(10));
        _ = Task.Run(ServeAsync);
    }

    private async Task ServeAsync()
    {
        while (true)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); } catch { return; }
            using (var reader = new StreamReader(context.Request.InputStream))
                _requests.Add((context.Request.HttpMethod, context.Request.Url!.AbsolutePath, await reader.ReadToEndAsync()));
            context.Response.StatusCode = _status;
            context.Response.SendChunked = true;
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(_answer));
            await context.Response.OutputStream.FlushAsync();
            if (!_hang) context.Response.Close();
        }
    }

    public void Dispose() { _client.Dispose(); _listener.Close(); }

    private sealed class Collector : IProgress<PullProgress>
    {
        public readonly List<PullProgress> Items = new();
        public Action? OnReport;
        public void Report(PullProgress value) { Items.Add(value); OnReport?.Invoke(); }
    }

    [Fact]
    public async Task Download_adds_up_the_layers_and_ends_with_success()
    {
        _answer = """
            {"status":"pulling manifest"}
            {"status":"pulling aaa","digest":"sha256:aaa","total":1000,"completed":250}
            {"status":"pulling bbb","digest":"sha256:bbb","total":1000,"completed":750}
            {"status":"verifying sha256 digest"}
            {"status":"success"}
            """;
        var progress = new Collector();
        var result = await _client.PullModelAsync("llama3.1:8b", progress);
        Assert.True(result.Success, result.Message);
        Assert.Equal(("POST", "/api/pull"), (_requests[0].Method, _requests[0].Path));
        Assert.Equal("llama3.1:8b", JsonDocument.Parse(_requests[0].Body).RootElement.GetProperty("model").GetString());
        Assert.Null(progress.Items[0].Percent);
        Assert.Equal(25, progress.Items[1].Percent);
        Assert.Equal((1000L, 2000L), (progress.Items[2].CompletedBytes, progress.Items[2].TotalBytes));
    }

    [Theory]
    [InlineData("{\"status\":\"pulling manifest\"}\n{\"error\":\"pull model manifest: file does not exist\"}\n", "file does not exist")]
    [InlineData("{\"status\":\"pulling manifest\"}\n", "ended before")]
    public async Task A_download_without_success_is_a_failure(string answer, string expected)
    {
        _answer = answer;
        var result = await _client.PullModelAsync("nope");
        Assert.False(result.Success);
        Assert.Contains(expected, result.Message);
    }

    [Fact]
    public async Task A_running_download_can_be_cancelled()
    {
        _answer = "{\"status\":\"pulling manifest\"}\n";
        _hang = true;
        using var cts = new CancellationTokenSource();
        var progress = new Collector { OnReport = cts.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.PullModelAsync("big", progress, cts.Token));
    }

    [Fact]
    public async Task Delete_names_the_model_and_shows_the_reason_of_a_failure()
    {
        Assert.True((await _client.DeleteModelAsync("gemma3:12b")).Success);
        Assert.Equal(("DELETE", "/api/delete", "{\"model\":\"gemma3:12b\"}"), _requests[0]);
        _status = 404;
        _answer = "{\"error\":\"model 'x' not found\"}";
        var result = await _client.DeleteModelAsync("x");
        Assert.False(result.Success);
        Assert.Equal("model 'x' not found", result.Message);
    }

    /// <summary>Ollama parses a text with Go's duration format and answers "00:05:00" with HTTP 400.</summary>
    [Fact]
    public async Task Load_sends_the_keep_alive_in_seconds()
    {
        _answer = "{\"done\":true}";
        Assert.True((await _client.LoadModelAsync("llama3.1:8b", TimeSpan.FromMinutes(5))).Success);
        Assert.Equal(300, JsonDocument.Parse(_requests[0].Body).RootElement.GetProperty("keep_alive").GetDouble());
    }
}
