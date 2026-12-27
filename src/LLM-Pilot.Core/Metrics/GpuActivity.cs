using System;
using System.Collections.Generic;
using System.Linq;

namespace LLM_Pilot.Core.Metrics;

/// <summary>What the GPU was doing while a piece of energy was measured.</summary>
public enum GpuActivity
{
    /// <summary>No utilisation reading: the energy counts towards the total, but to no state.</summary>
    Unknown,
    /// <summary>The GPU was computing. This includes load of other programs.</summary>
    Active,
    /// <summary>The GPU was idle while at least one model occupied VRAM.</summary>
    IdleLoaded,
    /// <summary>The GPU was idle and no model was loaded.</summary>
    IdleEmpty,
}

/// <summary>Splits GPU energy into computing, idle with a loaded model, and idle without one.</summary>
public static class GpuActivityClassifier
{
    /// <summary>Utilisation from which the GPU counts as computing; the desktop alone stays below it.</summary>
    public const int ActiveUtilizationPercent = 10;

    public static GpuActivity Classify(int? utilizationPercent, bool modelLoaded, bool ownRequestRunning = false)
    {
        if (ownRequestRunning) return GpuActivity.Active;
        if (utilizationPercent is not int util) return GpuActivity.Unknown;
        if (util >= ActiveUtilizationPercent) return GpuActivity.Active;
        return modelLoaded ? GpuActivity.IdleLoaded : GpuActivity.IdleEmpty;
    }
}

/// <summary>Energy, time and cost per GPU state over a set of history entries.</summary>
public sealed record IdleBreakdown
{
    public double ActiveWh { get; init; }
    public double IdleLoadedWh { get; init; }
    public double IdleEmptyWh { get; init; }

    /// <summary>Average power while idle with a loaded model; null when that state was never observed.</summary>
    public double? IdleLoadedWatts { get; init; }
    /// <summary>Average power while idle without a model; null when that state was never observed.</summary>
    public double? IdleEmptyWatts { get; init; }

    /// <summary>Cost of "loaded but idle" in the requested currency.</summary>
    public double IdleLoadedCost { get; init; }

    /// <summary>The same cost per currency, for a period in which the currency was changed.</summary>
    public IReadOnlyDictionary<string, double> IdleLoadedCosts { get; init; } = new Dictionary<string, double>();

    public bool HasData => ActiveWh > 0 || IdleLoadedWh > 0 || IdleEmptyWh > 0;

    /// <summary>
    /// What keeping a model loaded around the clock costs per year at the given price, from the measured idle
    /// power. Null without a measurement.
    /// </summary>
    public double? IdleLoadedCostPerYear(double pricePerKwh)
        => IdleLoadedWatts is double watts ? watts * 24 * 365 / 1000.0 * Math.Max(0, pricePerKwh) : null;

    public static IdleBreakdown From(IEnumerable<EnergyHistoryEntry>? entries, string currency)
    {
        var segments = (entries ?? Enumerable.Empty<EnergyHistoryEntry>()).SelectMany(e => e.PriceSegments).ToList();
        double loadedSeconds = segments.Sum(s => s.IdleLoadedSeconds);
        double emptySeconds = segments.Sum(s => s.IdleEmptySeconds);
        double loadedWh = segments.Sum(s => s.IdleLoadedWh);
        double emptyWh = segments.Sum(s => s.IdleEmptyWh);
        return new IdleBreakdown
        {
            ActiveWh = segments.Sum(s => s.ActiveWh),
            IdleLoadedWh = loadedWh,
            IdleEmptyWh = emptyWh,
            IdleLoadedWatts = loadedSeconds > 0 ? loadedWh * 3600 / loadedSeconds : null,
            IdleEmptyWatts = emptySeconds > 0 ? emptyWh * 3600 / emptySeconds : null,
            IdleLoadedCosts = segments.Where(s => s.IdleLoadedWh > 0).GroupBy(s => s.Currency)
                .ToDictionary(g => g.Key, g => g.Sum(s => s.IdleLoadedWh / 1000.0 * s.PricePerKwh)),
            IdleLoadedCost = segments.Where(s => s.Currency == currency).Sum(s => s.IdleLoadedWh / 1000.0 * s.PricePerKwh),
        };
    }
}

/// <summary>
/// Tracks how long the loaded models have been unused, for display only: LLM-PILOT never unloads a model on
/// its own. Two signals count as use: GPU utilisation, and a moved keep-alive deadline, which Ollama pushes
/// forward with every request.
/// </summary>
public sealed class IdleModelWatcher
{
    private readonly Dictionary<string, DateTimeOffset?> _deadlines = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset? _idleSince;

    /// <summary>How long the loaded models have been unused; null while none is loaded or the GPU computes.</summary>
    public TimeSpan? IdleFor(DateTimeOffset now) => _idleSince is DateTimeOffset since ? now - since : null;

    /// <summary>Feeds one observation. <paramref name="models"/> are the models that currently occupy VRAM.</summary>
    public void Observe(DateTimeOffset now, GpuActivity activity, IReadOnlyList<(string Name, DateTimeOffset? ExpiresAt)> models)
    {
        var used = activity is GpuActivity.Active or GpuActivity.Unknown;
        foreach (var (name, expires) in models)
        {
            // A second of tolerance: rounding of the reported deadline is not a request.
            if (!_deadlines.TryGetValue(name, out var known)
                || (expires - known)?.Duration() > TimeSpan.FromSeconds(1)
                || expires.HasValue != known.HasValue)
                used = true;
            _deadlines[name] = expires;
        }
        foreach (var gone in _deadlines.Keys.Where(k => models.All(m => !string.Equals(m.Name, k, StringComparison.OrdinalIgnoreCase))).ToList())
            _deadlines.Remove(gone);

        if (models.Count == 0) { _idleSince = null; return; }
        if (used) { _idleSince = activity == GpuActivity.Active ? null : now; return; }
        _idleSince ??= now;
    }
}
