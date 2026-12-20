using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// Tests for the Ollama client. The live-endpoint tests are skipped when no Ollama is reachable,
/// so the suite stays green on machines without Ollama.
/// </summary>
public sealed class OllamaClientTests
{
    private static readonly string Endpoint =
        Environment.GetEnvironmentVariable("LLM_PILOT_TEST_ENDPOINT") ?? "http://127.0.0.1:11434";

    private static async Task<bool> ReachableAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var resp = await http.GetAsync(Endpoint + "/api/version", cts.Token).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    [Fact]
    public async Task Unreachable_endpoint_reports_offline_without_throwing()
    {
        using var client = new OllamaClient("http://127.0.0.1:1", TimeSpan.FromSeconds(2));
        var status = await client.ProbeAsync().ConfigureAwait(false);
        Assert.Equal(OllamaState.Offline, status.State);
        Assert.Null(status.Version);
        Assert.Empty(status.Loaded);
        Assert.Empty(status.Installed);
        Assert.NotNull(status.Error);
    }

    [Fact]
    public async Task Unreachable_endpoint_is_reported_by_the_monitor_too()
    {
        using var monitor = new OllamaMonitor(
            ep => new OllamaClient(ep, TimeSpan.FromSeconds(2)),
            "http://127.0.0.1:1", intervalMs: 500, backgroundIntervalMs: 5000);
        monitor.Start();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        OllamaStatus? latest = monitor.Latest;
        while (DateTime.UtcNow < deadline && latest!.State != OllamaState.Offline)
        {
            await Task.Delay(200).ConfigureAwait(false);
            latest = monitor.Latest;
        }
        monitor.Stop();
        Assert.Equal(OllamaState.Offline, latest!.State);
        Assert.True(latest.FailureCount >= 1);
    }

    [Fact]
    public async Task Live_endpoint_reports_version_and_loaded_models()
    {
        if (!await ReachableAsync().ConfigureAwait(false))
        {
            // No Ollama on this machine: nothing to assert beyond the offline path above.
            return;
        }

        using var client = new OllamaClient(Endpoint, TimeSpan.FromSeconds(5));
        var status = await client.ProbeAsync().ConfigureAwait(false);
        Assert.Equal(OllamaState.Online, status.State);
        Assert.False(string.IsNullOrWhiteSpace(status.Version));
        Assert.NotNull(status.Loaded);
        Assert.NotNull(status.Installed);

        var installed = client.GetTagsAsync().GetAwaiter().GetResult();
        Assert.True(installed.Count >= status.Installed.Count);
    }

    [Fact]
    public async Task Live_ps_models_carry_size_vram_when_a_model_is_loaded()
    {
        if (!await ReachableAsync().ConfigureAwait(false)) return;

        using var client = new OllamaClient(Endpoint, TimeSpan.FromSeconds(5));
        var loaded = await client.GetPsAsync().ConfigureAwait(false);
        if (loaded.Count == 0) return; // nothing loaded: size_vram cannot be observed

        var first = loaded[0];
        Assert.False(string.IsNullOrWhiteSpace(first.DisplayName));
        Assert.True(first.Size is > 0);
        Assert.NotNull(first.SizeVram);
    }
}
