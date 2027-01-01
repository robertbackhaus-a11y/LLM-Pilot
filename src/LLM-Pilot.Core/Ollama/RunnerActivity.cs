using System.Text.Json;

namespace LLM_Pilot.Core.Ollama;

/// <summary>One processing slot of a llama-server runner, as reported by its GET /slots.</summary>
public sealed record RunnerSlot(int Id, bool Busy, long? TaskId, long? PromptTokens, long? GeneratedTokens);

/// <summary>
/// What the Ollama runners are doing right now, for any program that uses Ollama. <see cref="Busy"/> is null
/// when it could not be observed; <see cref="Reason"/> then says why.
/// </summary>
public sealed record RunnerActivity
{
    public bool? Busy { get; init; }
    public int BusySlots { get; init; }
    public int TotalSlots { get; init; }
    /// <summary>Prompt tokens of the requests being processed; null when the runner does not report them.</summary>
    public long? PromptTokens { get; init; }
    /// <summary>Generation speed between the last two observations; null without two of the same request.</summary>
    public double? TokensPerSecond { get; init; }
    /// <summary>Requests noticed since the start. A lower bound: requests between two observations can be missed.</summary>
    public long RequestsSeen { get; init; }
    /// <summary>Tokens noticed with the last observation; lower bounds for the same reason as <see cref="RequestsSeen"/>.</summary>
    public long NewPromptTokens { get; init; }
    public long NewGeneratedTokens { get; init; }
    /// <summary>The same new tokens by the process id of the runner; only runners with new tokens.</summary>
    public IReadOnlyList<(int Pid, long Prompt, long Generated)> NewTokensByRunner { get; init; } = Array.Empty<(int, long, long)>();
    public string? Reason { get; init; }

    public static RunnerActivity Unknown(string reason) => new() { Reason = reason };
}

/// <summary>Turns consecutive /slots answers into activity, request count and generation speed.</summary>
public sealed class RunnerActivityTracker
{
    private readonly Dictionary<(int Pid, int Slot), (RunnerSlot Slot, DateTimeOffset At)> _last = new();
    private readonly HashSet<int> _knownRunners = new();
    private long _seen;

    /// <summary>
    /// Parses a /slots answer. Fields other than id and is_processing differ between llama.cpp versions and
    /// stay null when they are absent. Null when the text is no slot list.
    /// </summary>
    public static IReadOnlyList<RunnerSlot>? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            var slots = new List<RunnerSlot>();
            foreach (var slot in document.RootElement.EnumerateArray())
            {
                if (slot.ValueKind != JsonValueKind.Object || !slot.TryGetProperty("is_processing", out var busy)
                    || busy.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
                // next_token is an object in older and a one-element array in newer versions.
                JsonElement next = default;
                if (slot.TryGetProperty("next_token", out var n))
                    next = n.ValueKind == JsonValueKind.Array && n.GetArrayLength() > 0 ? n[0] : n;
                slots.Add(new RunnerSlot((int)(Number(slot, "id") ?? slots.Count), busy.GetBoolean(),
                    // Basalt numbers no requests; the start time tells them apart just as well.
                    Number(slot, "id_task") ?? Milliseconds(slot, "started"),
                    Number(slot, "n_prompt_tokens") ?? Number(slot, "prompt_tokens"),
                    Number(next, "n_decoded") ?? Number(slot, "generated")));
            }
            return slots;
        }
        catch (JsonException) { return null; }
    }

    private static long? Number(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    private static long? Milliseconds(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? (long)(value.GetDouble() * 1000) : null;

    /// <summary>Feeds one observation of all runners. An empty list means that no model is loaded.</summary>
    public RunnerActivity Observe(IReadOnlyList<(int Pid, IReadOnlyList<RunnerSlot> Slots)> runners, DateTimeOffset now)
    {
        double? speed = null;
        long newPrompt = 0, newGenerated = 0;
        var byRunner = new List<(int, long, long)>();
        foreach (var (pid, slots) in runners)
        {
            var firstLook = _knownRunners.Add(pid);
            var (promptBefore, generatedBefore) = (newPrompt, newGenerated);
            foreach (var slot in slots)
            {
                var known = _last.TryGetValue((pid, slot.Id), out var before);
                var sameTask = known && before.Slot.TaskId == slot.TaskId;
                // A finished request of an unknown past is not counted, one that is running is.
                var isNew = slot.Busy ? !known || !sameTask || !before.Slot.Busy
                                      : slot.TaskId is not null && !firstLook && !sameTask;
                if (isNew) _seen++;
                // A known request adds what it gained since the last look, a new one everything it has so far.
                if (sameTask || isNew)
                {
                    newPrompt += Math.Max(0, (slot.PromptTokens ?? 0) - (sameTask ? before.Slot.PromptTokens ?? 0 : 0));
                    newGenerated += Math.Max(0, (slot.GeneratedTokens ?? 0) - (sameTask ? before.Slot.GeneratedTokens ?? 0 : 0));
                }

                if (sameTask && slot.Busy && slot.GeneratedTokens - before.Slot.GeneratedTokens is long tokens and > 0
                    && (now - before.At).TotalSeconds is double seconds and > 0)
                    speed = (speed ?? 0) + tokens / seconds;
                _last[(pid, slot.Id)] = (slot, now);
            }
            if (newPrompt + newGenerated > promptBefore + generatedBefore)
                byRunner.Add((pid, newPrompt - promptBefore, newGenerated - generatedBefore));
        }
        _knownRunners.IntersectWith(runners.Select(r => r.Pid));
        foreach (var gone in _last.Keys.Where(k => !_knownRunners.Contains(k.Pid)).ToList()) _last.Remove(gone);

        var all = runners.SelectMany(r => r.Slots).ToList();
        var busy = all.Where(s => s.Busy).ToList();
        return new RunnerActivity
        {
            Busy = busy.Count > 0,
            BusySlots = busy.Count,
            TotalSlots = all.Count,
            PromptTokens = busy.Any(s => s.PromptTokens is not null) ? busy.Sum(s => s.PromptTokens ?? 0) : null,
            TokensPerSecond = speed,
            RequestsSeen = _seen,
            NewPromptTokens = newPrompt,
            NewGeneratedTokens = newGenerated,
            NewTokensByRunner = byRunner,
        };
    }

    /// <summary>State that could not be observed; keeps the number of requests noticed so far.</summary>
    public RunnerActivity Unknown(string reason) => RunnerActivity.Unknown(reason) with { RequestsSeen = _seen };
}
