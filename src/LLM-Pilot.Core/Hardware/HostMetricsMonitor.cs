using System.Diagnostics;
using LLM_Pilot.Core.Backends;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot.Core.Hardware;

/// <summary>A model runner started by the Ollama server. <see cref="Port"/> is set when it can be asked for its slots.</summary>
public sealed record OllamaRunner(int Pid, int? Port, string? ModelPath);

/// <summary>The local Ollama server behind one endpoint and its runners.</summary>
public sealed record OllamaProcesses(int ServerPid, IReadOnlyList<OllamaRunner> Runners);

/// <summary>Operating system access of <see cref="HostMetricsMonitor"/>; replaced by a fake in tests.</summary>
public interface IHostProbe
{
    /// <summary>Null when the endpoint is not served by an Ollama process on this computer.</summary>
    OllamaProcesses? FindOllama(string endpoint);
    /// <summary>The same for a Basalt server; its engine answers /slots through the server's port.</summary>
    OllamaProcesses? FindBasalt(string endpoint) => null;
    /// <summary>GET /slots of a runner; null when it does not answer or does not offer it.</summary>
    string? ReadSlots(int port);
    (long WorkingSet, long Private)? Memory(int pid);
    /// <summary>All page files together; null when Windows does not report them.</summary>
    (long Used, long Total)? PageFiles();
    /// <summary>Folder used for the models while no runner names its model file.</summary>
    string DefaultModelFolder { get; }
    (long Free, long Total)? DriveSpace(string root);
    /// <summary>Bytes read from a drive since Windows started.</summary>
    long? DriveBytesRead(string root);
    /// <summary>Hottest ACPI thermal zone in °C. This is a board sensor, not the CPU core temperature.</summary>
    double? ThermalZoneCelsius();
}

/// <summary>One observation of the metrics that are neither GPU nor basic CPU/RAM values. Null = not reported.</summary>
public sealed record HostSnapshot
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public RunnerActivity Activity { get; init; } = RunnerActivity.Unknown("not observed yet");
    /// <summary>Model files by the process id of their runner.</summary>
    public IReadOnlyDictionary<int, string> ModelPaths { get; init; } = new Dictionary<int, string>();
    public int? OllamaProcessCount { get; init; }
    public long? OllamaWorkingSetBytes { get; init; }
    public long? OllamaPrivateBytes { get; init; }
    public long? PageFileUsedBytes { get; init; }
    public long? PageFileTotalBytes { get; init; }
    public string? ModelDrive { get; init; }
    public long? DriveFreeBytes { get; init; }
    public long? DriveTotalBytes { get; init; }
    public double? DriveReadBytesPerSecond { get; init; }
    public double? ThermalZoneCelsius { get; init; }
}

/// <summary>
/// Observes the local Ollama processes, page files and the model drive on a timer thread. It only reads: runners
/// are asked for their state directly, which does not extend the keep-alive of a model and never loads or unloads one.
/// </summary>
public sealed class HostMetricsMonitor : IDisposable
{
    public const int MinIntervalMs = 2000;
    private static readonly TimeSpan ThermalInterval = TimeSpan.FromSeconds(10);

    private readonly IHostProbe _probe;
    private readonly RunnerActivityTracker _tracker = new();
    private readonly Timer _timer;
    private readonly object _gate = new();
    private volatile HostSnapshot _latest = new();
    private volatile string _endpoint;
    private volatile BackendKind _kind = BackendKind.Ollama;
    private int _intervalMs = MinIntervalMs;
    private int _polling;
    private bool _running;
    private string? _modelPath;
    private (string Root, long Bytes, DateTimeOffset At)? _lastRead;
    private (double? Value, DateTimeOffset At)? _thermal;

    public HostMetricsMonitor(string endpoint, IHostProbe? probe = null)
    {
        _endpoint = endpoint;
        _probe = probe ?? new WindowsHostProbe();
        _timer = new Timer(_ => Tick());
    }

    public HostSnapshot Latest => _latest;

    /// <summary>Raised on the timer thread after every observation.</summary>
    public event Action<HostSnapshot>? Sampled;

    public string Endpoint { get => _endpoint; set { _endpoint = value; _modelPath = null; } }

    /// <summary>Kind of server expected behind <see cref="Endpoint"/>.</summary>
    public BackendKind Kind { get => _kind; set { _kind = value; _modelPath = null; } }

    public int IntervalMs
    {
        get => _intervalMs;
        set
        {
            lock (_gate)
            {
                _intervalMs = Math.Max(MinIntervalMs, value);
                if (_running) _timer.Change(_intervalMs, _intervalMs);
            }
        }
    }

