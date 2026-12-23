using System.Diagnostics;
using System.Text;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Several requests at the same time. <see cref="TotalTokensPerSecond"/> counts all of them together.</summary>
public sealed record ParallelPoint(int Parallel, double TotalTokensPerSecond, double? RequestTokensPerSecond,
    double? MedianTtftMs, double? MaxTtftMs);

/// <summary>One request with a prompt of a given length. <see cref="PromptTokens"/> is the count Ollama reported.</summary>
public sealed record ContextPoint(long PromptTokens, double? PromptTokensPerSecond, double? TokensPerSecond, double? TtftMs);

/// <summary>Outcome of a load test. <see cref="Error"/> is set when it ended early; finished points are kept.</summary>
public sealed record LoadTestResult(IReadOnlyList<ParallelPoint> Parallel, IReadOnlyList<ContextPoint> Context, string? Error)
{
    /// <summary>
    /// True when parallel requests bring hardly any extra throughput: Ollama then works through them one after
    /// another (OLLAMA_NUM_PARALLEL). Null without a comparison.
    /// </summary>
    public bool? Queued => Parallel.Count < 2 ? null
        : Parallel[^1].TotalTokensPerSecond < Parallel[0].TotalTokensPerSecond * 1.2;
}

/// <summary>
/// Measures speed and waiting time of one model with parallel requests and with growing prompts. Runs only on an
/// explicit click. The context window stays the one the model is loaded with, so Ollama does not reload it.
/// </summary>
public sealed class LoadTest
{
    public static readonly int[] ParallelLevels = { 1, 2, 4 };
    public static readonly int[] PromptLengths = { 500, 2000, 8000, 32000 };
    public const int MaxTokens = 128;
    public const int RoundsPerLevel = 2;
    /// <summary>Context window for a model that is not loaded yet.</summary>
    public const int DefaultContextWindow = 8192;

    public required Func<string, int, CancellationToken, Task<OllamaGenerateResult>> Request { get; init; }
    public required long ContextWindow { get; init; }
    public IProgress<string>? Progress { get; init; }

    /// <summary>Prompt lengths that fit into the context window together with the answer and some reserve.</summary>
    public static IReadOnlyList<int> LengthsFor(long contextWindow)
        => PromptLengths.Where(n => n * 1.25 + MaxTokens <= contextWindow).ToList();

    /// <summary>
    /// A prompt of roughly the given number of tokens. It starts with a unique number, because Ollama would
    /// otherwise answer from its prompt cache.
    /// </summary>
    public static string PromptOf(int tokens, int unique)
    {
        const string sentence = "The old harbour was quiet and the boats moved slowly in the wind. "; // about 14 tokens
        var text = new StringBuilder($"Text {unique}. ");
        for (int i = 0; i < tokens / 14; i++) text.Append(sentence);
        return text.Append("Continue this story in great detail and do not stop early.").ToString();
    }

    public async Task<LoadTestResult> RunAsync(CancellationToken ct = default)
    {
        var parallel = new List<ParallelPoint>();
        var context = new List<ContextPoint>();
        int unique = Environment.TickCount & 0xFFFFFF;
        try
        {
            Progress?.Report("warm-up"); // loads the model, so that loading is part of no measurement
            Check(await Request(PromptOf(50, unique++), 8, ct).ConfigureAwait(false));

            foreach (var level in ParallelLevels)
            {
                var results = new List<OllamaGenerateResult>();
                double seconds = 0;
                for (int round = 1; round <= RoundsPerLevel; round++)
                {
                    Progress?.Report($"{level}x ({round}/{RoundsPerLevel})");
                    var prompts = Enumerable.Range(0, level).Select(_ => PromptOf(50, unique++)).ToList();
                    var watch = Stopwatch.StartNew();
                    var answers = await Task.WhenAll(prompts.Select(p => Request(p, MaxTokens, ct))).ConfigureAwait(false);
                    seconds += watch.Elapsed.TotalSeconds;
                    foreach (var answer in answers) Check(answer);
                    results.AddRange(answers);
                }
                var ttft = results.Select(r => r.FirstTokenMs).ToList();
                parallel.Add(new ParallelPoint(level, results.Sum(r => r.EvalCount ?? 0) / seconds,
                    PerformanceStats.Percentile(results.Select(r => r.GenerationTokensPerSecond), 0.5),
                    PerformanceStats.Percentile(ttft, 0.5), ttft.Max()));
            }

            foreach (var length in LengthsFor(ContextWindow))
            {
                Progress?.Report($"{length} tokens");
                var r = await Request(PromptOf(length, unique++), MaxTokens, ct).ConfigureAwait(false);
                Check(r);
                context.Add(new ContextPoint(r.PromptEvalCount ?? length, r.PromptTokensPerSecond, r.GenerationTokensPerSecond, r.FirstTokenMs));
            }
            return new(parallel, context, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new(parallel, context, "aborted"); }
        catch (Exception ex) { return new(parallel, context, ex.Message); }
    }

    private static void Check(OllamaGenerateResult result)
    {
        if (!result.Success) throw new InvalidOperationException(result.Error ?? "request failed");
    }
}
