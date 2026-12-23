using System;
using System.Collections.Generic;
using System.Linq;

namespace LLM_Pilot.Core.Diagnostics;

/// <summary>
/// What was observed between two consecutive <c>/api/ps</c> polls.
/// </summary>
public enum LifecycleTransition
{
    /// <summary>The model was absent in the previous poll and present in this one.</summary>
    Load,
    /// <summary>The model was present in the previous poll and absent in this one.</summary>
    Unload,
}

/// <summary>
/// One observed state change. <see cref="VramDeltaBytes"/> and <see cref="VisibleFor"/> are null when the
/// source did not provide them - they are never filled with 0.
/// </summary>
public sealed record ModelLifecycleEvent
{
    public required string Model { get; init; }
    public required LifecycleTransition Transition { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    /// <summary>VRAM the backend reported for this model at the moment of the transition, when reported.</summary>
    public long? VramBytes { get; init; }
    /// <summary>Change of VRAM caused by this transition, when both observations carried a size.</summary>
    public long? VramDeltaBytes { get; init; }
    /// <summary>How long the model stayed loaded between the two polls that bracketed an unload; null when unknown.</summary>
    public TimeSpan? VisibleFor { get; init; }
    /// <summary>Keep-alive expiry reported by the backend for the last observation of this model, when reported.</summary>
    public DateTimeOffset? KeepAliveExpiresAt { get; init; }
}

/// <summary>
/// RT01 data basis for DG04: bounded record of observed model load/unload transitions, derived only from
/// consecutive <c>/api/ps</c> observations. Nothing is inferred between polls: a model that is loaded and
/// unloaded again inside one polling interval is invisible here, and that limitation is documented rather
/// than hidden (<see cref="PollingLimitation"/>).
/// </summary>
public sealed class ModelLifecycleHistory
{
    /// <summary>
    /// Documented polling boundary: transitions are detected only between two consecutive polls, so an
    /// unload shorter than the polling interval cannot be observed and is never counted.
    /// </summary>
    public const string PollingLimitation =
        "Transitions are observed only between two consecutive /api/ps polls; a load+unload inside one " +
        "polling interval is invisible and is not counted as a transition.";

    private readonly object _gate = new();
    private readonly List<ModelLifecycleEvent> _events = new();
    private int _polls;
    private readonly Dictionary<string, Observation> _previous = new(StringComparer.OrdinalIgnoreCase);

    public ModelLifecycleHistory(int capacity = 512, TimeSpan? maxAge = null)
    {
        Capacity = Math.Max(1, capacity);
        MaxAge = maxAge ?? TimeSpan.FromHours(1);
    }

    public int Capacity { get; }
    public TimeSpan MaxAge { get; }

    private sealed class Observation
    {
        public long? VramBytes;
        public DateTimeOffset FirstSeen { get; set; }
        public DateTimeOffset LastSeen { get; set; }
        public DateTimeOffset? ExpiresAt { get; set; }
    }

    /// <summary>Number of observed polls since the start, with or without a transition.</summary>
    public int Polls { get { lock (_gate) return _polls; } }

    /// <summary>Total number of recorded transitions (bounded).</summary>
    public int Count { get { lock (_gate) return _events.Count; } }

    /// <summary>Copy of the recorded transitions, oldest first.</summary>
    public IReadOnlyList<ModelLifecycleEvent> Events
    {
        get { lock (_gate) return _events.ToList(); }
    }

    /// <summary>
    /// Record one poll result. <paramref name="loadedModels"/> are exactly the models the backend reported as
    /// loaded; an empty (non-null) list means "none loaded", a null list means "not observed" and records
    /// nothing at all.
    /// </summary>
    public void Record(IEnumerable<string> loadedModels, DateTimeOffset timestamp, IEnumerable<(string Model, long? VramBytes, DateTimeOffset? ExpiresAt)>? details = null)
    {
        if (loadedModels is null) return; // not observed - never treated as "nothing loaded"
        var names = new HashSet<string>(loadedModels.Where(n => !string.IsNullOrWhiteSpace(n)), StringComparer.OrdinalIgnoreCase);
        var detailMap = new Dictionary<string, (long? Vram, DateTimeOffset? Expires)>(StringComparer.OrdinalIgnoreCase);
        if (details is not null)
            foreach (var (model, vram, expires) in details)
                if (!string.IsNullOrWhiteSpace(model)) detailMap[model] = (vram, expires);

        List<ModelLifecycleEvent> produced = new();
        lock (_gate)
        {
            _polls++;
            foreach (var name in names)
            {
                var isNew = !_previous.ContainsKey(name);
                if (!_previous.TryGetValue(name, out var obs))
                {
                    obs = new Observation { FirstSeen = timestamp, LastSeen = timestamp };
                    _previous[name] = obs;
                }
                obs.LastSeen = timestamp;
                var (vram, expires) = detailMap.TryGetValue(name, out var d) ? d : (null, null);
                if (vram is long v) obs.VramBytes = v;
                if (expires is DateTimeOffset e) obs.ExpiresAt = e;
                if (!isNew) continue; // still loaded: no transition
                produced.Add(new ModelLifecycleEvent
                {
                    Model = name,
                    Transition = LifecycleTransition.Load,
                    Timestamp = timestamp,
                    VramBytes = vram,
                    VramDeltaBytes = vram,
                    KeepAliveExpiresAt = obs.ExpiresAt,
                });
            }

            foreach (var name in _previous.Keys.ToList())
            {
                if (names.Contains(name)) continue;
                var obs = _previous[name];
                _previous.Remove(name);
                produced.Add(new ModelLifecycleEvent
                {
                    Model = name,
                    Transition = LifecycleTransition.Unload,
                    Timestamp = timestamp,
                    VramBytes = null,
                    VramDeltaBytes = obs.VramBytes is long v ? -v : null,
                    VisibleFor = timestamp - obs.FirstSeen,
                    KeepAliveExpiresAt = obs.ExpiresAt,
                });
            }

            _events.AddRange(produced);
            Prune(timestamp);
        }
    }

    private void Prune(DateTimeOffset now)
    {
        var cutoff = now - MaxAge;
        int first = 0;
        while (first < _events.Count && _events[first].Timestamp < cutoff) first++;
        if (first > 0) _events.RemoveRange(0, first);
        var excess = _events.Count - Capacity;
        if (excess > 0) _events.RemoveRange(0, excess);
    }

    /// <summary>Transitions of one model inside the window, oldest first.</summary>
    public IReadOnlyList<ModelLifecycleEvent> TransitionsOf(string model, TimeSpan window, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var cutoff = at - window;
        lock (_gate)
            return _events.Where(e => string.Equals(e.Model, model, StringComparison.OrdinalIgnoreCase) && e.Timestamp >= cutoff).ToList();
    }

    /// <summary>All transitions inside the window, oldest first.</summary>
    public IReadOnlyList<ModelLifecycleEvent> Transitions(TimeSpan window, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var cutoff = at - window;
        lock (_gate) return _events.Where(e => e.Timestamp >= cutoff).ToList();
    }

    /// <summary>Distinct models that changed state inside the window.</summary>
    public IReadOnlyList<string> Models(TimeSpan window, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var cutoff = at - window;
        lock (_gate)
            return _events.Where(e => e.Timestamp >= cutoff).Select(e => e.Model)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void Clear()
    {
        lock (_gate) { _events.Clear(); _previous.Clear(); _polls = 0; }
    }
}
