using System;
using System.Threading;
using LLM_Pilot.Core.Backends;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>An unknown backend type stays "N"; it is never served by the Ollama implementation.</summary>
public sealed class BackendAbstractionTests
{
    [Fact]
    public void UnknownBackendKind_IsUnknown_AndNeverServedByOllama()
    {
        Assert.Equal(BackendKind.Unknown, BackendKinds.Resolve("lm-studio"));
        Assert.Equal(BackendKind.Unknown, BackendKinds.Resolve(null));
        Assert.Equal(BackendKind.Unknown, BackendKinds.Resolve(""));
        Assert.False(BackendFactory.IsSupported("lm-studio"));
        Assert.True(BackendFactory.IsSupported("ollama"));
        Assert.Equal(BackendKind.Ollama, BackendKinds.Resolve("  OLLAMA "));

        Assert.Throws<BackendNotSupportedException>(() => BackendFactory.CreateClient("lm-studio", "http://127.0.0.1:1234", TimeSpan.FromSeconds(1)));
        Assert.Contains("N", BackendKinds.Describe(BackendKind.Unknown));
    }

    /// <summary>A configured server of an unknown kind is shown as offline; the monitor itself keeps running.</summary>
    [Fact]
    public void A_monitor_for_an_unknown_kind_reports_offline()
    {
        using var probed = new ManualResetEventSlim();
        using var monitor = new OllamaMonitor(
            endpoint => BackendFactory.CreateClient("vllm", endpoint, TimeSpan.FromSeconds(1)), "http://127.0.0.1:8000", 60_000, 60_000);
        monitor.Probed += (_, _) => probed.Set();
        monitor.Start();
        Assert.True(probed.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(OllamaState.Offline, monitor.Latest.State);
    }
}
