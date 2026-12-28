using System.Net;

namespace LLM_Pilot.Core.Ollama;

/// <summary>What a start or stop request actually achieved. The UI owns the wording.</summary>
public enum OllamaServerOutcome
{
    Started,
    Stopped,
    AlreadyRunning,
    NotRunning,
    /// <summary>The endpoint is not a plain http loopback address, so its process is not ours to control.</summary>
    NotLocal,
    NotInstalled,
    /// <summary>The port is served by something that is not Ollama (Docker, WSL relay, proxy); it is left alone.</summary>
    PortOwnedByOther,
    /// <summary>Ollama holds the port or its app is running, but the API does not answer.</summary>
    NotResponding,
    /// <summary>The server came back after the stop, e.g. because a Windows service supervises it.</summary>
    RestartedByOther,
    Failed,
}

public sealed record OllamaServerResult(OllamaServerOutcome Outcome, string? Detail = null)
{
    public bool Success => Outcome is OllamaServerOutcome.Started or OllamaServerOutcome.Stopped
        or OllamaServerOutcome.AlreadyRunning or OllamaServerOutcome.NotRunning;
}

/// <summary>One running process. <see cref="Path"/> is null when Windows denies access to it.</summary>
public sealed record OllamaProcessInfo(int Id, string Name, string? Path, int ParentId);

/// <summary>
/// How the server is launched; <see cref="Host"/> is set only when OLLAMA_HOST must be overridden. Without a
/// <see cref="WorkingDirectory"/> it is the folder of the executable.
/// </summary>
public sealed record OllamaLaunch(string FileName, string Arguments, string? Host, string? WorkingDirectory = null);

/// <summary>Operating system access needed by <see cref="OllamaServerControl"/>; replaced by a fake in tests.</summary>
public interface IOllamaServerHost
{
    /// <summary>PID listening on the port for the given loopback address, or null when nothing listens.</summary>
    int? FindListener(IPAddress address, int port);
    OllamaProcessInfo? GetProcess(int id);
    IReadOnlyList<int> FindProcesses(string name);
    /// <summary>Full path of an installed Ollama executable, or null.</summary>
    string? FindExecutable(string fileName);
    bool FileExists(string path);
    string? OllamaHostVariable { get; }
    void Start(OllamaLaunch launch);
    /// <summary>Ends the process and all its descendants (model runners hold the VRAM).</summary>
    void KillTree(int id);
    Task<bool> IsRespondingAsync(string endpoint, CancellationToken ct);
}

/// <summary>
/// Starts and stops the local Ollama server behind one endpoint.
/// The process is always identified by the endpoint's listening port, never by name alone, so a parallel
/// Ollama instance on another port is not touched. Behaviour of the Ollama desktop app this relies on
/// (checked in the Ollama v0.40.25 source, app/server/server.go and app/cmd/app/app.go):
/// it restarts "ollama serve" one second after it exits, so it has to be stopped itself; it accepts
/// "hidden" to start without a window; and on a port conflict it kills other "ollama serve" processes,
/// so it is only launched when it will use the endpoint's port.
/// </summary>
public sealed class OllamaServerControl
{
    public const string AppExecutable = "ollama app.exe";
    public const string ServerExecutable = "ollama.exe";
    private const string AppProcess = "ollama app";
    private const string ServerProcess = "ollama";
    private const int DefaultPort = 11434;

    private readonly IOllamaServerHost _host;
    private (int Port, string Path, bool IsApp)? _lastStopped;

