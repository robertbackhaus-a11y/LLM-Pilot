namespace LLM_Pilot.Core.Backends;

/// <summary>
/// MB01: single place that turns a configured backend type into an <see cref="IBackendClient"/>.
/// <c>ollama</c> and <c>basalt</c> are supported; any other type resolves to
/// <see cref="BackendKind.Unknown"/> and is reported as "N" - it is never guessed and never
/// silently served by another implementation.
/// </summary>
public static class BackendFactory
{
    /// <summary>Known backend type names. Anything not listed here is unknown by definition.</summary>
    public static IReadOnlyList<string> KnownKinds { get; } = new[] { BackendKinds.OllamaId, BackendKinds.BasaltId };

    public static BackendKind ResolveKind(string? configuredKind) => BackendKinds.Resolve(configuredKind);

    /// <summary>True when the configured type is supported in this version.</summary>
    public static bool IsSupported(string? configuredKind) => BackendKinds.Resolve(configuredKind) != BackendKind.Unknown;

    /// <summary>
    /// Creates the client for the configured type. Throws <see cref="BackendNotSupportedException"/>
    /// for an unknown type so the caller can show "N" instead of a value from another backend.
    /// </summary>
    public static IBackendClient Create(string? configuredKind, string endpoint, TimeSpan timeout)
        => new ModelServerBackend(CreateClient(configuredKind, endpoint, timeout), BackendKinds.Resolve(configuredKind));

    /// <summary>The client itself, for monitoring and measurements. Same rule for an unknown type as <see cref="Create"/>.</summary>
    public static IModelServerClient CreateClient(string? configuredKind, string endpoint, TimeSpan timeout)
    {
        return BackendKinds.Resolve(configuredKind) switch
        {
            BackendKind.Ollama => new Ollama.OllamaClient(endpoint, timeout),
            BackendKind.Basalt => new Basalt.BasaltClient(endpoint, timeout),
            _ => throw new BackendNotSupportedException(configuredKind ?? ""),
        };
    }
}
