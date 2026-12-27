using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using LLM_Pilot.Core.Backends;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Models;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>Regression guards for the findings of the code review before 1.3.0.</summary>
public sealed class ReviewRegressionTests : IDisposable
{
    private readonly ConcurrentBag<HttpListener> _servers = new();

    /// <summary>A small Ollama stand-in; <paramref name="answer"/> returns null to leave a request unanswered.</summary>
    private string Serve(Func<string, string?> answer)
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        probe.Stop();
        var listener = new HttpListener();
        listener.Prefixes.Add(url + "/");
        listener.Start();
        _servers.Add(listener);
        _ = Task.Run(async () =>
        {
            while (true)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync(); } catch { return; }
                if (answer(context.Request.Url!.AbsolutePath) is not string text) continue;
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(text));
                context.Response.Close();
            }
        });
        return url;
    }

    public void Dispose() { foreach (var server in _servers) server.Close(); }

    private static string? Models(string path, string version) => path switch
    {
        "/api/version" => $$"""{"version":"{{version}}"}""",
        "/api/ps" => """{"models":[{"name":"a:1"},{"name":"b:1"}]}""",
        "/api/generate" => """{"done":true}""",
        _ => """{"models":[]}""",
    };

    private static async Task<bool> WaitFor(Func<bool> condition)
    {
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromSeconds(10); await Task.Delay(20))
            if (condition()) return true;
        return false;
    }

    /// <summary>The click handlers cannot catch an exception, so a server that hangs used to end the application.</summary>
    [Fact]
    public async Task A_server_that_does_not_answer_makes_load_and_unload_fail_without_an_exception()
    {
        using var client = new OllamaClient(Serve(_ => null), TimeSpan.FromMilliseconds(300));
        Assert.False((await client.UnloadModelAsync("a")).Success);
        Assert.False((await client.LoadModelAsync("a", TimeSpan.FromMinutes(5))).Success);
    }

    [Fact]
    public async Task Unload_all_reports_how_many_models_were_unloaded()
    {
        using var backend = new OllamaBackend(Serve(path => Models(path, "1")), TimeSpan.FromSeconds(10));
        var result = await backend.UnloadAllAsync();
        Assert.True(result.Success);
        Assert.Equal((2L, 0L), (result.UnloadedCount, result.FailedCount));
    }

    /// <summary>The window starts the monitors on its own thread; an unreachable server must not freeze it.</summary>
    [Fact]
    public void Starting_the_monitors_does_not_wait_for_the_server()
    {
        var silent = Serve(_ => null);
        using var ollama = new OllamaMonitor(e => new OllamaClient(e, TimeSpan.FromSeconds(3)), silent, 1000, 5000);
        using var backend = new BackendMonitor(e => new OllamaBackend(e, TimeSpan.FromSeconds(3)), silent, 1000, 5000);
        var watch = Stopwatch.StartNew();
        ollama.Start();
        backend.Start();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), watch.Elapsed.ToString());
    }

    [Fact]
    public async Task After_a_change_of_the_endpoint_only_the_new_server_is_reported()
    {
        var silent = Serve(_ => null);
        var other = Serve(path => Models(path, "new"));
        using var monitor = new OllamaMonitor(e => new OllamaClient(e, TimeSpan.FromSeconds(3)), silent, 60_000, 60_000);
        var probed = new ConcurrentQueue<string>();
        monitor.Probed += (endpoint, _) => probed.Enqueue(endpoint);
        monitor.Start();
        await Task.Delay(200); // the first probe is waiting for the silent server
        monitor.SetEndpoint(other);
        Assert.True(await WaitFor(() => monitor.Latest.Version == "new")); // long before the next interval
        Assert.True(await WaitFor(() => !probed.IsEmpty));
        Assert.All(probed, endpoint => Assert.Equal(other, endpoint));
    }

    [Fact]
    public void Saving_the_settings_keeps_the_budget_notification_shown_meanwhile()
    {
        var running = new AppConfig();
        var dialog = ConfigStore.Clone(running);
        running.BudgetAlertShown = "2026-12|10|80";
        dialog.MonthlyBudget = 10;
        ConfigStore.CopyInto(dialog, running);
        Assert.Equal(10, running.MonthlyBudget);
        Assert.Equal("2026-12|10|80", running.BudgetAlertShown);
    }
}
