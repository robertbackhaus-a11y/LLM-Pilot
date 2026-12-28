using System.Net.Http;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot.Core.Basalt;

/// <summary>
/// Starts and stops the local Basalt server behind one endpoint. "basalt.exe serve" starts a Python server that listens
/// on the port, and that one starts the engine "basalt.exe --serve", which holds the VRAM. As with Ollama the process is
/// identified by the port, never by its name alone.
/// </summary>
public sealed class BasaltServerControl
{
    public const string ConfigFile = "basalt_config.json";
    private const string BasaltProcess = "basalt";

    private readonly IOllamaServerHost _host;
    private readonly Func<string, CancellationToken, Task<bool>> _isResponding;

    public BasaltServerControl(IOllamaServerHost? host = null, Func<string, CancellationToken, Task<bool>>? isResponding = null)
    {
        _host = host ?? new WindowsOllamaServerHost();
        _isResponding = isResponding ?? IsRespondingAsync;
    }

    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromSeconds(45);
    public TimeSpan StopTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Folder of the server that was stopped last, so that it can be started again without a setting.</summary>
    public string? LastFolder { get; private set; }

    public static string ExecutableIn(string folder) => Path.Combine(folder, "bin", "basalt.exe");

    /// <param name="folder">Installation folder with bin\basalt.exe and basalt_config.json.</param>
    public async Task<OllamaServerResult> StartAsync(string endpoint, string? folder, CancellationToken ct = default)
    {
        if (!OllamaServerControl.TryParse(endpoint, out var address, out var port)) return new(OllamaServerOutcome.NotLocal);
        try
        {
            if (_host.FindListener(address, port) is int listener)
                return await _isResponding(endpoint, ct).ConfigureAwait(false) ? new(OllamaServerOutcome.AlreadyRunning)
                    : InstallationOf(listener) is not null ? new(OllamaServerOutcome.NotResponding)
                    : new(OllamaServerOutcome.PortOwnedByOther, Describe(listener));

            if (string.IsNullOrWhiteSpace(folder)) folder = LastFolder;
            if (string.IsNullOrWhiteSpace(folder)) return new(OllamaServerOutcome.NotInstalled);
            folder = folder.Trim().Trim('"').TrimEnd('\\', '/');
            var config = Path.Combine(folder, ConfigFile);
            if (!_host.FileExists(ExecutableIn(folder)) || !_host.FileExists(config)) return new(OllamaServerOutcome.NotInstalled);

            // The command line wins over the port in the file, so the server answers where the dashboard asks.
            _host.Start(new OllamaLaunch(ExecutableIn(folder), $"serve --config \"{config}\" --port {port}", null, folder));
            // It answers at once and loads the model afterwards.
            return new(await WaitAsync(() => _isResponding(endpoint, ct), StartTimeout, ct).ConfigureAwait(false)
                ? OllamaServerOutcome.Started : OllamaServerOutcome.NotResponding);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return new(OllamaServerOutcome.Failed, ex.Message); }
    }

    public async Task<OllamaServerResult> StopAsync(string endpoint, CancellationToken ct = default)
    {
        if (!OllamaServerControl.TryParse(endpoint, out var address, out var port)) return new(OllamaServerOutcome.NotLocal);
        try
        {
            if (_host.FindListener(address, port) is not int listener) return new(OllamaServerOutcome.NotRunning);
            if (InstallationOf(listener) is not { } launcher) return new(OllamaServerOutcome.PortOwnedByOther, Describe(listener));
            if (Path.GetDirectoryName(Path.GetDirectoryName(launcher.Path)) is { Length: > 0 } folder) LastFolder = folder;
            _host.KillTree(launcher.Id);
            return new(await WaitAsync(() => Task.FromResult(_host.FindListener(address, port) is null), StopTimeout, ct).ConfigureAwait(false)
                ? OllamaServerOutcome.Stopped : OllamaServerOutcome.RestartedByOther);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return new(OllamaServerOutcome.Failed, ex.Message); }
    }

    /// <summary>
    /// The outermost basalt.exe above the listening process, reached through Python processes only. Null when there is
    /// none: then the port belongs to another program, or to a Basalt started in a way this class must not guess about.
    /// </summary>
    private OllamaProcessInfo? InstallationOf(int listener)
    {
        OllamaProcessInfo? found = null;
        var seen = new HashSet<int>();
        for (var id = listener; id > 0 && seen.Add(id);)
        {
            if (_host.GetProcess(id) is not { } process) break;
            var basalt = process.Name.Equals(BasaltProcess, StringComparison.OrdinalIgnoreCase);
            if (!basalt && !process.Name.StartsWith("python", StringComparison.OrdinalIgnoreCase)) break;
            if (basalt) found = process;
            id = process.ParentId;
        }
        return found;
    }

    private string Describe(int id) => _host.GetProcess(id) is { } process ? $"{process.Name} (PID {id})" : $"PID {id}";

    private static async Task<bool> IsRespondingAsync(string endpoint, CancellationToken ct)
    {
        try
        {
            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) };
            using var response = await http.GetAsync((endpoint.Contains("://") ? endpoint : "http://" + endpoint).TrimEnd('/') + "/health", ct).ConfigureAwait(false);
            return BasaltClient.IsBasalt(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; } // probe timeout
    }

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
