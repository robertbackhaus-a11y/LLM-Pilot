using System.Text.Json;

namespace LLM_Pilot.Core.Metrics;

/// <summary>Tokens of one day. <see cref="Input"/> never contains <see cref="CacheRead"/>.</summary>
public readonly record struct TokenUsage(long Input, long Output, long CacheRead = 0)
{
    /// <summary>Newly processed tokens; the cache is shown separately because it would drown everything else.</summary>
    public long Total => Input + Output;

    public static TokenUsage operator +(TokenUsage a, TokenUsage b) => new(a.Input + b.Input, a.Output + b.Output, a.CacheRead + b.CacheRead);
}

/// <summary>Tokens of today per tool; null when the tool has no log folder on this computer.</summary>
public sealed record CloudTokens(TokenUsage? ClaudeCode, TokenUsage? Codex);

/// <summary>
/// Reads today's tokens of Claude Code and Codex from the session logs both tools write on this computer. Nothing is
/// sent anywhere and only the counters are kept, never any text. Usage in the browser, in the apps, on other computers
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
    private readonly Dictionary<string, TokenUsage> _claudeAnswers = new(StringComparer.Ordinal);
    private DateTime _day;

    public CloudTokenReader(IReadOnlyList<string> claudeFolders, IReadOnlyList<string> codexFolders)
        => (_claudeFolders, _codexFolders) = (claudeFolders, codexFolders);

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
            new[] { Path.Combine(codex, "sessions"), Path.Combine(codex, "archived_sessions") });
    }

    /// <summary>Reads what was appended since the last scan and returns the tokens of the local day of <paramref name="now"/>.</summary>
    public CloudTokens Scan(DateTimeOffset now)
    {
        if (_day != now.Date)
        {
            _day = now.Date;
            _claudeFiles.Clear();
            _codexFiles.Clear();
            _claudeAnswers.Clear();
        }
        var claude = ReadNew(_claudeFolders, _claudeFiles, now, (_, line) => ReadClaude(line, now));
        var codex = ReadNew(_codexFolders, _codexFiles, now, (file, line) => ReadCodex(file, line, now));
        return new CloudTokens(
            claude ? _claudeAnswers.Values.Aggregate(default(TokenUsage), (sum, u) => sum + u) : null,
            codex ? _codexFiles.Values.Aggregate(default(TokenUsage), (sum, f) => sum + f.Usage) : null);
    }

    private sealed class LogFile
    {
        public long Offset;
        // Codex only:
        public TokenUsage Usage;
        public TokenUsage? Cumulative;
        public string? SessionId;
        public bool Inherited;
        public bool Local;
    }

    /// <summary>False when none of the folders exists.</summary>
    private static bool ReadNew(IReadOnlyList<string> folders, Dictionary<string, LogFile> files, DateTimeOffset now, Action<LogFile, ReadOnlyMemory<byte>> read)
    {
        var found = false;
        var midnight = new DateTimeOffset(now.Date, now.Offset);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            found = true;
            foreach (var info in new DirectoryInfo(folder).EnumerateFiles("*.jsonl", options))
            {
                if (info.LastWriteTimeUtc < midnight.UtcDateTime - ListingTolerance) continue;
                try
                {
                    using var stream = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
                    // Session file names are unique, and Codex moves a file when its session is archived. Files of
                    // Claude Code subagents can share a name, which their folder tells apart.
                    var key = info.Name.StartsWith("rollout-", StringComparison.Ordinal) ? info.Name : info.FullName;
                    var known = files.TryGetValue(key, out var file);
                    if (!known && File.GetLastWriteTimeUtc(stream.SafeFileHandle) < midnight.UtcDateTime && stream.Length == info.Length) continue;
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

    private void ReadClaude(ReadOnlyMemory<byte> line, DateTimeOffset now)
    {
        if (line.Span.IndexOf("\"usage\""u8) < 0) return;
        using var document = TryParse(line);
        if (document is null) return;
        var root = document.RootElement;
        if (Text(root, "type") != "assistant" || !IsToday(root, now)) return;
        var message = Object(root, "message");
        var usage = Object(message, "usage");
        if (usage.ValueKind != JsonValueKind.Object) return;
        // Claude Code can be pointed at a local server; those tokens belong to the local models.
        if (Text(message, "model") is string model && !model.Contains("claude", StringComparison.OrdinalIgnoreCase)) return;
        var id = Text(message, "id") is string answer ? answer + "|" + Text(root, "requestId") : Text(root, "uuid");
        if (id is null) return;
        var next = new TokenUsage(Number(usage, "input_tokens") + Number(usage, "cache_creation_input_tokens"),
            Number(usage, "output_tokens"), Number(usage, "cache_read_input_tokens"));
        // Earlier lines of one answer can carry a counter that is not final yet.
        _claudeAnswers.TryGetValue(id, out var known);
        _claudeAnswers[id] = new TokenUsage(Math.Max(known.Input, next.Input), Math.Max(known.Output, next.Output), Math.Max(known.CacheRead, next.CacheRead));
    }

    private static void ReadCodex(LogFile file, ReadOnlyMemory<byte> line, DateTimeOffset now)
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
                file.Inherited = Text(payload, "forked_from_id") is not null;
                file.Local = Text(payload, "model_provider") is string provider
                    && (provider.Contains("ollama", StringComparison.OrdinalIgnoreCase) || provider.Contains("lmstudio", StringComparison.OrdinalIgnoreCase)
                        || provider.Equals("oss", StringComparison.OrdinalIgnoreCase));
                return;
            // A forked session starts with a copy of its origin. The ids are ordered by time (UUIDv7), so the
            // first turn that is younger than the session itself ends the copy.
            case "turn_context" when file.Inherited:
                if (Text(payload, "turn_id") is string turn && string.CompareOrdinal(turn, file.SessionId) >= 0) file.Inherited = false;
                return;
            case "event_msg" when Text(payload, "type") == "token_count":
                var info = Object(payload, "info");
                var total = CodexUsage(Object(info, "total_token_usage"));
                var last = CodexUsage(Object(info, "last_token_usage"));
                var before = file.Cumulative;
                if (total is not null) file.Cumulative = total;
                if (total is not null && total == before) return; // the same state reported again
                if (file.Inherited || file.Local || !IsToday(root, now)) return;
                if (last is { } step) file.Usage += step;
                else if (total is { } sum)
                {
                    var old = before ?? default;
                    file.Usage += new TokenUsage(Math.Max(0, sum.Input - old.Input), Math.Max(0, sum.Output - old.Output), Math.Max(0, sum.CacheRead - old.CacheRead));
                }
                return;
        }
    }

    /// <summary>OpenAI counts cached tokens as part of the input and reasoning as part of the output.</summary>
    private static TokenUsage? CodexUsage(JsonElement usage)
    {
        if (usage.ValueKind != JsonValueKind.Object) return null;
        var input = Number(usage, "input_tokens");
        var cached = Math.Min(input, Number(usage, "cached_input_tokens"));
        return new TokenUsage(input - cached, Number(usage, "output_tokens"), cached);
    }

    private static bool IsToday(JsonElement root, DateTimeOffset now)
        => root.TryGetProperty("timestamp", out var value) && value.ValueKind == JsonValueKind.String
           && value.TryGetDateTimeOffset(out var time) && time.ToOffset(now.Offset).Date == now.Date;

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
}
