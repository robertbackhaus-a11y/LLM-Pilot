using System;
using System.Collections.Generic;
using System.Linq;
using LLM_Pilot.Core.Metrics;

namespace LLM_Pilot.Core.Diagnostics;

/// <summary>
/// One observed backend poll result. Availability and latency are kept per backend and are never merged
/// across backends (consistent with <c>PerformanceStats.ByBackend</c>); a backend that was not polled
/// contributes no sample, so an unobserved period never becomes a measurement.
/// </summary>
public sealed record BackendAvailabilitySample
{
    public required string BackendId { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    /// <summary>Availability of this backend at this sample: 1 = reachable, 0 = unreachable. Measured, not averaged across backends.</summary>
    public required bool Available { get; init; }
    /// <summary>Round-trip latency in ms, null when the backend did not report one.</summary>
    public double? LatencyMs { get; init; }
    /// <summary>Consecutive failures reported by the backend monitor at this sample.</summary>
    public int? FailureCount { get; init; }
    /// <summary>Models the backend reported as loaded; empty means "none", null means "not observed".</summary>
    public IReadOnlyList<string>? LoadedModels { get; init; }
}

/// <summary>
/// RT02 data basis for DG05: bounded, per-backend availability and response-time history. Each backend id
/// owns an independent buffer; there is no combined series, so a failing backend cannot change the values of
/// another one.
/// </summary>
public sealed class BackendAvailabilityHistory
{
    private readonly object _gate = new();
    private readonly Dictionary<string, HistoryBuffer> _buffers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<BackendAvailabilitySample>> _samples = new(StringComparer.OrdinalIgnoreCase);

    public BackendAvailabilityHistory(int capacity = 3600, TimeSpan? maxAge = null)
    {
        Capacity = Math.Max(1, capacity);
        MaxAge = maxAge ?? TimeSpan.FromHours(1);
    }

    public int Capacity { get; }
    public TimeSpan MaxAge { get; }

    private HistoryBuffer Buffer(string backendId)
    {
        lock (_gate)
        {
            if (!_buffers.TryGetValue(backendId, out var b))
            {
                b = new HistoryBuffer($"backend-availability:{backendId}", "available", Capacity, MaxAge);
                _buffers[backendId] = b;
                _samples[backendId] = new List<BackendAvailabilitySample>();
            }
            return b;
        }
    }

    /// <summary>Record one poll result of a single backend.</summary>
    public void Record(BackendAvailabilitySample sample)
    {
        if (sample is null || string.IsNullOrWhiteSpace(sample.BackendId)) return;
        var buf = Buffer(sample.BackendId);
        buf.Add(sample.Available ? 1.0 : 0.0, sample.Timestamp);
        lock (_gate)
        {
            if (!_samples.TryGetValue(sample.BackendId, out var list))
            {
                list = new List<BackendAvailabilitySample>();
                _samples[sample.BackendId] = list;
            }
            list.Add(sample);
            var cutoff = sample.Timestamp - MaxAge;
            int first = 0;
            while (first < list.Count && list[first].Timestamp < cutoff) first++;
            if (first > 0) list.RemoveRange(0, first);
            var excess = list.Count - Capacity;
            if (excess > 0) list.RemoveRange(0, excess);
        }
    }

    /// <summary>Availability samples of one backend inside the window, oldest first.</summary>
    public IReadOnlyList<BackendAvailabilitySample> Samples(string backendId, TimeSpan window, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var cutoff = at - window;
        lock (_gate)
            return _samples.TryGetValue(backendId, out var list)
                ? list.Where(s => s.Timestamp >= cutoff).ToList()
                : (IReadOnlyList<BackendAvailabilitySample>)Array.Empty<BackendAvailabilitySample>();
    }

    /// <summary>Backend ids that have at least one sample inside the window.</summary>
    public IReadOnlyList<string> Backends(TimeSpan window, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var cutoff = at - window;
        lock (_gate)
            return _samples.Keys.Where(id => _samples[id].Any(s => s.Timestamp >= cutoff))
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public int Count(string backendId)
    {
        lock (_gate) return _buffers.TryGetValue(backendId, out var b) ? b.Count : 0;
    }

    public void Clear()
    {
        lock (_gate) { _buffers.Clear(); _samples.Clear(); }
    }
}
