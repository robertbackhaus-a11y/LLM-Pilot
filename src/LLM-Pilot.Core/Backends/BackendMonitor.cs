using System.Net.Http;
using LLM_Pilot.Core.Diagnostics;using System.Text.Json;

namespace LLM_Pilot.Core.Backends;

/// <summary>
/// MB01: classifies an exception raised by one backend probe into the backend-neutral failure kinds.
/// The kinds stay distinguishable (unreachable / timeout / HTTP error / unexpected payload) and the
/// failure is always attributed to the backend that produced it - never merged across backends.
/// </summary>
public static class BackendErrors
{
    public static BackendErrorKind Classify(Exception ex) => ex switch
    {
        OperationCanceledException or TimeoutException => BackendErrorKind.Timeout,
        BackendNotSupportedException => BackendErrorKind.Unreachable,
        JsonException => BackendErrorKind.UnexpectedPayload,
        _ when ex is HttpRequestException => BackendErrorKind.Unreachable,
        _ => BackendErrorKind.BackendReported,
    };

    public static string Describe(Exception ex) => BackendKinds.Describe(BackendKind.Unknown) + ": " + ex.Message;
}

/// <summary>
/// MB01: polls one backend through <see cref="IBackendClient"/> and publishes an immutable
/// <see cref="BackendStatus"/> through a volatile field (same pattern as OllamaMonitor/HardwareMonitor).
/// A failed probe sets State=Offline and keeps the previous model lists, so a failure of this backend
/// never changes the values of another backend.
/// </summary>
public sealed class BackendMonitor : IDisposable
{
    private readonly Func<string, IBackendClient> _clientFactory;
    private readonly object _gate = new();
    private Timer? _timer;
    private volatile BackendStatus _latest;
    private volatile string _endpoint;
    private int _intervalMs;
    private int _polling;
    private int _failures;
    private IBackendClient? _client;
    private bool _running;

    public BackendMonitor(Func<string, IBackendClient> clientFactory, string endpoint, int intervalMs, int backgroundIntervalMs)
    {
        _clientFactory = clientFactory;
        _endpoint = endpoint;
        _latest = new BackendStatus { BackendId = "", Kind = BackendKind.Unknown, State = BackendState.Unknown };
        _intervalMs = Math.Clamp(intervalMs, 250, 3600_000);
        BackgroundIntervalMs = Math.Clamp(backgroundIntervalMs, 500, 3600_000);
    }

    public int BackgroundIntervalMs { get; set; }

    public BackendStatus Latest => _latest;

    /// <summary>RT02 basis for DG05: availability and response time of this backend only.
    /// Samples of other backends are never merged into this history.</summary>
    public BackendAvailabilityHistory Availability { get; } = new();

    public string Endpoint => _endpoint;

    public int IntervalMs
    {
        get => Volatile.Read(ref _intervalMs);
        set
        {
            var v = Math.Clamp(value, 250, 3600_000);
            if (Volatile.Read(ref _intervalMs) == v) return;
            Volatile.Write(ref _intervalMs, v);
            lock (_gate) { if (_running) _timer?.Change(v, v); }
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_running) return;
            _running = true;
        }
        lock (_gate)
        {
            // The first probe runs on the timer thread too: an unreachable server would block the caller for seconds.
            _timer ??= new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
            _timer.Change(0, IntervalMs);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!_running) return;
            _running = false;
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    public void SetReducedPolling(bool reduced)
    {
        var interval = reduced ? BackgroundIntervalMs : IntervalMs;
        lock (_gate)
        {
            if (!_running) return;
            _timer?.Change(interval, interval);
        }
    }

    public void SetEndpoint(string endpoint)
    {
        var normalized = endpoint?.Trim().TrimEnd('/') ?? "";
        if (string.Equals(normalized, _endpoint, StringComparison.OrdinalIgnoreCase)) return;
        lock (_gate)
        {
            _endpoint = normalized;
            _client?.Dispose();
            _client = null;
        }
    }

    private IBackendClient Client()
    {
        lock (_gate)
        {
            _client ??= _clientFactory(_endpoint);
            return _client;
        }
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1) return; // never overlap
        try
        {
            var status = Client().ProbeAsync().GetAwaiter().GetResult();
            if (status.State == BackendState.Online)
            {
                Interlocked.Exchange(ref _failures, 0);
            }
            else
            {
                var f = Interlocked.Increment(ref _failures);
                status = status with { FailureCount = f };
            }
            _latest = status;
            RecordAvailability(status);
        }
        catch (Exception ex)
        {
            var f = Interlocked.Increment(ref _failures);
            _latest = _latest with
            {
                State = BackendState.Offline,
                Failure = new BackendFailure
                {
                    BackendId = _latest.BackendId,
                    Kind = _latest.Kind,
                    ErrorKind = BackendErrors.Classify(ex),
                    Message = ex.Message,
                },
                FailureCount = f,
                Timestamp = DateTimeOffset.Now,
            };
            RecordAvailability(_latest);
        }
        finally { Volatile.Write(ref _polling, 0); }
    }

    private void RecordAvailability(BackendStatus status)
    {
        try
        {
            Availability.Record(new BackendAvailabilitySample
            {
                BackendId = status.BackendId,
                Timestamp = status.Timestamp,
                Available = status.State == BackendState.Online,
                LatencyMs = status.LatencyMs,
                FailureCount = status.FailureCount,
                LoadedModels = status.Loaded.Where(m => m.Loaded).Select(m => m.Name).ToList(),
            });
        }
        catch { /* history must never break polling */ }
    }

    public void RefreshAsync() => Task.Run(Tick);

    public void Dispose()
    {
        Stop();
        _timer?.Dispose();
        _timer = null;
        lock (_gate) { _client?.Dispose(); _client = null; }
    }
}