    public OllamaServerControl(IOllamaServerHost? host = null) => _host = host ?? new WindowsOllamaServerHost();

    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromSeconds(45);
    public TimeSpan StopTimeout { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>How long the port must stay free after a stop; longer than the app's one second restart delay.</summary>
    public TimeSpan RestartWatch { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>True for a plain http endpoint on this computer's loopback address.</summary>
    public static bool IsLocal(string? endpoint) => TryParse(endpoint, out _, out _);

    public async Task<OllamaServerResult> StartAsync(string endpoint, CancellationToken ct = default)
    {
        if (!TryParse(endpoint, out var address, out var port)) return new(OllamaServerOutcome.NotLocal);
        try
        {
            if (_host.FindListener(address, port) is int listener)
            {
                if (await _host.IsRespondingAsync(endpoint, ct).ConfigureAwait(false))
                    return new(OllamaServerOutcome.AlreadyRunning);
                var owner = _host.GetProcess(listener);
                return IsNamed(owner, ServerProcess)
                    ? new(OllamaServerOutcome.NotResponding)
                    : new(OllamaServerOutcome.PortOwnedByOther, Describe(owner, listener));
            }

            // A second launch of a running app only focuses its window; it is already (re)starting the server.
            if (!AppIsResponsibleFor(port))
            {
                var launch = PlanLaunch(address, port);
                if (launch is null) return new(OllamaServerOutcome.NotInstalled);
                _host.Start(launch);
            }

            var started = await WaitAsync(() => _host.IsRespondingAsync(endpoint, ct), StartTimeout, ct).ConfigureAwait(false);
            return new(started ? OllamaServerOutcome.Started : OllamaServerOutcome.NotResponding);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(OllamaServerOutcome.Failed, ex.Message);
        }
    }

    public async Task<OllamaServerResult> StopAsync(string endpoint, CancellationToken ct = default)
    {
        if (!TryParse(endpoint, out var address, out var port)) return new(OllamaServerOutcome.NotLocal);
        try
        {
            if (_host.FindListener(address, port) is int listener)
            {
                var server = _host.GetProcess(listener);
                if (!IsNamed(server, ServerProcess))
                    return new(OllamaServerOutcome.PortOwnedByOther, Describe(server, listener));

                var parent = _host.GetProcess(server!.ParentId);
                var target = IsNamed(parent, AppProcess) ? parent! : server;
                _host.KillTree(target.Id);
                if (target.Path is string path) _lastStopped = (port, path, target != server);
            }
            else if (AppIsResponsibleFor(port))
            {
                // No listener, but the app keeps retrying the server: stop the app so a new start is clean.
                foreach (var id in _host.FindProcesses(AppProcess)) _host.KillTree(id);
            }
            else
            {
                return new(OllamaServerOutcome.NotRunning);
            }

            Task<bool> PortFree() => Task.FromResult(_host.FindListener(address, port) is null);
            async Task<bool> PortTaken() => !await PortFree().ConfigureAwait(false);

            if (!await WaitAsync(PortFree, StopTimeout, ct).ConfigureAwait(false))
                return new(OllamaServerOutcome.RestartedByOther);
            return await WaitAsync(PortTaken, RestartWatch, ct).ConfigureAwait(false)
                ? new(OllamaServerOutcome.RestartedByOther)
                : new(OllamaServerOutcome.Stopped);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(OllamaServerOutcome.Failed, ex.Message);
        }
    }

    /// <summary>
    /// Prefers what was stopped last on this port, then the desktop app (it applies the user's model folder and
    /// network settings), then "ollama serve". OLLAMA_HOST is left alone when it already names the right port,
    /// so a LAN binding such as 0.0.0.0 survives.
    /// </summary>
    private OllamaLaunch? PlanLaunch(IPAddress address, int port)
    {
        var defaultPort = port == ConfiguredPort(_host.OllamaHostVariable);
        var host = defaultPort ? null : new IPEndPoint(address, port).ToString();

        if (_lastStopped is { } last && last.Port == port && _host.FileExists(last.Path))
        {
            if (!last.IsApp) return new(last.Path, "serve", host);
            if (defaultPort) return new(last.Path, "hidden", null);
        }
        if (defaultPort && _host.FindExecutable(AppExecutable) is string app) return new(app, "hidden", null);
        return _host.FindExecutable(ServerExecutable) is string server ? new(server, "serve", host) : null;
    }

    private bool AppIsResponsibleFor(int port) =>
        port == ConfiguredPort(_host.OllamaHostVariable) && _host.FindProcesses(AppProcess).Count > 0;

    /// <summary>Port Ollama derives from OLLAMA_HOST: "host", "host:port", ":port" or a URL.</summary>
    public static int ConfiguredPort(string? ollamaHost)
    {
        var value = (ollamaHost ?? "").Trim().Trim('"', '\'');
        var fallback = DefaultPort;
        var scheme = value.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            fallback = value[..scheme].ToLowerInvariant() switch { "http" => 80, "https" => 443, _ => DefaultPort };
            value = value[(scheme + 3)..];
        }
        value = value.Split('/')[0];
        var colon = value.LastIndexOf(':');
        var isBareIpv6 = colon >= 0 && value.IndexOf(':') != colon && !value.Contains("]:");
        return colon >= 0 && !isBareIpv6 && int.TryParse(value[(colon + 1)..], out var port) && port is > 0 and <= 65535
            ? port
            : fallback;
    }

    internal static bool TryParse(string? endpoint, out IPAddress address, out int port)
    {
        address = IPAddress.Loopback;
        port = 0;
        var text = (endpoint ?? "").Trim();
        if (text.Length == 0) return false;
        if (!text.Contains("://")) text = "http://" + text; // same rule as OllamaClient
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp) return false;
        port = uri.Port;
        if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(uri.Host, out var parsed) || !IPAddress.IsLoopback(parsed)) return false;
        address = parsed;
        return true;
    }

    private static bool IsNamed(OllamaProcessInfo? process, string name) =>
        string.Equals(process?.Name, name, StringComparison.OrdinalIgnoreCase);

    private static string Describe(OllamaProcessInfo? process, int id) =>
        process is null ? $"PID {id}" : $"{process.Name} (PID {id})";

    private async Task<bool> WaitAsync(Func<Task<bool>> condition, TimeSpan timeout, CancellationToken ct)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (await condition().ConfigureAwait(false)) return true;
            if (watch.Elapsed >= timeout) return false;
            await Task.Delay(PollInterval, ct).ConfigureAwait(false);
        }
    }
}
