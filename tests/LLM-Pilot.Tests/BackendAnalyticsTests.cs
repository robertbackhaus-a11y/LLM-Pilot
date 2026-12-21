using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// v0.8.0 / Schritt 6: inference and benchmark values must stay attributable to one backend, values of
/// different backends must never be merged into a single sample, and fields a backend does not deliver
/// stay "n/a" (never 0).
/// </summary>
public class BackendAnalyticsTests
{
    private const string BackendA = "http://127.0.0.1:11434";
    private const string BackendB = "http://127.0.0.1:1234/v1";

    private static InferenceSample Sample(string backendId, double? totalSeconds, double? tps) => new()
    {
        Model = "m",
        BackendId = backendId,
        Timestamp = DateTimeOffset.Now,
        TotalSeconds = totalSeconds,
        TokensPerSecond = tps,
        Phase = InferencePhase.Warm,
        Outcome = "stop",
    };

    // ---- values of different backends are never one sample ---------------------------------------

    [Fact]
    public void MixedBackendSamples_AreGroupedPerBackend_NotMerged()
    {
        var samples = new List<InferenceSample>
        {
            Sample(BackendA, 1, 10), Sample(BackendA, 1, 20), Sample(BackendA, 1, 30),
            Sample(BackendB, 4, 2.5),
        };

        var groups = PerformanceStats.ByBackend(samples).ToDictionary(g => g.Key, g => g.ToList());

        Assert.Equal(2, groups.Count);
        var keyA = PerformanceStats.BackendKey(BackendA);
        var keyB = PerformanceStats.BackendKey(BackendB);
        Assert.Equal(3, groups[keyA].Count);
        Assert.Equal(1, groups[keyB].Count);
        Assert.All(groups[keyA], s => Assert.Equal(keyA, PerformanceStats.BackendKey(s.BackendId)));
    }

    [Fact]
    public void PercentilesPerBackend_AreComputedSeparately()
    {
        var samples = new List<InferenceSample>
        {
            Sample(BackendA, 1, 10), Sample(BackendA, 1, 20), Sample(BackendA, 1, 30),
            Sample(BackendB, 4, 2.5), Sample(BackendB, 4, 3.5),
        };

        var perBackend = PerformanceStats.ForPhasePerBackend(samples);

        Assert.Equal(2, perBackend.Count);
        // no sample reports a load duration, so the cold-duration summary stays N = 0 (never 0 seconds)
        Assert.Equal(0, perBackend[PerformanceStats.BackendKey(BackendA)].TotalSeconds.N);
        Assert.Equal(0, perBackend[PerformanceStats.BackendKey(BackendB)].TotalSeconds.N);
        Assert.Equal(3, perBackend[PerformanceStats.BackendKey(BackendA)].TokensPerSecond.N);
        Assert.Equal(2, perBackend[PerformanceStats.BackendKey(BackendB)].TokensPerSecond.N);
        Assert.Equal(20, perBackend[PerformanceStats.BackendKey(BackendA)].TokensPerSecond.P50);
        Assert.Equal(3, perBackend[PerformanceStats.BackendKey(BackendB)].TokensPerSecond.P50);
    }