    public void Start()
    {
        lock (_gate) { _running = true; _timer.Change(0, _intervalMs); }
    }

    public void Stop()
    {
        lock (_gate) { _running = false; _timer.Change(Timeout.Infinite, Timeout.Infinite); }
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1) return; // never overlap
        try
        {
            _latest = Observe(DateTimeOffset.Now);
            Sampled?.Invoke(_latest);
        }
        catch { /* telemetry must never take the application down; keep the previous snapshot */ }
        finally { Volatile.Write(ref _polling, 0); }
    }

    /// <summary>Takes one observation. A source that fails leaves its own values empty and no others.</summary>
    internal HostSnapshot Observe(DateTimeOffset now)
    {
        var local = OllamaServerControl.IsLocal(_endpoint);
        var kind = _kind;
        var ollama = local ? Safe(() => kind == BackendKind.Basalt ? _probe.FindBasalt(_endpoint) : _probe.FindOllama(_endpoint)) : null;
        var activity = !local ? _tracker.Unknown(kind == BackendKind.Basalt ? "Basalt runs on another computer" : "Ollama runs on another computer")
            : ollama is null ? _tracker.Unknown(kind == BackendKind.Basalt ? "no local Basalt process found" : "no local Ollama process found")
            : ObserveRunners(ollama, now);

        var memory = ollama?.Runners.Select(r => r.Pid).Prepend(ollama.ServerPid)
            .Select(pid => Safe(() => _probe.Memory(pid))).ToList();
        // A partial sum would look like a measurement, so one unreadable process empties the figure.
        var memoryKnown = memory is not null && memory.All(m => m is not null);

        var pageFiles = Safe(_probe.PageFiles);
        if (_thermal is not { } thermal || now - thermal.At >= ThermalInterval)
            _thermal = thermal = (Safe(_probe.ThermalZoneCelsius), now);

        _modelPath = ollama?.Runners.Select(r => r.ModelPath).FirstOrDefault(p => p is not null) ?? _modelPath;
        var root = local ? Safe(() => Path.GetPathRoot(_modelPath ?? (kind == BackendKind.Basalt ? null : _probe.DefaultModelFolder))) : null;
        if (string.IsNullOrEmpty(root)) root = null;
        var space = root is null ? null : Safe(() => _probe.DriveSpace(root));

        return new HostSnapshot
        {
            Timestamp = now,
            Activity = activity,
            ModelPaths = ollama?.Runners.Where(r => r.ModelPath is not null).DistinctBy(r => r.Pid).ToDictionary(r => r.Pid, r => r.ModelPath!) ?? new(),
            OllamaProcessCount = memory?.Count,
            OllamaWorkingSetBytes = memoryKnown ? memory!.Sum(m => m!.Value.WorkingSet) : null,
            OllamaPrivateBytes = memoryKnown ? memory!.Sum(m => m!.Value.Private) : null,
            PageFileUsedBytes = pageFiles?.Used,
            PageFileTotalBytes = pageFiles?.Total,
            ModelDrive = root,
            DriveFreeBytes = space?.Free,
            DriveTotalBytes = space?.Total,
            DriveReadBytesPerSecond = root is null ? null : ReadSpeed(root, now),
            ThermalZoneCelsius = thermal.Value,
        };
    }

    private RunnerActivity ObserveRunners(OllamaProcesses ollama, DateTimeOffset now)
    {
        var observed = new List<(int, IReadOnlyList<RunnerSlot>)>();
        foreach (var runner in ollama.Runners.DistinctBy(r => r.Port ?? -r.Pid)) // Basalt engines share one port
        {
            if (runner.Port is not int port) return _tracker.Unknown("this model's runner does not report its activity");
            var json = Safe(() => _probe.ReadSlots(port));
            if (json is null || RunnerActivityTracker.Parse(json) is not { } slots)
                return _tracker.Unknown("the model runner did not report its activity");
            observed.Add((runner.Pid, slots));
        }
        return _tracker.Observe(observed, now);
    }

    private double? ReadSpeed(string root, DateTimeOffset now)
    {
        var bytes = Safe(() => _probe.DriveBytesRead(root));
        var last = _lastRead;
        _lastRead = bytes is long current ? (root, current, now) : null;
        if (bytes is not long b || last is not { } l || l.Root != root || b < l.Bytes) return null;
        var seconds = (now - l.At).TotalSeconds;
        return seconds > 0 ? (b - l.Bytes) / seconds : null;
    }

    private static T? Safe<T>(Func<T?> read)
    {
        try { return read(); }
        catch (Exception ex) { Debug.WriteLine(ex.Message); return default; }
    }

    public void Dispose()
    {
        Stop();
        _timer.Dispose();
    }
}
