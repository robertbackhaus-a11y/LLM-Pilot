using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Result of one power limit: speed and energy of the same fixed requests.</summary>
public sealed record PowerLimitPoint(double LimitWatts, double TokensPerSecond, double WhPer1kTokens, double AverageWatts, int Requests);

/// <summary>Outcome of a sweep. <see cref="Error"/> is set when it ended early; finished points are kept.</summary>
public sealed record PowerLimitSweepResult(IReadOnlyList<PowerLimitPoint> Points, PowerLimitPoint? Recommended,
    string? Error, bool NeedsAdmin, bool Restored);

/// <summary>
/// Measures tokens/s and Wh per token at several GPU power limits. Runs only on an explicit click, never goes
/// above the driver's default limit, and always restores the limit found at the start, also after an abort or an
/// error. The original limit is written to disk first, so a crash can be repaired at the next start.
/// </summary>
public sealed class PowerLimitSweep
{
    /// <summary>A long, fixed generation: short prompts finish before the GPU reaches a steady power.</summary>
    public const string Prompt = "Write a detailed, continuous description of how a combustion engine works. Do not stop early.";
    public const int MaxTokens = 512;
    public const int RequestsPerLimit = 3;

    /// <summary>Accepted loss of speed for the recommendation.</summary>
    public const double AcceptedSlowdown = 0.05;

    public required Func<GpuPowerLimits?> GetLimits { get; init; }
    public required Func<double, PowerLimitResult> SetLimit { get; init; }
    public required Func<CancellationToken, Task<OllamaGenerateResult>> Request { get; init; }
    public required Func<DateTimeOffset, DateTimeOffset, double?> EnergyBetween { get; init; }
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
    public IProgress<string>? Progress { get; init; }
    public string RestoreFile { get; init; } = DefaultRestoreFile;

    public static string DefaultRestoreFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "power-limit-restore.json");

    /// <summary>100, 90, 80, 70 and 60 % of the default limit, inside the range the driver allows.</summary>
    public static IReadOnlyList<double> LimitsFor(GpuPowerLimits limits)
        => new[] { 1.0, 0.9, 0.8, 0.7, 0.6 }
            .Select(f => Math.Round(limits.DefaultWatts * f))
            .Where(w => w >= limits.MinWatts && w <= limits.MaxWatts)
            .Distinct().ToList();

    /// <summary>
    /// The limit with the lowest energy per token among those that lose at most 5 % speed compared with the
    /// default limit (the first point). Null with fewer than two points.
    /// </summary>
    public static PowerLimitPoint? Recommend(IReadOnlyList<PowerLimitPoint> points)
        => points.Count < 2 ? null : points
            .Where(p => p.TokensPerSecond >= points[0].TokensPerSecond * (1 - AcceptedSlowdown))
            .OrderBy(p => p.WhPer1kTokens).First();

    public async Task<PowerLimitSweepResult> RunAsync(CancellationToken ct = default)
    {
        var points = new List<PowerLimitPoint>();
        if (GetLimits() is not GpuPowerLimits limits)
            return new(points, null, "the driver reports no power limits", false, true);

        // Checks the rights without changing anything: sets the limit that is already active.
        var probe = SetLimit(limits.CurrentWatts);
        if (!probe.Success) return new(points, null, probe.Message, probe.NeedsAdmin, true);

        string? error = null;
        bool restored = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RestoreFile)!);
            File.WriteAllText(RestoreFile, JsonSerializer.Serialize(limits.CurrentWatts));

            // Loads the model, so that loading is part of no measurement.
            Progress?.Report("warm-up");
            var warmup = await Request(ct).ConfigureAwait(false);
            if (!warmup.Success) throw new InvalidOperationException(warmup.Error ?? "request failed");

            foreach (var watts in LimitsFor(limits))
            {
                ct.ThrowIfCancellationRequested();
                var set = SetLimit(watts);
                if (!set.Success) throw new InvalidOperationException(set.Message);
                await Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
                points.Add(await MeasureAsync(watts, ct).ConfigureAwait(false));
            }
        }
        catch (OperationCanceledException) { error = "aborted"; }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            restored = SetLimit(limits.CurrentWatts).Success;
            if (restored) TryDelete(RestoreFile);
        }
        return new(points, error is null ? Recommend(points) : null, error, false, restored);
    }

    private async Task<PowerLimitPoint> MeasureAsync(double watts, CancellationToken ct)
    {
        double wh = 0, generationSeconds = 0, wallSeconds = 0;
        long tokens = 0;
        for (int i = 1; i <= RequestsPerLimit; i++)
        {
            Progress?.Report($"{watts:0} W ({i}/{RequestsPerLimit})");
            var start = DateTimeOffset.Now;
            var r = await Request(ct).ConfigureAwait(false);
            var end = DateTimeOffset.Now;
            if (!r.Success) throw new InvalidOperationException(r.Error ?? "request failed");
            if (r.EvalCount is not long count || count <= 0 || r.EvalDurationNs is not long ns || ns <= 0
                || EnergyBetween(start, end) is not double energy)
                throw new InvalidOperationException("the request was too short to measure its energy");
            tokens += count;
            generationSeconds += ns / 1e9;
            wh += energy;
            wallSeconds += (end - start).TotalSeconds;
        }
        return new(watts, tokens / generationSeconds, wh / (tokens / 1000.0), wh * 3600 / wallSeconds, RequestsPerLimit);
    }

    /// <summary>
    /// Restores the limit after a crash during a sweep. Returns null when nothing is pending, otherwise whether
    /// it worked; the note stays on disk until it did.
    /// </summary>
    public static bool? RestorePending(Func<double, PowerLimitResult> setLimit, string? file = null)
    {
        file ??= DefaultRestoreFile;
        if (!File.Exists(file)) return null;
        double watts;
        try { watts = JsonSerializer.Deserialize<double>(File.ReadAllText(file)); }
        catch (JsonException) { TryDelete(file); return null; }
        catch (IOException) { return false; }
        if (!setLimit(watts).Success) return false;
        TryDelete(file);
        return true;
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
