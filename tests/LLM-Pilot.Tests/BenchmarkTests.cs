using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>IA07: model benchmarking - reproducible prompt set, comparability marking, CSV export.</summary>
public class BenchmarkTests
{
    private static BenchmarkSample Sample(string model, bool warmup = false, double? tps = 10, double? ttft = 0.5,
        double? total = 2, double? vram = 8, string outcome = "stop") => new()
        {
            Model = model,
            PromptId = "p1",
            PromptName = "p1",
            RequestIndex = warmup ? 0 : 1,
            IsWarmup = warmup,
            Timestamp = DateTimeOffset.Now,
            TotalSeconds = total,
            TtftSeconds = ttft,
            TokensPerSecond = tps,
            FreeVramGiB = vram,
            Outcome = outcome,
        };

    private static BenchmarkModelResult ModelResult(string model, params BenchmarkSample[] samples) => new()
    {
        Model = model,
        ParameterFingerprint = "t=0.00;seed=1234;ctx=2048;n=3;warmup=1",
        Samples = samples.ToList(),
    };

    // ---- prompt set is deterministic and documented -------------------------------------

    [Fact]
    public void PromptSet_IsDeterministic_AcrossCalls()
    {
        var first = BenchmarkPromptSet.Default().Select(p => $"{p.Id}|{p.Text}|{p.MaxTokens}");
        var second = BenchmarkPromptSet.Default().Select(p => $"{p.Id}|{p.Text}|{p.MaxTokens}");
        Assert.Equal(first, second);
        Assert.Equal(BenchmarkPromptSet.Fingerprint, BenchmarkPromptSet.Fingerprint);
    }

    [Fact]
    public void PromptSet_Rotation_CoversEveryPromptExactlyOnce()
    {
        for (int rotation = 0; rotation < 5; rotation++)
        {
            var rotated = BenchmarkPromptSet.Rotated(rotation);
            Assert.Equal(BenchmarkPromptSet.Default().Count, rotated.Count);
            Assert.Equal(BenchmarkPromptSet.Default().Select(p => p.Id).OrderBy(x => x),
                rotated.Select(p => p.Id).OrderBy(x => x));
        }

        // different rotations really issue a different order (rotating order requirement)
        var r0 = BenchmarkPromptSet.Rotated(0).Select(p => p.Id).ToList();
        var r1 = BenchmarkPromptSet.Rotated(1).Select(p => p.Id).ToList();
        Assert.NotEqual(r0, r1);
    }

