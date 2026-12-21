namespace LLM_Pilot.Core.Backends;

/// <summary>
/// MB01: single place that turns a configured backend type into an <see cref="IBackendClient"/>.
/// Only <c>ollama</c> is supported in this version; any other type resolves to
/// <see cref="BackendKind.Unknown"/> and is reported as "N" - it is never guessed and never
/// silently served by the Ollama implementation.
/// </summary>
public static class BackendFactory
{
    /// <summary>Known backend type names. Anything not listed here is unknown by definition.</summary>
    public static IReadOnlyList<string> KnownKinds { get; } = new[] { BackendKinds.OllamaId };

    public static BackendKind ResolveKind(string? configuredKind) => BackendKinds.Resolve(configuredKind);

    /// <summary>True when the configured type is supported in this version.</summary>
    public static bool IsSupported(string? configuredKind) => BackendKinds.Resolve(configuredKind) != BackendKind.Unknown;

    /// <summary>
    /// Creates the client for the configured type. Throws <see cref="BackendNotSupportedException"/>
    /// for an unknown type so the caller can show "N" instead of a value from another backend.
    /// </summary>
    public static IBackendClient Create(string? configuredKind, string endpoint, TimeSpan timeout)
    {
        return BackendKinds.Resolve(configuredKind) switch
        {
            BackendKind.Ollama => new OllamaBackend(endpoint, timeout),
            _ => throw new BackendNotSupportedException(configuredKind ?? ""),
        };
    }
}
