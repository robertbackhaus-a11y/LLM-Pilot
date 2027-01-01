using System.Text.Json;

namespace LLM_Pilot.Core.Usage;

/// <summary>
/// Keeps the last usage of one provider and renews it in the background. The figures are also kept in a file, so a
/// restart shows them at once and does not ask again earlier than necessary. The key itself is never in that file.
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

    /// <summary>Asks the provider when the figures are old enough; <paramref name="force"/> shortens that to a minute. Returns at once when there is nothing to do.</summary>
    public async Task RefreshAsync(DateTimeOffset now, bool force = false)
    {
        // A cached time in the future comes from a changed clock.
        if (now - _triedAt < (force ? TimeSpan.FromMinutes(1) : Interval) && _triedAt <= now) return;
        if (Interlocked.Exchange(ref _reading, 1) == 1) return;
        _triedAt = now;
        try
        {
            var usage = await _client.ReadAsync(UsageTable.Earliest(DateOnly.FromDateTime(now.UtcDateTime)), now, _stop.Token).ConfigureAwait(false);
            _stop.Token.ThrowIfCancellationRequested();
            _latest = usage;
            _error = null;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(usage));
            File.Move(_path + ".tmp", _path, overwrite: true);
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
