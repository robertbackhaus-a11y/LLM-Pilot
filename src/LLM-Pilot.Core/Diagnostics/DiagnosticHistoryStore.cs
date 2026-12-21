using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Models;

namespace LLM_Pilot.Core.Diagnostics;

/// <summary>
/// DG06: one observed state change of one rule - the rule left a state and entered a new one.
/// <see cref="StartedAt"/> is when the new state was first observed, <see cref="EndedAt"/> when the rule
/// left it (null while the state is still the current one). Missing measurements stay <c>null</c> and are
/// never written as 0, so "no data" can never be read as "zero" later on.
/// </summary>
public sealed class DiagnosticTransition
{
    /// <summary>Rule that produced the state, e.g. "DG02.gpu.compute".</summary>
    public string RuleId { get; set; } = "";

    /// <summary>Target kind of the rule ("host", "gpu", "backend").</summary>
    public string TargetKind { get; set; } = "";

    /// <summary>Target identity (GPU index or backend id); empty when the target carries no id.</summary>
    public string TargetId { get; set; } = "";

    /// <summary>Confirmed / Suspected / NotDetermineable - the labelling is kept, never collapsed.</summary>
    public DiagnosticFindingStatus Status { get; set; }

    /// <summary>Language-neutral key of the plain-language statement.</summary>
    public string MessageKey { get; set; } = "";

    /// <summary>Local time when the state began (first observation of it).</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Local time when the state ended; null while it is still the current state.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>Measurements that triggered the transition; null value = not reported.</summary>
    public Dictionary<string, double?> Values { get; set; } = new();

    /// <summary>Number of samples actually observed for the rule (never an interpolated count).</summary>
    public int SampleCount { get; set; }

    /// <summary>Documented reason for an N state (missing source, sample below minimum, ...).</summary>
    public string? Note { get; set; }

    /// <summary>Duration in seconds between <see cref="StartedAt"/> and <see cref="EndedAt"/>; null while open.</summary>
    [JsonIgnore]
    public double? DurationSeconds =>
        EndedAt is DateTimeOffset end ? (end - StartedAt).TotalSeconds : (double?)null;

    /// <summary>Stable identity of the rule/target pair this transition belongs to.</summary>
    [JsonIgnore]
    public string StateKey => RuleId + "|" + TargetKind + "|" + TargetId;
}

/// <summary>Whole persisted transition file: schema version plus the transitions, oldest first.</summary>
public sealed class DiagnosticHistoryDocument
{
    public int Version { get; set; } = DiagnosticHistoryStore.Version;
    public List<DiagnosticTransition> Transitions { get; set; } = new();
}

/// <summary>
/// DG06: persistent store of diagnostic state transitions in %APPDATA%\LLM-Pilot\diagnostic-history.json.
/// Conventions are the ones of <see cref="LLM_Pilot.Core.Metrics.InferenceSampleStore"/>: indented JSON, atomic
/// write via a .tmp file and <see cref="File.Move"/>, and an unparseable file is preserved as "&lt;path&gt;.defekt"
/// instead of being overwritten. Retention is bounded by a maximum transition count and a maximum age; a
/// transition that is still open (no <see cref="DiagnosticTransition.EndedAt"/>) is never pruned by age alone,
/// because its end has not been observed yet - an unobserved end stays unobserved instead of becoming a value.
/// </summary>
public static class DiagnosticHistoryStore
{
    public const int Version = 1;

    /// <summary>Default upper bound of kept transitions (oldest are dropped first).</summary>
    public const int DefaultMaxTransitions = 2000;

