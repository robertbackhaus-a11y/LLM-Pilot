using System.Text.Json;

namespace LLM_Pilot.Core.Usage;

/// <summary>
/// Keeps the last usage of one provider and renews it in the background. The figures are also kept in a file, so a
/// restart shows them at once and does not ask again earlier than necessary. Older months are read once and then stay in
/// that file, also when the provider no longer has them. The key itself is never in it.
/// </summary>
public sealed class ProviderUsageMonitor : IDisposable
{
    /// <summary>The providers update their figures every few minutes to hours.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    private readonly ProviderUsageClient _client;
    private readonly string _path;
    private readonly CancellationTokenSource _stop = new();
    private volatile ProviderUsage? _latest;
    private volatile string? _error;
    private DateTimeOffset _triedAt;
    private int _reading;

    public ProviderUsageMonitor(UsageProvider provider, ProviderUsageClient client, string? path = null)
    {
        _client = client;
        _path = path ?? CachePath(provider);
        try { _latest = File.Exists(_path) ? JsonSerializer.Deserialize<ProviderUsage>(File.ReadAllText(_path)) : null; }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException or UnauthorizedAccessException) { /* only a cache */ }
        if (_latest is { Rows: null }) _latest = null;
        _triedAt = _latest?.FetchedAt ?? default;
    }

    public static string CachePath(UsageProvider provider) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", $"usage-{provider.ToString().ToLowerInvariant()}.json");

    /// <summary>Figures of a removed or exchanged key must not stay behind.</summary>
    public static void Forget(UsageProvider provider)
    {
        try { File.Delete(CachePath(provider)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public ProviderUsage? Latest => _latest;
    /// <summary>Why the last attempt failed; null after a success.</summary>
    public string? Error => _error;
    /// <summary>False while months the provider still has are missing.</summary>
    public bool HistoryComplete(DateTimeOffset now) => _latest?.Since is { } since && since <= _client.Oldest(UtcDay(now));

    private static DateOnly UtcDay(DateTimeOffset time) => DateOnly.FromDateTime(time.UtcDateTime);

    /// <summary>
    /// First day to ask for again. Late figures can still change the last month, so it is read once a day; after a
    /// longer break the range reaches back to the last known day.
    /// </summary>
    private DateOnly FirstToRead(DateOnly today)
    {
        var first = UsageTable.Earliest(today);
        if (_latest is { Since: not null } known && UtcDay(known.FetchedAt) == today) return first;
        first = UsageTable.First(UsageRange.LastMonth, today);
        if (_latest is { Since: not null } old && UtcDay(old.FetchedAt).AddDays(-2) is var last && last < first) first = last;
        return first > _client.Oldest(today) ? first : _client.Oldest(today);
    }

    /// <summary>Replaces the days of <paramref name="read"/> and keeps all others.</summary>
    private void Merge(ProviderUsage read, DateOnly end)
    {
        var known = _latest is { Since: { } since } latest && since <= end ? latest : null;
        var first = read.Since!.Value;
        var rows = (known?.Rows ?? Array.Empty<UsageRow>()).Where(r => r.Day < first || r.Day >= end).Concat(read.Rows).OrderBy(r => r.Day).ToList();
        _latest = new ProviderUsage(_client.Named(rows), read.FetchedAt, read.DataUntil ?? known?.DataUntil, known?.Since < first ? known.Since : first);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_latest));
        File.Move(_path + ".tmp", _path, overwrite: true);
    }

    /// <summary>Reads the missing older months, newest first. What a failure leaves out follows with a later attempt.</summary>
    private async Task ReadHistoryAsync(DateTimeOffset now)
    {
        var oldest = _client.Oldest(UtcDay(now));
        while (_latest?.Since is { } end && end > oldest)
        {
            var first = end.AddDays(-ProviderUsageClient.MaxDays);
            var older = await _client.ReadAsync(first > oldest ? first : oldest, now, end, _stop.Token).ConfigureAwait(false);
            _stop.Token.ThrowIfCancellationRequested();
            Merge(older with { DataUntil = null }, end);
        }
    }

    /// <summary>Asks the provider when the figures are old enough; <paramref name="force"/> shortens that to a minute. Returns at once when there is nothing to do.</summary>
    public async Task RefreshAsync(DateTimeOffset now, bool force = false)
    {
        // A cached time in the future comes from a changed clock.
        if (now - _triedAt < (force ? TimeSpan.FromMinutes(1) : Interval) && _triedAt <= now) return;
        if (Interlocked.Exchange(ref _reading, 1) == 1) return;
        _triedAt = now;
        try
        {
            var today = UtcDay(now);
            var usage = await _client.ReadAsync(FirstToRead(today), now, ct: _stop.Token).ConfigureAwait(false);
            _stop.Token.ThrowIfCancellationRequested();
            _error = null;
            Merge(usage, today.AddDays(1));
            try { await ReadHistoryAsync(now).ConfigureAwait(false); }
            catch (ProviderUsageException) { /* the current figures are there; the view says since when */ }
        }
        catch (ProviderUsageException ex) { _error = ex.Message; }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException or UnauthorizedAccessException) { /* stopped, or only the cache failed */ }
        finally { Volatile.Write(ref _reading, 0); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _client.Dispose();
    }
}