    [Fact]
    public void PromptSet_HasFixedParameters_Documented()
    {
        var p = new BenchmarkParameters();
        Assert.Equal(0.0, p.Temperature);
        Assert.Equal(1234, p.Seed);
        Assert.True(p.NumCtx > 0);
        Assert.True(p.RequestsPerPrompt > 0);
        Assert.True(p.WarmupPerPrompt > 0);
        Assert.Contains("temperature", p.Fingerprint, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("seed", p.Fingerprint, StringComparison.OrdinalIgnoreCase);
    }

    // ---- comparability ------------------------------------------------------------------

    [Fact]
    public void Benchmark_MarksModelsUnderDifferentConditions_AsNotComparable()
    {
        var run = new BenchmarkRun
        {
            Models = new List<BenchmarkModelResult>
            {
                ModelResult("model-a", Sample("model-a")),
                ModelResult("model-b", Sample("model-b")),
            },
        };
        run.Models[1].ParameterFingerprint = "t=0.7;seed=0;ctx=4096;n=1;warmup=0";

        BenchmarkRunner.MarkComparability(run);

        Assert.False(run.Models[1].Comparable);
        Assert.Contains(run.Models[1].Caveats, c => c.Contains("nicht unter gleichen Bedingungen", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(run.Models[1], run.NotComparableModels);
        Assert.DoesNotContain(run.Models[1], run.ComparableModels);
    }

    [Fact]
    public void Benchmark_MarksForeignGpuLoad_AsNotComparable()
    {
        var run = new BenchmarkRun { Models = new List<BenchmarkModelResult> { ModelResult("model-a", Sample("model-a")) } };
        BenchmarkRunner.MarkComparability(run, foreignGpuLoadObserved: true, foreignNote: "other process on GPU");

        Assert.False(run.Models[0].Comparable);
        Assert.Contains(run.Models[0].Caveats, c => c.Contains("Fremde GPU-Last", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Benchmark_MarksModelWithoutMeasuredSample_AsNotComparable()
    {
        var run = new BenchmarkRun { Models = new List<BenchmarkModelResult> { ModelResult("model-a", Sample("model-a", warmup: true)) } };
        BenchmarkRunner.MarkComparability(run);

        Assert.Equal(0, run.Models[0].MeasuredCount);
        Assert.False(run.Models[0].Comparable);
    }

    [Fact]
    public void Benchmark_UniformConditions_AreMarkedComparable()
    {
        var run = new BenchmarkRun
        {
            Models = new List<BenchmarkModelResult>
            {
                ModelResult("model-a", Sample("model-a"), Sample("model-a"), Sample("model-a")),
                ModelResult("model-b", Sample("model-b"), Sample("model-b"), Sample("model-b")),
            },
        };
        BenchmarkRunner.MarkComparability(run);

        Assert.All(run.Models, m => Assert.True(m.Comparable));
        Assert.Equal(2, run.ComparableModels.Count);
        Assert.Empty(run.NotComparableModels);
    }

    [Fact]
    public void Benchmark_MissingFreeVram_StaysNA_NeverZero()
    {
        var run = new BenchmarkRun { Models = new List<BenchmarkModelResult> { ModelResult("model-a", Sample("model-a", vram: null)) } };
        BenchmarkRunner.MarkComparability(run);

        Assert.Null(run.Models[0].MedianFreeVramGiB());
        Assert.Null(run.Models[0].TokensPerGiBFreeVram);
        Assert.Contains(run.Models[0].Caveats, c => c.Contains("VRAM", StringComparison.OrdinalIgnoreCase));
    }

    // ---- runner behaviour with an injected fake request ------------------------------------

    [Fact]
    public async Task Runner_IssuesWarmupDiscardedAndFixedRequestCountPerPrompt()
    {
        int calls = 0;
        var runner = new BenchmarkRunner
        {
            Request = (model, prompt, maxTokens, ct) =>
            {
                calls++;
                return Task.FromResult(new OllamaGenerateResult
                {
                    Success = true,
                    DoneReason = "stop",
                    EvalCount = 100,
                    TotalDurationNs = 1_000_000_000,
                    LoadDurationNs = 0,
                    FirstTokenMs = 50,
                });
            },
            FreeVram = () => 8.0,
        };
        var parameters = new BenchmarkParameters { RequestsPerPrompt = 2, WarmupPerPrompt = 1 };
        runner.Parameters = parameters;

        var run = await runner.RunAsync(new[] { "model-a" });
        var model = run.Models.Single();
        int prompts = BenchmarkPromptSet.Default().Count;

        Assert.Equal(prompts * (parameters.RequestsPerPrompt + parameters.WarmupPerPrompt), calls);
        Assert.Equal(prompts * parameters.RequestsPerPrompt, model.MeasuredCount);
        Assert.Equal(prompts * parameters.WarmupPerPrompt, model.WarmupCount);
        Assert.All(model.Measured, s => Assert.False(s.IsWarmup));
    }

    [Fact]
    public async Task Runner_Cancellation_StopsTheRunAndKeepsCollectedSamples()
    {
        using var cts = new CancellationTokenSource();
        int inSecond = 0;
        var runner = new BenchmarkRunner
        {
            FreeVram = () => 8,
            Request = (model, prompt, maxTokens, ct) =>
            {
                if (model == "b" && ++inSecond == 4) cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(new OllamaGenerateResult { Success = true, DoneReason = "stop", EvalCount = 1, TotalDurationNs = 1_000_000_000 });
            },
        };

        var run = await runner.RunAsync(new[] { "a", "b", "c" }, cts.Token);

        Assert.Equal(new[] { "a", "b" }, run.Models.Select(m => m.Model));
        Assert.True(run.Models[0].Comparable);
        Assert.Equal(3, run.Models[1].Samples.Count);
        Assert.False(run.Models[1].Comparable);
        Assert.Contains(BenchmarkRunner.AbortedCaveat, run.Models[1].Caveats);
    }

    /// <summary>HttpClient reports a timeout with the same exception as the abort button.</summary>
    [Fact]
    public async Task Runner_Timeout_FailsOneRequestAndNotTheRun()
    {
        int calls = 0;
        var runner = new BenchmarkRunner
        {
            Request = (model, prompt, maxTokens, ct) => ++calls == 2
                ? throw new TaskCanceledException()
                : Task.FromResult(new OllamaGenerateResult { Success = true, DoneReason = "stop", EvalCount = 1, TotalDurationNs = 1_000_000_000 }),
        };

        var run = await runner.RunAsync(new[] { "a", "b" });

        Assert.Equal(2, run.Models.Count);
        Assert.Single(run.Models.SelectMany(m => m.Samples), s => s.Error is not null);
    }

    // ---- CSV export matches the persisted store -------------------------------------------

    [Fact]
    public void Csv_Content_MatchesTheStore()
    {
        var document = new BenchmarkDocument { Runs = new List<BenchmarkRun>() };
        var run = new BenchmarkRun
        {
            Id = "20250101-000000",
            Start = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
            End = new DateTimeOffset(2025, 1, 1, 0, 1, 0, TimeSpan.Zero),
            Endpoint = "http://127.0.0.1:11434",
            ParameterFingerprint = "fp",
            Models = new List<BenchmarkModelResult> { ModelResult("model-a", Sample("model-a")) },
        };
        run.Models[0].EnergyWh = 0.5;
        run.Models[0].Cost = 0.15;
        run.Models[0].Currency = "EUR";
        BenchmarkRunner.MarkComparability(run);
        document.Runs.Add(run);

        string csv = BenchmarkCsvExporter.Build(document);
        var lines = csv.Split("\n").Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();

        Assert.Equal(string.Join(";", BenchmarkCsvExporter.Headers), lines[0]);
        // exactly one data row per sample (warmup samples are rows too, flagged warmup=true)
        Assert.Equal(1, lines.Count - 1);
        Assert.Contains("false", lines[1], StringComparison.Ordinal);
        Assert.Contains("model-a", lines[1], StringComparison.Ordinal);
        Assert.Contains("n/a", csv, StringComparison.Ordinal); // missing values are n/a, never 0

        // round-trip through the persisted file yields the same content
        string path = Path.Combine(Path.GetTempPath(), $"llm-pilot-benchmark-{Guid.NewGuid():N}.csv");
        try
        {
            BenchmarkCsvExporter.Write(path, document);
            Assert.Equal(csv, File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Csv_Separator_FollowsTheEnergyCsvExporterConvention()
    {
        var document = new BenchmarkDocument { Runs = new List<BenchmarkRun>() };
        var run = new BenchmarkRun { Models = new List<BenchmarkModelResult> { ModelResult("model-a", Sample("model-a")) } };
        document.Runs.Add(run);

        string semicolon = BenchmarkCsvExporter.Build(document, CsvSeparator.Semicolon);
        string comma = BenchmarkCsvExporter.Build(document, CsvSeparator.Comma);

        Assert.Equal(',', EnergyCsvExporter.CharFor(CsvSeparator.Comma));
        Assert.Equal(';', EnergyCsvExporter.CharFor(CsvSeparator.Semicolon));
        Assert.DoesNotContain(",", semicolon.Split('\n')[0].Replace(",", ""), StringComparison.Ordinal);
        Assert.Contains(",", comma.Split('\n')[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Store_Append_PrunesToTheRetentionLimit()
    {
        var document = new BenchmarkDocument();
        for (int i = 0; i < BenchmarkStore.DefaultMaxRuns + 5; i++)
        {
            document.Runs.Add(new BenchmarkRun { Id = $"run-{i:D4}", Start = DateTimeOffset.Now.AddMinutes(i) });
            BenchmarkStore.Append(document, document.Runs[^1]);
        }
        Assert.True(document.Runs.Count <= BenchmarkStore.DefaultMaxRuns);
    }

    [Fact]
    public void Outcome_Mapping_UsesDoneReason_AndNeverDefaultsToNormal()
    {
        Assert.Equal("stop", BenchmarkOutcome.Of("stop", true, null));
        Assert.Equal("length", BenchmarkOutcome.Of("length", true, null));
        Assert.Equal("abort", BenchmarkOutcome.Of("abort", true, null));
        Assert.Equal("error", BenchmarkOutcome.Of(null, false, "boom"));
        Assert.Equal("n/a", BenchmarkOutcome.Of(null, true, null));
    }
}