    [Fact]
    public void UnknownBackend_StaysItsOwnGroup_AndIsNeverAssumedToBeOllama()
    {
        var samples = new List<InferenceSample>
        {
            Sample(BackendA, 1, 10), Sample("", 1, 12), Sample(null, 1, 14),
        };

        var groups = PerformanceStats.ByBackend(samples).ToList();

        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => g.Key == "n/a");
        Assert.Empty(groups.Where(g => g.Key.Contains("ollama", StringComparison.OrdinalIgnoreCase)));
    }

    // ---- backend identifier is carried from the result into the sample and the file ------------------

    [Fact]
    public void BackendId_IsDerivedFromEndpoint_AndEmptyStaysEmpty()
    {
        Assert.Equal(InferenceResult.BackendIdOf(BackendA), InferenceResult.BackendIdOf(BackendA));
        Assert.NotEqual(InferenceResult.BackendIdOf(BackendA), InferenceResult.BackendIdOf(BackendB));
        Assert.Equal("", InferenceResult.BackendIdOf(null));
        Assert.Equal("", InferenceResult.BackendIdOf("   "));
    }

    [Fact]
    public void ToSample_CarriesBackendId_AndRoundTripsThroughTheJsonFile()
    {
        var a = InferenceResult.From("m1", new OllamaGenerateResult { Success = true, DoneReason = "stop" }, BackendA);
        var b = InferenceResult.From("m2", new OllamaGenerateResult { Success = true, DoneReason = "stop" }, BackendB);
        var unknown = InferenceResult.From("m3", new OllamaGenerateResult { Success = true }, null);

        Assert.Equal(InferenceResult.BackendIdOf(BackendA), InferenceSampleStore.ToSample(a).BackendId);
        Assert.Equal(InferenceResult.BackendIdOf(BackendB), InferenceSampleStore.ToSample(b).BackendId);
        Assert.Equal("", InferenceSampleStore.ToSample(unknown).BackendId);

        string path = Path.Combine(Path.GetTempPath(), "llmpilot-backend-samples-" + Guid.NewGuid().ToString("n") + ".json");
        try
        {
            var doc = new InferenceSampleDocument();
            InferenceSampleStore.Append(doc, InferenceSampleStore.ToSample(a));
            InferenceSampleStore.Append(doc, InferenceSampleStore.ToSample(b));
            InferenceSampleStore.Append(doc, InferenceSampleStore.ToSample(unknown));
            InferenceSampleStore.Save(doc, path);

            var loaded = InferenceSampleStore.Load(path);
            Assert.Equal(3, loaded.Samples.Count);
            Assert.Contains(loaded.Samples, s => s.BackendId == InferenceResult.BackendIdOf(BackendA));
            Assert.Contains(loaded.Samples, s => s.BackendId == InferenceResult.BackendIdOf(BackendB));
            Assert.Contains(loaded.Samples, s => string.IsNullOrEmpty(s.BackendId));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    // ---- v0.9.0: in-memory analytics are attributed per backend, never merged -----------------------

    private static InferenceResult Result(string backendId, string model, double? ttftMs = null, string? doneReason = "stop", bool success = true)
        => new()
        {
            Model = model,
            Success = success,
            Failure = success ? null : "boom",
            EvalCount = 100,
            PromptEvalCount = 50,
            TotalDurationNs = 10_000_000_000,
            PromptEvalDurationNs = 5_000_000_000,
            DoneReason = doneReason,
            FirstTokenMs = ttftMs,
            Streamed = ttftMs is not null,
            BackendId = backendId,
        };

    [Fact]
    public void ThroughputSummary_IsPerBackend_AndNeverMergedAcrossBackends()
    {
        var tracker = new InferenceTracker();
        tracker.RecordForTests(Result(BackendA, "m", doneReason: "stop"));
        tracker.RecordForTests(Result(BackendA, "m", doneReason: "stop"));
        tracker.RecordForTests(Result(BackendB, "m", doneReason: "stop"));
        tracker.RecordForTests(Result("", "m", doneReason: "stop"));

        var perBackend = tracker.SummaryByBackend();

        Assert.Equal(3, perBackend.Count);
        var keyA = PerformanceStats.BackendKey(BackendA);
        var keyB = PerformanceStats.BackendKey(BackendB);
        Assert.Equal(keyA, perBackend[0].BackendId);
        Assert.Equal(keyB, perBackend[1].BackendId);
        Assert.Equal("n/a", perBackend[2].BackendId);
        Assert.Equal(2, perBackend[0].N);
        Assert.Equal(1, perBackend[1].N);
        Assert.Equal(1, perBackend[2].N);
        // the merged legacy summary still exists but the UI must not rely on it for attribution
        Assert.Equal(4, tracker.Summary().count);
    }

    [Fact]
    public void TtftSummary_IsPerBackend_AndBackendWithoutStreamingStaysN()
    {
        var tracker = new InferenceTracker();
        tracker.RecordForTests(Result(BackendA, "m", ttftMs: 100));
        tracker.RecordForTests(Result(BackendA, "m", ttftMs: 300));
        tracker.RecordForTests(Result(BackendB, "m", ttftMs: null));

        var perBackend = tracker.TtftSummaryByBackend();

        Assert.Equal(2, perBackend.Count);
        Assert.Equal(PerformanceStats.BackendKey(BackendA), perBackend[0].BackendId);
        Assert.Equal(2, perBackend[0].N);
        Assert.Equal(200, perBackend[0].MeanMs);
        Assert.Equal(100, perBackend[0].MinMs);
        Assert.Equal(300, perBackend[0].MaxMs);
        Assert.Equal(PerformanceStats.BackendKey(BackendB), perBackend[1].BackendId);
        Assert.Equal(0, perBackend[1].N);
        Assert.Null(perBackend[1].MeanMs);
    }

    [Fact]
    public void OutcomeRates_AreGroupedByModelAndBackend_NotAcrossBackends()
    {
        var completed = new List<InferenceResult>
        {
            Result(BackendA, "m", doneReason: "stop"),
            Result(BackendA, "m", doneReason: "length"),
            Result(BackendA, "m", doneReason: "stop", success: false),
            Result(BackendB, "m", doneReason: "stop"),
        };

        var byModel = InferenceOutcomeAggregator.ByModel(completed);
        var byBackend = InferenceOutcomeAggregator.ByModelAndBackend(completed);

        Assert.Single(byModel); // legacy model-only view still merges models
        Assert.Equal(2, byBackend.Count);
        Assert.All(byBackend, s => Assert.Equal(s.Model, "m"));
        Assert.Equal(new[] { PerformanceStats.BackendKey(BackendA), PerformanceStats.BackendKey(BackendB) },
            byBackend.Select(s => PerformanceStats.BackendKey(s.BackendId)).ToArray());
        Assert.Equal(3, byBackend[0].N);
        Assert.Equal(1, byBackend[1].N);
        Assert.Equal(1, byBackend[0].LengthLimit);
        Assert.Equal(1, byBackend[0].Errors);
        Assert.Equal(0, byBackend[1].LengthLimit);
        Assert.Equal(0, byBackend[1].Errors);
    }

    // ---- fields a backend does not deliver stay n/a, never 0 --------------------------------------

    [Fact]
    public void MissingBackendFields_AreNA_NotZero()
    {
        var result = InferenceResult.From("m", new OllamaGenerateResult { Success = true, DoneReason = "stop" }, BackendB);
        var sample = InferenceSampleStore.ToSample(result);

        Assert.Null(result.PromptEvalCachedCount);
        Assert.Null(result.ContextLength);
        Assert.Null(result.ContextTokenCount);
        Assert.Null(result.ContextUsage.Fraction);
        Assert.Null(result.TtftSeconds);
        Assert.Null(sample.TtftSeconds);
        Assert.Null(sample.LoadSeconds);
    }

    // ---- CSV export attributes every row to its backend ------------------------------------------

    [Fact]
    public void CsvExport_HasBackendColumn_AndKeepsBackendAttribution()
    {
        Assert.Contains("backend_id", BenchmarkCsvExporter.Headers);

        var run = new BenchmarkRun { Id = "r1", Endpoint = BackendA, BackendId = InferenceResult.BackendIdOf(BackendA) };
        var model = new BenchmarkModelResult
        {
            Model = "m1",
            BackendId = InferenceResult.BackendIdOf(BackendA),
            ParameterFingerprint = "t=0;seed=1",
            Samples = new List<BenchmarkSample>
            {
                new() { Model = "m1", PromptId = "p1", PromptName = "p1", RequestIndex = 1, IsWarmup = false,
                        Timestamp = DateTimeOffset.Now, TotalSeconds = 2, TokensPerSecond = 10, Outcome = "stop" },
            },
        };
        run.Models.Add(model);

        string csv = BenchmarkCsvExporter.Build(new BenchmarkDocument { Runs = new List<BenchmarkRun> { run } });
        string[] lines = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        string[] header = lines[0].Split(';');
        int backendIndex = Array.IndexOf(header, "backend_id");
        Assert.True(backendIndex > 0);
        Assert.Equal(backendIndex, Array.IndexOf(header, "model") + 1);

        string[] row = lines[1].Split(';');
        Assert.Equal(InferenceResult.BackendIdOf(BackendA), row[backendIndex]);
        Assert.Equal("m1", row[Array.IndexOf(header, "model")]);

        // a run without a known backend is exported as "n/a", never as an assumed backend name
        string unknownCsv = BenchmarkCsvExporter.Build(new BenchmarkDocument
        {
            Runs = new List<BenchmarkRun>
            {
                new()
                {
                    Id = "r2",
                    BackendId = "",
                    Models = new List<BenchmarkModelResult>
                    {
                        new()
                        {
                            Model = "m2",
                            BackendId = "",
                            Samples = new List<BenchmarkSample>
                            {
                                new() { Model = "m2", PromptId = "p1", PromptName = "p1", RequestIndex = 1, IsWarmup = false,
                                        Timestamp = DateTimeOffset.Now, TotalSeconds = 2, TokensPerSecond = 5, Outcome = "stop" },
                            },
                        },
                    },
                },
            },
        });
        string[] unknownRow = unknownCsv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)[1].Split(';');
        Assert.Equal("n/a", unknownRow[backendIndex]);
    }
}