    /// <summary>Default retention age in days; 0 means "keep everything".</summary>
    public const int DefaultMaxAgeDays = 30;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "diagnostic-history.json");

    /// <summary>
    /// Loads the transitions. A missing file yields an empty document; a file that cannot be parsed is kept as
    /// "&lt;path&gt;.defekt" and an empty document is returned - user data is never destroyed.
    /// </summary>
    public static DiagnosticHistoryDocument Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new DiagnosticHistoryDocument();
        try
        {
            var doc = JsonSerializer.Deserialize<DiagnosticHistoryDocument>(File.ReadAllText(path), Options);
            doc ??= new DiagnosticHistoryDocument();
            doc.Transitions ??= new List<DiagnosticTransition>();
            doc.Transitions.RemoveAll(t => t is null);
            doc.Transitions.Sort((a, b) => a.StartedAt.CompareTo(b.StartedAt));
            return doc;
        }
        catch (JsonException)
        {
            try { File.Copy(path, path + ".defekt", overwrite: true); } catch { }
            return new DiagnosticHistoryDocument();
        }
        catch (IOException)
        {
            return new DiagnosticHistoryDocument();
        }
    }

    /// <summary>Writes the document atomically; the previous file is replaced only after the tmp write succeeded.</summary>
    public static void Save(DiagnosticHistoryDocument document, string? path = null)
    {
        path ??= DefaultPath;
        document.Transitions ??= new List<DiagnosticTransition>();
        document.Version = Version;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(document, Options));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// Retention: drops transitions that are older than <paramref name="maxAgeDays"/> days or that exceed
    /// <paramref name="maxTransitions"/> (oldest first). A transition without an observed end is kept, so an
    /// unobserved end never turns into a measured duration. Returns the number of removed transitions.
    /// </summary>
    public static int Prune(DiagnosticHistoryDocument document, DateTimeOffset now,
        int maxAgeDays = DefaultMaxAgeDays, int maxTransitions = DefaultMaxTransitions)
    {
        if (document?.Transitions is null) return 0;
        int before = document.Transitions.Count;
        if (maxAgeDays > 0)
        {
            var cutoff = now.AddDays(-maxAgeDays);
            document.Transitions.RemoveAll(t => t.EndedAt is DateTimeOffset end && end < cutoff);
        }
        if (maxTransitions > 0 && document.Transitions.Count > maxTransitions)
        {
            var keep = document.Transitions.Count - maxTransitions;
            // Open transitions are the newest ones per state, so they survive the count bound.
            var dropped = document.Transitions.GetRange(0, keep).Where(t => t.EndedAt is not null).ToList();
            foreach (var t in dropped) document.Transitions.Remove(t);
            while (document.Transitions.Count > maxTransitions)
            {
                var oldestClosedIndex = -1;
                for (int i = 0; i < document.Transitions.Count; i++)
                    if (document.Transitions[i].EndedAt is not null) { oldestClosedIndex = i; break; }
                if (oldestClosedIndex < 0) break;
                document.Transitions.RemoveAt(oldestClosedIndex);
            }
        }
        return before - document.Transitions.Count;
    }

    /// <summary>Transitions of one rule/target pair, oldest first.</summary>
    public static List<DiagnosticTransition> Select(DiagnosticHistoryDocument? document, string ruleId, string targetKind = "", string targetId = "")
        => document?.Transitions?.Where(t => t is not null
            && string.Equals(t.RuleId, ruleId, StringComparison.Ordinal)
            && string.Equals(t.TargetKind, targetKind, StringComparison.Ordinal)
            && string.Equals(t.TargetId, targetId, StringComparison.Ordinal)).ToList()
           ?? new List<DiagnosticTransition>();

    /// <summary>All transitions, oldest first.</summary>
    public static List<DiagnosticTransition> SelectAll(DiagnosticHistoryDocument? document) =>
        document?.Transitions?.Where(t => t is not null).OrderBy(t => t.StartedAt).ToList()
        ?? new List<DiagnosticTransition>();
}

/// <summary>
/// DG06: turns a set of current findings into state transitions. Only actual changes are recorded: a state
/// that stays the same produces no new transition, it only keeps the open one open. Nothing is recorded for a
/// rule that was not evaluated in this pass, so an unobserved period stays an unobserved period.
/// </summary>
public sealed class DiagnosticHistoryRecorder
{
    private readonly Dictionary<string, DiagnosticTransition> _open = new(StringComparer.Ordinal);

    /// <summary>
    /// Records the transitions implied by <paramref name="findings"/> at <paramref name="now"/> and appends them
    /// to <paramref name="document"/>. Returns the newly appended transitions, oldest first.
    /// </summary>
    public List<DiagnosticTransition> Record(DiagnosticHistoryDocument document, IEnumerable<DiagnosticFinding> findings, DateTimeOffset now)
    {
        var appended = new List<DiagnosticTransition>();
        if (document is null || findings is null) return appended;
        document.Transitions ??= new List<DiagnosticTransition>();

        foreach (var finding in findings)
        {
            if (finding is null) continue;
            var key = finding.RuleId + "|" + finding.Target.Kind + "|" + finding.Target.Id;
            if (_open.TryGetValue(key, out var open) && open.Status == finding.Status)
            {
                // Same state: the trigger values are refreshed, but no new state is invented.
                open.Values = new Dictionary<string, double?>(finding.Values, StringComparer.Ordinal);
                open.SampleCount = finding.SampleCount;
                continue;
            }

            if (open is not null)
            {
                open.EndedAt = now;
                appended.Add(open);
            }

            var transition = new DiagnosticTransition
            {
                RuleId = finding.RuleId,
                TargetKind = finding.Target.Kind,
                TargetId = finding.Target.Id,
                Status = finding.Status,
                MessageKey = finding.MessageKey,
                StartedAt = now,
                EndedAt = null,
                Values = new Dictionary<string, double?>(finding.Values, StringComparer.Ordinal),
                SampleCount = finding.SampleCount,
                Note = finding.NotDetermineableReason,
            };
            _open[key] = transition;
            document.Transitions.Add(transition);
        }

        document.Transitions.Sort((a, b) => a.StartedAt.CompareTo(b.StartedAt));
        return appended;
    }

