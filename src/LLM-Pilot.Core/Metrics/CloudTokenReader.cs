using System.Text.Json;
using LLM_Pilot.Core.Usage;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Tokens of one day. <see cref="Input"/> never contains <see cref="CacheRead"/>.</summary>
public readonly record struct TokenUsage(long Input, long Output, long CacheRead = 0)
{
    /// <summary>Newly processed tokens; the cache is shown separately because it would drown everything else.</summary>
    public long Total => Input + Output;

    public static TokenUsage operator +(TokenUsage a, TokenUsage b) => new(a.Input + b.Input, a.Output + b.Output, a.CacheRead + b.CacheRead);
}

/// <summary>
/// Rows per day, project folder and model and tool; null when the tool has no log folder on this computer. Days are
/// local days, and <see cref="UsageRow.Program"/> holds the project folder.
/// </summary>
public sealed record CloudTokens(IReadOnlyList<UsageRow>? ClaudeCode, IReadOnlyList<UsageRow>? Codex, CodexLimits? Limits = null);

/// <summary>Used share of one limit of a plan. <see cref="ResetsAt"/> is null when it is not known.</summary>
public sealed record PlanLimit(double UsedPercent, TimeSpan Window, DateTimeOffset? ResetsAt);

/// <summary>Limits and credits of the ChatGPT plan at the last answer Codex got. <see cref="Credits"/> is null when not reported.</summary>
public sealed record CodexLimits(DateTimeOffset At, IReadOnlyList<PlanLimit> Limits, string? Credits);

/// <summary>
/// Reads the tokens of Claude Code and Codex from the session logs both tools write on this computer. Claude Code deletes
/// old logs, so the sums per day are kept in a file of their own. Only the first scan reads all logs. Nothing is sent anywhere and only the counters are kept, never any text. Usage in the browser, in the apps, on other computers
/// or through an API key in other programs is not in these logs. Not thread-safe: one scan at a time.
/// </summary>
public sealed class CloudTokenReader
{
    /// <summary>
    /// Windows updates the time in the folder listing only when a file is closed, and Codex keeps its log open. Files
    /// of the last days are therefore opened, where a length other than the listed one shows that the file is in use.
    /// </summary>
    private static readonly TimeSpan ListingTolerance = TimeSpan.FromDays(7);

    private readonly IReadOnlyList<string> _claudeFolders;
    private readonly IReadOnlyList<string> _codexFolders;
    private readonly Dictionary<string, LogFile> _claudeFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LogFile> _codexFiles = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Claude Code repeats an answer on several lines and copies it into resumed sessions; its id counts once.</summary>
    private readonly Dictionary<string, UsageRow> _claudeAnswers = new(StringComparer.Ordinal);
    private DateOnly _first;
    private CodexLimits? _limits;
    private readonly string? _historyPath;
    private History? _history;

    /// <summary>The sums at the time of the last save; the days since then are read from the logs again.</summary>
    private sealed record History(DateOnly SavedOn, IReadOnlyList<UsageRow>? ClaudeCode, IReadOnlyList<UsageRow>? Codex);

