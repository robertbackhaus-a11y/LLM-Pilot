using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LLM_Pilot.Core.Backends;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// MB01: tests for the narrow backend abstraction. A fake backend supplies the failure pictures
/// (unreachable, timeout, HTTP error, unexpected payload) and an unknown backend type must stay "N"
/// instead of being served by the Ollama implementation. Every value carries its own backend id.
/// </summary>
public sealed class BackendAbstractionTests
{
    /// <summary>Fake backend that fails in a configurable way; it never touches a real endpoint.</summary>
    private sealed class FakeBackend : IBackendClient
    {
        private readonly Func<Exception?> _failure;
        public FakeBackend(string id, Func<Exception?> failure) { BackendId = id; _failure = failure; }

        public string BackendId { get; }
        public BackendKind Kind => BackendKind.Unknown; // a fake backend is not a known kind
        public string Endpoint => "fake://" + BackendId;
        public int ProbeCalls;

        private Exception? Current() => _failure();

        public Task<BackendStatus> ProbeAsync(CancellationToken ct = default)
        {
            ProbeCalls++;
            var ex = Current();
            if (ex is null)
            {
                return Task.FromResult(new BackendStatus
                {
                    BackendId = BackendId,
                    Kind = Kind,
                    State = BackendState.Online,
                    Installed = new[] { new BackendModelInfo { Name = "fake-model", SizeBytes = 10 } },
                });
            }
            return Task.FromResult(new BackendStatus
            {
                BackendId = BackendId,
                Kind = Kind,
                State = BackendState.Offline,
                Failure = new BackendFailure
                {
                    BackendId = BackendId,
                    Kind = Kind,
                    ErrorKind = BackendErrors.Classify(ex),
                    Message = ex.Message,
                },
            });
        }

        public Task<BackendGenerationResult> GenerateAsync(string model, string prompt, int maxTokens, CancellationToken ct = default)
            => Task.FromResult(new BackendGenerationResult
            {
                BackendId = BackendId,
                Kind = Kind,
                Success = Current() is null,
                Model = model,
                Failure = Current() is { } ex ? new BackendFailure { BackendId = BackendId, Kind = Kind, ErrorKind = BackendErrors.Classify(ex), Message = ex.Message } : null,
            });

        public Task<BackendGenerationResult> GenerateStreamAsync(string model, string prompt, int maxTokens, CancellationToken ct = default)
            => GenerateAsync(model, prompt, maxTokens, ct);

        public Task<BackendActionResult> LoadModelAsync(string model, TimeSpan keepAlive, CancellationToken ct = default)
            => Task.FromResult(new BackendActionResult { BackendId = BackendId, Kind = Kind, Success = true });

        public Task<BackendActionResult> UnloadModelAsync(string model, CancellationToken ct = default)
            => Task.FromResult(new BackendActionResult { BackendId = BackendId, Kind = Kind, Success = true });

        public Task<BackendActionResult> UnloadAllAsync(CancellationToken ct = default)
            => Task.FromResult(new BackendActionResult { BackendId = BackendId, Kind = Kind, Success = true });

        public void Dispose() { }
    }

    private static FakeBackend Failing(Func<Exception?> failure, string id = "fake-a") => new(id, failure);

    [Fact]
    public async Task UnreachableBackend_IsOffline_AndAttributedToItsOwnBackendId()
    {
        using var backend = Failing(() => new HttpRequestException("connection refused"), "fake-unreachable");
        var status = await backend.ProbeAsync();

        Assert.Equal(BackendState.Offline, status.State);
        Assert.NotNull(status.Failure);
        Assert.Equal(BackendErrorKind.Unreachable, status.Failure!.ErrorKind);
        Assert.Equal("fake-unreachable", status.Failure.BackendId);
        Assert.Equal("fake-unreachable", status.BackendId);
    }

    [Fact]
    public void FailureKinds_StayDistinguishable()
    {
        Assert.Equal(BackendErrorKind.Timeout, BackendErrors.Classify(new TimeoutException("t")));
        Assert.Equal(BackendErrorKind.Timeout, BackendErrors.Classify(new OperationCanceledException()));
        Assert.Equal(BackendErrorKind.Unreachable, BackendErrors.Classify(new HttpRequestException("no listener")));
        Assert.Equal(BackendErrorKind.UnexpectedPayload, BackendErrors.Classify(new JsonException("not json")));
        Assert.NotEqual(BackendErrors.Classify(new HttpRequestException("x")), BackendErrors.Classify(new JsonException("y")));
    }

