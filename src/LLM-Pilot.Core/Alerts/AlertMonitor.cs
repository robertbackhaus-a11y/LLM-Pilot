using System.Globalization;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot.Core.Alerts;

public enum AlertKind { Temperature, Vram, Outage, Budget }

/// <summary>
/// Decides when a lasting condition is worth a notification: once when it starts, and again only after it was gone
/// for <see cref="Rearm"/>. A value that swings around its limit therefore does not notify again and again.
/// </summary>
public sealed class AlertMonitor
{
    public static readonly TimeSpan Rearm = TimeSpan.FromMinutes(10);
    private readonly Dictionary<AlertKind, DateTimeOffset> _lastActive = new();

    public bool ShouldNotify(AlertKind kind, bool active, DateTimeOffset now)
    {
        if (!active) return false;
        var notify = !_lastActive.TryGetValue(kind, out var last) || now - last >= Rearm;
        _lastActive[kind] = now;
        return notify;
    }
}

/// <summary>Reports an Ollama server that was reachable and has been gone for a while.</summary>
public sealed class OutageDetector
{
    /// <summary>Loading a large model can delay a few answers; that is no outage.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private bool _wasOnline;
    private DateTimeOffset? _offlineSince;
    private DateTimeOffset _ignoreUntil;

    /// <param name="now">Time of the probe that delivered <paramref name="state"/>.</param>
    public bool IsOut(OllamaState state, DateTimeOffset now)
    {
        if (now <= _ignoreUntil) return false;
        if (state == OllamaState.Online) { _wasOnline = true; _offlineSince = null; }
        if (state != OllamaState.Offline || !_wasOnline) return false;
        _offlineSince ??= now;
        return now - _offlineSince >= Patience;
    }

    /// <summary>The server was stopped on purpose or the endpoint changed: wait until it is reachable again.</summary>
    public void Reset(DateTimeOffset now) { _wasOnline = false; _offlineSince = null; _ignoreUntil = now; }
}

/// <summary>Notifies once per month at 80 % and once at 100 % of the budget, also across restarts.</summary>
public static class BudgetAlert
{
    public const int WarningPercent = 80;

    /// <summary>
    /// Percentage to notify about, or null. <paramref name="shown"/> is the stored result of the last notification;
    /// a changed budget starts over.
    /// </summary>
    public static int? Due(string? shown, double? cost, double budget, DateTimeOffset now, out string key)
    {
        key = "";
        if (budget <= 0 || cost is not double spent) return null;
        int level = spent >= budget ? 100 : spent >= budget * WarningPercent / 100 ? WarningPercent : 0;
        if (level == 0) return null;
        var prefix = string.Create(CultureInfo.InvariantCulture, $"{now:yyyy-MM}|{budget}|");
        key = prefix + level;
        var done = shown is not null && shown.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(shown[prefix.Length..], out var last) ? last : 0;
        return level > done ? level : null;
    }
}