    /// <summary>Rebuilds the open-state map from an already persisted document (restart survival).</summary>
    public void Restore(DiagnosticHistoryDocument? document)
    {
        _open.Clear();
        if (document?.Transitions is null) return;
        foreach (var t in document.Transitions.Where(t => t is not null && t.EndedAt is null))
            _open[t.StateKey] = t;
    }
}

/// <summary>
/// DG06: builds the CSV export of the persisted diagnostic transitions. UTF-8 with byte-order mark (Excel reads
/// umlauts correctly), a header line that carries the unit of every column, one line per transition. Transitions
/// that are not persisted are not written: a hole in the history stays a hole instead of becoming a row.
/// </summary>
public static class DiagnosticCsvExporter
{
    /// <summary>Column headers of the export, each carrying its unit.</summary>
    public static IReadOnlyList<string> Headers { get; } = new[]
    {
        "rule_id",          // deterministic rule id, e.g. DG02.gpu.compute
        "target_kind",      // host | gpu | backend
        "target_id",        // gpu index or backend id; empty = target carries no id
        "status",           // Confirmed | Suspected | NotDetermineable
        "message_key",      // language-neutral statement key resolved by the UI
        "start",            // local time the state began, ISO-8601
        "end",              // local time the state ended; empty while the state is still open
        "duration_s",       // observed duration in seconds; empty while the state is open
        "sample_count",     // samples actually observed for the rule
        "note",             // documented reason for an N state
        "values",           // trigger measurements as key=value pairs, "|" separated; missing = n/a
    };

    /// <summary>Renders one transition as a single CSV line (without line terminator).</summary>
    public static string FormatEntry(DiagnosticTransition transition, CsvSeparator separator = CsvSeparator.Semicolon)
    {
        if (transition is null) return string.Empty;
        var values = transition.Values is { Count: > 0 }
            ? string.Join("|", transition.Values.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => kv.Key + "=" + (kv.Value.HasValue
                    ? kv.Value.Value.ToString("0.000000", CultureInfo.InvariantCulture)
                    : "n/a")))
            : "n/a";
        var fields = new[]
        {
            transition.RuleId,
            transition.TargetKind,
            transition.TargetId,
            transition.Status.ToString(),
            transition.MessageKey,
            transition.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            transition.EndedAt is DateTimeOffset end
                ? end.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : string.Empty,
            transition.DurationSeconds is double seconds
                ? seconds.ToString("0.000", CultureInfo.InvariantCulture)
                : string.Empty,
            Math.Max(0, transition.SampleCount).ToString(CultureInfo.InvariantCulture),
            transition.Note ?? string.Empty,
            values,
        };
        return string.Join(CharFor(separator), fields.Select(f => Quote(f, separator)));
    }

    /// <summary>Renders the header line (units included).</summary>
    public static string FormatHeader(CsvSeparator separator = CsvSeparator.Semicolon)
        => string.Join(CharFor(separator), Headers.Select(h => Quote(h, separator)));

    /// <summary>Builds the complete CSV text: header line plus one line per persisted transition, oldest first.</summary>
    public static string Build(DiagnosticHistoryDocument? document, CsvSeparator separator = CsvSeparator.Semicolon)
    {
        var sb = new StringBuilder();
        sb.AppendLine(FormatHeader(separator));
        foreach (var t in DiagnosticHistoryStore.SelectAll(document))
            sb.AppendLine(FormatEntry(t, separator));
        return sb.ToString();
    }

    /// <summary>Writes the CSV export to <paramref name="path"/> as UTF-8 with BOM.</summary>
    public static void Write(string path, DiagnosticHistoryDocument? document, CsvSeparator separator = CsvSeparator.Semicolon)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(path, Build(document, separator), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string Quote(string field, CsvSeparator separator)
    {
        var sep = CharFor(separator);
        if (field.IndexOf(sep) < 0 && field.IndexOf('"') < 0 && field.IndexOf('\n') < 0 && field.IndexOf('\r') < 0)
            return field;
        return "\"" + field.Replace("\"", "\"\"") + "\"";
    }

    private static char CharFor(CsvSeparator separator) => EnergyCsvExporter.CharFor(separator);
}
