using System.Threading;
using LLM_Pilot.Core.Diagnostics;
namespace LLM_Pilot.Core.Ollama;

/// <summary>
/// Polls the active model server (Ollama or Basalt) on a dedicated background thread (same pattern as HardwareMonitor)
/// and publishes an immutable <see cref="OllamaStatus"/> through a volatile field. The UI only
/// reads <see cref="Latest"/>; no HTTP call ever runs on the UI thread. A failed probe sets
/// State=Offline and keeps the previous model lists so the window stays usable.
/// </summary>
public sealed class OllamaMonitor : IDisposable
{
    private readonly Func<string, Backends.IModelServerClient> _clientFactory;
    private readonly object _gate = new();
    private Timer? _timer;
    private volatile OllamaStatus _latest = new();
    private volatile string _endpoint;
    private int _intervalMs;
    private int _polling;
    private int _failures;
    private Backends.IModelServerClient? _client;
    private bool _running;

    /// <param name="clientFactory">Creates the client for the current endpoint (re-created on change).</param>
    /// <param name="intervalMs">Foreground polling interval.</param>
    /// <param name="backgroundIntervalMs">Interval used while the dashboard is closed.</param>
    public OllamaMonitor(Func<string, Backends.IModelServerClient> clientFactory, string endpoint, int intervalMs, int backgroundIntervalMs)
    {
        _clientFactory = clientFactory;
        _endpoint = endpoint;
        _intervalMs = Math.Clamp(intervalMs, 250, 3600_000);
        BackgroundIntervalMs = Math.Clamp(backgroundIntervalMs, 500, 3600_000);
    }

    public int BackgroundIntervalMs { get; set; }

    public OllamaStatus Latest => _latest;

    /// <summary>RT01 basis for DG04: bounded record of observed model load/unload transitions.
    /// Only transitions between polls are observable; an unload+load inside one interval is invisible.
    /// </summary>
    public ModelLifecycleHistory Lifecycle { get; } = new();

    /// <summary>Raised on the polling thread after every probe, with the endpoint that was asked.</summary>
    public event Action<string, OllamaStatus>? Probed;

    public string Endpoint => _endpoint;

    /// <summary>Foreground polling interval; changing it restarts the timer.</summary>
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

    /// <summary>
    /// Switch to reduced polling while the dashboard is closed (requirement: reduced update rate
    /// when the dashboard is hidden). Restores the foreground interval on <paramref name="closed"/>: false.
    /// </summary>
    public void SetReducedPolling(bool reduced)
    {
        var interval = reduced ? BackgroundIntervalMs : IntervalMs;
        lock (_gate)
        {
            if (!_running) return;
            _timer?.Change(interval, interval);
        }
    }

    /// <summary>Point the monitor at another endpoint; the client is rebuilt on the next tick.</summary>
    /// <param name="force">Also rebuild for the same address, because another kind of server is expected there.</param>
    public void SetEndpoint(string endpoint, bool force = false)
    {
        var normalized = endpoint?.Trim().TrimEnd('/') ?? "";
        if (!force && string.Equals(normalized, _endpoint, StringComparison.OrdinalIgnoreCase)) return;
        lock (_gate)
        {
            _endpoint = normalized;
            _latest = new OllamaStatus(); // nothing is known about the new server yet
            Interlocked.Exchange(ref _failures, 0);
            _client?.Dispose();
            _client = null;
        }
    }

    private Backends.IModelServerClient Client()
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
        var endpoint = _endpoint;
        try
        {
            Probe(endpoint);
        }
        finally { Volatile.Write(ref _polling, 0); }
        // The endpoint changed during the probe: its answer was dropped, so ask the new one right away.
        if (!string.Equals(endpoint, _endpoint, StringComparison.Ordinal)) Tick();
    }

    private void Probe(string endpoint)
    {
        try
        {
            var status = Client().ProbeAsync().GetAwaiter().GetResult();
            if (status.State == OllamaState.Online)
            {
                Interlocked.Exchange(ref _failures, 0);
            }
            else
            {
                var f = Interlocked.Increment(ref _failures);
                status = status with { FailureCount = f };
            }
            if (!string.Equals(endpoint, _endpoint, StringComparison.Ordinal)) return;
            _latest = status;
            if (status.State == OllamaState.Online)
            {
                Lifecycle.Record(
                    status.Loaded.Select(m => m.Name ?? "").Where(n => n.Length > 0),
                    status.Timestamp,
                    status.Loaded.Select(m => (Model: m.Name ?? "", VramBytes: m.SizeVram, ExpiresAt: m.ExpiresAt)));
            }
        }
        catch (Exception ex)
        {
            if (!string.Equals(endpoint, _endpoint, StringComparison.Ordinal)) return;
            var f = Interlocked.Increment(ref _failures);
            _latest = _latest with
            {
                State = OllamaState.Offline,
                Error = OllamaClient.Describe(ex),
                FailureCount = f,
                Timestamp = DateTimeOffset.Now,
            };
            Lifecycle.Record(Array.Empty<string>(), _latest.Timestamp);
        }
        try { Probed?.Invoke(endpoint, _latest); }
        catch { /* a consumer must never break polling */ }
    }

    /// <summary>Force one immediate probe from the calling thread without blocking it.</summary>
    public void RefreshAsync() => Task.Run(Tick);

    public void Dispose()
    {
        Stop();
        _timer?.Dispose();
        _timer = null;
        lock (_gate) { _client?.Dispose(); _client = null; }
    }
}
