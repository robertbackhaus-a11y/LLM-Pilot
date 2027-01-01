namespace LLM_Pilot.Core.Backends;

/// <summary>
/// MB01: known backend kinds, Ollama and Basalt; anything else is
/// reported as <see cref="Unknown"/> ("N"), never guessed or silently mapped onto Ollama.
/// </summary>
public enum BackendKind
{
    Unknown,
    Ollama,
    Basalt,
}

/// <summary>
/// MB01: maps a configured backend type onto a known <see cref="BackendKind"/>. An unrecognised type
/// yields <see cref="BackendKind.Unknown"/> (reported as "N"), it is never guessed.
/// </summary>
public static class BackendKinds
{
    public const string OllamaId = "ollama";
    public const string BasaltId = "basalt";

    public static BackendKind Resolve(string? kind)
        => (kind ?? "").Trim().ToLowerInvariant() switch
        {
            OllamaId => BackendKind.Ollama,
            BasaltId => BackendKind.Basalt,
            _ => BackendKind.Unknown,
        };

    public static string Describe(BackendKind kind) => kind switch
    {
        BackendKind.Ollama => "Ollama",
        BackendKind.Basalt => "Basalt",
        _ => "N (unknown backend)",
    };
}

/// <summary>
/// MB03: stable identifiers for configured backend endpoints. The id is derived from the endpoint so it
/// survives a restart and is unique per endpoint; it is what attributes every value to one backend.
/// </summary>
public static class BackendIds
{
    /// <summary>Derive a stable, non-empty identifier from an endpoint URL (host:port or path).</summary>
    public static string FromEndpoint(string? endpoint)
    {
        var value = (endpoint ?? "").Trim().TrimEnd('/');
        if (value.Length == 0) return "backend";
        try
        {
            var uri = new Uri(value);
            var hostPort = uri.Host + (uri.IsDefaultPort ? "" : ":" + uri.Port);
            var path = uri.AbsolutePath.Trim('/');
            return path.Length == 0 ? hostPort : hostPort + "/" + path;
        }
        catch
        {
            return value; // not a parseable URL: keep it as configured rather than inventing an id
        }
    }
}

/// <summary>Raised when a configured backend type is not supported; the value stays "N".</summary>
public sealed class BackendNotSupportedException : Exception
{
    public BackendNotSupportedException(string kind) : base($"Unsupported backend type '{kind}' - reported as N.")
    { Kind = BackendKind.Unknown; }

    public BackendKind Kind { get; }
}