    /// <summary>Without <paramref name="historyPath"/> only the days still in the logs are known.</summary>
    public CloudTokenReader(IReadOnlyList<string> claudeFolders, IReadOnlyList<string> codexFolders, string? historyPath = null)
    {
        (_claudeFolders, _codexFolders, _historyPath) = (claudeFolders, codexFolders, historyPath);
        try { _history = File.Exists(historyPath) ? JsonSerializer.Deserialize<History>(File.ReadAllText(historyPath)) : null; }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException or UnauthorizedAccessException) { /* the logs are read in full again */ }
    }

    public static string HistoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", "log-token-history.json");

    /// <summary>Uses the folders of the current user, or those set by CLAUDE_CONFIG_DIR and CODEX_HOME.</summary>
    public static CloudTokenReader ForCurrentUser()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var claude = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var codex = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(codex)) codex = Path.Combine(home, ".codex");
        return new CloudTokenReader(
            string.IsNullOrWhiteSpace(claude)
                ? new[] { Path.Combine(home, ".claude", "projects"), Path.Combine(home, ".config", "claude", "projects") }
                : new[] { Path.Combine(claude, "projects") },
            new[] { Path.Combine(codex, "sessions"), Path.Combine(codex, "archived_sessions") }, HistoryPath);
    }

    /// <summary>Reads what was appended since the last scan and returns the rows up to the local day of <paramref name="now"/>.</summary>
    public CloudTokens Scan(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var first = UsageTable.Beginning;
        if (_history is not null)
        {
            first = UsageTable.First(UsageRange.LastMonth, today);
            if (_history.SavedOn.AddDays(-1) < first) first = _history.SavedOn.AddDays(-1);
        }
        if (first < _first) Clear(); // the clock was set back: older lines were skipped
        _first = first;
        var claude = ReadNew(_claudeFolders, _claudeFiles, now, ReadClaude);
        var codex = ReadNew(_codexFolders, _codexFiles, now, ReadCodex);
        foreach (var old in _claudeAnswers.Where(a => a.Value.Day < first).Select(a => a.Key).ToList()) _claudeAnswers.Remove(old);
        var tokens = new CloudTokens(
            WithHistory(claude ? Merge(_claudeAnswers.Values, first, today) : null, _history?.ClaudeCode, today),
            WithHistory(codex ? Merge(_codexFiles.Values.SelectMany(f => f.Usage.Select(u => new UsageRow(u.Key.Day, f.Project, u.Key.Model, u.Value))), first, today) : null, _history?.Codex, today), _limits);
        if (_historyPath is not null && _history?.SavedOn != today) Save(new History(today, tokens.ClaudeCode, tokens.Codex));
        return tokens;
    }

    /// <summary>A day counts as a whole from the side that knows more of it, because logs disappear one by one.</summary>
    private static IReadOnlyList<UsageRow>? WithHistory(List<UsageRow>? read, IReadOnlyList<UsageRow>? kept, DateOnly today)
    {
        if (kept is null || kept.Count == 0) return read;
        static long Size(IEnumerable<UsageRow> rows) => UsageTable.Sum(rows) is var sum ? sum.Total + sum.CacheRead : 0;
        var days = (read ?? new()).ToLookup(r => r.Day);
        var old = kept.Where(r => r.Day <= today).ToLookup(r => r.Day);
        return days.Select(d => d.Key).Union(old.Select(d => d.Key)).Order()
            .SelectMany(day => Size(days[day]) >= Size(old[day]) ? days[day] : old[day]).ToList();
    }

    private void Save(History history)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_historyPath)!);
            File.WriteAllText(_historyPath + ".tmp", JsonSerializer.Serialize(history));
            File.Move(_historyPath + ".tmp", _historyPath!, overwrite: true);
            _history = history;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the next scan tries again */ }
    }

    private void Clear()
    {
        _claudeFiles.Clear();
        _codexFiles.Clear();
        _claudeAnswers.Clear();
    }

    private static List<UsageRow> Merge(IEnumerable<UsageRow> rows, DateOnly first, DateOnly last)
        => UsageTable.Within(rows, first, last).GroupBy(r => (r.Day, r.Program, r.Model))
            .Select(g => new UsageRow(g.Key.Day, g.Key.Program, g.Key.Model, UsageTable.Sum(g))).ToList();

    private sealed class LogFile
    {
        public long Offset;
        /// <summary>Folder the session was started in.</summary>
        public string Project = "";
        // Codex only:
        public readonly Dictionary<(DateOnly Day, string Model), TokenUsage> Usage = new();
        public string Model = "";
        public TokenUsage? Cumulative;
        public string? SessionId;
        public bool Inherited;
        public bool Local;
    }

    /// <summary>False when none of the folders exists.</summary>
    private bool ReadNew(IReadOnlyList<string> folders, Dictionary<string, LogFile> files, DateTimeOffset now, Action<LogFile, ReadOnlyMemory<byte>> read)
    {
        var found = false;
        var start = _first.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            found = true;
            foreach (var info in new DirectoryInfo(folder).EnumerateFiles("*.jsonl", options))
            {
                if (info.LastWriteTimeUtc < start - ListingTolerance) continue;
                // Session file names are unique, and Codex moves a file when its session is archived. Files of
                // Claude Code subagents can share a name, which their folder tells apart.
                var key = info.Name.StartsWith("rollout-", StringComparison.Ordinal) ? info.Name : info.FullName;
                var known = files.TryGetValue(key, out var file);
                // A month can hold thousands of finished files; only those of the last days can still be open.
                if (known && info.Length == file!.Offset && info.LastWriteTimeUtc < now.UtcDateTime - ListingTolerance) continue;
                try
                {
                    using var stream = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
                    if (!known && File.GetLastWriteTimeUtc(stream.SafeFileHandle) < start && stream.Length == info.Length) continue;
                    if (file is null || stream.Length < file.Offset) files[key] = file = new LogFile();
                    if (stream.Length > file.Offset) ReadLines(stream, file, read);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the next scan tries again */ }
            }
        }
        return found;
    }

    /// <summary>Hands over every complete line after the offset; a line still being written waits for the next scan.</summary>
    private static void ReadLines(FileStream stream, LogFile file, Action<LogFile, ReadOnlyMemory<byte>> read)
    {
        stream.Position = file.Offset;
        var buffer = new byte[1 << 16];
        var filled = 0;
        while (true)
        {
            if (filled == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
            var count = stream.Read(buffer, filled, buffer.Length - filled);
            if (count == 0) return;
            var start = 0;
            var search = filled;
            filled += count;
            int length;
            while ((length = buffer.AsSpan(search, filled - search).IndexOf((byte)'\n')) >= 0)
            {
                var end = search + length;
                file.Offset += end + 1 - start;
                read(file, buffer.AsMemory(start, end - start));
                start = search = end + 1;
            }
            buffer.AsSpan(start, filled - start).CopyTo(buffer);
            filled -= start;
        }
    }

    private void ReadClaude(LogFile file, ReadOnlyMemory<byte> line)
    {
        if (line.Span.IndexOf("\"usage\""u8) < 0) return;
        using var document = TryParse(line);
        if (document is null) return;
        var root = document.RootElement;
        if (Text(root, "type") != "assistant" || Day(root) is not { } day || day < _first) return;
        var message = Object(root, "message");
        var usage = Object(message, "usage");
        if (usage.ValueKind != JsonValueKind.Object) return;
        // Claude Code can be pointed at a local server; those tokens belong to the local models.
        var model = Text(message, "model") ?? "";
        if (model.Length > 0 && !model.Contains("claude", StringComparison.OrdinalIgnoreCase)) return;
        var id = Text(message, "id") is string answer ? answer + "|" + Text(root, "requestId") : Text(root, "uuid");
        if (id is null) return;
        var next = new TokenUsage(Number(usage, "input_tokens") + Number(usage, "cache_creation_input_tokens"),
            Number(usage, "output_tokens"), Number(usage, "cache_read_input_tokens"));
        // The folder can change within a session; the one it was started in names the project.
        if (file.Project.Length == 0) file.Project = ProjectFolder(Text(root, "cwd") ?? "");
        if (!_claudeAnswers.TryGetValue(id, out var known)) { _claudeAnswers[id] = new UsageRow(day, file.Project, model, next); return; }
        // Earlier lines of one answer can carry a counter that is not final yet.
        var old = known.Tokens;
        _claudeAnswers[id] = known with { Tokens = new TokenUsage(Math.Max(old.Input, next.Input), Math.Max(old.Output, next.Output), Math.Max(old.CacheRead, next.CacheRead)) };
    }

    private void ReadCodex(LogFile file, ReadOnlyMemory<byte> line)
    {
        var span = line.Span;
        if (span.IndexOf("\"token_count\""u8) < 0 && span.IndexOf("\"session_meta\""u8) < 0 && span.IndexOf("\"turn_context\""u8) < 0) return;
        using var document = TryParse(line);
        if (document is null) return;
        var root = document.RootElement;
        var payload = Object(root, "payload");
        switch (Text(root, "type"))
        {
            // Only the first one describes this file; a forked session repeats the one of its origin.
            case "session_meta" when file.SessionId is null:
                file.SessionId = Text(payload, "id") ?? "";
                file.Project = ProjectFolder(Text(payload, "cwd") ?? "");
                file.Inherited = Text(payload, "forked_from_id") is not null;
                file.Local = Text(payload, "model_provider") is string provider
                    && (provider.Contains("ollama", StringComparison.OrdinalIgnoreCase) || provider.Contains("lmstudio", StringComparison.OrdinalIgnoreCase)
                        || provider.Equals("oss", StringComparison.OrdinalIgnoreCase));
                return;
            // A forked session starts with a copy of its origin. The ids are ordered by time (UUIDv7), so the
            // first turn that is younger than the session itself ends the copy.
            case "turn_context":
                file.Model = Text(payload, "model") ?? file.Model;
                if (file.Inherited && Text(payload, "turn_id") is string turn && string.CompareOrdinal(turn, file.SessionId) >= 0) file.Inherited = false;
                return;
            case "event_msg" when Text(payload, "type") == "token_count":
                if (!file.Local) ReadLimits(root, Object(payload, "rate_limits"));
                var info = Object(payload, "info");
                var total = CodexUsage(Object(info, "total_token_usage"));
                var last = CodexUsage(Object(info, "last_token_usage"));
                var before = file.Cumulative;
                if (total is not null) file.Cumulative = total;
                if (total is not null && total == before) return; // the same state reported again
                if (file.Inherited || file.Local || Day(root) is not { } day || day < _first) return;
                if (last is { } step) Add(step);
                else if (total is { } sum)
                {
                    var old = before ?? default;
                    Add(new TokenUsage(Math.Max(0, sum.Input - old.Input), Math.Max(0, sum.Output - old.Output), Math.Max(0, sum.CacheRead - old.CacheRead)));
                }
                return;

                void Add(TokenUsage tokens) => file.Usage[(day, file.Model)] = file.Usage.GetValueOrDefault((day, file.Model)) + tokens;
        }
    }

    /// <summary>Keeps the newest limits of the plan. Single models can have limits of their own, which are left out.</summary>
    private void ReadLimits(JsonElement root, JsonElement limits)
    {
        if (limits.ValueKind != JsonValueKind.Object || Text(limits, "limit_id") is not (null or "codex")) return;
        if (!root.TryGetProperty("timestamp", out var value) || value.ValueKind != JsonValueKind.String || !value.TryGetDateTimeOffset(out var at) || at < _limits?.At) return;
        var windows = new List<PlanLimit>();
        foreach (var name in new[] { "primary", "secondary" })
        {
            var window = Object(limits, name);
            if (window.ValueKind != JsonValueKind.Object || !window.TryGetProperty("used_percent", out var used) || used.ValueKind != JsonValueKind.Number) continue;
            var reset = Number(window, "resets_at");
            windows.Add(new PlanLimit(used.GetDouble(), TimeSpan.FromMinutes(Math.Min(Number(window, "window_minutes"), 60 * 24 * 366)),
                reset is > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(reset) : null));
        }
        var credits = Object(limits, "credits");
        string? balance = null;
        if (credits.ValueKind == JsonValueKind.Object && credits.TryGetProperty("balance", out var left) && left.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            balance = left.ToString();
        if (windows.Count > 0 || balance is not null) _limits = new CodexLimits(at, windows, balance);
    }

    /// <summary>OpenAI counts cached tokens as part of the input and reasoning as part of the output.</summary>
    private static TokenUsage? CodexUsage(JsonElement usage)
    {
        if (usage.ValueKind != JsonValueKind.Object) return null;
        var input = Number(usage, "input_tokens");
        var cached = Math.Min(input, Number(usage, "cached_input_tokens"));
        return new TokenUsage(input - cached, Number(usage, "output_tokens"), cached);
    }

    /// <summary>Local day of a line; null without a readable time.</summary>
    private static DateOnly? Day(JsonElement root)
        => root.TryGetProperty("timestamp", out var value) && value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out var time)
            ? DateOnly.FromDateTime(time.LocalDateTime) : null;

    private static JsonDocument? TryParse(ReadOnlyMemory<byte> line)
    {
        try
        {
            var document = JsonDocument.Parse(line);
            if (document.RootElement.ValueKind == JsonValueKind.Object) return document;
            document.Dispose();
        }
        catch (JsonException) { /* a damaged line says nothing about the others */ }
        return null;
    }

    private static JsonElement Object(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : default;

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long Number(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? Math.Max(0, number) : 0;

    /// <summary>A worktree of Claude Code (project\.claude\worktrees\name) belongs to the project it was made from.</summary>
    internal static string ProjectFolder(string folder)
    {
        var at = folder.Replace('\\', '/').IndexOf("/.claude/worktrees/", StringComparison.OrdinalIgnoreCase);
        return at > 0 ? folder[..at] : folder;
    }
}
