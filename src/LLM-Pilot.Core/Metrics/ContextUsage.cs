namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// IA03: context utilisation of one own request. The *used* figure comes only from the `context[]`
/// array that Ollama returns for the request itself (its length is the number of tokens the runner
/// actually holds for that request). The *window* figure comes from the configured context window
/// (/api/ps `context_length`) and is a configuration, never a measurement of usage. The two are kept
/// apart: a missing used value stays null ("n/a") and is never replaced by the window; a missing window
/// means no percentage can be computed.
/// </summary>
public readonly record struct ContextUsage(long? UsedTokens, long? WindowTokens)
{
    /// <summary>True when Ollama delivered the `context[]` array for this request.</summary>
    public bool HasUsed => UsedTokens is long u && u >= 0;

    /// <summary>True when the configured context window of the model is known.</summary>
    public bool HasWindow => WindowTokens is long w && w > 0;

    /// <summary>
    /// Utilisation as a fraction 0..1, or null when either basis is missing. Never derived from the
    /// configured window alone.
    /// </summary>
    public double? Fraction
    {
        get
        {
            if (UsedTokens is long u && WindowTokens is long w && w > 0) return (double)u / w;
            return null;
        }
    }

    /// <summary>Empty record: both bases unknown, everything renders as "n/a".</summary>
    public static ContextUsage Unknown => new(null, null);

    public ContextUsage WithWindow(long? window) => this with { WindowTokens = window };
}