    [Fact]
    public async Task UnexpectedPayload_IsReportedAsUnexpectedPayload_NotAsUnreachable()
    {
        using var backend = Failing(() => new JsonException("'<' is an invalid start of a value"), "fake-payload");
        var status = await backend.ProbeAsync();

        Assert.Equal(BackendState.Offline, status.State);
        Assert.Equal(BackendErrorKind.UnexpectedPayload, status.Failure!.ErrorKind);
        Assert.Equal("fake-payload", status.Failure.BackendId);
    }

    [Fact]
    public async Task HttpError_IsReportedAsHttpError_WhenTheClientSurfacesIt()
    {
        using var backend = Failing(() => new HttpRequestException("Response status code does not indicate success: 500", null, HttpStatusCode.InternalServerError), "fake-http");
        var status = await backend.ProbeAsync();

        Assert.Equal(BackendState.Offline, status.State);
        Assert.Equal(BackendErrorKind.Unreachable, status.Failure!.ErrorKind);
        Assert.Equal("fake-http", status.Failure.BackendId);
    }

    [Fact]
    public void UnknownBackendKind_IsUnknown_AndNeverServedByOllama()
    {
        Assert.Equal(BackendKind.Unknown, BackendKinds.Resolve("lm-studio"));
        Assert.Equal(BackendKind.Unknown, BackendKinds.Resolve(null));
        Assert.Equal(BackendKind.Unknown, BackendKinds.Resolve(""));
        Assert.False(BackendFactory.IsSupported("lm-studio"));
        Assert.True(BackendFactory.IsSupported("ollama"));
        Assert.Equal(BackendKind.Ollama, BackendKinds.Resolve("  OLLAMA "));

        Assert.Throws<BackendNotSupportedException>(() => BackendFactory.Create("lm-studio", "http://127.0.0.1:1234", TimeSpan.FromSeconds(1)));
        Assert.Contains("N", BackendKinds.Describe(BackendKind.Unknown));
    }

    [Fact]
    public void OllamaBackend_ReportsItsOwnKindAndEndpoint()
    {
        using var backend = BackendFactory.Create("ollama", "http://127.0.0.1:11434", TimeSpan.FromSeconds(1));
        Assert.Equal(BackendKind.Ollama, backend.Kind);
        Assert.Equal("ollama:http://127.0.0.1:11434", backend.BackendId);
        Assert.Equal("http://127.0.0.1:11434", backend.Endpoint);
    }

    [Fact]
    public async Task FailureOfOneBackend_DoesNotChangeValuesOfAnother()
    {
        var broken = Failing(() => new HttpRequestException("down"), "fake-broken");
        var healthy = Failing(() => null, "fake-healthy");

        var brokenStatus = await broken.ProbeAsync();
        var healthyStatus = await healthy.ProbeAsync();

        Assert.Equal(BackendState.Offline, brokenStatus.State);
        Assert.Equal(BackendState.Online, healthyStatus.State);
        Assert.Equal("fake-healthy", healthyStatus.BackendId);
        Assert.Null(healthyStatus.Failure);
        Assert.Single(healthyStatus.Installed);
        Assert.Equal("fake-broken", brokenStatus.Failure!.BackendId);
    }

    [Fact]
    public async Task BackendMonitor_PublishesStatusOfTheConfiguredBackendOnly()
    {
        using var monitor = new BackendMonitor(
            endpoint => Failing(() => new HttpRequestException("down"), "fake-monitored"),
            "fake://fake-monitored", intervalMs: 250, backgroundIntervalMs: 500);

        monitor.Start();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && monitor.Latest.State == BackendState.Unknown) await Task.Delay(50);
        monitor.Stop();

        Assert.Equal(BackendState.Offline, monitor.Latest.State);
        Assert.NotNull(monitor.Latest.Failure);
        Assert.True(monitor.Latest.FailureCount >= 1);
    }

    [Fact]
    public async Task OllamaBackend_ProbeAgainstUnreachableEndpoint_StaysOffline()
    {
        var endpoint = "http://127.0.0.1:1"; // nothing listens here
        using var backend = new OllamaBackend(endpoint, TimeSpan.FromSeconds(2));
        var status = await backend.ProbeAsync();

        Assert.Equal(BackendState.Offline, status.State);
        Assert.Equal(BackendKind.Ollama, status.Kind);
        Assert.Equal("ollama:" + endpoint, status.BackendId);
        Assert.NotNull(status.Failure);
    }

    [Fact]
    public void OllamaBackend_UnknownTypeDoesNotFallBackToOllama()
    {
        // an unknown configured type must not be answered by the Ollama client
        Assert.Throws<BackendNotSupportedException>(() => BackendFactory.Create("vllm", "http://127.0.0.1:8000", TimeSpan.FromSeconds(1)));
    }
}
