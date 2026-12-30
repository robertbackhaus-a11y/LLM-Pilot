using System;
using System.Collections.Generic;
using System.Linq;

namespace LLM_Pilot.Core.Diagnostics;

/// <summary>
/// DG04/DG05 runtime rules applied per backend. The scope never merges two backends: every finding carries the
/// backend id it was measured on, and a backend with too few samples stays an "N" finding instead of inheriting
/// the value of another backend. The model lifecycle history belongs to exactly one backend (the one whose
/// endpoint produced it); the availability history is keyed per backend id and is therefore the natural source
/// of the backend list.
/// </summary>
public sealed class BackendDiagnosticScope
{
    private readonly RuntimeThresholds _thresholds;
    private readonly ModelLifecycleHistory? _lifecycle;
    private readonly BackendAvailabilityHistory? _availability;
    private readonly string _lifecycleBackendId;

    /// <param name="thresholds">Clamped DG04/DG05 thresholds (window, minimum sample count).</param>
    /// <param name="lifecycle">Model lifecycle transitions of <paramref name="lifecycleBackendId"/>; may be null.</param>
    /// <param name="availability">Per-backend availability samples; may be null.</param>
    /// <param name="lifecycleBackendId">Backend id that owns <paramref name="lifecycle"/>; "" means "not observed".</param>
    public BackendDiagnosticScope(RuntimeThresholds thresholds, ModelLifecycleHistory? lifecycle,
        BackendAvailabilityHistory? availability, string lifecycleBackendId = "")
    {
        _thresholds = thresholds ?? throw new ArgumentNullException(nameof(thresholds));
        _lifecycle = lifecycle;
        _availability = availability;
        _lifecycleBackendId = lifecycleBackendId ?? "";
    }

    public RuntimeThresholds Thresholds => _thresholds;

    /// <summary>
    /// Backend ids observed in the window: every id the availability history holds samples for, plus the owner of
    /// the lifecycle history (it can be a backend that is currently not answering, and that must stay visible).
    /// </summary>
    public IReadOnlyList<string> BackendIds()
    {
        var ids = new List<string>();
        if (_availability is not null)
            ids.AddRange(_availability.Backends(_thresholds.Window));
        if (!string.IsNullOrEmpty(_lifecycleBackendId) && !ids.Contains(_lifecycleBackendId, StringComparer.OrdinalIgnoreCase))
            ids.Add(_lifecycleBackendId);
        return ids
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// True for a backend that is not the active one and did not answer its latest poll: it is switched off on
    /// purpose rather than failing. The active backend is never unused, so its outage always stays visible.
    /// </summary>
    public bool IsUnused(string backendId)
        => _lifecycleBackendId.Length > 0
            && !string.Equals(backendId, _lifecycleBackendId, StringComparison.OrdinalIgnoreCase)
            && _availability?.Samples(backendId, _thresholds.Window).LastOrDefault() is { Available: false };

    /// <summary>
    /// Evaluate the four runtime rules for every observed backend. Findings are ordered by backend id and then by
    /// rule id so the UI shows a stable, grouped list.
    /// </summary>
    public IReadOnlyList<DiagnosticFinding> Evaluate()
    {
        var findings = new List<DiagnosticFinding>();
        foreach (var id in BackendIds())
        {
            if (_lifecycle is not null && string.Equals(id, _lifecycleBackendId, StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(RuntimeDiagnosticRules.Thrashing(_thresholds, _lifecycle, id));
                findings.Add(RuntimeDiagnosticRules.UnusedModelVram(_thresholds, _lifecycle, id));
            }
            findings.Add(RuntimeDiagnosticRules.BackendAvailability(_thresholds, _availability ?? new BackendAvailabilityHistory(), id));
            findings.Add(RuntimeDiagnosticRules.BackendLatency(_thresholds, _availability ?? new BackendAvailabilityHistory(), id));
        }
        return findings;
    }
}
