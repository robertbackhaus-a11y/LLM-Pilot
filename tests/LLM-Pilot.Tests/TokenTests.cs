using System.IO;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;
using LLM_Pilot.Core.Usage;
using Xunit;

namespace LLM_Pilot.Tests;

public sealed class TokenTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(DateTime.Today.AddHours(12), TimeZoneInfo.Local.GetUtcOffset(DateTime.Today.AddHours(12)));
    private readonly string _root = Directory.CreateTempSubdirectory("llm-pilot-tokens").FullName;
    private string Claude => Path.Combine(_root, "claude");
    private string Codex => Path.Combine(_root, "codex");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);

    /// <summary>Tokens of one day; null when the tool has no logs.</summary>
    private static TokenUsage? On(IReadOnlyList<UsageRow>? rows, DateOnly? day = null)
        => rows is null ? null : UsageTable.Sum(rows.Where(r => r.Day == (day ?? Today)));

    private CloudTokenReader Reader() => new(new[] { Claude }, new[] { Codex });

    private static void Append(string folder, string name, string text)
    {
        Directory.CreateDirectory(folder);
        File.AppendAllText(Path.Combine(folder, name), text);
        File.SetLastWriteTimeUtc(Path.Combine(folder, name), Now.UtcDateTime);
    }

    private static string Time(DateTimeOffset? at = null) => (at ?? Now).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

    private static string Answer(string id, int output, DateTimeOffset? at = null, string model = "claude-opus") =>
        $$$$"""{"type":"assistant","timestamp":"{{{{Time(at)}}}}","requestId":"r-{{{{id}}}}","message":{"id":"{{{{id}}}}","model":"{{{{model}}}}","usage":{"input_tokens":10,"cache_creation_input_tokens":5,"cache_read_input_tokens":1000,"output_tokens":{{{{output}}}}}}}""" + "\n";

    private static string Usage(int input, int cached, int output) => $$$$"""{"input_tokens":{{{{input}}}},"cached_input_tokens":{{{{cached}}}},"output_tokens":{{{{output}}}}}""";

    private static string Count(string? last, string? total, DateTimeOffset? at = null) =>
        $$$$"""{"timestamp":"{{{{Time(at)}}}}","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{{{{last ?? "null"}}}},"total_token_usage":{{{{total ?? "null"}}}}}}}""" + "\n";

    [Fact]
    public void Missing_folders_are_unknown_and_empty_ones_are_zero()
    {
        Assert.Equal(new CloudTokens(null, null), Reader().Scan(Now));
        Directory.CreateDirectory(Claude);
        Assert.Empty(Reader().Scan(Now).ClaudeCode!);
        Assert.Null(Reader().Scan(Now).Codex);
    }

    [Fact]
    public void Claude_answers_count_once_with_their_final_value()
    {
        Append(Path.Combine(Claude, "a"), "one.jsonl", """{"type":"user","message":{"content":"\"usage\""}}""" + "\n" + "{damaged \"usage\"\n"
            + Answer("m1", 3) + Answer("m1", 80) + Answer("old", 500, Now.AddDays(-1)) + Answer("local", 500, model: "qwen3:8b"));
        Append(Path.Combine(Claude, "a", "one", "subagents"), "agent.jsonl", Answer("m1", 80) + Answer("m2", 20));
        Assert.Equal(new TokenUsage(30, 100, 2000), On(Reader().Scan(Now).ClaudeCode));
        Assert.Equal(500, On(Reader().Scan(Now).ClaudeCode, Today.AddDays(-1))!.Value.Output);
    }

    [Fact]
    public void Only_complete_appended_lines_are_read()
    {
        var reader = Reader();
        var line = Answer("m1", 7);
        Append(Claude, "one.jsonl", line[..40]);
        Assert.Empty(reader.Scan(Now).ClaudeCode!);
        Append(Claude, "one.jsonl", line[40..]);
        Assert.Equal(7, On(reader.Scan(Now).ClaudeCode)!.Value.Output);
        Append(Claude, "one.jsonl", new string('x', 200_000) + "\n" + Answer("m2", 5)); // longer than the read buffer
        Assert.Equal(12, On(reader.Scan(Now).ClaudeCode)!.Value.Output);
        Assert.Equal(12, On(reader.Scan(Now).ClaudeCode)!.Value.Output);
        Assert.Equal(0, On(reader.Scan(Now.AddDays(1)).ClaudeCode, Today.AddDays(1))!.Value.Output); // a new day starts at 0
        Assert.Equal(12, On(reader.Scan(Now.AddDays(400)).ClaudeCode)!.Value.Output); // and old days stay
        Assert.Equal(12, On(reader.Scan(Now).ClaudeCode)!.Value.Output); // the clock was set back
    }

    [Fact]
    public void Codex_counts_every_step_once_without_the_cached_input()
    {
        Append(Path.Combine(Codex, "2026"), "rollout-a.jsonl",
            Count(Usage(100, 0, 10), Usage(100, 0, 10), Now.AddDays(-1))
            + Count(Usage(200, 150, 20), Usage(300, 150, 30)) + Count(Usage(200, 150, 20), Usage(300, 150, 30)) // repeated
            + Count(null, null)
            + Count(null, Usage(360, 190, 35))); // only the running total
        Assert.Equal(new TokenUsage(70, 25, 190), On(Reader().Scan(Now).Codex));
    }

    [Fact]
    public void Codex_skips_the_copied_start_of_a_fork_and_local_models()
    {
        static string Meta(string id, string more) => $$$$"""{"type":"session_meta","payload":{"id":"{{{{id}}}}"{{{{more}}}}}}""" + "\n";
        static string Turn(string id) => $$$$"""{"type":"turn_context","payload":{"turn_id":"{{{{id}}}}"}}""" + "\n";
        Append(Codex, "rollout-fork.jsonl", Meta("0199-5", ",\"forked_from_id\":\"0199-1\"") + Meta("0199-1", "") + Turn("0199-2")
            + Count(Usage(900, 0, 90), Usage(900, 0, 90)) + Turn("0199-6") + Count(Usage(50, 40, 5), Usage(950, 40, 95)));
        Append(Codex, "rollout-local.jsonl", Meta("0199-7", ",\"model_provider\":\"ollama\"") + Count(Usage(70, 0, 7), Usage(70, 0, 7)));
        Assert.Equal(new TokenUsage(10, 5, 40), On(Reader().Scan(Now).Codex));
    }

    [Fact]
    public void A_session_moved_to_the_archive_is_not_counted_twice()
    {
        var reader = new CloudTokenReader(Array.Empty<string>(), new[] { Path.Combine(Codex, "sessions"), Path.Combine(Codex, "archive") });
        Append(Path.Combine(Codex, "sessions"), "rollout-a.jsonl", Count(Usage(10, 0, 1), null));
        Assert.Equal(11, On(reader.Scan(Now).Codex)!.Value.Total);
        Directory.Move(Path.Combine(Codex, "sessions"), Path.Combine(Codex, "archive"));
        Assert.Equal(11, On(reader.Scan(Now).Codex)!.Value.Total);
    }

    [Fact]
    public void Logs_are_split_by_project_folder_and_model()
    {
        static string In(string folder, string line) => line.Replace("{\"type\":\"assistant\"", "{\"cwd\":\"" + folder + "\",\"type\":\"assistant\"");
        Append(Path.Combine(Claude, "a"), "one.jsonl", In("/a", Answer("m1", 1)) + In("/a/sub", Answer("m2", 2)) + In("/a", Answer("m3", 4, model: "claude-haiku")));
        Append(Path.Combine(Claude, "b"), "two.jsonl", In("/b", Answer("m4", 8)));
        static string Turn(string model) => $$$$"""{"type":"turn_context","payload":{"turn_id":"1","model":"{{{{model}}}}"}}""" + "\n";
        Append(Codex, "rollout-a.jsonl", """{"type":"session_meta","payload":{"id":"1","cwd":"/c"}}""" + "\n"
            + Turn("gpt-a") + Count(Usage(5, 0, 1), null) + Turn("gpt-b") + Count(Usage(7, 0, 2), null));
        var tokens = Reader().Scan(Now);
        Assert.Equal(new[] { ("/a", "claude-haiku", 4L), ("/a", "claude-opus", 3L), ("/b", "claude-opus", 8L) },
            tokens.ClaudeCode!.Select(r => (r.Program, r.Model, r.Tokens.Output)).Order());
        Assert.Equal(new[] { ("/c", "gpt-a", 1L), ("/c", "gpt-b", 2L) }, tokens.Codex!.Select(r => (r.Program, r.Model, r.Tokens.Output)).Order());
    }

    [Theory]
    [InlineData(@"C:\src\App\.claude\worktrees\calm-river-1a2b3c", @"C:\src\App")]
    [InlineData("/src/App/.claude/worktrees/calm-river/sub", "/src/App")]
    [InlineData(@"C:\src\App", @"C:\src\App")]
    [InlineData("", "")]
    public void A_worktree_counts_for_its_project(string folder, string project)
        => Assert.Equal(project, CloudTokenReader.ProjectFolder(folder));

    [Fact]
    public void Days_stay_known_after_their_logs_are_deleted()
    {
        var path = Path.Combine(_root, "history", "log-token-history.json");
        CloudTokenReader Reader() => new(new[] { Claude }, new[] { Codex }, path);
        var old = Now.AddDays(-100);
        Append(Path.Combine(Claude, "a"), "old.jsonl", Answer("m1", 7, old));
        Append(Path.Combine(Claude, "a"), "gone.jsonl", Answer("m2", 5, Now.AddDays(-3)));
        Append(Path.Combine(Claude, "a"), "new.jsonl", Answer("m3", 3));
        Assert.Equal(15, UsageTable.Sum(Reader().Scan(Now).ClaudeCode!).Output); // the first scan reads everything

        File.Delete(Path.Combine(Claude, "a", "old.jsonl"));
        File.Delete(Path.Combine(Claude, "a", "gone.jsonl"));
        Append(Path.Combine(Claude, "a"), "new.jsonl", Answer("m4", 20));
        var reader = Reader();
        var rows = reader.Scan(Now).ClaudeCode!;
        Assert.Equal(7, On(rows, DateOnly.FromDateTime(old.LocalDateTime))!.Value.Output);
        Assert.Equal(5, On(rows, Today.AddDays(-3))!.Value.Output);
        Assert.Equal(23, On(rows)!.Value.Output);

        Append(Path.Combine(Claude, "a"), "new.jsonl", Answer("m5", 1, Now.AddDays(1)));
        Assert.Equal(36, UsageTable.Sum(reader.Scan(Now.AddDays(1)).ClaudeCode!).Output);
        File.WriteAllText(path, "{broken");
        Assert.Equal(24, UsageTable.Sum(Reader().Scan(Now.AddDays(1)).ClaudeCode!).Output);
    }

    [Fact]
    public void Codex_limits_are_those_of_the_newest_answer()
    {
        static string Limits(string limits, DateTimeOffset at) => $$$"""{"timestamp":"{{{Time(at)}}}","type":"event_msg","payload":{"type":"token_count","info":null,"rate_limits":{{{limits}}}}}""" + "\n";
        Append(Codex, "rollout-b.jsonl", Limits("""{"limit_id":"codex","primary":{"used_percent":37.5,"window_minutes":300,"resets_at":1800000000},"secondary":{"used_percent":60,"window_minutes":10080,"resets_at":null},"credits":{"has_credits":true,"unlimited":false,"balance":"120.5"}}""", Now)
            + Limits("""{"limit_id":"other_model","primary":{"used_percent":1,"window_minutes":300}}""", Now.AddMinutes(1)) + Limits("null", Now.AddMinutes(2)));
        Append(Codex, "rollout-c.jsonl", Limits("""{"primary":{"used_percent":99,"window_minutes":300}}""", Now.AddHours(-1)));
        var limits = Reader().Scan(Now).Limits!;
        Assert.Equal("120.5", limits.Credits);
        Assert.Equal(new[] { new PlanLimit(37.5, TimeSpan.FromHours(5), DateTimeOffset.FromUnixTimeSeconds(1800000000)), new PlanLimit(60, TimeSpan.FromDays(7), null) }, limits.Limits);
    }

    [Fact]
    public void Runner_observations_add_only_what_is_new()
    {
        var tracker = new RunnerActivityTracker();
        (long, long) See(int second, RunnerSlot slot)
        {
            var activity = tracker.Observe(new[] { (1, (IReadOnlyList<RunnerSlot>)new[] { slot }) }, Now.AddSeconds(second));
            return (activity.NewPromptTokens, activity.NewGeneratedTokens);
        }
        Assert.Equal((0, 0), See(0, new RunnerSlot(0, false, 5, 900, 80))); // finished before the start
        Assert.Equal((900, 10), See(2, new RunnerSlot(0, true, 6, 900, 10)));
        Assert.Equal((0, 100), See(4, new RunnerSlot(0, true, 6, 900, 110)));
        Assert.Equal((0, 40), See(6, new RunnerSlot(0, false, 6, 900, 150)));
        Assert.Equal((0, 0), See(8, new RunnerSlot(0, false, 6, 900, 150)));
        Assert.Equal((300, 30), See(10, new RunnerSlot(0, false, 9, 300, 30))); // ran between two observations
        Assert.Equal((0, 0), See(12, new RunnerSlot(0, false, null, null, null)));
    }

    [Fact]
    public void Local_tokens_survive_a_restart()
    {
        var path = Path.Combine(_root, "token-history.json");
        var log = new LocalTokenLog();
        Assert.Null(log.Day(Now));
        log.Add(1, 1, Now.AddDays(-400));
        log.Add(100, 20, Now);
        log.Save(path);
        var loaded = LocalTokenLog.Load(path);
        loaded.Add(1, 2, Now);
        Assert.Equal(new TokenUsage(101, 22), loaded.Day(Now));
        Assert.Equal(new TokenUsage(1, 1), loaded.Day(Now.AddDays(-400)));
        File.WriteAllText(path, $$$"""{"{{{Today:yyyy-MM-dd}}}":{"Input":100,"Output":20,"CacheRead":0,"Total":120}}"""); // written by 1.5.0
        loaded = LocalTokenLog.Load(path);
        loaded.Add(5, 1, Now, "Ollama", "qwen3:8b");
        loaded.Save(path);
        loaded = LocalTokenLog.Load(path);
        Assert.Equal(new TokenUsage(105, 21), loaded.Day(Now));
        Assert.Equal(new[] { new UsageRow(Today, "Ollama", "qwen3:8b", new TokenUsage(5, 1)), new UsageRow(Today, "", "", new TokenUsage(100, 20)) }, loaded.Rows());
        File.WriteAllText(path, "{broken");
        Assert.Null(LocalTokenLog.Load(path).Day(Now));
        Assert.True(File.Exists(path + ".defekt"));
    }
}
