using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Diagnostics;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Models;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// DG06: persistence of diagnostic state transitions (JSON under %APPDATA%\LLM-Pilot), retention,
/// restart survival, corrupt files, the "never a measurement" rule for missing values, the CSV export and
/// the idempotent migration of a v0.8.0 configuration.
/// </summary>
public sealed class DiagnosticHistoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "llmpilot-dg06-" + Guid.NewGuid().ToString("N"));

    public DiagnosticHistoryTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string Path_(string name) => Path.Combine(_dir, name);

    private static DiagnosticFinding Finding(string ruleId, DiagnosticTarget target,
        DiagnosticFindingStatus status, int samples, Dictionary<string, double?>? values = null)
        => new()
        {
            RuleId = ruleId,
            Target = target,
            Status = status,
            MessageKey = "diag.test",
            Values = values ?? new Dictionary<string, double?>(),
            SampleCount = samples,
        };

    // ---- persistence / restart ----

    [Fact]
    public void Save_Then_Load_RoundTrips_Transitions_With_MissingValues_Staying_Null()
    {
        var path = Path_("diagnostic-history.json");
        var doc = new DiagnosticHistoryDocument();
        var t = new DiagnosticTransition
        {
            RuleId = "DG02.gpu.compute",
            TargetKind = "gpu",
            TargetId = "0",
            Status = DiagnosticFindingStatus.Confirmed,
            MessageKey = "diag.gpu.compute.confirmed",
            StartedAt = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero),
            EndedAt = new DateTimeOffset(2026, 1, 1, 10, 5, 0, TimeSpan.Zero),
            Values = new Dictionary<string, double?> { ["gpu"] = 97.5, ["throttle"] = null },
            SampleCount = 42,
        };
        doc.Transitions.Add(t);
        DiagnosticHistoryStore.Save(doc, path);

        var loaded = DiagnosticHistoryStore.Load(path);
        Assert.Single(loaded.Transitions);
        var back = loaded.Transitions[0];
        Assert.Equal("DG02.gpu.compute", back.RuleId);
        Assert.Equal(DiagnosticFindingStatus.Confirmed, back.Status);
        Assert.Equal(42, back.SampleCount);
        // A missing measurement stays missing; it is never read back as 0.
        Assert.True(back.Values["throttle"].HasValue == false);
        Assert.Equal(97.5, back.Values["gpu"]);
        Assert.Equal(300.0, back.DurationSeconds);
    }

    [Fact]
    public void Load_MissingFile_YieldsEmptyDocument_AndDoesNotCreateOne()
    {
        var path = Path_("does-not-exist.json");
        var doc = DiagnosticHistoryStore.Load(path);
        Assert.Empty(doc.Transitions);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Load_CorruptFile_IsPreserved_AndYieldsEmptyDocument()
    {
        var path = Path_("corrupt.json");
        File.WriteAllText(path, "{{{ not json at all", Encoding.UTF8);
        var doc = DiagnosticHistoryStore.Load(path);
        Assert.Empty(doc.Transitions);
        // The broken file is kept as evidence instead of being overwritten silently.
        Assert.True(File.Exists(path + ".defekt"));
        Assert.Contains("not json", File.ReadAllText(path + ".defekt"));
    }

    [Fact]
    public void Restart_RebuildsOpenStates_SoAnOpenStateIsNotClosedTwice()
    {
        var path = Path_("restart.json");
        var now = new DateTimeOffset(2026, 2, 1, 8, 0, 0, TimeSpan.Zero);
        var recorder = new DiagnosticHistoryRecorder();
        var doc = new DiagnosticHistoryDocument();

        recorder.Record(doc, new[] { Finding("DG05.backend.availability", DiagnosticTarget.Backend("ollama"),
            DiagnosticFindingStatus.Confirmed, 30) }, now);
        DiagnosticHistoryStore.Save(doc, path);

        // "restart": a fresh process loads the file and continues recording.
        var reloaded = DiagnosticHistoryStore.Load(path);
        var recorder2 = new DiagnosticHistoryRecorder();
        recorder2.Restore(reloaded);
        recorder2.Record(reloaded, new[] { Finding("DG05.backend.availability", DiagnosticTarget.Backend("ollama"),
            DiagnosticFindingStatus.Confirmed, 31) }, now.AddMinutes(5));

        // The state never changed, so no second transition was invented.
        Assert.Single(reloaded.Transitions);
        Assert.Null(reloaded.Transitions[0].EndedAt);
        Assert.Equal(31, reloaded.Transitions[0].SampleCount);

        // A real state change closes the persisted one and opens a new one.
        recorder2.Record(reloaded, new[] { Finding("DG05.backend.availability", DiagnosticTarget.Backend("ollama"),
            DiagnosticFindingStatus.NotDetermineable, 3) }, now.AddMinutes(10));
        Assert.Equal(2, reloaded.Transitions.Count);
        Assert.Equal(600.0, reloaded.Transitions[0].DurationSeconds);
        Assert.Null(reloaded.Transitions[1].EndedAt);
    }

    [Fact]
    public void Recorder_DoesNotRecord_ForRulesThatWereNotEvaluated()
    {
        var doc = new DiagnosticHistoryDocument();
        var recorder = new DiagnosticHistoryRecorder();
        var now = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

        recorder.Record(doc, new[] { Finding("DG03.ram.pressure", DiagnosticTarget.Host,
            DiagnosticFindingStatus.Confirmed, 30) }, now);
        // Next pass the rule is not evaluated at all (no data): nothing is appended and nothing is closed.
        recorder.Record(doc, Array.Empty<DiagnosticFinding>(), now.AddMinutes(30));

        Assert.Single(doc.Transitions);
        Assert.Null(doc.Transitions[0].EndedAt);
    }

    // ---- retention ----

    [Fact]
    public void Prune_Retention_Age_DropsOnlyClosedTransitions()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var doc = new DiagnosticHistoryDocument();
        doc.Transitions.Add(Closed("DG02.gpu.compute", now.AddDays(-40), now.AddDays(-39)));
        doc.Transitions.Add(Closed("DG02.gpu.compute", now.AddDays(-5), now.AddDays(-4)));
        doc.Transitions.Add(Open("DG02.gpu.compute", now.AddHours(-5)));

        int removed = DiagnosticHistoryStore.Prune(doc, now, maxAgeDays: 30, maxTransitions: 0);
        Assert.Equal(1, removed);
        Assert.Equal(2, doc.Transitions.Count);
        // Only the closed state that ended before the cutoff is gone; the open state survives even
        // though it started outside the window, so an unobserved end never becomes a measured duration.
        Assert.DoesNotContain(doc.Transitions, t => t.EndedAt is DateTimeOffset e && e < now.AddDays(-30));
        Assert.Single(doc.Transitions.Where(t => t.EndedAt is null));
        Assert.Equal(now.AddHours(-5), doc.Transitions.Single(t => t.EndedAt is null).StartedAt);
    }

    [Fact]
    public void Prune_CountBound_DropsOldestClosedButNeverAnOpenTransition()
    {
        var now = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var doc = new DiagnosticHistoryDocument();
        for (int i = 0; i < 10; i++)
            doc.Transitions.Add(Closed("DG02.gpu.compute", now.AddMinutes(i * 10), now.AddMinutes(i * 10 + 5)));
        doc.Transitions.Add(Open("DG02.gpu.compute", now.AddMinutes(200)));

        int removed = DiagnosticHistoryStore.Prune(doc, now.AddMinutes(400), maxAgeDays: 0, maxTransitions: 5);
        Assert.Equal(6, removed); // 11 kept down to the bound of 5
        Assert.Equal(5, doc.Transitions.Count);
        Assert.Single(doc.Transitions.Where(t => t.EndedAt is null));
        // The kept ones are the newest states, oldest first.
        var starts = doc.Transitions.Select(t => t.StartedAt).ToList();
        Assert.Equal(starts.OrderBy(s => s).ToList(), starts);
    }

    [Fact]
    public void Prune_ZeroBounds_KeepEverything()
    {
        var now = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var doc = new DiagnosticHistoryDocument();
        for (int i = 0; i < 50; i++) doc.Transitions.Add(Closed("DG04.thrashing", now.AddDays(-400).AddDays(i), now.AddDays(-400).AddDays(i).AddMinutes(1)));
        Assert.Equal(0, DiagnosticHistoryStore.Prune(doc, now, maxAgeDays: 0, maxTransitions: 0));
        Assert.Equal(50, doc.Transitions.Count);
    }

    // ---- CSV export ----

    [Fact]
    public void Csv_Header_Carries_Units_For_Every_Column()
    {
        var header = DiagnosticCsvExporter.FormatHeader();
        var fields = header.Split(';');
        Assert.Equal(DiagnosticCsvExporter.Headers.Count, fields.Length);
        Assert.Contains("duration_s", header);
        Assert.Contains("sample_count", header);
        Assert.Contains("start", header);
        Assert.Contains("end", header);
    }

    [Fact]
    public void Csv_OpenState_HasEmptyEndAndDuration_MissingValuesAreNA()
    {
        var t = Open("DG02.gpu.compute", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        t.Values = new Dictionary<string, double?> { ["gpu"] = null };
        var line = DiagnosticCsvExporter.FormatEntry(t);
        var fields = line.Split(';');
        Assert.Equal("DG02.gpu.compute", fields[0]);
        Assert.Equal(string.Empty, fields[6]);   // end
        Assert.Equal(string.Empty, fields[7]);   // duration_s
        Assert.Contains("gpu=n/a", fields[10]);  // missing measurement is n/a, never 0
    }

    [Fact]
    public void Csv_Write_EmitsBom_AndOneLinePerPersistedTransition()
    {
        var doc = new DiagnosticHistoryDocument();
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        doc.Transitions.Add(Closed("DG05.backend.availability", now, now.AddMinutes(1)));
        doc.Transitions.Add(Open("DG05.backend.availability", now.AddMinutes(5)));
        var path = Path_("diagnostics.csv");
        DiagnosticCsvExporter.Write(path, doc);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3));
        var lines = File.ReadAllText(path).Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length); // header + two transitions
        Assert.Equal(DiagnosticCsvExporter.FormatHeader(), lines[0]);
    }

    [Fact]
    public void Csv_CommaSeparator_QuotesFieldsContainingTheSeparator()
    {
        var t = Open("DG06.test", DateTimeOffset.UtcNow);
        t.Note = "a,b;"; // contains the active separator
        var line = DiagnosticCsvExporter.FormatEntry(t, CsvSeparator.Comma);
        Assert.Contains("\"a,b;\"", line);
        Assert.DoesNotContain(";", line.Split(',')[0]);
    }

    // ---- configuration migration ----

    [Fact]
    public void Load_V080_Config_KeepsAllSettings_AndAddsDiagnosticDefaults()
    {
        var json = """
        {
          "UpdateIntervalMs": 2500,
          "BackgroundUpdateIntervalMs": 5000,
          "ChartWindowMinutes": 60,
          "DefaultKeepAliveSeconds": 300,
          "PowerPricePerKwh": 0.42,
          "Currency": "CHF",
          "Language": "de",
          "Theme": "dark",
          "OverviewSlots_": { "gpu": "gpu.utilization", "vram": null },
          "EnergyHistoryRetentionDays": 90,
          "OllamaEndpoint": "http://127.0.0.1:11434",
          "Backends": [
            { "Id": "b1", "Name": "local", "Kind": "ollama", "Endpoint": "http://127.0.0.1:11434", "Active": true },
            { "Id": "b2", "Name": "second", "Kind": "", "Endpoint": "http://10.0.0.9:11434", "Active": false }
          ]
        }
        """;
        var path = Path_("v080.json");
        File.WriteAllText(path, json, Encoding.UTF8);

        var config = ConfigStore.Load(path);
        Assert.NotNull(config);
        // Nothing from v0.8.0 is lost.
        Assert.Equal(2500, config!.UpdateIntervalMs);
        Assert.Equal(0.42, config.PowerPricePerKwh, 6);
        Assert.Equal("CHF", config.Currency);
        Assert.Equal("de", config.Language);
        Assert.Equal(ThemeMode.Dark, config.Theme);
        Assert.Equal(2, config.Backends.Count);
        Assert.Equal(2, config.OverviewSlots_.Count); // slot -> metric dictionary survives
        Assert.Equal(90, config.EnergyHistoryRetentionDays);
        // The new DG06 settings exist with their defaults.
        Assert.True(config.DiagnosticHistoryEnabled);
        Assert.Equal(DiagnosticHistoryStore.DefaultMaxAgeDays, config.DiagnosticHistoryRetentionDays);
        Assert.Equal(DiagnosticHistoryStore.DefaultMaxTransitions, config.DiagnosticHistoryMaxTransitions);
        Assert.True(config.DiagnosticMinSamples >= 2);
    }

    [Fact]
    public void Load_ConfigWithUnknownField_DoesNotThrow_AndKeepsKnownValues()
    {
        var json = """
        { "UpdateIntervalMs": 1000, "Language": "en", "SomeFieldFromTheFuture": { "a": 1 }, "AnotherOne": "x",
          "Backends": [ { "Id": "b1", "Endpoint": "http://127.0.0.1:11434", "Active": true } ] }
        """;
        var path = Path_("future.json");
        File.WriteAllText(path, json, Encoding.UTF8);
        var config = ConfigStore.Load(path);
        Assert.NotNull(config);
        Assert.Equal(1000, config!.UpdateIntervalMs);
        Assert.Single(config.Backends);
    }

    [Fact]
    public void Sanitize_IsIdempotent_AndClampsHandEditedDiagnosticValues()
    {
        var config = new AppConfig
        {
            DiagnosticGpuUtilizationHighPercent = 1000,
            DiagnosticMinSamples = -5,
            DiagnosticRuntimeWindowMinutes = 0,
            DiagnosticHistoryRetentionDays = -10,
            DiagnosticHistoryMaxTransitions = -1,
            DiagnosticBackendLatencyHighMs = double.NaN,
        };
        ConfigStore.Sanitize(config);
        Assert.Equal(100, config.DiagnosticGpuUtilizationHighPercent);
        Assert.True(config.DiagnosticMinSamples >= 2);
        Assert.Equal(1, config.DiagnosticRuntimeWindowMinutes);
        Assert.Equal(0, config.DiagnosticHistoryRetentionDays);
        Assert.Equal(0, config.DiagnosticHistoryMaxTransitions);
        Assert.Equal(2000, config.DiagnosticBackendLatencyHighMs);

        var snapshot = JsonSerializer.Serialize(config);
        ConfigStore.Sanitize(config);
        Assert.Equal(snapshot, JsonSerializer.Serialize(config)); // idempotent
    }

    [Fact]
    public void SanitizeDiagnostics_DoesNotTouchBackendList_Prices_AndLanguage()
    {
        var config = new AppConfig { Language = "de", Currency = "EUR", PowerPricePerKwh = 0.3 };
        config.Backends.Add(new BackendEndpointConfig { Id = "b1", Endpoint = "http://127.0.0.1:11434", Active = true });
        config.Backends.Add(new BackendEndpointConfig { Id = "b2", Endpoint = "http://10.0.0.9:11434" });
        ConfigStore.Sanitize(config);
        Assert.Equal(2, config.Backends.Count);
        Assert.Equal("de", config.Language);
        Assert.Equal(0.3, config.PowerPricePerKwh, 6);
        Assert.Equal("EUR", config.Currency);
        Assert.True(config.DiagnosticHistoryEnabled);
    }

    // ---- helpers ----

    private static DiagnosticTransition Closed(string ruleId, DateTimeOffset start, DateTimeOffset end) => new()
    {
        RuleId = ruleId,
        TargetKind = "gpu",
        TargetId = "0",
        Status = DiagnosticFindingStatus.Confirmed,
        MessageKey = "diag.test",
        StartedAt = start,
        EndedAt = end,
        SampleCount = 30,
    };

    private static DiagnosticTransition Open(string ruleId, DateTimeOffset start) => new()
    {
        RuleId = ruleId,
        TargetKind = "gpu",
        TargetId = "0",
        Status = DiagnosticFindingStatus.NotDetermineable,
        MessageKey = "diag.test",
        StartedAt = start,
        SampleCount = 3,
    };
}
