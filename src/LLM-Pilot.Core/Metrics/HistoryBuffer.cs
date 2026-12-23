using System;
using System.Collections.Generic;

namespace LLM_Pilot.Core.Metrics;

/// <summary>One timestamped measurement.</summary>
public readonly record struct MetricSample(DateTimeOffset Timestamp, double Value);

/// <summary>
/// Bounded, time-pruned series of samples. Capacity is fixed (the longest supported window at the
/// fastest sampling rate), so memory never grows without limit: on every <see cref="Add"/> the buffer
/// drops samples older than <see cref="MaxAge"/> and, if the capacity is still exceeded, the oldest ones.
/// Sampling is done by <see cref="MetricsHistory"/> on the hardware monitor thread, never by the UI.
/// </summary>
public sealed class HistoryBuffer
{
    private readonly object _gate = new();
    private readonly List<MetricSample> _samples = new();

    public HistoryBuffer(string name, string unit, int capacity, TimeSpan maxAge)
    {
        Name = name;
        Unit = unit;
        Capacity = Math.Max(16, capacity);
        MaxAge = maxAge;
    }

    public string Name { get; }
    public string Unit { get; }
    public int Capacity { get; }
    public TimeSpan MaxAge { get; }

    /// <summary>
    /// Raised after a sample was stored, on the thread that added it. Consumers that need a running total
    /// (energy) must use this instead of re-reading the bounded window, which forgets old samples.
    /// </summary>
    public event Action<MetricSample>? Added;

    /// <summary>Append a value; the buffer stays bounded.</summary>
    public void Add(double value, DateTimeOffset? timestamp = null)
    {
        if (double.IsNaN(value)) return; // "not reported" is not a measurement
        var ts = timestamp ?? DateTimeOffset.Now;
        lock (_gate)
        {
            _samples.Add(new MetricSample(ts, value));
            Prune(ts);
        }
        Added?.Invoke(new MetricSample(ts, value));
    }

    private void Prune(DateTimeOffset now)
    {
        var cutoff = now - MaxAge;
        int first = 0;
        while (first < _samples.Count && _samples[first].Timestamp < cutoff) first++;
        if (first > 0) _samples.RemoveRange(0, first);
        var excess = _samples.Count - Capacity;
        if (excess > 0) _samples.RemoveRange(0, excess);
    }

    public int Count
    {
        get { lock (_gate) return _samples.Count; }
    }

    /// <summary>Copy of the samples not older than <paramref name="window"/> (newest last).</summary>
    public List<MetricSample> Window(TimeSpan window)
    {
        var now = DateTimeOffset.Now;
        lock (_gate)
        {
            Prune(now);
            if (_samples.Count == 0) return new List<MetricSample>(0);
            var cutoff = now - window;
            int first = 0;
            while (first < _samples.Count && _samples[first].Timestamp < cutoff) first++;
            var result = new List<MetricSample>(_samples.Count - first);
            for (int i = first; i < _samples.Count; i++) result.Add(_samples[i]);
            return result;
        }
    }

    /// <summary>Copy of every sample still held, oldest first (no pruning against the wall clock).</summary>
    public List<MetricSample> Snapshot()
    {
        lock (_gate) return new List<MetricSample>(_samples);
    }

    /// <summary>Mean of the values inside <paramref name="window"/>; null when nothing was recorded.</summary>
    public double? Average(TimeSpan window)
    {
        var samples = Window(window);
        if (samples.Count == 0) return null;
        double sum = 0;
        foreach (var s in samples) sum += s.Value;
        return sum / samples.Count;
    }

    public double? Max(TimeSpan window)
    {
        var samples = Window(window);
        if (samples.Count == 0) return null;
        double max = double.NegativeInfinity;
        foreach (var s in samples) if (s.Value > max) max = s.Value;
        return max;
    }

    public void Clear()
    {
        lock (_gate) _samples.Clear();
    }
}
